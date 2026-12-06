# Build reference files for a private test, never included in the Lens ZIP or installed by this script.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OfcmRoot,[Parameter(Mandatory)][string]$OfflineClient,
      [Parameter(Mandatory)][string]$Output,[switch]$CheckInstalled)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/BuildInfo.ps1"
$lock=Get-Content -Raw "$PSScriptRoot/toolchain.json" | ConvertFrom-Json
$ofcm=(Resolve-Path -LiteralPath $OfcmRoot).Path
$client=(Resolve-Path -LiteralPath $OfflineClient).Path
$source=Get-LockedRevision $ofcm
if($source -cne $lock.ofcmCommit){throw 'Unexpected OFCM source'}
$sdk=(Get-Content -Raw "$PSScriptRoot/../global.json" | ConvertFrom-Json).sdk.version
if((dotnet --version) -cne $sdk){throw 'Unexpected SDK'}
$out=[IO.Path]::GetFullPath($Output)
foreach($root in @($ofcm,$client)){if($out -ieq $root -or $out.StartsWith($root.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Place reference files outside the client and OFCM.'}}
$names=@('Rf4.Ofcm.Api.dll','Rf4.Ofcm.Core.dll','Rf4.Ofcm.BepInEx.dll')
if($CheckInstalled){
    $proof=Get-Content -Raw -LiteralPath "$out/host.json" | ConvertFrom-Json
    if($proof.commit -cne $source -or $proof.sdk -cne $sdk -or (Compare-Object $names @($proof.files.name) -CaseSensitive)){throw 'Unexpected reference record'}
    foreach($f in $proof.files){foreach($where in @("$out/host","$client/BepInEx/plugins/OFCM")){
        if((Get-LensHash "$where/$($f.name)") -cne $f.sha256){throw "Reference or installed host mismatch: $($f.name)"}
    }}
    Write-Output 'Installed OFCM matches all three reference files.';return
}
if(Test-Path -LiteralPath $out){throw 'Reference build requires a new output directory.'}
$null=[IO.Directory]::CreateDirectory($out)
& dotnet build "$ofcm/client/src/Rf4.Ofcm.BepInEx/Rf4.Ofcm.BepInEx.csproj" --artifacts-path "$out/work" -c Release "-p:BepInExRoot=$client" "-p:UnityInteropRoot=$client/BepInEx/interop" --nologo -v:q
if($LASTEXITCODE){throw 'Standard OFCM build failed'}
$null=[IO.Directory]::CreateDirectory("$out/host")
$files=@(foreach($n in $names){
    $f="$out/work/bin/Rf4.Ofcm.BepInEx/release/$n"
    if (![Diagnostics.FileVersionInfo]::GetVersionInfo($f).ProductVersion.EndsWith("+$source")){throw "Wrong product revision: $n"}
    [IO.File]::Copy($f,"$out/host/$n",$false)
    [ordered]@{name=$n;sha256=(Get-LensHash "$out/host/$n")}
})
[ordered]@{commit=$source;sdk=$sdk;files=$files} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$out/host.json" -Encoding utf8NoBOM
Write-Output "Standard host reference built in $out"
