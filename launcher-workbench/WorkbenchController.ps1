#requires -Version 5.1
# A long-lived controller owns the native job. Closing the launcher only detaches.
# All private paths live in the user's config; this file is safe to publish.
param(
 [Parameter(Mandatory=$true)][ValidateSet('status','play','stop','warm','build','benchmark','submit','cancel','inventory','census')][string]$Action,
 [Parameter(Mandatory=$true)][string]$ConfigPath,
 [Parameter(Mandatory=$true)][string]$RequestPath
)
$ErrorActionPreference='Stop'
$utf8=New-Object Text.UTF8Encoding($false)
$cfg=Get-Content -LiteralPath $ConfigPath -Raw|ConvertFrom-Json
if($cfg.schemaVersion -ne 1){throw 'Unsupported workbench config'}
$stateRoot=[IO.Path]::GetFullPath([string]$cfg.stateRoot).TrimEnd('\')
function Utc { [DateTime]::UtcNow.ToString('o') }
function Hash([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash}
function Need-Hash([string]$path,[string]$expected){
 if(-not $expected -or -not [IO.File]::Exists($path) -or (Hash $path) -ine $expected){throw ('Pinned file differs: '+[IO.Path]::GetFileName($path))}
}
function Plain-Path([string]$path){
 $at=[IO.Path]::GetFullPath($path)
 while($at){if(Test-Path -LiteralPath $at){if((Get-Item -LiteralPath $at -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw ('Reparse path is not allowed: '+$at)}};$at=[IO.Path]::GetDirectoryName($at)}
}
function Private-Path([string]$path){
 $full=[IO.Path]::GetFullPath($path)
 if(-not $full.StartsWith($stateRoot+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'State path escaped its configured root'}
 Plain-Path $full
 return $full
}
function Write-Json([string]$path,$value){
 $path=Private-Path $path
 [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
 $temp=$path+'.'+$PID+'.tmp'
 [IO.File]::WriteAllText($temp,($value|ConvertTo-Json -Depth 24),$utf8)
 if([IO.File]::Exists($path)){[IO.File]::Replace($temp,$path,[NullString]::Value)}else{[IO.File]::Move($temp,$path)}
}
function Quote([string]$value){
 if($value.IndexOf([char]0) -ge 0 -or $value.Contains('"')){throw 'Unsupported quote in executable argument'}
 return '"'+$value.TrimEnd('\')+'"'
}
function Live-Controller($s){
 if(-not $s -or -not $s.controllerPid -or -not $s.controllerCreationFileTime){return $false}
 try{$p=Get-Process -Id ([int]$s.controllerPid) -ErrorAction Stop;return ($p.ProcessName -eq 'powershell' -and $p.StartTime.ToUniversalTime().ToFileTimeUtc().ToString() -ceq [string]$s.controllerCreationFileTime)}catch{return $false}
}
function Load-Json([string]$path){if([IO.File]::Exists($path)){return Get-Content -LiteralPath $path -Raw|ConvertFrom-Json};return $null}
function Closure-Proven([string]$runId){
 if($runId -cnotmatch '^[0-9a-f]{32}$'){return $false}
 $proofPath=Private-Path (Join-Path $stateRoot ('runs\'+$runId+'\result.json'))
 $proof=Load-Json $proofPath
 if(-not $proof -or -not $proof.finishedUtc -or $proof.runId -cne $runId -or $proof.closureComplete -ne $true){return $false}
 if($proof.normalRuntimeUnchanged -eq $true -and $proof.normalProfileUnchanged -eq $true -and $proof.sourceUnchanged -eq $true){return $true}
 $repair=Load-Json (Private-Path (Join-Path $stateRoot ('runs\'+$runId+'\closure-reconciliation.json')))
 if(-not $repair -or $repair.kind -cne 'profile-closure-reconciliation' -or $repair.runId -cne $runId -or -not $repair.finishedUtc -or $repair.originalResultSha256 -ine (Hash $proofPath)){return $false}
 if($repair.nativePid -ne $proof.nativePid -or [string]$repair.nativeCreationFileTime -cne [string]$proof.nativeCreationFileTime -or $repair.runtimeSha256 -ine $proof.candidate.sha256 -or $repair.candidateCommit -cne $proof.candidate.commit){return $false}
 if($repair.profileProofPath -ine $proof.profileProof -or -not (Test-Path -LiteralPath $repair.profileProofPath) -or $repair.profileProofSha256 -ine (Hash $repair.profileProofPath)){return $false}
 return [bool]($repair.complete -eq $true -and $repair.closureComplete -eq $true -and $repair.normalRuntimeUnchanged -eq $true -and $repair.normalProfileUnchanged -eq $true -and $repair.sourceUnchanged -eq $true)
}
Plain-Path $stateRoot
[void][IO.Directory]::CreateDirectory($stateRoot)
$requests=Join-Path $stateRoot 'requests'
[void][IO.Directory]::CreateDirectory($requests)
$request=Load-Json (Private-Path $RequestPath)
if(-not $request -or $request.schemaVersion -ne 1 -or [string]$request.requestId -cnotmatch '^[0-9a-f]{32}$' -or [string]$request.action -cne $Action){throw 'Invalid request identity/action'}
$id=[string]$request.requestId
if([IO.Path]::GetFullPath($RequestPath) -ine (Join-Path $requests ($id+'.json'))){throw 'Request filename must match requestId'}
$receiptPath=Join-Path $requests ($id+'.receipt.json')
if(Test-Path -LiteralPath $receiptPath){exit 0}
try{$claim=[IO.File]::Open(($receiptPath+'.claim'),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read);$claim.Dispose()}catch [IO.IOException]{exit 0} # at-most-once admission of a request ID
$receipt=[ordered]@{schemaVersion=1;requestId=$id;action=$Action;state='requested';message='';error=$null;accepted=$false;completed=$false;updatedUtc=(Utc);runId=$null;artifactPath=$null}
function Receipt([string]$state,[string]$message,[bool]$accepted,[bool]$completed,[string]$error=''){
 $receipt.state=$state;$receipt.message=$message;$receipt.accepted=$accepted;$receipt.completed=$completed;$receipt.error=$(if($error){$error}else{$null});$receipt.updatedUtc=Utc
 Write-Json $receiptPath $receipt
}
$statusPath=Private-Path ([string]$cfg.statusPath)
$old=Load-Json $statusPath
$active=Live-Controller $old
function Outbox {
 $dir=Join-Path $stateRoot 'outbox'
 $rows=@()
 if(Test-Path -LiteralPath $dir){foreach($f in Get-ChildItem -LiteralPath $dir -Filter '*.json'){
  try{$d=Load-Json $f.FullName;if($d.schemaVersion -ne 'portwatch-nomination-v1'){continue};$done=Load-Json ($f.FullName+'.result.json')
   $qualified=Load-Json ($f.FullName+'.qualification.json')
   $eligible=$false
   if($qualified -and $qualified.ready -eq $true -and $qualified.payloadSha256 -ceq $d.payloadSha256 -and $qualified.repository -ceq $d.repository){
    $when=[DateTime]::Parse([string]$qualified.checkedUtc).ToUniversalTime()
    $eligible=([DateTime]::UtcNow-$when).TotalMinutes -le 15 -and $when -le [DateTime]::UtcNow.AddMinutes(1) -and -not $done -and -not (Test-Path -LiteralPath ($f.FullName+'.attempt.json'))
   }
   $rows += [pscustomobject]@{id=$f.BaseName;createdUtc=$d.createdUtc;label=$d.repository;state=$(if($done){$done.state}else{'queued'});message=$(if($done){$done.message}elseif($qualified){$qualified.message}else{'Waiting for public fork and eligible PortWatch login'});eligible=$eligible;payloadSha256=$d.payloadSha256;qualifiedUtc=$(if($qualified){$qualified.checkedUtc}else{$null});artifactPath=$f.FullName}
  }catch{}
 }}
 return @($rows)
}
function Get-WorkbenchHistory { $h=Load-Json (Join-Path $stateRoot 'history.json');if($h){return @($h.entries)};return @() }
function Allowed {
 $a=@('status','play','warm','build','submit')
 if(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Toolkit.ps1')){$a+=@('inventory','census')}
 if($cfg.labEnabled){$a+='benchmark'}
 return $a
}
function Candidate {
 $selected=Load-Json (Join-Path $stateRoot 'selected-candidate.json')
 if($selected){return $selected}
 return [pscustomobject]@{path=$cfg.candidatePath;sha256=$cfg.candidateSha256;label=$cfg.candidateLabel;commit=$cfg.upstreamCommit;sourceRoot=$cfg.candidateSourceRoot;runtimeFiles=@($cfg.candidateRuntimeFiles|Where-Object{$_})}
}
function Idle-Status([string]$state='idle',[string]$message='Ready'){
 $c=Candidate
 return [ordered]@{schemaVersion=1;updatedUtc=(Utc);requestId=$id;action=$Action;state=$state;message=$message;error=$null;progressPercent=$null;gameOwned=$false;canStop=$false;canCancel=$false;allowedActions=@(Allowed);candidateLabel=$c.label;candidateCommit=$c.commit;runtimeSha256=$c.sha256;profileSha256=$null;hardwareId=$cfg.hardwareId;upstreamCommit=$cfg.upstreamCommit;nativeFps=$null;vendorShownFps=$null;onePercentLowFps=$null;p99FrameMs=$null;fgStatus='Not running';frameTimesMs=@();gfxMetrics=@{};logEntries=@();history=@(Get-WorkbenchHistory);outbox=@(Outbox);controllerPid=$null;controllerCreationFileTime=$null;runId=$null;stopPath=$null;effectiveProfile=$null;reviewRequired=$false;reviewRunId=$null}
}
if($Action -in @('stop','cancel')){
 if(-not $active -or -not $old.runId -or -not $old.stopPath){Receipt 'rejected' 'No active controller-owned task to stop.' $false $true;exit 1}
 if(($Action -eq 'stop' -and -not $old.canStop) -or ($Action -eq 'cancel' -and -not $old.canCancel)){Receipt 'rejected' 'This action is not available for the active task.' $false $true;exit 1}
 $stop=Private-Path ([string]$old.stopPath)
 if($stop -ine (Join-Path (Join-Path $stateRoot ('runs\'+$old.runId)) 'stop.json')){throw 'Active stop path does not match its run'}
 Write-Json $stop ([ordered]@{requestId=$id;targetRunId=$old.runId;controllerPid=$old.controllerPid;controllerCreationFileTime=$old.controllerCreationFileTime;requestedUtc=(Utc)})
 $receipt.runId=$old.runId
 Receipt 'accepted' 'Stop requested for this owned task; waiting for its job to drain.' $true $true
 exit 0
}
if($Action -eq 'status'){
 if($active){Receipt 'complete' 'Controller identity is alive; status file contains the active task.' $true $true;exit 0}
 $probe=New-Object Threading.Mutex($false,'Local\VIctory-GTA6-Laptop-Play');$free=$false
 try{try{$free=$probe.WaitOne(0)}catch [Threading.AbandonedMutexException]{$free=$true}
  if(-not $free){Receipt 'complete' 'A controlled task owns the play mutex; shared status left to its owner.' $true $true;exit 0}
  $old=Load-Json $statusPath
  if(Live-Controller $old){Receipt 'complete' 'Active controller retains ownership of shared status.' $true $true;exit 0}
  $runtime=@(Get-Process -Name victory,victory_sm,cargo,rustc -ErrorAction SilentlyContinue)
  $s=Idle-Status
  if(-not $free -or $runtime.Count -gt 0){$s.state='external-task';$s.message='Another runtime or build is active. Reconcile after it finishes.';$s.allowedActions=@('status')
   if($old -and ($old.gameOwned -or $old.reviewRequired -or $old.state -eq 'interrupted')){
    $reviewId=$(if($old.reviewRunId){[string]$old.reviewRunId}else{[string]$old.runId})
    if(-not (Closure-Proven $reviewId)){$s.reviewRequired=$true;$s.reviewRunId=$reviewId}
   }}
  elseif($old -and ($old.gameOwned -or $old.reviewRequired -or $old.state -eq 'interrupted')){
   $reviewId=$(if($old.reviewRunId){[string]$old.reviewRunId}else{[string]$old.runId})
   if(-not (Closure-Proven $reviewId)){$s.state='interrupted';$s.message='Previous task closure is not certified; retained run evidence needs review.';$s.allowedActions=@('status');$s.reviewRequired=$true;$s.reviewRunId=$reviewId}
  }
  Write-Json $statusPath $s
  Receipt 'complete' $s.message $true $true
 }finally{if($free){$probe.ReleaseMutex()};$probe.Dispose()}
 exit 0
}
if($active){Receipt 'rejected' 'The current owned task must finish before starting another.' $false $true;exit 1}
if($old -and ($old.gameOwned -or $old.reviewRequired -or $old.state -eq 'interrupted')){
 $reviewId=$(if($old.reviewRunId){[string]$old.reviewRunId}else{[string]$old.runId})
 if(-not (Closure-Proven $reviewId)){Receipt 'rejected' 'The previous task has an unresolved closure or preservation check.' $false $true;exit 1}
}

$playMutex=New-Object Threading.Mutex($false,'Local\VIctory-GTA6-Laptop-Play')
$held=$false;$owned=$null;$telemetry=$null;$sensors=$null
$locks=New-Object 'Collections.Generic.List[IO.FileStream]'
$profile=$null;$profileName=$null;$profilePrepared=$false
$runDir=Join-Path $stateRoot ('runs\'+$id)
$run=[ordered]@{schemaVersion=1;runId=$id;action=$Action;startedUtc=(Utc);finishedUtc=$null;complete=$false;closureComplete=$false;error=$null;cancelled=$false;nativeExitCode=$null;assignedBeforeResume=$false;activeAfterDrain=$null;normalRuntimeUnchanged=$false;normalProfileUnchanged=$false;sourceUnchanged=$false;labProtocolQualified=$false}
$status=Idle-Status 'starting' 'Preparing isolated task'
$me=Get-Process -Id $PID
$status.controllerPid=$PID;$status.controllerCreationFileTime=$me.StartTime.ToUniversalTime().ToFileTimeUtc().ToString()
$status.requestId=$id;$status.runId=$id;$status.action=$Action;$status.allowedActions=@('status')
$status.stopPath=Join-Path $runDir 'stop.json'
$receipt.runId=$id;$receipt.artifactPath=Join-Path $runDir 'result.json'
$normal=@()
function Hold([string]$path,[string]$sha){
 Need-Hash $path $sha
 $handle=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
 $locks.Add($handle)
 Need-Hash $path $sha
}
function Source-Stamp([string]$repo){
 $head=[string](& git -C $repo rev-parse HEAD);$e=$LASTEXITCODE
 if($e -ne 0){throw 'Could not resolve repository HEAD'}
 # Hash tracked build inputs and their relative paths; target/logs are never inputs.
 $paths=@(& git -C $repo ls-files --cached --others --exclude-standard);if($LASTEXITCODE -ne 0){throw 'Could not list source inputs'}
 $rows=New-Object 'Collections.Generic.List[string]'
 foreach($rel in $paths){
  if($rel -match '^(crates/|apps/|xtask/|Cargo\.(toml|lock)$|rust-toolchain|\.cargo/)' -and [IO.File]::Exists((Join-Path $repo $rel))){
   $rows.Add($rel+' '+(Hash (Join-Path $repo $rel)))
  }
 }
 $sha=[Security.Cryptography.SHA256]::Create()
 try{$fingerprint=[BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes(($rows -join "`n")))).Replace('-','')}finally{$sha.Dispose()}
 return [pscustomobject]@{head=$head.Trim();fingerprint=$fingerprint;files=$rows.Count}
}
function Build-CacheKey($identity){
 $sha=[Security.Cryptography.SHA256]::Create()
 try{return [BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes(($identity|ConvertTo-Json -Depth 12 -Compress)))).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose()}
}
function New-BuildPlan([string]$repo,[string]$cargo,[string]$toolchainBin,[string]$userProfile){
 # Source revisions deliberately do not enter this identity: Cargo checks them.
 if(-not $toolchainBin -or -not $userProfile){throw 'A pinned host toolchain and user profile are required for a dist build'}
 $repo=[IO.Path]::GetFullPath($repo).TrimEnd('\');$cargo=[IO.Path]::GetFullPath($cargo)
 $toolchainBin=[IO.Path]::GetFullPath($toolchainBin).TrimEnd('\')
 if([IO.Path]::GetDirectoryName($cargo) -ine $toolchainBin -or [IO.Path]::GetFileName($cargo) -ine 'cargo.exe'){throw 'cargoPath must name cargo.exe in rustToolchainBin, not a rustup shim'}
 Plain-Path $repo;Plain-Path $toolchainBin
 $compiler=@($cargo,(Join-Path $toolchainBin 'rustc.exe'))+@(Get-ChildItem -LiteralPath $toolchainBin -Filter '*.dll' -File|Sort-Object Name|ForEach-Object{$_.FullName})
 $pins=@(foreach($path in $compiler){Plain-Path $path;if(-not [IO.File]::Exists($path)){throw 'The configured compiler is incomplete'};[ordered]@{path=[IO.Path]::GetFullPath($path).ToLowerInvariant();sha256=(Hash $path)}})
 $flags=@(('--remap-path-prefix='+[IO.Path]::GetFullPath($userProfile).TrimEnd('\')+'=~'),('--remap-path-prefix='+$repo+'=.'),'-C','target-cpu=x86-64-v3')
 $identity=[ordered]@{schemaVersion=1;repository=$repo.ToLowerInvariant();toolchain=$pins;profile='dist';package='victory';target='host';rustFlags=$flags;jobs=2;incremental=$false;messageFormat='json-render-diagnostics'}
 $key=Build-CacheKey $identity
 # Keep linker output paths below the legacy Windows limit. The complete
 # identity still keys receipts and rejects a truncated-name collision.
 $cache=Private-Path (Join-Path $stateRoot ('build-cache\'+$key.Substring(0,20)))
 $target=Private-Path (Join-Path $cache 'target')
 return [pscustomobject]@{key=$key;identity=$identity;toolchainFiles=$pins;rustc=(Join-Path $toolchainBin 'rustc.exe');rustFlags=$flags;directory=$cache;target=$target;identityPath=(Join-Path $cache 'identity.json');reused=[IO.Directory]::Exists($target)}
}
function Open-BuildCache($plan){
 [void][IO.Directory]::CreateDirectory((Private-Path $plan.directory))
 if([IO.File]::Exists($plan.identityPath)){
  if((Build-CacheKey (Load-Json $plan.identityPath)) -cne $plan.key){throw 'The private build-cache identity differs'}
 }else{
  if([IO.Directory]::Exists($plan.target)){throw 'A build cache without its identity cannot be adopted'}
  Write-Json $plan.identityPath $plan.identity
 }
 [void][IO.Directory]::CreateDirectory((Private-Path $plan.target))
}
function Read-BuildArtifact([string]$log,[string]$repo,[string]$target){
 $expected=[IO.Path]::GetFullPath((Join-Path $target 'dist\victory.exe'))
 $pdb=[IO.Path]::GetFullPath((Join-Path $target 'dist\victory.pdb'))
 $manifest=[IO.Path]::GetFullPath((Join-Path $repo 'apps\victory\Cargo.toml'))
 $main=[IO.Path]::GetFullPath((Join-Path $repo 'apps\victory\src\main.rs'))
 $artifact=$null;$finished=0;$lineNumber=0;$artifactLine=0
 $stream=[IO.File]::Open($log,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
 try{
  if($stream.Length -gt 134217728){throw 'Cargo artifact log exceeds the bounded reader'}
  $reader=New-Object IO.StreamReader($stream,$utf8)
  try{
   while(($line=$reader.ReadLine()) -ne $null){
    $lineNumber++;if($line.Length -gt 4194304){throw 'Cargo artifact line exceeds the bounded reader'}
    if(-not $line.StartsWith('{')){continue}
    try{$row=$line|ConvertFrom-Json}catch{throw 'Malformed JSON in the current Cargo artifact log'}
    if($row.reason -ceq 'build-finished'){
     $finished++;if($finished -ne 1 -or $row.success -isnot [bool] -or -not $row.success){throw 'Cargo did not report one successful build-finished record'}
    }elseif($row.reason -ceq 'compiler-artifact' -and $row.target.name -ceq 'victory'){
     if($artifact -or $finished -ne 0){throw 'Duplicate or out-of-order victory artifact'}
     if(-not $row.package_id -or [string]$row.manifest_path -ine $manifest -or [string]$row.target.src_path -ine $main -or @($row.target.kind).Count -ne 1 -or $row.target.kind[0] -cne 'bin' -or @($row.target.crate_types).Count -ne 1 -or $row.target.crate_types[0] -cne 'bin'){throw 'Cargo artifact does not identify the expected victory binary target'}
     if($row.profile.test -isnot [bool] -or $row.profile.test -or [string]$row.profile.opt_level -cne '3' -or $row.profile.debug_assertions -isnot [bool] -or $row.profile.debug_assertions -or @($row.features) -contains 'diagnostics'){throw 'Cargo artifact is not the expected optimized non-test binary'}
     if($row.fresh -isnot [bool] -or [string]$row.executable -ine $expected -or @($row.filenames|Where-Object{[string]$_ -ieq $expected}).Count -ne 1){throw 'Cargo did not report the expected cache executable for this invocation'}
     foreach($file in @($row.filenames)){if([string]$file -ine $expected -and [string]$file -ine $pdb){throw 'Unexpected binary companion in the Cargo artifact'}}
     if(@($row.filenames|Where-Object{[string]$_ -ieq $pdb}).Count -gt 1){throw 'Duplicate PDB in the Cargo artifact'}
     $artifact=$row;$artifactLine=$lineNumber
    }
   }
  }finally{$reader.Dispose()}
 }finally{$stream.Dispose()}
 if(-not $artifact -or $finished -ne 1){throw 'No complete current-invocation Cargo artifact proof; an existing cached executable is insufficient'}
 if(-not [IO.File]::Exists($expected)){throw 'Cargo reported an executable that is absent'}
 $debugPath=$(if(@($artifact.filenames|Where-Object{[string]$_ -ieq $pdb}).Count -eq 1){$pdb}else{$null})
 if($debugPath -and -not [IO.File]::Exists($debugPath)){throw 'Cargo reported a PDB that is absent'}
 return [pscustomobject]@{executable=$expected;pdb=$debugPath;logSha256=(Hash $log);artifactLine=$artifactLine;artifact=$artifact;buildFinished=$true}
}
function Get-CandidateRuntimeFiles($candidate){
 $root=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath([string]$candidate.path))
 $hasManifest=[bool]$candidate.artifactManifestPath
 if($hasManifest -ne [bool]$candidate.artifactManifestSha256){throw 'Candidate artifact manifest path/hash must be paired'}
 if($hasManifest){
  if([string]$candidate.artifactManifestPath -ine (Join-Path $root 'build-artifact.json')){throw 'Candidate artifact manifest is outside its snapshot'}
  Plain-Path ([string]$candidate.artifactManifestPath);Hold ([string]$candidate.artifactManifestPath) ([string]$candidate.artifactManifestSha256)
  $manifest=Load-Json ([string]$candidate.artifactManifestPath)
  if($manifest.schemaVersion -ne 1 -or $manifest.buildRunId -cne $candidate.buildRunId -or $manifest.cacheKey -cne $candidate.buildCacheKey -or $manifest.commit -cne $candidate.commit -or $manifest.sourceFingerprint -cne $candidate.sourceFingerprint -or [string]$manifest.sourceRoot -ine [string]$candidate.sourceRoot -or @($manifest.runtimeFiles).Count -ne @($candidate.runtimeFiles).Count){throw 'Candidate artifact manifest does not match the selected source/run'}
  for($i=0;$i -lt @($manifest.runtimeFiles).Count;$i++){
   $a=$manifest.runtimeFiles[$i];$b=$candidate.runtimeFiles[$i]
   if($a.relativePath -cne $b.relativePath -or $a.sha256 -ine $b.sha256 -or [long]$a.size -ne [long]$b.size){throw 'Candidate runtime-file pins differ from their artifact manifest'}
  }
 }
 $known=@('victory.exe','victory.pdb','D3D12\D3D12Core.dll','D3D12\LICENSE.txt')
 $seen=@{};$companions=@()
 foreach($pin in @($candidate.runtimeFiles|Where-Object{$_})){
  $relative=[string]$pin.relativePath
  if($relative -cnotin $known -or $seen.ContainsKey($relative) -or [string]$pin.sha256 -notmatch '^[0-9a-fA-F]{64}$' -or $null -eq $pin.size){throw 'Invalid or duplicate candidate runtime-file pin'}
  $seen[$relative]=$true;$path=Join-Path $root $relative;Plain-Path $path;Need-Hash $path ([string]$pin.sha256)
  if((Get-Item -LiteralPath $path).Length -ne [long]$pin.size){throw 'Candidate runtime-file size differs'}
  if($relative -ceq 'victory.exe'){if([string]$pin.sha256 -ine [string]$candidate.sha256){throw 'Candidate executable pin differs'}}
  else{$companions += [pscustomobject]@{relativePath=$relative;path=$path;sha256=[string]$pin.sha256;size=[long]$pin.size}}
 }
 if($hasManifest -and -not $seen.ContainsKey('victory.exe')){throw 'Candidate artifact manifest lacks its executable pin'}
 if([IO.Directory]::Exists((Join-Path $root 'D3D12')) -or $seen.ContainsKey('D3D12\D3D12Core.dll') -or $seen.ContainsKey('D3D12\LICENSE.txt')){
  if(-not $seen.ContainsKey('D3D12\D3D12Core.dll') -or -not $seen.ContainsKey('D3D12\LICENSE.txt')){throw 'The selected D3D12 SDK requires pinned D3D12Core.dll and LICENSE.txt; refusing a silent OS-runtime fallback'}
 }
 return $companions
}
function Copy-BuildCandidate($proof,$plan,$source,$runtimeFiles,[string]$directory,[string]$runId){
 $staging=Private-Path (Join-Path $directory 'candidate.staging');$destination=Private-Path (Join-Path $directory 'candidate')
 if((Test-Path -LiteralPath $staging) -or (Test-Path -LiteralPath $destination)){throw 'This run already has candidate artifacts; immutable selections are never overwritten'}
 [void][IO.Directory]::CreateDirectory($staging)
 $inputs=@([pscustomobject]@{relativePath='victory.exe';path=$proof.executable;sha256=(Hash $proof.executable)})
 if($proof.pdb){$inputs += [pscustomobject]@{relativePath='victory.pdb';path=$proof.pdb;sha256=(Hash $proof.pdb)}}
 $inputs += @($runtimeFiles|Where-Object{$_.relativePath -clike 'D3D12\*'})
 $pins=@()
 foreach($inputFile in $inputs){
  Plain-Path ([string]$inputFile.path);Hold ([string]$inputFile.path) ([string]$inputFile.sha256)
  $output=Private-Path (Join-Path $staging ([string]$inputFile.relativePath))
  [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))
  [IO.File]::Copy([string]$inputFile.path,$output,$false)
  Need-Hash $output ([string]$inputFile.sha256)
  $pins += [ordered]@{relativePath=$inputFile.relativePath;sha256=$inputFile.sha256;size=(Get-Item -LiteralPath $output).Length}
  [IO.File]::SetAttributes($output,([IO.File]::GetAttributes($output) -bor [IO.FileAttributes]::ReadOnly))
 }
 $manifest=[ordered]@{schemaVersion=1;buildRunId=$runId;cacheKey=$plan.key;sourceRoot=$plan.identity.repository;commit=$source.head;sourceFingerprint=$source.fingerprint;artifactProof=$proof;runtimeFiles=$pins}
 $manifestPath=Join-Path $staging 'build-artifact.json'
 $file=[IO.File]::Open($manifestPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
 try{$bytes=$utf8.GetBytes(($manifest|ConvertTo-Json -Depth 24));$file.Write($bytes,0,$bytes.Length);$file.Flush()}finally{$file.Dispose()}
 [IO.File]::SetAttributes($manifestPath,[IO.FileAttributes]::ReadOnly)
 [IO.Directory]::Move($staging,$destination)
 foreach($pin in $pins){Hold (Join-Path $destination $pin.relativePath) ([string]$pin.sha256)}
 $manifestPath=Join-Path $destination 'build-artifact.json';$manifestHash=Hash $manifestPath;Hold $manifestPath $manifestHash
 return [ordered]@{path=(Join-Path $destination 'victory.exe');sha256=$pins[0].sha256;label=('Workbench '+$source.head.Substring(0,8));commit=$source.head;sourceRoot=$plan.identity.repository;sourceFingerprint=$source.fingerprint;buildRunId=$runId;buildCacheKey=$plan.key;artifactManifestPath=$manifestPath;artifactManifestSha256=$manifestHash;runtimeFiles=$pins}
}
function Build-CancelRequested($taskStatus,[string]$runId){
 $stop=Load-Json ([string]$taskStatus.stopPath)
 return [bool]($stop -and $stop.targetRunId -ceq $runId -and [int]$stop.controllerPid -eq [int]$taskStatus.controllerPid -and [string]$stop.controllerCreationFileTime -ceq [string]$taskStatus.controllerCreationFileTime)
}
function Promote-BuildCandidate($completedRun,$taskStatus){
 if($completedRun.cancelled){$taskStatus.message='Build cancelled; previous candidate retained';return $false}
 if($completedRun.action -cne 'build' -or $completedRun.complete -ne $true -or $completedRun.closureComplete -ne $true -or $completedRun.rootExitObserved -ne $true -or $completedRun.assignedBeforeResume -ne $true -or $null -eq $completedRun.nativeExitCode -or $completedRun.nativeExitCode -ne 0 -or $null -eq $completedRun.activeAfterDrain -or $completedRun.activeAfterDrain -ne 0 -or $completedRun.timedOut -or $completedRun.forcedChildCleanup -or $completedRun.error -or $completedRun.normalRuntimeUnchanged -ne $true -or $completedRun.normalProfileUnchanged -ne $true -or $completedRun.sourceUnchanged -ne $true -or $completedRun.buildSourceUnchanged -ne $true){throw 'Build selection requires successful owned closure and all source/preservation checks'}
 $selection=$completedRun.builtCandidate
 $directory=Private-Path (Join-Path $stateRoot ('runs\'+$completedRun.runId+'\candidate'))
 if(-not $selection -or [string]$selection.path -ine (Join-Path $directory 'victory.exe') -or [string]$selection.artifactManifestPath -ine (Join-Path $directory 'build-artifact.json') -or $selection.buildRunId -cne $completedRun.runId){throw "Only this run's immutable snapshot can be selected"}
 Need-Hash ([string]$selection.path) ([string]$selection.sha256);Need-Hash ([string]$selection.artifactManifestPath) ([string]$selection.artifactManifestSha256)
 [void](Get-CandidateRuntimeFiles $selection)
 # Last cancellation read is immediately before the atomic selection replacement.
 if(Build-CancelRequested $taskStatus ([string]$completedRun.runId)){$completedRun.cancelled=$true;$taskStatus.message='Build cancelled before selection; previous candidate retained';return $false}
 Write-Json (Join-Path $stateRoot 'selected-candidate.json') $selection
 $completedRun.candidatePromoted=$true;$taskStatus.candidateLabel=$selection.label;$taskStatus.candidateCommit=$selection.commit;$taskStatus.runtimeSha256=$selection.sha256
 $taskStatus.message='Verified dist candidate selected for the next isolated session'
 return $true
}
function Pulse {
 $status.updatedUtc=Utc
 $status.history=@(Get-WorkbenchHistory);$status.outbox=@(Outbox)
 Write-Json $statusPath $status
 Write-Json (Join-Path $runDir 'result.json') $run
}
function Queue-Nomination {
 Need-Hash (Join-Path $PSScriptRoot 'PortWatchClient.cs') ([string]$cfg.portWatchClientSha256)
 if(-not ('PortWatchWorkbench.PortWatchClient' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'PortWatchClient.cs') -ReferencedAssemblies System.dll,System.Core.dll,System.Web.Extensions.dll}
 $repo=[string]$cfg.localRepository
 $reason='Fork of Foxhound v0.8.2 with a Windows workbench launcher, live PortWatch comparison, separate native and vendor FG telemetry, isolated test profiles and read-only toolkit reports. No new gameplay score is claimed.'
 $draft=[PortWatchWorkbench.PortWatchClient]::CreateNominationDraft($repo,'victory.exe',$reason)
 $out=Join-Path $stateRoot ('outbox\nomination-'+$draft.PayloadSha256.ToLowerInvariant()+'.json')
 if(-not (Test-Path -LiteralPath $out)){[void][PortWatchWorkbench.PortWatchClient]::SaveNominationOutbox($out,$draft)}
 $run.nominationOutbox=$out
 $qualification=[ordered]@{schemaVersion=1;repository=$repo;payloadSha256=$draft.PayloadSha256;checkedUtc=(Utc);ready=$false;commit=$null;message='Waiting for a clean commit published to the public fork'}
 $client=$null
 try{
  $localHead=[string](& git -C ([string]$cfg.repositoryRoot) rev-parse HEAD)
  if($LASTEXITCODE -ne 0){throw 'Cannot resolve the local source commit'}
  $dirty=@(& git -C ([string]$cfg.repositoryRoot) status --porcelain=v1 --untracked-files=all)
  if($LASTEXITCODE -ne 0 -or $dirty.Count -ne 0){throw 'Commit the complete workbench source before nomination'}
  $client=New-Object PortWatchWorkbench.PortWatchClient($repo,[string]$cfg.upstreamRepository)
  $draft=$client.VerifyNominationDraft($draft,[Threading.CancellationToken]::None)
  $head=$localHead.Trim()
  if($head -cnotmatch '^[0-9a-f]{40}$'){throw 'Unexpected source commit identity'}
  [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
  $public=Invoke-RestMethod -Uri ('https://api.github.com/repos/'+$repo+'/commits/'+$head) -Headers @{'User-Agent'='FoxhoundWorkbench'} -TimeoutSec 10
  if([string]$public.sha -cne $head){throw 'The exact source commit is not public in the fork'}
  $publicUi=Invoke-RestMethod -Uri ('https://api.github.com/repos/'+$repo+'/contents/launcher-workbench/WorkbenchLauncher.cs?ref='+$head) -Headers @{'User-Agent'='FoxhoundWorkbench'} -TimeoutSec 10
  $localBlob=[string](& git -C ([string]$cfg.repositoryRoot) rev-parse ($head+':launcher-workbench/WorkbenchLauncher.cs'))
  if($LASTEXITCODE -ne 0 -or [string]$publicUi.sha -cne $localBlob.Trim()){throw 'Published launcher source does not match the commit'}
  $qualification.ready=$true;$qualification.commit=$head;$qualification.message='Public source verified; official PortWatch login and tester eligibility are checked before posting'
 }catch{$qualification.message=$_.Exception.Message}
 finally{if($client){$client.Dispose()}}
 $qualification.checkedUtc=Utc
 Write-Json ($out+'.qualification.json') $qualification
 $status.message=$(if($qualification.ready){'Nomination ready for the authenticated PortWatch queue'}else{'Nomination queued: '+$qualification.message})
}
try{$held=$playMutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$held=$true}
if(-not $held){Receipt 'rejected' 'A controlled build or game already holds the play mutex.' $false $true;$playMutex.Dispose();exit 1}
$admitted=Load-Json $statusPath
$admissionBlocked=Live-Controller $admitted
if($admitted -and ($admitted.gameOwned -or $admitted.reviewRequired -or $admitted.state -eq 'interrupted')){
 $reviewId=$(if($admitted.reviewRunId){[string]$admitted.reviewRunId}else{[string]$admitted.runId})
 if(-not (Closure-Proven $reviewId)){$admissionBlocked=$true}
}
if($admissionBlocked){Receipt 'rejected' 'Current task or unresolved closure changed before admission.' $false $true;$playMutex.ReleaseMutex();$playMutex.Dispose();exit 1}
try {
 if(Get-Process -Name victory,victory_sm,cargo,rustc -ErrorAction SilentlyContinue){throw 'Another runtime or compiler is active'}
 [void][IO.Directory]::CreateDirectory((Private-Path $runDir))
 foreach($f in @($cfg.protectedFiles)){Hold ([string]$f.path) ([string]$f.sha256);$normal+=$f}
 $candidate=Candidate
 Need-Hash ([string]$candidate.path) ([string]$candidate.sha256)
 $run.candidate=$candidate
 $source=Source-Stamp ([string]$candidate.sourceRoot)
 $run.sourceBefore=$source
 $status.candidateLabel=$candidate.label;$status.candidateCommit=$candidate.commit
 Receipt 'accepted' 'Controller accepted the task and is preparing its inputs.' $true $false
 Pulse
 if($Action -in @('inventory','census')){
  Need-Hash (Join-Path $PSScriptRoot 'Toolkit.ps1') ([string]$cfg.toolkitSha256)
  . (Join-Path $PSScriptRoot 'Toolkit.ps1')
  $output=Join-Path $runDir ($Action+'.json')
  if($Action -eq 'inventory'){Invoke-ToolkitInventory -GameRoot ([IO.Path]::GetDirectoryName([string]$cfg.gameExe)) -OutputPath $output|Out-Null}
  else{Invoke-ToolkitCensus -CacheDir ([string]$cfg.cacheDir) -OutputPath $output|Out-Null}
  $run.artifactPath=$output;$status.message='Read-only toolkit report saved.';$run.complete=$true;$run.closureComplete=$true
 } elseif($Action -eq 'submit'){
  Queue-Nomination
  $run.complete=$true;$run.closureComplete=$true
 } else {
  Hold (Join-Path $PSScriptRoot 'OwnedNativeProcess.cs') ([string]$cfg.ownedHelperSha256)
  Add-Type -Path (Join-Path $PSScriptRoot 'OwnedNativeProcess.cs')
  $program=[string]$candidate.path;$working=[string]$candidate.sourceRoot;$timeoutSeconds=0
  if($Action -in @('play','benchmark','warm')){
   Hold ([string]$candidate.path) ([string]$candidate.sha256)
   foreach($runtimeFile in @(Get-CandidateRuntimeFiles $candidate)){Hold ([string]$runtimeFile.path) ([string]$runtimeFile.sha256)}
   Hold ([string]$cfg.environmentPath) ([string]$cfg.environmentSha256)
   Get-ChildItem Env:VICTORY_* -ErrorAction SilentlyContinue|ForEach-Object{Remove-Item ('Env:'+$_.Name)}
   $values=Load-Json ([string]$cfg.environmentPath)
   foreach($v in $values.PSObject.Properties){[Environment]::SetEnvironmentVariable($v.Name,[string]$v.Value,'Process')}
   $env:VICTORY_CACHE_DIR=[string]$cfg.cacheDir;$env:VICTORY_GAME_DIR=[IO.Path]::GetDirectoryName([string]$cfg.gameExe)
   $env:VICTORY_STREAMLINE_DIR=[string]$cfg.streamlineDir
   if($Action -eq 'warm'){
    $env:VICTORY_HOST_WAVE='32';$env:VICTORY_DATA_DIR=Join-Path $runDir 'data'
    [void][IO.Directory]::CreateDirectory($env:VICTORY_DATA_DIR)
    $arguments='warm --jobs 2 --used';$timeoutSeconds=1800
    $status.state='warming';$status.message='Warming previously used pipelines';$status.canCancel=$true;$status.allowedActions=@('status','cancel')
   } else {
    $profile=$request.profile
    if(-not $profile -or $profile.console -notin @('series-s','series-x') -or $profile.dlssMode -notin @('performance','balanced','quality','off')){throw 'Unsupported graphics profile'}
    if([int]$profile.frameCap -notin @(0,30,40,60,90,120)){throw 'Unsupported frame cap'}
    if([int]$profile.frameGenerationMultiplier -notin @(1,2)){throw 'This GPU profile supports off or 2X frame generation'}
    if($profile.frameGenerationEnabled -isnot [bool]){throw 'Frame generation flag must be Boolean'}
    if($profile.frameGenerationEnabled -and ($profile.dlssMode -eq 'off' -or [int]$profile.frameGenerationMultiplier -ne 2)){throw 'DLSS FG requires an enabled DLSS mode and 2X multiplier'}
    $w=[int]$profile.outputWidth;$h=[int]$profile.outputHeight
    if(-not (($w -eq 1920 -and $h -eq 1080 -and $profile.console -eq 'series-s') -or ($w -eq 2560 -and $h -eq 1440 -and $profile.console -eq 'series-x') -or ($w -eq 3840 -and $h -eq 2160 -and $profile.console -eq 'series-x'))){throw 'Resolution and console profile are not a supported upstream combination'}
    if($Action -eq 'benchmark'){
     if(-not $cfg.labEnabled){throw 'Lab benchmarking is not enabled until the full current protocol is configured'}
     if($profile.id -ne 'portwatch-lab' -or $profile.frameGenerationEnabled -or $profile.console -ne 'series-x' -or $w -ne 3840 -or $h -ne 2160 -or $profile.dlssMode -ne 'quality'){throw 'PortWatch Lab requires the dedicated 1440p to 4K FG-off profile'}
    }
    Need-Hash ([string]$cfg.profileHelperPath) ([string]$cfg.profileHelperSha256)
    $profileName='wb-'+$id
    & ([string]$cfg.profileHelperPath) -Action Prepare -Name $profileName
    $profileProof=Join-Path ([string]$cfg.profileProofRoot) ($profileName+'-settings.json')
    $prepared=Load-Json $profileProof
    if(-not $prepared.Complete -or -not $prepared.CloneInputVerified -or -not $prepared.NormalProfileUnchanged -or $prepared.Error){throw 'Isolated save preparation failed'}
    $profilePrepared=$true;$run.profileProof=$profileProof;$run.requestedProfile=$profile
    $env:VICTORY_DATA_DIR=[string]$prepared.DataRoot
    $env:VICTORY_DLSS=$(if($profile.dlssMode -eq 'off'){'0'}else{'1'})
    $env:VICTORY_DLSS_MODE=[string]$profile.dlssMode
    $env:VICTORY_FRAMEGEN=$(if($profile.frameGenerationEnabled){'1'}else{'0'})
    $env:VICTORY_FRAMEGEN_FRAMES=$(if($profile.frameGenerationEnabled){'2'}else{'1'})
    if($h -eq 1440){$env:VICTORY_NATIVE_1440P='1'}else{Remove-Item Env:VICTORY_NATIVE_1440P -ErrorAction SilentlyContinue}
    if([int]$profile.frameCap -gt 0){$env:VICTORY_FRAME_INTERVAL_MS=(1000.0/[int]$profile.frameCap).ToString('0.######',[Globalization.CultureInfo]::InvariantCulture)}else{Remove-Item Env:VICTORY_FRAME_INTERVAL_MS -ErrorAction SilentlyContinue}
    $arguments='run '+(Quote ([string]$cfg.gameExe))+' --console '+$profile.console+' --execute'
    $run.environment=[ordered]@{};foreach($v in Get-ChildItem Env:VICTORY_*){$run.environment[$v.Name]=$v.Value}
    $status.state='starting-game';$status.message='Starting isolated game session';$status.gameOwned=$true;$status.canStop=$true;$status.allowedActions=@('status','stop')
    Hold (Join-Path $PSScriptRoot 'WorkbenchTelemetry.cs') ([string]$cfg.telemetrySha256)
    Add-Type -Path (Join-Path $PSScriptRoot 'WorkbenchTelemetry.cs') -ReferencedAssemblies System.dll,System.Core.dll
    $telemetry=New-Object PortWatchWorkbench.TelemetryReader([bool]$profile.frameGenerationEnabled)
    $sensors=New-Object PortWatchWorkbench.WorkbenchSensors([string]$cfg.nvidiaSmiPath,[string]$cfg.cpuName)
    $run.labProtocolQualified=$false # Request fields are not evidence of the Lab protocol.
   }
  } elseif($Action -eq 'build'){
   $program=[string]$cfg.cargoPath;Hold $program ([string]$cfg.cargoSha256)
   $working=[IO.Path]::GetFullPath([string]$cfg.repositoryRoot).TrimEnd('\')
   $buildSource=Source-Stamp $working;$run.buildSourceBefore=$buildSource
   $buildPlan=New-BuildPlan $working $program ([string]$cfg.rustToolchainBin) ([string]$env:USERPROFILE)
   foreach($compiler in $buildPlan.toolchainFiles){Hold ([string]$compiler.path) ([string]$compiler.sha256)}
   $buildRuntimeFiles=@(Get-CandidateRuntimeFiles $candidate)
   foreach($runtimeFile in $buildRuntimeFiles){Hold ([string]$runtimeFile.path) ([string]$runtimeFile.sha256)}
   Open-BuildCache $buildPlan
   $target=$buildPlan.target;$run.buildCache=[ordered]@{key=$buildPlan.key;target=$target;reused=$buildPlan.reused;identity=$buildPlan.identity}
   # Match upstream's host dist build. Encoded flags preserve remap paths with spaces.
   Get-ChildItem Env:|Where-Object{$_.Name -match '^(RUSTFLAGS|CARGO_ENCODED_RUSTFLAGS|CARGO_BUILD_RUSTFLAGS|RUSTC_WRAPPER|RUSTC_WORKSPACE_WRAPPER|CARGO_BUILD_TARGET|CARGO_BUILD_TARGET_DIR|CARGO_PROFILE_.*)$'}|ForEach-Object{Remove-Item ('Env:'+$_.Name)}
   $env:CARGO_BUILD_JOBS='2';$env:CARGO_TARGET_DIR=$target;$env:CARGO_INCREMENTAL='0'
   $env:CARGO_ENCODED_RUSTFLAGS=$buildPlan.rustFlags -join [char]31
   $env:PATH=[string]$cfg.rustToolchainBin+';'+$env:PATH;$env:RUSTC=$buildPlan.rustc
   $arguments='build --profile dist --locked -p victory --message-format=json-render-diagnostics --target-dir '+(Quote $target)
   $timeoutSeconds=3600;$status.state='building';$status.message='Building an optimized dist candidate with reusable dependencies';$status.canCancel=$true;$status.allowedActions=@('status','cancel')
  }
  $stdout=Join-Path $runDir 'stdout.log';$stderr=Join-Path $runDir 'stderr.log'
  $run.stdout=$stdout;$run.stderr=$stderr;$run.program=$program;$run.arguments=$arguments
  $owned=[VictoryBucketVerification.OwnedNativeProcess]::Launch($program,$arguments,$working,$stdout,$stderr)
  $run.nativePid=$owned.ProcessId;$run.nativeCreationFileTime=$owned.CreationFileTime.ToString();$run.assignedBeforeResume=$true
  if($Action -in @('play','benchmark')){
   $gameProcess=Get-Process -Id $owned.ProcessId
   if($gameProcess.StartTime.ToUniversalTime().ToFileTimeUtc().ToString() -cne $run.nativeCreationFileTime){throw 'Owned game identity changed'}
   $gameProcess.PriorityClass=[Diagnostics.ProcessPriorityClass]::Normal
   $status.state='running';$status.message='Game session active - isolated save'
  }
  $start=[DateTime]::UtcNow;$nextSensor=[DateTime]::MinValue;$nextSample=[DateTime]::MinValue
  $metricsPath=Join-Path $runDir 'telemetry.jsonl'
  Pulse
  while(-not $owned.WaitForExit(250)){
   $stop=Load-Json $status.stopPath
   if($stop -and $stop.targetRunId -ceq $id -and [int]$stop.controllerPid -eq $PID -and [string]$stop.controllerCreationFileTime -ceq [string]$status.controllerCreationFileTime){
    $run.cancelled=$true;$status.state='stopping';$status.message='Draining the owned process tree';Pulse;$owned.Terminate(0);break
   }
   if($timeoutSeconds -gt 0 -and ([DateTime]::UtcNow-$start).TotalSeconds -gt $timeoutSeconds){$run.timedOut=$true;throw 'Owned task exceeded its time limit'}
   if([DateTime]::UtcNow -ge $nextSample){
    $nextSample=[DateTime]::UtcNow.AddSeconds(1)
    if($telemetry){
     $telemetry.Read($stderr);$telemetry.Read($stdout)
     try{$gp=Get-Process -Id $owned.ProcessId -ErrorAction Stop;if($gp.StartTime.ToUniversalTime().ToFileTimeUtc().ToString() -ceq $run.nativeCreationFileTime){$telemetry.ReadCaption($gp.MainWindowTitle)}}catch{}
     $m=$telemetry.Snapshot()
     foreach($k in $m.Keys){$status[$k]=$m[$k]}
     if([DateTime]::UtcNow -ge $nextSensor){$status.gfxMetrics=$sensors.Snapshot();$nextSensor=[DateTime]::UtcNow.AddSeconds(2)}
     $status.gfxMetrics['drawsPerFrame']=$m['drawsPerFrame']
     $sample=[ordered]@{utc=(Utc);nativeFps=$status.nativeFps;vendorShownFps=$status.vendorShownFps;p99FrameMs=$status.p99FrameMs;fgStatus=$status.fgStatus;gfxMetrics=$status.gfxMetrics}
     [IO.File]::AppendAllText($metricsPath,($sample|ConvertTo-Json -Depth 6 -Compress)+[Environment]::NewLine,$utf8)
    }
    Pulse
   }
  }
  if($owned.ActiveProcesses -ne 0 -and -not $run.cancelled){$run.forcedChildCleanup=$true;$owned.Terminate(125)}
  while($owned.ActiveProcesses -ne 0){$status.state='draining';$status.message='Waiting for owned descendants to exit';Pulse;Start-Sleep -Milliseconds 250}
  while(-not $owned.WaitForExit(250)){$status.state='draining';$status.message='Waiting for the owned root process to finish exiting';Pulse}
  $run.rootExitObserved=$true
  $run.nativeExitCode=$owned.ExitCode;$run.activeAfterDrain=$owned.ActiveProcesses;$run.closureComplete=($run.activeAfterDrain -eq 0)
  if($telemetry){$telemetry.Read($stderr);$telemetry.Read($stdout);$run.finalTelemetry=$telemetry.Snapshot()}
  if(-not $run.cancelled -and $run.nativeExitCode -ne 0){throw ('Native task exited with code '+$run.nativeExitCode)}
  if($run.forcedChildCleanup){throw 'The task root exited with descendants still active'}
  if($Action -eq 'build' -and -not $run.cancelled){
   $after=Source-Stamp $working
   if($after.head -cne $buildSource.head -or $after.fingerprint -cne $buildSource.fingerprint){throw 'Source changed while the candidate was compiling'}
   $run.buildArtifactProof=Read-BuildArtifact $stdout $working $target
   $run.builtCandidate=Copy-BuildCandidate $run.buildArtifactProof $buildPlan $after $buildRuntimeFiles $runDir $id
   $status.message='Dist candidate staged; checking preservation before selection'
  }
  $run.complete=$true
 }
} catch {
 $run.error=$_.Exception.Message;$run.complete=$false;$status.error=$run.error;$status.message=$run.error;$status.state='failed'
} finally {
 if($owned){
  try{
   if($owned.ActiveProcesses -ne 0){$owned.Terminate(126)}
   while($owned.ActiveProcesses -ne 0){$status.state='draining';$status.message='Waiting for the owned job to drain';Pulse;$owned.Terminate(126);Start-Sleep -Milliseconds 500}
   while(-not $owned.WaitForExit(250)){$status.state='draining';$status.message='Waiting for the owned root process to finish exiting';Pulse}
   $run.rootExitObserved=$true
   $run.activeAfterDrain=$owned.ActiveProcesses;$run.closureComplete=($run.activeAfterDrain -eq 0)
   if($run.nativeExitCode -eq $null){$run.nativeExitCode=$owned.ExitCode}
   $owned.Dispose()
  }catch{$run.complete=$false;$run.error=$_.Exception.Message}
 }
 if($profilePrepared -and $run.closureComplete){
  try{
   & ([string]$cfg.profileHelperPath) -Action Close -Name $profileName
   $closed=Load-Json $run.profileProof
   $run.normalProfileUnchanged=[bool]($closed.Closed -and $closed.NormalProfileUnchanged -and -not $closed.Error)
   if(-not $run.normalProfileUnchanged){throw 'Normal profile preservation was not certified'}
  }catch{$run.complete=$false;$run.error=$_.Exception.Message}
 } elseif(-not $profilePrepared){$run.normalProfileUnchanged=$true}
 try{$run.normalRuntimeUnchanged=(@($normal|Where-Object{(Hash $_.path) -ine $_.sha256}).Count -eq 0)}catch{$run.normalRuntimeUnchanged=$false}
 try{if($source){$after=Source-Stamp ([string]$candidate.sourceRoot);$run.sourceAfter=$after;$run.sourceUnchanged=($after.head -ceq $source.head -and $after.fingerprint -ceq $source.fingerprint)}else{$run.sourceUnchanged=$true}}catch{$run.sourceUnchanged=$false}
 if($buildSource){
  try{$after=Source-Stamp $working;$run.buildSourceAfter=$after;$run.buildSourceUnchanged=($after.head -ceq $buildSource.head -and $after.fingerprint -ceq $buildSource.fingerprint)}catch{$run.buildSourceUnchanged=$false}
  if(-not $run.buildSourceUnchanged){$run.complete=$false;if(-not $run.error){$run.error='Build source changed before candidate selection'}}
 }
 if(-not $run.normalRuntimeUnchanged -or -not $run.normalProfileUnchanged -or -not $run.sourceUnchanged){$run.complete=$false;if(-not $run.error){$run.error='Preservation check did not pass'}}
 if($run.complete -and $run.closureComplete -and $run.builtCandidate){
  try{
   $promoted=Promote-BuildCandidate $run $status
   if($promoted -and $request.autoSubmit -eq $true){try{Queue-Nomination}catch{$run.nominationQueueError=$_.Exception.Message}}
  }catch{$run.complete=$false;$run.error=$_.Exception.Message}
 }
 if($telemetry){$telemetry.Dispose()}
 if($sensors){
  while(-not $sensors.DrainProbes()){$status.state='draining';$status.message='Waiting for the owned sensor query to exit';Pulse;Start-Sleep -Milliseconds 250}
  $run.sensorProbesDrained=$true;$sensors.Dispose()
 }
 $run.finishedUtc=Utc
 if(Test-Path -LiteralPath $runDir){
  Write-Json (Join-Path $runDir 'result.json') $run
  $hist=@(Get-WorkbenchHistory)+@([pscustomobject]@{utc=$run.finishedUtc;label=$status.candidateLabel;nativeFps=$null;vendorShownFps=$null;profile=$(if($profile){$profile.id}else{$Action});state=$(if($run.complete){if($run.cancelled){'stopped'}else{'complete'}}else{'failed'});artifactPath=(Join-Path $runDir 'result.json')})
  Write-Json (Join-Path $stateRoot 'history.json') ([ordered]@{entries=@($hist|Select-Object -Last 100)})
 }
 foreach($l in $locks){$l.Dispose()}
 $status.controllerPid=$null;$status.controllerCreationFileTime=$null;$status.gameOwned=$false;$status.canStop=$false;$status.canCancel=$false
 $status.nativeFps=$null;$status.vendorShownFps=$null;$status.onePercentLowFps=$null;$status.p99FrameMs=$null
 $status.allowedActions=@(Allowed);$status.error=$run.error
 if($run.complete){$status.state=$(if($run.cancelled){'stopped'}else{'complete'});if($Action -in @('play','benchmark','warm')){$status.message='Owned task finished; runtime, source and normal profile preserved'}}
 else{$status.state='failed';$status.message=$run.error}
 $status.reviewRequired=[bool](-not $run.closureComplete -or -not $run.normalProfileUnchanged -or -not $run.normalRuntimeUnchanged -or -not $run.sourceUnchanged)
 $status.reviewRunId=$(if($status.reviewRequired){$id}else{$null})
 if($status.reviewRequired){$status.allowedActions=@('status')}
 $status.history=@(Get-WorkbenchHistory);$status.outbox=@(Outbox);$status.updatedUtc=Utc
 try{
  Write-Json $statusPath $status
  Receipt $status.state $status.message $receipt.accepted $true $run.error
 }finally{if($held){$playMutex.ReleaseMutex()};$playMutex.Dispose()}
}
if(-not $run.complete){exit 1}
exit 0
