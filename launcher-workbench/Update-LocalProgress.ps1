[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$InputPath,
    [Parameter(Mandatory=$true)][string]$ExpectedInputSha256,
    [Parameter(Mandatory=$true)][string]$OutputPath,
    [Parameter(Mandatory=$true)][string]$AssemblyPath,
    [Parameter(Mandatory=$true)][string]$ExpectedAssemblySha256,
    [Parameter(Mandatory=$true)][string[]]$AllowedEvidenceRoots
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version 2
# Evaluates only local, hash-bound evidence. This script never launches a game,
# changes settings, writes shared status.json, fetches a network resource or submits a score.
function Get-SafeLocalPath([string]$Value) {
    if([string]::IsNullOrWhiteSpace($Value) -or -not [IO.Path]::IsPathRooted($Value) -or $Value.StartsWith('\\')){
        throw 'An explicit local path is required.'
    }
    $full=[IO.Path]::GetFullPath($Value)
    $part=$full
    while($part){
        if([IO.File]::Exists($part) -or [IO.Directory]::Exists($part)){
            if(([IO.File]::GetAttributes($part) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Links and junctions are not permitted.'}
        }
        $part=[IO.Path]::GetDirectoryName($part)
    }
    return $full
}
function Get-BytesSha256([byte[]]$Bytes) {
    $sha=[Security.Cryptography.SHA256]::Create()
    try {return [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-','')}
    finally {$sha.Dispose()}
}
$inputFull=Get-SafeLocalPath $InputPath
$outputFull=Get-SafeLocalPath $OutputPath
$assemblyFull=Get-SafeLocalPath $AssemblyPath
if($ExpectedInputSha256 -notmatch '^[0-9a-fA-F]{64}$' -or $ExpectedAssemblySha256 -notmatch '^[0-9a-fA-F]{64}$'){throw 'Explicit SHA256 pins are required.'}
if([IO.Path]::GetFileName($outputFull) -notmatch '^local-progress(?:-[a-zA-Z0-9_-]+)?\.json$'){throw 'Output must be an explicitly named local-progress JSON artifact, never shared status or source evidence.'}
if($inputFull -eq $outputFull -or $assemblyFull -eq $outputFull){throw 'Input and executable artifacts cannot be overwritten.'}
$roots=@()
foreach($root in $AllowedEvidenceRoots){
    $full=Get-SafeLocalPath $root
    if(-not [IO.Directory]::Exists($full)){throw 'An allowed evidence root does not exist.'}
    $roots+=,$full.TrimEnd('\')
}
$within=$false
foreach($root in $roots){if($outputFull.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){$within=$true}}
if(-not $within){throw 'The score output must remain inside an explicit project evidence root.'}
if(-not [IO.Directory]::Exists([IO.Path]::GetDirectoryName($outputFull))){throw 'The score output directory must already exist.'}
$inputInfo=Get-Item -LiteralPath $inputFull
if($inputInfo.Length -gt 1048576){throw 'Score input exceeds one MiB.'}
$bytes=[IO.File]::ReadAllBytes($inputFull)
$inputHash=Get-BytesSha256 $bytes
if($inputHash -ne $ExpectedInputSha256){throw 'Score input SHA256 changed before evaluation.'}
$assemblyHash=(Get-FileHash -LiteralPath $assemblyFull -Algorithm SHA256).Hash
if($assemblyHash -ne $ExpectedAssemblySha256){throw 'Calculator assembly SHA256 mismatch.'}
$json=([Text.UTF8Encoding]::new($false,$true)).GetString($bytes).TrimStart([char]0xFEFF)
# Load this exact private calculator assembly; no SDK discovery or remote dependency.
$assembly=[Reflection.Assembly]::LoadFile($assemblyFull)
$type=$assembly.GetType('PortWatchWorkbench.LocalProgressCalculator',$true)
$evaluate=$type.GetMethod('EvaluateJson',[Reflection.BindingFlags]'Public,Static')
$serialize=$type.GetMethod('SerializeSnapshot',[Reflection.BindingFlags]'Public,Static')
try {
    $snapshot=$evaluate.Invoke($null,[object[]]@($json,[string[]]$roots))
    $serialized=$serialize.Invoke($null,[object[]]@($snapshot))
}catch [Reflection.TargetInvocationException]{
    throw $_.Exception.InnerException
}
$result=$serialized | ConvertFrom-Json
$result | Add-Member -NotePropertyName inputPath -NotePropertyValue $inputFull
$result | Add-Member -NotePropertyName inputSha256 -NotePropertyValue $inputHash
$result | Add-Member -NotePropertyName calculatorAssemblySha256 -NotePropertyValue $assemblyHash
$result | Add-Member -NotePropertyName calculatorAssemblyPath -NotePropertyValue $assemblyFull
$result | Add-Member -NotePropertyName artifactKind -NotePropertyValue 'project-defined-local-goal-score'
$temp=$outputFull+'.tmp-'+[Guid]::NewGuid().ToString('N')
try{
    $text=$result | ConvertTo-Json -Depth 20
    $outputBytes=([Text.UTF8Encoding]::new($false)).GetBytes($text+[Environment]::NewLine)
    $stream=[IO.File]::Open($temp,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try {$stream.Write($outputBytes,0,$outputBytes.Length);$stream.Flush($true)}
    finally {$stream.Dispose()}
    if([IO.File]::Exists($outputFull)){[IO.File]::Replace($temp,$outputFull,[NullString]::Value)}
    else {[IO.File]::Move($temp,$outputFull)}
}finally{if([IO.File]::Exists($temp)){[IO.File]::Delete($temp)}}
[ordered]@{complete=$true;outputPath=$outputFull;outputSha256=(Get-FileHash -LiteralPath $outputFull -Algorithm SHA256).Hash;
    inputSha256=$inputHash;scorePercent=$result.scorePercent;nativeGameplayFps=$result.nativeGameplayFps;
    nativeGoalReached=$result.nativeGoalReached;modelId=$result.modelId;updatedUtc=$result.updatedUtc} | ConvertTo-Json -Compress
