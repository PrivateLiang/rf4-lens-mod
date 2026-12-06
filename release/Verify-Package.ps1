#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Zip,[string]$SourceRoot)
$ErrorActionPreference='Stop'
$path=(Resolve-Path -LiteralPath $Zip).Path
$info=Get-Content -Raw -LiteralPath "$path.manifest.json" | ConvertFrom-Json
$hash=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()
$name=[IO.Path]::GetFileName($path)
if ($info.schema -ne 1 -or $info.project -cne 'rf4-lens-mod' -or $info.modId -cne 'community.privateliang.rf4lens' -or
    $info.archive.name -cne $name -or $info.archive.sha256 -cne $hash -or $info.validation.manualEvidenceKey -cne $hash -or
    $info.archive.bytes -ne (Get-Item -LiteralPath $path).Length -or
    (Get-Content -Raw -LiteralPath "$path.sha256").TrimEnd() -cne "$hash  $name") { throw 'Archive, manifest or checksum mismatch.' }
if ($SourceRoot) {
    $rev=git -C $SourceRoot rev-parse --verify "refs/tags/$($info.source.tag)^{commit}"
    if ($LASTEXITCODE -or $rev -cne $info.source.commit) { throw 'Local source tag does not identify this commit.' }
}
$d='Tools/RF4Lens'; $m="Mods/OFCM/$($info.modId)"; $s='BepInEx/plugins/RF4Lens.Scene'
$allowed=@("$d/RF4Lens.exe","$d/安装说明.txt","$d/LICENSE","$d/licenses/NETCore/LICENSE.TXT",
    "$d/licenses/NETCore/THIRD-PARTY-NOTICES.TXT","$d/licenses/WindowsDesktop/LICENSE","$d/licenses/ThirdPartyNotices.txt",
    "$m/mod.json","$m/LICENSE","$m/RF4Lens.Managed.dll","$s/LICENSE","$s/RF4Lens.Scene.dll")
$zipFile=[IO.Compression.ZipFile]::OpenRead($path)
try {
    if ((Compare-Object $allowed @($zipFile.Entries.FullName) -CaseSensitive) -or
        (Compare-Object $allowed @($info.files.path) -CaseSensitive)) { throw 'Unexpected, missing or duplicate entries.' }
    foreach ($f in $info.files) {
        $entry=$zipFile.GetEntry($f.path); $stream=$entry.Open()
        try { $h=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant() }
        finally { $stream.Dispose() }
        if ($h -cne $f.sha256 -or $entry.Length -ne $f.bytes) { throw "Bad entry: $($f.path)" }
    }
    $rd=[IO.StreamReader]::new($zipFile.GetEntry("$m/mod.json").Open())
    try { $manifest=$rd.ReadToEnd() | ConvertFrom-Json } finally { $rd.Dispose() }
    if ($manifest.id -cne $info.modId -or $manifest.version -cne $info.version -or $manifest.gameVersion -cne $info.build.game) { throw 'Mod manifest mismatch.' }
} finally { $zipFile.Dispose() }
Write-Output "Verified $name : $hash ($($allowed.Count) entries)"
