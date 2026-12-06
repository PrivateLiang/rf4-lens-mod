function Get-LockedRevision([string]$Root) {
    $rev = git -C $Root rev-parse --verify HEAD
    if ($LASTEXITCODE -or $rev -notmatch '^[a-f0-9]{40}$') { throw 'A committed source checkout is required.' }
    $dirty = @(git -C $Root status --porcelain=v1 --untracked-files=all)
    if ($LASTEXITCODE -or $dirty.Count) { throw "Build from a clean checkout: $Root" }
    return $rev
}
function Get-LensHash([string]$File) {
    (Get-FileHash -Algorithm SHA256 -LiteralPath $File).Hash.ToLowerInvariant()
}
function New-PlayerArchive([string]$Zip, [Collections.IDictionary]$Files) {
    [string[]]$paths = $Files.Keys
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    $fixed = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
    $archive = [IO.Compression.ZipFile]::Open($Zip,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $paths) {
            # The desktop app is compressed during publish. Store its bytes as-is;
            # keep host file times, permissions and locale out of the ZIP headers.
            $entry = $archive.CreateEntry($path,[IO.Compression.CompressionLevel]::NoCompression)
            $entry.LastWriteTime = $fixed
            $entry.ExternalAttributes = 0
            $inputFile = [IO.File]::OpenRead($Files[$path])
            try { $output = $entry.Open(); try { $inputFile.CopyTo($output) } finally { $output.Dispose() } }
            finally { $inputFile.Dispose() }
        }
    } finally { $archive.Dispose() }
}
