# Build a player ZIP from this repository. OFCM and the offline game are read-only inputs.
#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OfcmRoot, [Parameter(Mandatory)][string]$OfflineClient,
      [Parameter(Mandatory)][ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+(?:-rc\.[1-9][0-9]*)?$')][string]$SourceTag,
      [string]$Destination = (Join-Path $PSScriptRoot 'artifacts/releases'))
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Build on Windows x64 with 64-bit PowerShell.' }
$ofcm = (Resolve-Path -LiteralPath $OfcmRoot).Path
$client = (Resolve-Path -LiteralPath $OfflineClient).Path
$meta = Get-Content -Raw -LiteralPath "$PSScriptRoot/Managed/mod.json" | ConvertFrom-Json
. (Join-Path $PSScriptRoot 'release/BuildInfo.ps1')
$lock = Get-Content -Raw -LiteralPath "$PSScriptRoot/release/toolchain.json" | ConvertFrom-Json
$commit = Get-LockedRevision $PSScriptRoot
$actualOfcm = Get-LockedRevision $ofcm
if ($actualOfcm -cne $lock.ofcmCommit) { throw 'Wrong official OFCM source revision.' }
$tagCommit = git -C $PSScriptRoot rev-parse --verify "refs/tags/${SourceTag}^{commit}"
if ($LASTEXITCODE -or $tagCommit -cne $commit -or ($SourceTag.Split('-')[0] -cne ('v'+$meta.version))) { throw 'Tag must identify the exact source version and commit.' }
$sdkVersion = (Get-Content -Raw "$PSScriptRoot/global.json" | ConvertFrom-Json).sdk.version
if ((dotnet --version) -cne $sdkVersion -or $PSVersionTable.PSVersion.ToString() -cne $lock.powershell) { throw 'Use the SDK and PowerShell versions in global.json and release/toolchain.json.' }
$name = "RF4-Lens-$($meta.version)-win-x64.zip"
$dest = [IO.Path]::GetFullPath($Destination)
foreach ($root in @($ofcm,$client)) {
    if ($dest -eq $root -or $dest.StartsWith($root.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Choose a destination outside OFCM and the client.' }
}
foreach ($suffix in '','.sha256','.manifest.json') { if (Test-Path -LiteralPath "$dest/$name$suffix") { throw 'Choose an empty release destination.' } }
$tmp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$tag = 'rf4-lens-pack-'+[guid]::NewGuid().ToString('N')
$work = (New-Item -ItemType Directory -Path (Join-Path $tmp $tag)).FullName
function Invoke-LensDotnet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE) { throw "dotnet failed: $($Arguments[0])" }
}
try {
    & "$PSScriptRoot/build.ps1" -OfcmRoot $ofcm -OfflineClient $client -OutputRoot "$work/dev"
    $pub = "$work/published"
    Invoke-LensDotnet @('publish',"$PSScriptRoot/Desktop/Lens.Desktop.csproj",'-c','Release','--artifacts-path',"$work/sdk",'-o',$pub,
        '-r',$lock.rid,'--self-contained','true',"-p:RuntimeFrameworkVersion=$($lock.runtime)",'-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true','-p:DebugSymbols=false','-p:DebugType=None','--nologo','-v:q')
    $published = @(Get-ChildItem -LiteralPath $pub -Recurse -File -Force)
    if ($published.Count -ne 1 -or $published[0].Name -cne 'RF4Lens.exe') { throw 'Unexpected desktop publish layout.' }

    $desktop = 'Tools/RF4Lens'; $mod = "Mods/OFCM/$($meta.id)"; $plugin = 'BepInEx/plugins/RF4Lens.Scene'
    $files = [ordered]@{}
    $files["$desktop/RF4Lens.exe"] = "$pub/RF4Lens.exe"
    $files["$desktop/安装说明.txt"] = "$PSScriptRoot/安装说明.txt"
    $files["$desktop/LICENSE"] = "$PSScriptRoot/LICENSE"
    foreach ($key in @("$mod/mod.json","$mod/RF4Lens.Managed.dll","$mod/LICENSE",
                        "$plugin/RF4Lens.Scene.dll","$plugin/LICENSE")) { $files[$key] = "$work/dev/full/$key" }
    # Include the licenses of the exact runtime packs that dotnet bundled.
    $deps = Get-ChildItem "$work/sdk/bin" -Filter 'RF4Lens.deps.json' -Recurse -File | Select-Object -First 1
    $assets = Get-ChildItem "$work/sdk/obj" -Filter 'project.assets.json' -Recurse -File | Select-Object -First 1
    $libraries = (Get-Content -Raw -LiteralPath $deps.FullName | ConvertFrom-Json -AsHashtable).libraries.Keys
    $folders = (Get-Content -Raw -LiteralPath $assets.FullName | ConvertFrom-Json -AsHashtable).packageFolders.Keys
    foreach ($kind in @('NETCore','WindowsDesktop')) {
        $id = "Microsoft.$kind.App.Runtime.win-x64"
        $ver = @(foreach ($lib in $libraries) { if ($lib.StartsWith("runtimepack.$id/")) { $lib.Split('/')[1] } })
        if ($ver.Count -ne 1 -or $ver[0] -cne $lock.runtime) { throw "Unexpected runtime pack: $id" }
        $pack = @($folders | ForEach-Object { Join-Path $_ "$($id.ToLowerInvariant())/$($ver[0])" } | Where-Object { Test-Path -LiteralPath $_ -PathType Container })[0]
        if (!$pack) { throw "Missing runtime notices: $id" }
        $notices = @(Get-ChildItem -LiteralPath $pack -File | Where-Object { $_.Name -match '^(license|third.party.notices)(\.txt)?$' })
        if (!($notices.Name -match '^license')) { throw "Missing runtime license: $id" }
        foreach ($f in $notices) { $files["$desktop/licenses/$kind/$($f.Name)"] = $f.FullName }
    }
    $files["$desktop/licenses/ThirdPartyNotices.txt"] = "$work/dev/full/$desktop/ThirdPartyNotices.txt"

    $zip = "$work/$name"
    foreach ($pe in "$desktop/RF4Lens.exe","$mod/RF4Lens.Managed.dll","$plugin/RF4Lens.Scene.dll") {
        $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($files[$pe])
        if ($version.FileVersion -cne "$($meta.version).0") { throw "Version mismatch: $pe" }
    }
    New-PlayerArchive $zip $files
    $test = "$work/解压验收 空目录"
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$test)
    $actual = @(Get-ChildItem -LiteralPath $test -Recurse -File -Force | ForEach-Object { [IO.Path]::GetRelativePath($test,$_.FullName).Replace('\','/') })
    if (Compare-Object @($files.Keys) $actual -CaseSensitive) { throw 'Extracted files differ from install layout.' }
    foreach ($key in $files.Keys) {
        if ((Get-FileHash -LiteralPath "$test/$key").Hash -cne (Get-FileHash -LiteralPath $files[$key]).Hash) { throw "Bad ZIP entry: $key" }
    }
    Invoke-LensDotnet @('build',"$ofcm/client/tools/Rf4.Ofcm.Cli/Rf4.Ofcm.Cli.csproj",'--artifacts-path',"$work/check",'-c','Release','--nologo','-v:q')
    Invoke-LensDotnet @("$work/check/bin/Rf4.Ofcm.Cli/release/Rf4.Ofcm.Cli.dll",'validate',"$test/Mods/OFCM",'--game-version',$meta.gameVersion)
    Invoke-LensDotnet @('build',"$PSScriptRoot/Checks/Lens.Checks.csproj","-p:OfcmRoot=$ofcm",'--artifacts-path',"$work/check",'-c','Release','--nologo','-v:q')
    $checks = "$work/check/bin/Lens.Checks/release/Lens.Checks.dll"
    $null = [IO.Directory]::CreateDirectory("$work/empty-mods")
    Invoke-LensDotnet @($checks,'--without-lens',"$work/empty-mods")
    Invoke-LensDotnet @($checks,"$test/$mod/mod.json","$client/BepInEx/interop/Assembly-CSharp.dll")
    Invoke-LensDotnet @($checks,'--verify-bundled-viewer',$test)
    Invoke-LensDotnet @($checks,'--verify-viewer-lifetime',$test)

    $null = [IO.Directory]::CreateDirectory($dest)
    $hash = (Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
    $inputs = @('BepInEx/core/BepInEx.Core.dll','BepInEx/core/BepInEx.Unity.IL2CPP.dll','BepInEx/core/Il2CppInterop.Runtime.dll','BepInEx/interop/UnityEngine.CoreModule.dll','BepInEx/interop/UnityEngine.InputLegacyModule.dll','BepInEx/interop/Il2Cppmscorlib.dll')
    [string[]]$names = $files.Keys
    [Array]::Sort($names,[StringComparer]::Ordinal)
    $release = [ordered]@{schema=1;project='rf4-lens-mod';modId=$meta.id;version=$meta.version;source=[ordered]@{commit=$commit;tag=$SourceTag};
        archive=[ordered]@{name=$name;sha256=$hash;bytes=(Get-Item -LiteralPath $zip).Length};
        build=[ordered]@{sdk=$sdkVersion;runtime=$lock.runtime;rid=$lock.rid;powerShell=$lock.powershell;ofcmCommit=$actualOfcm;game=$meta.gameVersion};
        referenceHashes=@(foreach ($i in $inputs) { [ordered]@{path=$i;sha256=(Get-LensHash (Join-Path $client $i))} });
        files=@(foreach ($n in $names) { [ordered]@{path=$n;bytes=(Get-Item -LiteralPath $files[$n]).Length;sha256=(Get-LensHash $files[$n])} });
        validation=[ordered]@{packageChecks='passed';manualEvidenceKey=$hash}}
    if ((Get-LockedRevision $PSScriptRoot) -cne $commit -or (Get-LockedRevision $ofcm) -cne $actualOfcm) { throw 'Source changed during build.' }
    [IO.File]::WriteAllText("$work/release.json",($release | ConvertTo-Json -Depth 8)+"`n")
    [IO.File]::Copy($zip,"$dest/$name",$false)
    if ((Get-FileHash -LiteralPath "$dest/$name").Hash -ine $hash) { throw 'Release copy verification failed.' }
    [IO.File]::WriteAllText("$dest/$name.sha256","$hash  $name" + [Environment]::NewLine)
    [IO.File]::Copy("$work/release.json","$dest/$name.manifest.json",$false)
    Write-Host "Verified: $dest/$name ($($actual.Count) files); SHA-256 $hash"
} finally {
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ([IO.Path]::GetFileName($resolved) -ceq $tag -and
        [IO.Path]::GetDirectoryName($resolved) -ieq $tmp.TrimEnd('\','/') -and
        !((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
