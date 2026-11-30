#requires -Version 5.1
<#
.SYNOPSIS
Builds Foxhound Workbench with an already-installed .NET Framework compiler.
.DESCRIPTION
Creates a fresh bundle, source manifest, compiler logs and contract receipt outside
the repository. Installs nothing, downloads no SDK, launches no game, and leaves
the user's current configuration unchanged. The generated config is a setup seed.
#>
[CmdletBinding()]
param(
    [string]$OutputRoot,
    [string]$CompilerPath,
    [ValidateRange(10,600)][int]$CompilerTimeoutSeconds=120,
    [ValidateRange(5,120)][int]$ContractTimeoutSeconds=30
)
$ErrorActionPreference='Stop'
$utf8=New-Object Text.UTF8Encoding($false)
$sourceRoot=[IO.Path]::GetFullPath($PSScriptRoot)
$repositoryRoot=[IO.Path]::GetFullPath((Split-Path -Parent $sourceRoot))
$buildMutex=$null
$ownsMutex=$false
$locks=New-Object 'System.Collections.Generic.List[System.IO.FileStream]'
$receipt=$null
$receiptPath=$null
$exitStatus=1

function Utc { [DateTime]::UtcNow.ToString('o') }
function Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
function Plain-Path([string]$Path) {
    $at=[IO.Path]::GetFullPath($Path)
    while($at){
        if(Test-Path -LiteralPath $at){
            if((Get-Item -LiteralPath $at -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){
                throw ('A reparse path cannot be used for build outputs: '+$at)
            }
        }
        $at=[IO.Path]::GetDirectoryName($at)
    }
}
function Is-Within([string]$Path,[string]$Root) {
    $p=[IO.Path]::GetFullPath($Path).TrimEnd('\','/')
    $r=[IO.Path]::GetFullPath($Root).TrimEnd('\','/')
    return ($p -ieq $r -or $p.StartsWith($r+'\',[StringComparison]::OrdinalIgnoreCase))
}
function Write-Json([string]$Path,$Value) {
    $temp=$Path+'.tmp'
    [IO.File]::WriteAllText($temp,($Value|ConvertTo-Json -Depth 24),$utf8)
    if([IO.File]::Exists($Path)){[IO.File]::Replace($temp,$Path,[NullString]::Value)}
    else{[IO.File]::Move($temp,$Path)}
}
function Save-Receipt {
    if($receipt -and $receiptPath){$receipt.updatedUtc=Utc;Write-Json $receiptPath $receipt}
}
function Quote-Argument([string]$Value) {
    if($null -eq $Value){$Value=''}
    if($Value.IndexOf([char]0) -ge 0){throw 'NUL is not a command argument'}
    $b=New-Object Text.StringBuilder
    [void]$b.Append('"')
    $slashes=0
    foreach($c in $Value.ToCharArray()){
        if($c -eq [char]92){$slashes++;continue}
        if($c -eq [char]34){[void]$b.Append([char]92,($slashes*2+1));[void]$b.Append([char]34)}
        else{[void]$b.Append([char]92,$slashes);[void]$b.Append($c)}
        $slashes=0
    }
    [void]$b.Append([char]92,($slashes*2))
    [void]$b.Append('"')
    return $b.ToString()
}
function Run-Native([string]$File,[string[]]$Arguments,[string]$WorkingDirectory,[string]$LogPrefix,[int]$TimeoutSeconds) {
    $argumentLine=($Arguments|ForEach-Object {Quote-Argument $_}) -join ' '
    $p=$null
    $identity=[ordered]@{pid=$null;creationFileTime=$null;exitCode=$null;timedOut=$false;exited=$false;closureVerified=$false;updatedUtc=(Utc);closureError=$null}
    try {
        $start=@{FilePath=$File;ArgumentList=$argumentLine;WorkingDirectory=$WorkingDirectory;RedirectStandardOutput=($LogPrefix+'.stdout.log');RedirectStandardError=($LogPrefix+'.stderr.log');WindowStyle='Hidden';PassThru=$true}
        $p=Start-Process @start
        [void]$p.Handle
        $identity.pid=$p.Id
        $identity.creationFileTime=$p.StartTime.ToUniversalTime().ToFileTimeUtc().ToString()
        if(-not $p.WaitForExit($TimeoutSeconds*1000)){
            $identity.timedOut=$true
            $p.Kill() # This exact Process object was created by this function.
            if(-not $p.WaitForExit(10000)){throw 'The owned build/check process did not exit after termination'}
            $p.WaitForExit()
            $identity.exited=$true
            $identity.closureVerified=$true
            $identity.updatedUtc=Utc
            $identity.exitCode=$p.ExitCode
            Write-Json ($LogPrefix+'.process.json') $identity
            throw ('The owned process exceeded '+$TimeoutSeconds+' seconds. Logs and identity were retained.')
        }
        $p.WaitForExit() # Drain redirected output before accepting the result.
        $identity.exited=$true
        $identity.closureVerified=$true
        $identity.updatedUtc=Utc
        $identity.exitCode=$p.ExitCode
        Write-Json ($LogPrefix+'.process.json') $identity
        return [pscustomobject]$identity
    } finally {
        if($p){
            # Never abandon the exact process or release the outer mutex while its exit is unverified.
            $observedExit=$false
            while(-not $observedExit){
                try {
                    $observedExit=$p.HasExited
                    if(-not $observedExit){
                        try{$p.Kill()}catch{$identity.closureError=$_.Exception.Message}
                        $observedExit=$p.WaitForExit(1000)
                    }
                } catch {
                    $identity.closureError=$_.Exception.Message
                    Start-Sleep -Milliseconds 1000
                }
                $identity.updatedUtc=Utc
                $identity.exited=$observedExit
                $identity.closureVerified=$observedExit
                try{Write-Json ($LogPrefix+'.process.json') $identity}catch{
                    # A logging error cannot justify releasing a known-live owned process.
                    $identity.closureError='Identity receipt write failed: '+$_.Exception.Message
                }
            }
            try {
                $p.WaitForExit()
                $identity.exitCode=$p.ExitCode
                $identity.updatedUtc=Utc
                $identity.exited=$true
                $identity.closureVerified=$true
                Write-Json ($LogPrefix+'.process.json') $identity
            } finally {$p.Dispose()}
        }
    }
}

try {
    if(-not $OutputRoot){
        $localAppDataDirectory=[Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
        if(-not $localAppDataDirectory){throw 'Specify an absolute OutputRoot outside the repository'}
        $OutputRoot=Join-Path $localAppDataDirectory 'FoxhoundWorkbench\builds'
    }
    $OutputRoot=[IO.Path]::GetFullPath($OutputRoot)
    if(Is-Within $OutputRoot $repositoryRoot){throw 'OutputRoot must be outside the source repository'}
    Plain-Path $OutputRoot

    if(-not $CompilerPath){
        $windowsDirectory=[Environment]::GetFolderPath([Environment+SpecialFolder]::Windows)
        $CompilerPath=Join-Path $windowsDirectory 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
        if(-not [IO.File]::Exists($CompilerPath)){
            $CompilerPath=Join-Path $windowsDirectory 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
        }
    }
    $CompilerPath=[IO.Path]::GetFullPath($CompilerPath)
    if(-not [IO.File]::Exists($CompilerPath)){throw 'An existing .NET Framework C# 5 compiler is required; this script installs nothing'}

    $buildMutex=New-Object Threading.Mutex($false,'Local\VIctory-GTA6-Laptop-Play')
    try{$ownsMutex=$buildMutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$ownsMutex=$true}
    if(-not $ownsMutex){throw 'A managed runtime/build owns the mutex; finish that task before building the launcher'}
    if(Get-Process -Name victory,victory_sm,cargo,rustc -ErrorAction SilentlyContinue){
        throw 'A runtime or renderer compiler is active; finish it before building the launcher'
    }

    $buildId=[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+([Guid]::NewGuid().ToString('N').Substring(0,8))
    $buildDirectory=Join-Path $OutputRoot $buildId
    $bundleDirectory=Join-Path $buildDirectory 'app'
    [void][IO.Directory]::CreateDirectory($bundleDirectory)
    $receiptPath=Join-Path $buildDirectory 'build-receipt.json'
    $receipt=[ordered]@{
        schemaVersion=1;kind='foxhound-workbench-build';buildId=$buildId;startedUtc=(Utc);updatedUtc=(Utc);finishedUtc=$null
        state='preparing';complete=$false;sourceRoot=$sourceRoot;repositoryRoot=$repositoryRoot
        compilerPath=$CompilerPath;compilerSha256=(Sha $CompilerPath);compilerResult=$null
        applicationPath=(Join-Path $bundleDirectory 'FoxhoundWorkbench.exe');applicationSha256=$null
        contractResult=$null;contractReportPath=(Join-Path $buildDirectory 'ui-contract-checks.json')
        sourceManifestPath=(Join-Path $buildDirectory 'source-manifest.json');sourceUnchanged=$false
        generatedConfigPath=(Join-Path $buildDirectory 'workbench.config.generated.json');configurationReadyForGame=$false
        downloadsPerformed=$false;toolchainInstalled=$false;gameLaunched=$false;error=$null
    }
    Save-Receipt

    $compileNames=@('WorkbenchLauncher.cs','PortWatchClient.cs','PortWatchBrowserBridge.cs','LocalProgress.cs')
    $bundleNames=@(
        'WorkbenchController.ps1','OwnedNativeProcess.cs','WorkbenchTelemetry.cs','PortWatchClient.cs',
        'PortWatchBrowserBridge.cs','WorkbenchLauncher.cs','Toolkit.ps1','UI-CONTRACT.md',
        'README.md','workbench.config.example.json','Build-Workbench.ps1','LocalProgress.cs',
        'Reconcile-WorkbenchClosure.ps1','Update-LocalProgress.ps1','PERFORMANCE-PLAN.md'
    )
    $names=@($bundleNames|Sort-Object -Unique)
    $manifest=@()
    foreach($name in $names){
        $path=Join-Path $sourceRoot $name
        if(-not [IO.File]::Exists($path)){throw ('Required package file is missing: '+$name)}
        $stream=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        $locks.Add($stream)
        $manifest += [pscustomobject]@{path=$name;length=$stream.Length;sha256=(Sha $path)}
        if([IO.Path]::GetExtension($path) -ieq '.ps1'){
            $tokens=$null;$errors=$null
            [void][System.Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$errors)
            if($errors.Count){throw ('PowerShell syntax errors in '+$name+': '+($errors.Message -join '; '))}
        }
    }
    Write-Json $receipt.sourceManifestPath @($manifest)
    $compilerArguments=@('/nologo','/target:winexe','/platform:x64','/langversion:5','/codepage:65001','/optimize+','/warn:4',
        '/main:PortWatchWorkbench.WorkbenchProgram',('/out:'+(Quote-Argument $receipt.applicationPath)),
        '/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll',
        '/reference:System.Windows.Forms.dll','/reference:System.Web.Extensions.dll')
    foreach($name in $compileNames){$compilerArguments+=(Quote-Argument (Join-Path $sourceRoot $name))}
    $responseFile=Join-Path $buildDirectory 'compiler.rsp'
    [IO.File]::WriteAllLines($responseFile,[string[]]$compilerArguments,$utf8)
    $receipt.state='compiling';Save-Receipt
    $receipt.compilerResult=Run-Native $CompilerPath @('@'+$responseFile) $sourceRoot (Join-Path $buildDirectory 'compiler') $CompilerTimeoutSeconds
    if($receipt.compilerResult.exitCode -ne 0){throw 'C# compilation failed; see compiler stdout/stderr logs'}
    if(-not [IO.File]::Exists($receipt.applicationPath)){throw 'The compiler returned without producing the launcher'}
    $receipt.applicationSha256=Sha $receipt.applicationPath

    $receipt.state='checking-contracts';Save-Receipt
    $receipt.contractResult=Run-Native $receipt.applicationPath @('--self-test-output',$receipt.contractReportPath) $bundleDirectory (Join-Path $buildDirectory 'contracts') $ContractTimeoutSeconds
    if($receipt.contractResult.exitCode -ne 0){throw 'Headless UI contract checks failed'}
    if(-not [IO.File]::Exists($receipt.contractReportPath)){throw 'The contract-check result was not written'}
    $check=Get-Content -LiteralPath $receipt.contractReportPath -Raw|ConvertFrom-Json
    $expected=@(
        'nullable_native_and_vendor_fps_are_independent','freshness_expires_and_future_time_does_not_claim_live',
        'unknown_logical_cpu_values_keep_their_indices','controller_receipt_requires_exact_request_and_action',
        'argv_quotes_and_trailing_backslashes_round_trip','stale_or_owned_session_blocks_new_exclusive_work',
        'controller_authorized_stop_cancel_survive_pending_request','effective_resolution_and_upscaling_are_not_inferred',
        'local_goal_credit_requires_current_runtime_subject'
    )
    if($check.kind -cne 'workbench-contract-checks' -or $check.passed -ne $expected.Count -or $check.failed -ne 0 -or
       @($check.checks).Count -ne $expected.Count -or @(Compare-Object $expected @($check.checks) -CaseSensitive).Count -ne 0 -or
       $check.controllerInvoked -ne $false -or $check.browserInitialized -ne $false -or $check.networkInvoked -ne $false){
        throw 'The actual contract-check receipt did not satisfy the required check identities/counts'
    }

    $receipt.state='packaging';Save-Receipt
    foreach($entry in $manifest){
        $original=Join-Path $sourceRoot $entry.path
        if((Sha $original) -ine $entry.sha256){throw ('Source changed during build: '+$entry.path)}
        [IO.File]::Copy($original,(Join-Path $bundleDirectory $entry.path),$false)
    }
    $pins=[ordered]@{}
    foreach($entry in $manifest){$pins[$entry.path]=$entry.sha256}
    Write-Json (Join-Path $buildDirectory 'source-pins.json') $pins
    $config=Get-Content -LiteralPath (Join-Path $sourceRoot 'workbench.config.example.json') -Raw|ConvertFrom-Json
    $config.controllerPath=Join-Path $bundleDirectory 'WorkbenchController.ps1'
    $config.stateRoot=Join-Path $buildDirectory 'state'
    $config.statusPath=Join-Path $config.stateRoot 'status.json'
    $config.repositoryRoot=$repositoryRoot
    $config.ownedHelperSha256=$pins['OwnedNativeProcess.cs']
    $config.telemetrySha256=$pins['WorkbenchTelemetry.cs']
    $config.portWatchClientSha256=$pins['PortWatchClient.cs']
    $config.toolkitSha256=$pins['Toolkit.ps1']
    if($pins.Contains('LocalProgress.cs')){$config.localProgressSha256=$pins['LocalProgress.cs']}
    Write-Json $receipt.generatedConfigPath $config
    $receipt.sourceUnchanged=$true
    $receipt.complete=$true
    $receipt.state='complete'
    $receipt.finishedUtc=Utc
    Save-Receipt
    $exitStatus=0
    Write-Output ('Launcher built: '+$receipt.applicationPath)
    Write-Output ('Actual build/check receipt: '+$receiptPath)
    Write-Output ('Configuration seed: '+$receipt.generatedConfigPath)
    Write-Output 'Complete the game/profile/toolchain paths and hashes before Play. No game, SDK download or installation was performed.'
} catch {
    if($receipt){$receipt.complete=$false;$receipt.state='failed';$receipt.error=$_.Exception.Message;$receipt.finishedUtc=Utc;Save-Receipt}
    Write-Error -Message $_.Exception.Message -ErrorAction Continue
} finally {
    foreach($stream in $locks){$stream.Dispose()}
    if($ownsMutex -and $buildMutex){$buildMutex.ReleaseMutex()}
    if($buildMutex){$buildMutex.Dispose()}
}
exit $exitStatus
