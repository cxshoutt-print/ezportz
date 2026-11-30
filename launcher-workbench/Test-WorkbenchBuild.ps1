#requires -Version 5.1
param([Parameter(Mandatory=$true)][string]$OutputRoot)
# Exercises the real controller helpers with private files and Cargo JSON fixtures.
# It never launches Cargo, a game, a browser, or the controller's startup path.
$ErrorActionPreference='Stop'
if($env:OS -ne 'Windows_NT'){throw 'These filesystem fixtures require Windows PowerShell 5.1'}
$controller=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\WorkbenchController.ps1'))
$tokens=$null;$parseErrors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($controller,[ref]$tokens,[ref]$parseErrors)
if($parseErrors.Count -ne 0){throw ('Controller syntax errors: '+($parseErrors.Message -join '; '))}
$names=@('Hash','Need-Hash','Plain-Path','Private-Path','Write-Json','Load-Json','Hold','Build-CacheKey','New-BuildPlan','Open-BuildCache','Read-BuildArtifact','Get-CandidateRuntimeFiles','Copy-BuildCandidate','Build-CancelRequested','Promote-BuildCandidate')
$definitions=@(foreach($name in $names){
 $matches=@($ast.FindAll({param($node)$node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $name},$true))
 if($matches.Count -ne 1){throw ('Expected one production helper: '+$name)}
 $matches[0].Extent.Text
})
. ([scriptblock]::Create(($definitions -join [Environment]::NewLine)))
$utf8=New-Object Text.UTF8Encoding($false)
$OutputRoot=[IO.Path]::GetFullPath($OutputRoot).TrimEnd('\')
$sourceRoot=[IO.Path]::GetDirectoryName($controller).TrimEnd('\')
if($OutputRoot -ieq $sourceRoot -or $OutputRoot.StartsWith($sourceRoot+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Fixture outputs must be outside the launcher source'}
Plain-Path $OutputRoot
$stateRoot=Join-Path $OutputRoot ('build-contract-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($stateRoot)
$locks=New-Object 'Collections.Generic.List[IO.FileStream]'
$checks=New-Object 'Collections.Generic.List[object]'
$mutex=New-Object Threading.Mutex($false,'Local\VIctory-GTA6-Laptop-Play');$held=$false
function Assert([bool]$condition,[string]$message){if(-not $condition){throw $message}}
function Reject([scriptblock]$body,[string]$message){$failed=$false;try{& $body|Out-Null}catch{$failed=$true};Assert $failed $message}
function Close-HeldFiles {foreach($handle in $locks){$handle.Dispose()};$locks.Clear()}
function Check([string]$name,[scriptblock]$body){
 try{& $body;$checks.Add([ordered]@{name=$name;passed=$true;error=$null})}
 catch{$checks.Add([ordered]@{name=$name;passed=$false;error=$_.Exception.Message})}
 finally{Close-HeldFiles}
}
function Fixture([string]$name){
 $root=Join-Path $stateRoot $name;$repo=Join-Path $root 'repo';$bin=Join-Path $root 'toolchain\bin'
 [void][IO.Directory]::CreateDirectory((Join-Path $repo 'apps\victory\src'));[void][IO.Directory]::CreateDirectory($bin)
 foreach($file in @('cargo.exe','rustc.exe','rustc_driver-fixture.dll','std-fixture.dll')){[IO.File]::WriteAllText((Join-Path $bin $file),('fixture compiler '+$file),$utf8)}
 [IO.File]::WriteAllText((Join-Path $repo 'apps\victory\src\main.rs'),'source-v1',$utf8)
 [IO.File]::WriteAllText((Join-Path $repo 'apps\victory\Cargo.toml'),'fixture manifest',$utf8)
 $plan=New-BuildPlan $repo (Join-Path $bin 'cargo.exe') $bin $root
 Open-BuildCache $plan
 [void][IO.Directory]::CreateDirectory((Join-Path $plan.target 'dist'))
 $exe=Join-Path $plan.target 'dist\victory.exe';[IO.File]::WriteAllText($exe,'fixture executable v1',$utf8)
 $base=Join-Path $root 'base';[void][IO.Directory]::CreateDirectory($base)
 $baseExe=Join-Path $base 'victory.exe';[IO.File]::WriteAllText($baseExe,'previous qualified executable',$utf8)
 return [pscustomobject]@{root=$root;repo=$repo;bin=$bin;plan=$plan;exe=$exe;base=[pscustomobject]@{path=$baseExe;sha256=(Hash $baseExe);runtimeFiles=@()};source=[pscustomobject]@{head=('a'*40);fingerprint=('b'*64)}}
}
function Artifact($fixture,[bool]$withPdb=$false){
 $files=@($fixture.exe)
 if($withPdb){$pdb=Join-Path $fixture.plan.target 'dist\victory.pdb';[IO.File]::WriteAllText($pdb,'fixture symbols v1',$utf8);$files+=$pdb}
 return [ordered]@{reason='compiler-artifact';package_id='path+file:///fixture/apps/victory#0.0.0';manifest_path=(Join-Path $fixture.repo 'apps\victory\Cargo.toml');target=[ordered]@{name='victory';kind=@('bin');crate_types=@('bin');src_path=(Join-Path $fixture.repo 'apps\victory\src\main.rs')};profile=[ordered]@{opt_level='3';debug_assertions=$false;test=$false};features=@();filenames=$files;executable=$fixture.exe;fresh=$true}
}
function Cargo-Log($fixture,[object[]]$records){
 $path=Join-Path $fixture.root ([Guid]::NewGuid().ToString('N')+'.jsonl')
 $lines=@(foreach($record in $records){$record|ConvertTo-Json -Depth 12 -Compress})
 [IO.File]::WriteAllText($path,($lines -join [Environment]::NewLine),$utf8)
 return $path
}
function Proof($fixture,[bool]$withPdb=$false){
 $log=Cargo-Log $fixture @((Artifact $fixture $withPdb),[ordered]@{reason='build-finished';success=$true})
 return Read-BuildArtifact $log $fixture.repo $fixture.plan.target
}
function Snapshot($fixture,$proof){
 $id=[Guid]::NewGuid().ToString('N');$directory=Join-Path $stateRoot ('runs\'+$id)
 [void][IO.Directory]::CreateDirectory($directory)
 return Copy-BuildCandidate $proof $fixture.plan $fixture.source @(Get-CandidateRuntimeFiles $fixture.base) $directory $id
}
function Successful-Run($selection){
 return [pscustomobject]@{runId=$selection.buildRunId;action='build';complete=$true;closureComplete=$true;rootExitObserved=$true;assignedBeforeResume=$true;nativeExitCode=0;activeAfterDrain=0;timedOut=$false;forcedChildCleanup=$false;cancelled=$false;error=$null;normalRuntimeUnchanged=$true;normalProfileUnchanged=$true;sourceUnchanged=$true;buildSourceUnchanged=$true;builtCandidate=$selection;candidatePromoted=$false}
}
try{
 try{$held=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$held=$true}
 if(-not $held -or @(Get-Process -Name victory,victory_sm,cargo,rustc -ErrorAction SilentlyContinue).Count -ne 0){throw 'Run the focused fixtures only when the runtime/build admission gate is free'}
 Check 'dependency_cache_reuses_across_source_revisions' {
  $f=Fixture 'cache-reuse';$marker=Join-Path $f.plan.target 'dependency.marker'
  $segment=[IO.Path]::GetFileName($f.plan.directory)
  Assert ($segment.Length -eq 20 -and $segment -ceq $f.plan.key.Substring(0,20) -and $f.plan.key.Length -eq 64) 'The cache path must use 20 hex characters while retaining its full identity'
  [IO.File]::WriteAllText($marker,'retained dependency',$utf8)
  [IO.File]::WriteAllText((Join-Path $f.repo 'apps\victory\src\main.rs'),'source-v2',$utf8)
  $next=New-BuildPlan $f.repo (Join-Path $f.bin 'cargo.exe') $f.bin $f.root
  Open-BuildCache $next
  Assert ($next.key -ceq $f.plan.key -and $next.target -ceq $f.plan.target -and $next.reused) 'A source-only change discarded the dependency cache'
  Assert ([IO.File]::ReadAllText($marker) -ceq 'retained dependency') 'Reopening the cache replaced existing dependencies'
  # Simulate a distinct full key with the same directory prefix. It must not
  # adopt the first cache, even though its shortened path is identical.
  $collision=$next|ConvertTo-Json -Depth 16|ConvertFrom-Json
  $last=$(if($next.key.EndsWith('0')){'1'}else{'0'})
  $collision.key=$next.key.Substring(0,63)+$last
  Reject {Open-BuildCache $collision} 'A same-prefix cache with a different full identity was adopted'
  Assert ((Build-CacheKey (Load-Json $next.identityPath)) -ceq $next.key -and [IO.File]::ReadAllText($marker) -ceq 'retained dependency') 'Collision rejection changed the existing cache'
 }
 Check 'cache_identity_separates_toolchains_and_flags' {
  $f=Fixture 'cache-identity'
  [IO.File]::WriteAllText((Join-Path $f.bin 'rustc.exe'),'compiler-v2',$utf8)
  $next=New-BuildPlan $f.repo (Join-Path $f.bin 'cargo.exe') $f.bin $f.root
  Assert ($next.key -cne $f.plan.key) 'A different compiler reused the prior identity'
  $identity=$f.plan.identity|ConvertTo-Json -Depth 12|ConvertFrom-Json
  $identity.rustFlags[-1]='target-cpu=x86-64-v2'
  Assert ((Build-CacheKey $identity) -cne $f.plan.key) 'Different code-generation flags reused the prior identity'
  $other=Join-Path $f.root 'other-repo';[void][IO.Directory]::CreateDirectory($other)
  $otherPlan=New-BuildPlan $other (Join-Path $f.bin 'cargo.exe') $f.bin $f.root
  Assert ($otherPlan.key -cne $next.key) 'A different repository shared the target'
 }
 Check 'current_cargo_receipt_required_for_cached_artifacts' {
  $f=Fixture 'cargo-proof';$good=Artifact $f;$end=[ordered]@{reason='build-finished';success=$true}
  $missing=Cargo-Log $f @($end)
  Reject {Read-BuildArtifact $missing $f.repo $f.plan.target} 'A leftover executable was accepted without an artifact'
  $unfinished=Cargo-Log $f @($good)
  Reject {Read-BuildArtifact $unfinished $f.repo $f.plan.target} 'A missing build-finished record was accepted'
  $wrong=$good|ConvertTo-Json -Depth 12|ConvertFrom-Json;$wrong.manifest_path=Join-Path $f.repo 'other\Cargo.toml'
  $wrongLog=Cargo-Log $f @($wrong,$end)
  Reject {Read-BuildArtifact $wrongLog $f.repo $f.plan.target} 'A different package artifact was accepted'
  $wrong.executable=Join-Path $f.root 'unrelated.exe';$wrong.manifest_path=$good.manifest_path
  $wrongLog=Cargo-Log $f @($wrong,$end)
  Reject {Read-BuildArtifact $wrongLog $f.repo $f.plan.target} 'An unrelated executable was accepted'
  $duplicate=Cargo-Log $f @($good,$good,$end)
  Reject {Read-BuildArtifact $duplicate $f.repo $f.plan.target} 'Contradictory duplicate artifacts were accepted'
  $failed=Cargo-Log $f @($good,[ordered]@{reason='build-finished';success=$false})
  Reject {Read-BuildArtifact $failed $f.repo $f.plan.target} 'An unsuccessful build-finished record was accepted'
  $proof=Proof $f
  Assert ($proof.artifact.fresh -eq $true -and $proof.executable -ieq $f.exe) 'A valid current Cargo fresh artifact was rejected'
 }
 Check 'candidate_snapshot_stays_immutable_across_cache_reuse' {
  $f=Fixture 'immutable-copy';$one=Snapshot $f (Proof $f $true)
  $oldHash=Hash $one.path;$oldManifest=Hash $one.artifactManifestPath
  Assert (@($one.runtimeFiles|Where-Object{$_.relativePath -ceq 'victory.pdb'}).Count -eq 1) 'A current-artifact PDB was not copied'
  Close-HeldFiles
  [IO.File]::WriteAllText($f.exe,'fixture executable v2',$utf8)
  $two=Snapshot $f (Proof $f)
  Assert ($one.path -ine $two.path -and $one.sha256 -ine $two.sha256) 'Different builds did not get separate snapshots'
  Assert ((Hash $one.path) -ceq $oldHash -and (Hash $one.artifactManifestPath) -ceq $oldManifest) 'Cache reuse modified a previously selected snapshot'
  Assert (-not [IO.File]::Exists((Join-Path ([IO.Path]::GetDirectoryName($two.path)) 'victory.pdb'))) 'An unreported stale PDB leaked out of the cache'
  $runDirectory=[IO.Path]::GetDirectoryName([IO.Path]::GetDirectoryName($one.path))
  Reject {Copy-BuildCandidate (Proof $f) $f.plan $f.source @() $runDirectory $one.buildRunId} 'A prior immutable snapshot was overwritten'
 }
 Check 'promotion_preserves_selection_on_failure_or_late_cancel' {
  $f=Fixture 'promotion';$selection=Snapshot $f (Proof $f)
  $selectedPath=Join-Path $stateRoot 'selected-candidate.json'
  Write-Json $selectedPath ([ordered]@{path=$f.base.path;sha256=$f.base.sha256})
  $original=Hash $selectedPath
  $status=[ordered]@{stopPath=(Join-Path $stateRoot ('runs\'+$selection.buildRunId+'\stop.json'));controllerPid=101;controllerCreationFileTime='123456';message='';candidateLabel='';candidateCommit='';runtimeSha256=''}
  foreach($field in @('complete','closureComplete','rootExitObserved','normalRuntimeUnchanged','normalProfileUnchanged','sourceUnchanged','buildSourceUnchanged')){
   $run=Successful-Run $selection;$run.$field=$false
   Reject {Promote-BuildCandidate $run $status} ('Failed gate was accepted: '+$field)
   Assert ((Hash $selectedPath) -ceq $original) ('Failed gate replaced the selection: '+$field)
  }
  foreach($field in @('timedOut','forcedChildCleanup')){
   $run=Successful-Run $selection;$run.$field=$true
   Reject {Promote-BuildCandidate $run $status} ('Failed task was accepted: '+$field)
   Assert ((Hash $selectedPath) -ceq $original) ('Failed task replaced the selection: '+$field)
  }
  $run=Successful-Run $selection;$run.cancelled=$true
  Assert (-not (Promote-BuildCandidate $run $status)) 'Cancelled build was promoted'
  Assert ((Hash $selectedPath) -ceq $original) 'Cancelled build replaced the selection'
  # Cancellation arrives after the executable was copied, immediately before selection.
  Write-Json $status.stopPath ([ordered]@{targetRunId=$selection.buildRunId;controllerPid=101;controllerCreationFileTime='123456'})
  $run=Successful-Run $selection
  Assert (-not (Promote-BuildCandidate $run $status) -and $run.cancelled) 'Late cancellation was missed'
  Assert ((Hash $selectedPath) -ceq $original) 'Late cancellation replaced the previous selection'
  Remove-Item -LiteralPath $status.stopPath
  $run=Successful-Run $selection
  Assert (Promote-BuildCandidate $run $status) 'A fully qualified build was not selected'
  Assert ($run.candidatePromoted -and (Load-Json $selectedPath).path -ieq $selection.path) 'Selection did not point at the immutable snapshot'
 }
 Check 'sdk_companions_require_and_preserve_exact_pins' {
  $f=Fixture 'sdk-pins';$sdk=Join-Path ([IO.Path]::GetDirectoryName($f.base.path)) 'D3D12'
  [void][IO.Directory]::CreateDirectory($sdk)
  [IO.File]::WriteAllText((Join-Path $sdk 'D3D12Core.dll'),'qualified fixture SDK',$utf8)
  [IO.File]::WriteAllText((Join-Path $sdk 'LICENSE.txt'),'fixture SDK license',$utf8)
  Reject {Get-CandidateRuntimeFiles $f.base} 'An unpinned SDK silently fell back to the OS runtime'
  $pins=@(foreach($name in @('D3D12Core.dll','LICENSE.txt')){$path=Join-Path $sdk $name;[ordered]@{relativePath=('D3D12\'+$name);sha256=(Hash $path);size=(Get-Item -LiteralPath $path).Length}})
  $f.base.runtimeFiles=@($pins[0]);Reject {Get-CandidateRuntimeFiles $f.base} 'An incomplete SDK pin set was accepted'
  $f.base.runtimeFiles=$pins;$expected=$pins[0].sha256;$pins[0].sha256=('0'*64)
  Reject {Get-CandidateRuntimeFiles $f.base} 'A mismatched SDK hash was accepted'
  $pins[0].sha256=$expected
  $selection=Snapshot $f (Proof $f)
  $copied=@(Get-CandidateRuntimeFiles $selection)
  Assert ($copied.Count -eq 2) 'The qualified SDK pair was not preserved'
  foreach($pin in $pins){Assert ((Hash (Join-Path ([IO.Path]::GetDirectoryName($selection.path)) $pin.relativePath)) -ceq $pin.sha256) 'Copied SDK bytes differ'}
  $saved=$selection.runtimeFiles[0].sha256;$selection.runtimeFiles[0].sha256=('0'*64)
  Reject {Get-CandidateRuntimeFiles $selection} 'A prior snapshot disagreed with its artifact manifest but was admitted'
  $selection.runtimeFiles[0].sha256=$saved
  Close-HeldFiles
  $missing=$selection.artifactManifestPath+'.missing';[IO.File]::Move($selection.artifactManifestPath,$missing)
  Reject {Get-CandidateRuntimeFiles $selection} 'A prior snapshot without its pinned manifest was admitted'
  [IO.File]::Move($missing,$selection.artifactManifestPath)
 }
}finally{
 Close-HeldFiles
 if($held){$mutex.ReleaseMutex()};$mutex.Dispose()
}
$report=[ordered]@{schemaVersion=1;finishedUtc=[DateTime]::UtcNow.ToString('o');controllerPath=$controller;controllerSha256=(Hash $controller);expectedChecks=6;passed=@($checks|Where-Object{$_.passed}).Count;failed=@($checks|Where-Object{-not $_.passed}).Count;checks=$checks.ToArray();artifactRoot=$stateRoot;compiledOrLaunchedNativeCode=$false}
Write-Json (Join-Path $stateRoot 'build-contract-checks.json') $report
$report|ConvertTo-Json -Depth 6
if($report.failed -ne 0 -or $report.passed -ne 6){exit 1}
exit 0
