# Read-only PortWatch Toolkit integration. Dot-source this file; it never runs a tool or game.
# C-1/C-2 provenance: fishingpvalues/gta6-pc-port-hub @ 3a7d8d18f6fdc2071f8609f35153fb07ac25d1b5 (CC0).
# Output is metadata only, outside this source tree and the inspected input tree. Existing outputs are not overwritten.
$script:ToolkitImplementationRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$script:ToolkitHubCommit = '3a7d8d18f6fdc2071f8609f35153fb07ac25d1b5'
$script:ToolkitRuntimeCommit = '7281175102a5c5347380e3fb550962dfe6b73986'

function Get-ToolkitProvenance {
    [pscustomobject][ordered]@{
        catalogue = 'https://portwatch-vi.xyz/#toolkit'
        catalogueData = 'https://portwatch-vi.xyz/data/tracker.json'
        repository = 'fishingpvalues/gta6-pc-port-hub'
        commit = $script:ToolkitHubCommit
        licence = 'CC0-1.0 for the hub text and data'
        inventoryConvention = ('https://github.com/fishingpvalues/gta6-pc-port-hub/blob/' + $script:ToolkitHubCommit + '/docs/package-inventory.md')
        censusConvention = ('https://github.com/fishingpvalues/gta6-pc-port-hub/blob/' + $script:ToolkitHubCommit + '/docs/shader-census.md')
        runtimeBookFormat = ('https://github.com/readmet3xt-lab/foxhound/blob/' + $script:ToolkitRuntimeCommit + '/crates/victory-gpu/src/pipeline/known.rs')
        runtimeWarmSemantics = ('https://github.com/readmet3xt-lab/foxhound/blob/' + $script:ToolkitRuntimeCommit + '/apps/victory/src/warm.rs')
    }
}

function Get-ToolkitRoot {
    param([Parameter(Mandatory=$true)][string]$Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if (-not $item.PSIsContainer) { throw 'The selected input must be a directory.' }
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'A symbolic link or junction cannot be the input root.' }
    $full = [IO.Path]::GetFullPath($item.FullName)
    if ($full.Equals([IO.Path]::GetPathRoot($full),[StringComparison]::OrdinalIgnoreCase)) { return $full }
    return $full.TrimEnd([char[]]@('\','/'))
}

function Test-ToolkitWithin {
    param([string]$Root,[string]$Path)
    $r = [IO.Path]::GetFullPath($Root).TrimEnd([char[]]@('\','/'))
    $p = [IO.Path]::GetFullPath($Path).TrimEnd([char[]]@('\','/'))
    return $p.Equals($r,[StringComparison]::OrdinalIgnoreCase) -or $p.StartsWith($r + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)
}

function Get-ToolkitRelative {
    param([string]$Root,[string]$Path)
    $r = [IO.Path]::GetFullPath($Root).TrimEnd([char[]]@('\','/'))
    $p = [IO.Path]::GetFullPath($Path)
    if (-not (Test-ToolkitWithin $Root $p)) { throw 'An entry escaped the selected input directory.' }
    if ($p.TrimEnd([char[]]@('\','/')).Equals($r,[StringComparison]::OrdinalIgnoreCase)) { return '.' }
    return $p.Substring($r.Length + 1).Replace('\','/')
}

function Assert-ToolkitOutput {
    param([string]$InputRoot,[string]$OutputPath)
    $full = [IO.Path]::GetFullPath($OutputPath)
    if ([IO.Path]::GetExtension($full) -ine '.json') { throw 'Toolkit output must be a JSON file.' }
    if ((Test-ToolkitWithin $InputRoot $full) -or (Test-ToolkitWithin $script:ToolkitImplementationRoot $full)) {
        throw 'Toolkit output must be outside both the inspected directory and the source checkout.'
    }
    if (Test-Path -LiteralPath $full) { throw 'Toolkit output already exists; choose a fresh artifact name.' }
    # Existing output ancestors must not redirect a supposedly separate output back into an input/source tree.
    $parent = [IO.Path]::GetDirectoryName($full)
    while ($parent) {
        if (Test-Path -LiteralPath $parent) {
            $p = Get-Item -LiteralPath $parent -Force -ErrorAction Stop
            if (($p.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Toolkit output ancestors cannot be links or junctions.' }
        }
        $next = [IO.Path]::GetDirectoryName($parent)
        if ($next -eq $parent) { break }
        $parent = $next
    }
    return $full
}

function Get-ToolkitFiles {
    param([string]$Root,[int]$MaxFiles = 200000,[int]$MaxDirectories = 100000)
    $started = [DateTime]::UtcNow
    $pending = New-Object 'System.Collections.Generic.Stack[string]'
    $files = New-Object 'System.Collections.Generic.List[object]'
    $skipped = New-Object 'System.Collections.Generic.List[object]'
    $errors = New-Object 'System.Collections.Generic.List[object]'
    $pending.Push($Root)
    $directories = 0
    $limited = $false
    while ($pending.Count -gt 0 -and -not $limited) {
        $directory = $pending.Pop()
        try {
            $current = Get-Item -LiteralPath $directory -Force -ErrorAction Stop
            if (($current.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                $skipped.Add([pscustomobject]@{relativePath=(Get-ToolkitRelative $Root $directory);reason='reparse-point'})
                continue
            }
            $directories++
            if ($directories -gt $MaxDirectories) { $limited = $true; break }
            $entries = @(Get-ChildItem -LiteralPath $directory -Force -ErrorAction Stop)
            foreach ($entry in $entries) {
                $relative = Get-ToolkitRelative $Root $entry.FullName
                if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                    $skipped.Add([pscustomobject]@{relativePath=$relative;reason='reparse-point'})
                    continue
                }
                if ($entry.PSIsContainer) { $pending.Push($entry.FullName); continue }
                if ($files.Count -ge $MaxFiles) { $limited = $true; break }
                try {
                    $extension = [IO.Path]::GetExtension($entry.Name).ToLowerInvariant()
                    if (-not $extension) { $extension = '(none)' }
                    $files.Add([pscustomobject]@{
                        relativePath=$relative;sizeBytes=[long]$entry.Length;extension=$extension
                        lastWriteUtc=$entry.LastWriteTimeUtc.ToString('o');fullName=$entry.FullName
                    })
                } catch {
                    $errors.Add([pscustomobject]@{relativePath=$relative;errorType=$_.Exception.GetType().Name})
                }
            }
        } catch {
            $errors.Add([pscustomobject]@{relativePath=(Get-ToolkitRelative $Root $directory);errorType=$_.Exception.GetType().Name})
        }
    }
    [pscustomobject]@{
        files=$files.ToArray();skipped=$skipped.ToArray();errors=$errors.ToArray()
        directoryCount=$directories;limitReached=$limited;startedUtc=$started.ToString('o')
        finishedUtc=[DateTime]::UtcNow.ToString('o')
        complete=($errors.Count -eq 0 -and $skipped.Count -eq 0 -and -not $limited)
    }
}

function Get-ToolkitFileSummary {
    param([object[]]$Files)
    $extensions = @{}
    [long]$total = 0
    foreach ($file in $Files) {
        $total += [long]$file.sizeBytes
        if (-not $extensions.ContainsKey($file.extension)) { $extensions[$file.extension] = [pscustomobject]@{extension=$file.extension;files=0;bytes=[long]0} }
        $extensions[$file.extension].files++
        $extensions[$file.extension].bytes += [long]$file.sizeBytes
    }
    [pscustomobject]@{
        fileCount=@($Files).Count;totalBytes=$total
        byExtension=@($extensions.Values | Sort-Object extension)
    }
}

function Get-ToolkitManifestDeclarations {
    param([string]$Root,[object]$Walk)
    $known = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($f in $Walk.files) { [void]$known.Add([IO.Path]::GetFullPath($f.fullName)) }
    $declarations = New-Object 'System.Collections.Generic.List[object]'
    $manifests = New-Object 'System.Collections.Generic.List[object]'
    foreach ($file in $Walk.files) {
        $name = [IO.Path]::GetFileName($file.fullName)
        if ($name -ine 'MicrosoftGame.Config' -and $name -ine 'appxmanifest.xml') { continue }
        $status = 'parsed'
        $reader = $null
        try {
            $current = Get-Item -LiteralPath $file.fullName -Force -ErrorAction Stop
            if (($current.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Manifest became a reparse point.' }
            if ($current.Length -gt 2097152) { throw 'Manifest exceeds the two-MiB metadata limit.' }
            $settings = New-Object System.Xml.XmlReaderSettings
            $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
            $settings.XmlResolver = $null
            $reader = [System.Xml.XmlReader]::Create($file.fullName,$settings)
            $doc = New-Object System.Xml.XmlDocument
            $doc.XmlResolver = $null
            $doc.Load($reader)
            if ($name -ieq 'MicrosoftGame.Config') {
                $nodes = @($doc.SelectNodes('//*[local-name()="Executable"]/@*[local-name()="Name"]'))
            } else {
                $nodes = @($doc.SelectNodes('//*[local-name()="Application"]/@*[local-name()="Executable"]'))
            }
            foreach ($node in $nodes) {
                $declared = [string]$node.Value
                $presence = 'unverified'
                $relativeTarget = $null
                if ($declared.Length -gt 0 -and $declared.Length -le 1024 -and -not [IO.Path]::IsPathRooted($declared) -and $declared.IndexOf(':') -lt 0) {
                    try {
                        $target = [IO.Path]::GetFullPath([IO.Path]::Combine([IO.Path]::GetDirectoryName($file.fullName),$declared))
                        if (Test-ToolkitWithin $Root $target) {
                            $relativeTarget = Get-ToolkitRelative $Root $target
                            if ($known.Contains($target)) { $presence = 'present-in-enumerated-files' }
                            elseif ($Walk.complete) { $presence = 'missing-from-complete-enumeration' }
                        } else { $presence = 'unsafe-outside-root-declaration' }
                    } catch { $presence = 'unresolved-declaration' }
                } else { $presence = 'unresolved-or-absolute-declaration' }
                # Absolute/invalid declarations are not copied into the report.
                $declarations.Add([pscustomobject][ordered]@{
                    manifest=$file.relativePath;executable=$relativeTarget;presence=$presence
                })
            }
        } catch { $status = 'unparsed-metadata:' + $_.Exception.GetType().Name }
        finally { if ($reader) { $reader.Dispose() } }
        $manifests.Add([pscustomobject]@{relativePath=$file.relativePath;status=$status})
    }
    [pscustomobject]@{manifests=$manifests.ToArray();declarations=$declarations.ToArray()}
}

function Write-ToolkitReport {
    param([string]$Path,[object]$Report)
    $parent = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($parent)) { [void][IO.Directory]::CreateDirectory($parent) }
    $json = $Report | ConvertTo-Json -Depth 14
    $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($json)
    $file = [IO.FileStream]::new($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
    try { $file.Write($bytes,0,$bytes.Length);$file.Flush($true) } finally { $file.Dispose() }
}

function Invoke-ToolkitInventory {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory=$true)][string]$GameRoot,
        [Parameter(Mandatory=$true)][string]$OutputPath,
        [ValidateRange(1,1000000)][int]$MaxFiles = 200000
    )
    $root = Get-ToolkitRoot $GameRoot
    $output = Assert-ToolkitOutput $root $OutputPath
    $walk = Get-ToolkitFiles -Root $root -MaxFiles $MaxFiles
    $summary = Get-ToolkitFileSummary -Files @($walk.files)
    $manifest = Get-ToolkitManifestDeclarations -Root $root -Walk $walk
    $report = [pscustomobject][ordered]@{
        schemaVersion='portwatch-toolkit-inventory-v1'
        kind='C-1 local package inventory'
        provenance=(Get-ToolkitProvenance)
        scope='Relative names and file metadata from the selected directory; XML executable declarations only.'
        startedUtc=$walk.startedUtc;finishedUtc=$walk.finishedUtc
        complete=$walk.complete
        fileCount=$summary.fileCount;totalBytes=$summary.totalBytes;byExtension=$summary.byExtension
        executableCount=@($walk.files | Where-Object { $_.extension -eq '.exe' }).Count
        executables=@($walk.files | Where-Object { $_.extension -eq '.exe' } | ForEach-Object { $_.relativePath } | Sort-Object)
        manifests=$manifest.manifests;declaredExecutables=$manifest.declarations
        files=@($walk.files | Sort-Object relativePath | Select-Object relativePath,sizeBytes,extension,lastWriteUtc)
        skipped=$walk.skipped;errors=$walk.errors;limitReached=$walk.limitReached
        limits=@(
            'No game executable or archive was executed, copied, unpacked or content-hashed.'
            'Links and junctions are not traversed. Missing declarations remain unverified when enumeration is incomplete.'
            'This is not an atomic filesystem snapshot; files can change while being enumerated.'
            'The coordination hub historical package counts are provenance, not expected values for this copy.'
            'The report remains local. No submission or upload is performed.'
        )
    }
    Write-ToolkitReport -Path $output -Report $report
    [pscustomobject]@{outputPath=$output;kind='inventory';complete=$walk.complete;fileCount=$summary.fileCount;totalBytes=$summary.totalBytes}
}

function Get-ToolkitBookMetadata {
    param([string]$Path,[ValidateSet('pipeline','shader')][string]$Kind,[int]$MaxRecords=250000)
    $current = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($current.PSIsContainer -or ($current.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Cache book is not a regular file.' }
    $beforeLength = [long]$current.Length
    $beforeWrite = $current.LastWriteTimeUtc
    $stream = [IO.FileStream]::new($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    $reader = [IO.BinaryReader]::new($stream)
    $hashes = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $stages = [ordered]@{vs=0;ps=0;ds=0;hs=0;gs=0;cs=0;as=0;ms=0;unknown=0}
    $stageNames = @('vs','ps','ds','hs','gs','cs','as','ms')
    $records = 0;$badMetadata = 0;$truncated = $false;$limited = $false
    [long]$end = 0
    try {
        [long]$snapshotLength = $stream.Length
        while ($stream.Position -lt $snapshotLength) {
            if ($records -ge $MaxRecords) { $limited=$true;break }
            [long]$left = $snapshotLength - $stream.Position
            if ($Kind -eq 'pipeline') {
                if ($left -lt 4) { $truncated=$true;break }
                [long]$size = $reader.ReadUInt32()
                if ($size -gt ($snapshotLength - $stream.Position)) { $truncated=$true;break }
                if ($size -ge 16) {
                    $key = $reader.ReadBytes(16)
                    if ($key.Length -ne 16) { $truncated=$true;break }
                    [void]$hashes.Add(([BitConverter]::ToString($key)).Replace('-','').ToLowerInvariant())
                    [void]$stream.Seek(($size-16),[IO.SeekOrigin]::Current)
                } else { $badMetadata++;[void]$stream.Seek($size,[IO.SeekOrigin]::Current) }
            } else {
                if ($left -lt 37) { $truncated=$true;break }
                $stage = $reader.ReadByte();$hash = $reader.ReadBytes(32);[long]$size = $reader.ReadUInt32()
                if ($hash.Length -ne 32 -or $size -gt ($snapshotLength - $stream.Position)) { $truncated=$true;break }
                [void]$hashes.Add(([BitConverter]::ToString($hash)).Replace('-','').ToLowerInvariant())
                if ($stage -lt $stageNames.Count) { $stages[$stageNames[$stage]]++ } else { $stages.unknown++;$badMetadata++ }
                [void]$stream.Seek($size,[IO.SeekOrigin]::Current)
            }
            $records++;$end=$stream.Position
        }
    } finally { $reader.Dispose() }
    $after = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    $changed = $after.Length -ne $beforeLength -or $after.LastWriteTimeUtc -ne $beforeWrite
    [pscustomobject][ordered]@{
        kind=$Kind;observedFileBytes=$beforeLength;completeFramedRecords=$records;distinctStoredIds=$hashes.Count
        byStage=$(if ($Kind -eq 'shader') { [pscustomobject]$stages } else { $null })
        metadataInvalidRecords=$badMetadata;lastCompleteOffset=$end
        truncatedTail=$truncated;limitReached=$limited;changedDuringRead=$changed
        recordCountComplete=(-not $truncated -and -not $limited -and -not $changed)
        identityMeaning=$(if ($Kind -eq 'shader') { 'Stored BLAKE3 container hashes; not recomputed or validated against payload.' } else { 'Stored pipeline keys; not game-wide shader program records.' })
        payloadRead=$false;payloadCopied=$false
    }
}

function Get-ToolkitWarmText {
    param([string]$Path,[ValidateSet('done','bad','early','slow')][string]$Kind,[int]$MaxLines=100000)
    $file = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $file.Length -gt 16777216) {
        return [pscustomobject]@{kind=$Kind;status='unreadable-or-over-16MiB-limit';uniqueKeys=$null;byFingerprint=@()}
    }
    $keys = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $byFingerprint = @{}
    $lines = 0;$invalid = 0;$limited=$false
    foreach ($line in [IO.File]::ReadLines($Path)) {
        $lines++
        if ($lines -gt $MaxLines) { $limited=$true;break }
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        if ($Kind -eq 'done') {
            if ($line -cmatch '^([0-9a-f]{16}) ([0-9a-f]{32})$') {
                $fingerprint=$Matches[1];$key=$Matches[2]
                if (-not $byFingerprint.ContainsKey($fingerprint)) { $byFingerprint[$fingerprint] = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal) }
                [void]$byFingerprint[$fingerprint].Add($key);[void]$keys.Add($key)
            } else { $invalid++ }
        } elseif ($line -imatch '^([0-9a-f]{32})(?:\s|$)') { [void]$keys.Add($Matches[1]) }
        else { $invalid++ }
    }
    $after = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    $changed = $after.Length -ne $file.Length -or $after.LastWriteTimeUtc -ne $file.LastWriteTimeUtc
    [pscustomobject][ordered]@{
        kind=$Kind;status=$(if($limited -or $changed){'partial-or-changing'}else{'observed'})
        linesRead=[Math]::Min($lines,$MaxLines);uniqueKeys=$keys.Count;invalidLines=$invalid
        byFingerprint=@($byFingerprint.Keys | Sort-Object | ForEach-Object { [pscustomobject]@{fingerprint=$_;uniqueKeys=$byFingerprint[$_].Count} })
        limitReached=$limited;changedDuringRead=$changed
        meaning=$(if($Kind -eq 'done'){'Historical warm completion callbacks, including callbacks with no host pipeline; not proof of a usable current-driver pipeline.'}else{'Historical runtime key list; not archive shader coverage.'})
    }
}

function Get-ToolkitWarmLog {
    param([string]$Path,[int]$MaxLines=100000)
    $file = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $file.Length -gt 16777216) { throw 'Selected warm log is not a regular file within the 16-MiB limit.' }
    $runs = New-Object 'System.Collections.Generic.List[object]'
    $active = $null;$lineNumber=0;$limited=$false
    foreach ($line in [IO.File]::ReadLines($Path)) {
        $lineNumber++;if($lineNumber -gt $MaxLines){$limited=$true;break}
        if ($line -match '^(\d+) pipelines known, (\d+) made before \(([0-9a-f]{16})\), (\d+) bad; (\d+) to make, (\d+) processes$') {
            $active=[pscustomobject][ordered]@{
                headerLine=$lineNumber;known=[long]$Matches[1];madeBefore=[long]$Matches[2];fingerprint=$Matches[3]
                badBefore=[long]$Matches[4];toMake=[long]$Matches[5];processes=[long]$Matches[6];summary=$null
            }
            $runs.Add($active)
        } elseif ($line -match '^(\d+) made in (\d+) s \((\d+) have no host pipeline, (\d+) ended their process\); ms each:') {
            if ($null -ne $active -and $null -eq $active.summary) {
                $active.summary=[pscustomobject]@{
                    line=$lineNumber;completionCallbacks=[long]$Matches[1];reportedElapsedSeconds=[long]$Matches[2]
                    noHostPipeline=[long]$Matches[3];endedProcess=[long]$Matches[4]
                }
            }
        }
    }
    $after=Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    [pscustomobject]@{
        status='observed-log-metadata';runs=$runs.ToArray();limitReached=$limited
        changedDuringRead=($after.Length -ne $file.Length -or $after.LastWriteTimeUtc -ne $file.LastWriteTimeUtc)
        rawLinesCopied=$false
        meaning='Warm command statements only; no game-wide shader denominator, GPU-execution proof, or frame-rate evidence.'
    }
}

function Invoke-ToolkitCensus {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory=$true)][string]$CacheDir,
        [Parameter(Mandatory=$true)][string]$OutputPath,
        [string]$WarmLogPath,
        [ValidateRange(1,1000000)][int]$MaxFiles = 200000
    )
    $root=Get-ToolkitRoot $CacheDir
    $output=Assert-ToolkitOutput $root $OutputPath
    $walk=Get-ToolkitFiles -Root $root -MaxFiles $MaxFiles
    $summary=Get-ToolkitFileSummary -Files @($walk.files)
    $books=New-Object 'System.Collections.Generic.List[object]'
    $warm=New-Object 'System.Collections.Generic.List[object]'
    foreach($file in $walk.files) {
        $name=[IO.Path]::GetFileName($file.fullName).ToLowerInvariant()
        try {
            if ($name -eq 'known-pipelines.bin' -or $name -eq 'known-shaders.bin') {
                $kind=if($name -eq 'known-pipelines.bin'){'pipeline'}else{'shader'}
                $books.Add([pscustomobject]@{relativePath=$file.relativePath;metadata=(Get-ToolkitBookMetadata -Path $file.fullName -Kind $kind)})
            } elseif ($name -in @('warm-done.txt','warm-bad.txt','early-pipelines.txt','slow-pipelines.txt')) {
                $kind=switch($name){'warm-done.txt'{'done'}'warm-bad.txt'{'bad'}'early-pipelines.txt'{'early'}'slow-pipelines.txt'{'slow'}}
                $warm.Add([pscustomobject]@{relativePath=$file.relativePath;metadata=(Get-ToolkitWarmText -Path $file.fullName -Kind $kind)})
            }
        } catch {
            if ($name -in @('known-pipelines.bin','known-shaders.bin')) {
                $books.Add([pscustomobject]@{relativePath=$file.relativePath;errorType=$_.Exception.GetType().Name})
            } else { $warm.Add([pscustomobject]@{relativePath=$file.relativePath;errorType=$_.Exception.GetType().Name}) }
        }
    }
    $log=$null
    if ($WarmLogPath) { $log=Get-ToolkitWarmLog -Path $WarmLogPath }
    $report=[pscustomobject][ordered]@{
        schemaVersion='portwatch-toolkit-census-v1'
        provenance=(Get-ToolkitProvenance)
        startedUtc=$walk.startedUtc;finishedUtc=[DateTime]::UtcNow.ToString('o')
        archiveCensus=[pscustomobject][ordered]@{
            status='unmeasured';archive=$null;total=$null
            by_stage=[pscustomobject][ordered]@{vs=$null;ps=$null;cs=$null;gs=$null;hs=$null;ds=$null;as=$null;ms=$null}
            by_format=[pscustomobject]@{rdna2_binary=$null;console_cache_entry=$null}
            programRecordIdentity=@('archive','stage','byte-size','content-hash')
            method='No RPF9 PSIN archive walk or per-program content hashing was performed.'
            coveragePercent=$null
            states=[pscustomobject]@{parsed=$null;translated=$null;validated=$null;bound=$null;executed=$null;matched=$null}
        }
        cacheInventory=[pscustomobject]@{
            complete=$walk.complete;fileCount=$summary.fileCount;totalBytes=$summary.totalBytes;byExtension=$summary.byExtension
            files=@($walk.files | Sort-Object relativePath | Select-Object relativePath,sizeBytes,extension,lastWriteUtc)
            skipped=$walk.skipped;errors=$walk.errors;limitReached=$walk.limitReached
        }
        runtimePipelineWarmup=[pscustomobject]@{
            population='Previously observed runtime cache records and warm bookkeeping, separate from the C-2 archive population.'
            activeRuntimeFingerprint=$null;currentFingerprintCoveragePercent=$null
            knownBooks=$books.ToArray();warmBookkeeping=$warm.ToArray();selectedWarmLog=$log
        }
        limits=@(
            'Pipeline keys, stored shader-container hashes, cache files and archive PSIN records are different populations.'
            'Header-only book walks skip payloads; stored hashes are not recomputed and do not establish validation or GPU execution.'
            'Warm completion callbacks can include refused host pipelines. Old fingerprints are not current-driver coverage.'
            'No archive-wide denominator, graphical fidelity score, FPS result or PortWatch percentage is inferred.'
            'No executable, compiler, extractor, driver installer, network request, submission or upload is run.'
        )
    }
    Write-ToolkitReport -Path $output -Report $report
    [pscustomobject]@{outputPath=$output;kind='census';cacheFileCount=$summary.fileCount;cacheBytes=$summary.totalBytes;archiveStatus='unmeasured'}
}
