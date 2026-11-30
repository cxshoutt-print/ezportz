#requires -Version 5.1
# Recheck a finished owned run whose isolated-profile closure was held during exit.
# The original failed run result is preserved. This never repairs performance data.
param(
 [Parameter(Mandatory=$true)][string]$ConfigPath,
 [Parameter(Mandatory=$true)][ValidatePattern('^[0-9a-f]{32}$')][string]$RunId
)
$ErrorActionPreference='Stop'
$utf8=New-Object Text.UTF8Encoding($false)
$cfg=Get-Content -Raw -LiteralPath $ConfigPath|ConvertFrom-Json
if($cfg.schemaVersion -ne 1){throw 'Unsupported configuration'}
function Hash([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash}
function Plain([string]$path){
 $at=[IO.Path]::GetFullPath($path)
 while($at){if((Test-Path -LiteralPath $at) -and ((Get-Item -LiteralPath $at -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Reparse paths are not allowed'};$at=[IO.Path]::GetDirectoryName($at)}
}
function Need([string]$path,[string]$hash){
 Plain $path
 if(-not $hash -or (Hash $path) -ine $hash){throw ('Pinned file changed: '+[IO.Path]::GetFileName($path))}
}
function Source-Stamp([string]$repo){
 $head=[string](& git -C $repo rev-parse HEAD);if($LASTEXITCODE -ne 0){throw 'Cannot resolve source HEAD'}
 $paths=@(& git -C $repo ls-files --cached --others --exclude-standard);if($LASTEXITCODE -ne 0){throw 'Cannot list source inputs'}
 $rows=New-Object 'Collections.Generic.List[string]'
 foreach($rel in $paths){if($rel -match '^(crates/|apps/|xtask/|Cargo\.(toml|lock)$|rust-toolchain|\.cargo/)' -and [IO.File]::Exists((Join-Path $repo $rel))){$rows.Add($rel+' '+(Hash (Join-Path $repo $rel)))}}
 $sha=[Security.Cryptography.SHA256]::Create()
 try{$fp=[BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes(($rows -join "`n")))).Replace('-','')}finally{$sha.Dispose()}
 [pscustomobject]@{head=$head.Trim();fingerprint=$fp;files=$rows.Count}
}
function Same-Lifetime([int]$processId,[string]$birth){
 try{$p=Get-Process -Id $processId -ErrorAction Stop;return $p.StartTime.ToUniversalTime().ToFileTimeUtc().ToString() -ceq $birth}catch{return $false}
}
$state=[IO.Path]::GetFullPath([string]$cfg.stateRoot).TrimEnd('\')
$dir=Join-Path $state ('runs\'+$RunId)
Plain $dir
$resultPath=Join-Path $dir 'result.json'
$repairPath=Join-Path $dir 'closure-reconciliation.json'
if(Test-Path -LiteralPath $repairPath){throw 'A reconciliation record already exists; inspect it before another attempt'}
$run=Get-Content -Raw -LiteralPath $resultPath|ConvertFrom-Json
if($run.runId -cne $RunId -or -not $run.finishedUtc -or $run.closureComplete -ne $true -or $run.activeAfterDrain -ne 0 -or $run.assignedBeforeResume -ne $true -or $run.cancelled -ne $true){throw 'Run does not have the required finished owned-job proof'}
if($run.error -cne 'A game is still running; clone preparation/closure held.' -or $run.normalRuntimeUnchanged -ne $true -or $run.sourceUnchanged -ne $true){throw 'Only the known deferred-profile-closure case can be reconciled'}
if($run.candidate.sha256 -notmatch '^[A-Fa-f0-9]{64}$' -or $run.candidate.commit -notmatch '^[a-f0-9]{40}$' -or -not $run.nativePid -or -not $run.nativeCreationFileTime){throw 'Incomplete candidate/lifetime identity'}
$expectedProof=Join-Path ([string]$cfg.profileProofRoot) ('wb-'+$RunId+'-settings.json')
if($run.profileProof -ine $expectedProof){throw 'Profile proof is not the exact run-bound configured path'}
$mutex=New-Object Threading.Mutex($false,'Local\VIctory-GTA6-Laptop-Play')
$held=$false
$locks=New-Object 'Collections.Generic.List[IO.FileStream]'
try {
 try{$held=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$held=$true}
 if(-not $held){throw 'Another controlled task is active'}
 if(Get-Process -Name victory,victory_sm,cargo,rustc -ErrorAction SilentlyContinue){throw 'A runtime or compiler is active; reconciliation held'}
 if(Same-Lifetime ([int]$run.nativePid) ([string]$run.nativeCreationFileTime)){throw 'The original root process is still alive'}
 Need ([string]$cfg.profileHelperPath) ([string]$cfg.profileHelperSha256)
 Need ([string]$run.candidate.path) ([string]$run.candidate.sha256)
 foreach($file in @($cfg.protectedFiles)){
  Need ([string]$file.path) ([string]$file.sha256)
  $locks.Add([IO.File]::Open([string]$file.path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
  Need ([string]$file.path) ([string]$file.sha256)
 }
 $before=Source-Stamp ([string]$run.candidate.sourceRoot)
 if($before.head -cne $run.sourceBefore.head -or $before.fingerprint -cne $run.sourceBefore.fingerprint){throw 'Source differs from the finished run'}
 $originalHash=Hash $resultPath
 & ([string]$cfg.profileHelperPath) -Action Close -Name ('wb-'+$RunId)
 $profile=Get-Content -Raw -LiteralPath $expectedProof|ConvertFrom-Json
 if($profile.Closed -ne $true -or $profile.NormalProfileUnchanged -ne $true -or $profile.Error){throw 'Profile preservation was not certified'}
 $after=Source-Stamp ([string]$run.candidate.sourceRoot)
 if($after.head -cne $before.head -or $after.fingerprint -cne $before.fingerprint){throw 'Source changed during reconciliation'}
 foreach($file in @($cfg.protectedFiles)){Need ([string]$file.path) ([string]$file.sha256)}
 Need ([string]$run.candidate.path) ([string]$run.candidate.sha256)
 if((Hash $resultPath) -ine $originalHash){throw 'Original result changed during reconciliation'}
 $repair=[ordered]@{
  schemaVersion=1;kind='profile-closure-reconciliation';runId=$RunId;finishedUtc=[DateTime]::UtcNow.ToString('o')
  complete=$true;closureComplete=$true;normalRuntimeUnchanged=$true;normalProfileUnchanged=$true;sourceUnchanged=$true
  originalResultSha256=$originalHash;originalRunComplete=[bool]$run.complete;originalError=$run.error
  nativePid=$run.nativePid;nativeCreationFileTime=$run.nativeCreationFileTime;runtimeSha256=$run.candidate.sha256;candidateCommit=$run.candidate.commit
  nativeExitCodeObserved=$null;nativeExitCodeNote='Original retained-handle exit code was unavailable; no value has been inferred'
  profileProofPath=$expectedProof;profileProofSha256=(Hash $expectedProof);sourceAfter=$after
  checks=@('owned job was empty before original completion','original root lifetime is gone','play mutex held','no runtime or compiler active','pinned profile helper closed exact clone','normal profile verified','normal runtime hashes verified under read locks','runtime candidate and source unchanged','original failed result retained')
  performanceQualified=$false
 }
 $stream=[IO.File]::Open($repairPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 try{$bytes=$utf8.GetBytes(($repair|ConvertTo-Json -Depth 6));$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
 $repair|ConvertTo-Json -Depth 6
} finally {
 foreach($handle in $locks){$handle.Dispose()}
 if($held){$mutex.ReleaseMutex()}
 $mutex.Dispose()
}
