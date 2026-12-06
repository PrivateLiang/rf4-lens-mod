# Build the optional tool only. Never write to the supplied offline client.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OfcmRoot, [string]$OfflineClient, [switch]$Check, [string]$OutputRoot)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath $OfcmRoot).Path
if (!(Test-Path -LiteralPath (Join-Path $repo 'client/src/Rf4.Ofcm.Api/Rf4.Ofcm.Api.csproj'))) { throw 'OfcmRoot must be an OFCM source checkout.' }
if (!$OutputRoot) { $OutputRoot = Join-Path $PSScriptRoot 'artifacts/dev' }
$out = [IO.Path]::GetFullPath($OutputRoot)
$profile = if ($OfflineClient) { 'full' } else { 'desktop-managed' }
$bundle = Join-Path $out $profile
$work = Join-Path $out 'work'
$mode = 'release'
$id = 'community.privateliang.rf4lens'
if ($OfflineClient) {
    $bep = (Resolve-Path -LiteralPath (Join-Path $OfflineClient 'BepInEx/core')).Path
    $interop = (Resolve-Path -LiteralPath (Join-Path $OfflineClient 'BepInEx/interop')).Path
}
function Build([string]$project, [string[]]$opts=@()) {
    & dotnet build $project --artifacts-path $work -c Release --nologo -v:q "-p:OfcmRoot=$repo" @opts
    if ($LASTEXITCODE) { throw "Build failed: $project" }
}
function RunCheck([string[]]$argv) {
    & dotnet @argv
    if ($LASTEXITCODE) { throw "Check failed: $($argv[0])" }
}
Build (Join-Path $PSScriptRoot 'Desktop/Lens.Desktop.csproj')
Build (Join-Path $PSScriptRoot 'Managed/Lens.Managed.csproj') @('-p:DebugType=None','-p:DebugSymbols=false')
if ($OfflineClient) {
    Build (Join-Path $PSScriptRoot 'Companion/Lens.Scene.csproj') @("-p:BepCore=$bep","-p:UnityInterop=$interop",'-p:DebugType=None','-p:DebugSymbols=false')
}

# Stage by filename. The build tree contains reference assemblies and is never an installation package.
$files = [ordered]@{}
$desktop = "Tools/RF4Lens"
foreach ($f in 'RF4Lens.exe','RF4Lens.dll','RF4Lens.deps.json','RF4Lens.runtimeconfig.json') {
    $files["$desktop/$f"] = "$work/bin/Lens.Desktop/$mode/$f"
}
$sdk = Split-Path (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
foreach ($f in 'LICENSE.txt','ThirdPartyNotices.txt') { $files["$desktop/$f"] = Join-Path $sdk $f }
$files["$desktop/LICENSE"] = Join-Path $PSScriptRoot 'LICENSE'
$files["Mods/OFCM/$id/mod.json"] = Join-Path $PSScriptRoot 'Managed/mod.json'
$files["Mods/OFCM/$id/RF4Lens.Managed.dll"] = "$work/bin/Lens.Managed/$mode/RF4Lens.Managed.dll"
$files["Mods/OFCM/$id/LICENSE"] = Join-Path $PSScriptRoot 'LICENSE'
if ($OfflineClient) {
    $files['BepInEx/plugins/RF4Lens.Scene/RF4Lens.Scene.dll'] = "$work/bin/Lens.Scene/$mode/RF4Lens.Scene.dll"
    $files['BepInEx/plugins/RF4Lens.Scene/LICENSE'] = Join-Path $PSScriptRoot 'LICENSE'
}
if (Test-Path -LiteralPath $bundle) {
    foreach ($old in Get-ChildItem -LiteralPath $bundle -Recurse -File -Force) {
        $rel = [IO.Path]::GetRelativePath($bundle,$old.FullName).Replace('\','/')
        if (!$files.Contains($rel)) { throw "Unexpected file in staging: $rel. Use a fresh -OutputRoot." }
    }
}
foreach ($rel in $files.Keys) {
    $dest = Join-Path $bundle $rel
    $null = New-Item -ItemType Directory -Path (Split-Path $dest) -Force
    Copy-Item -LiteralPath $files[$rel] -Destination $dest -Force
}
if ($Check) {
    Build (Join-Path $repo 'client/tools/Rf4.Ofcm.Cli/Rf4.Ofcm.Cli.csproj')
    RunCheck @("$work/bin/Rf4.Ofcm.Cli/$mode/Rf4.Ofcm.Cli.dll",'validate',"$bundle/Mods/OFCM",'--game-version','4.0.25034')
    Build (Join-Path $PSScriptRoot 'Checks/Lens.Checks.csproj')
    $checks = "$work/bin/Lens.Checks/$mode/Lens.Checks.dll"
    $inputs = @($checks,"$bundle/Mods/OFCM/$id/mod.json")
    if ($OfflineClient) { $inputs += (Resolve-Path -LiteralPath (Join-Path $interop 'Assembly-CSharp.dll')).Path }
    RunCheck $inputs
    $scratch = Join-Path $work ('window-checks/' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path "$scratch/Tools" -Force
    Copy-Item -LiteralPath "$bundle/$desktop" -Destination "$scratch/Tools" -Recurse
    RunCheck @($checks,'--verify-open-on-demand',$scratch)
    RunCheck @($checks,'--verify-viewer-lifetime',$scratch)
}
Write-Host "RF4 Lens ($profile): $bundle"
