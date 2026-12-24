param(
  [Parameter(Mandatory)][string]$GamePath,
  [Parameter(Mandatory)][string]$OutputDirectory,
  [Parameter(Mandatory)][string]$CompilerPath,
  [Parameter(Mandatory)][string]$BundlePath,
  [Parameter(Mandatory)][string]$DataDll
)
$ErrorActionPreference='Stop'
$manifest=Get-Content -LiteralPath "$PSScriptRoot/VALIDATION.json" -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath (Join-Path $GamePath 'NuclearOption_Data/Managed/Assembly-CSharp.dll')).Hash -ne $manifest.gameAssemblySha256) {
    throw "Game build differs from Nuclear Option $($manifest.gameVersion) in VALIDATION.json."
}
$bundle=$manifest.requiredAssets | Where-Object name -eq 'JFD-28 Courier_0.3.0.nobp'
$data=$manifest.requiredAssets | Where-Object name -eq 'SuperheavyAirframeData.dll'
if ((Get-FileHash -LiteralPath $BundlePath).Hash -ne $bundle.sha256) { throw 'Model bundle hash differs.' }
if ((Get-FileHash -LiteralPath $DataDll).Hash -ne $data.sha256) { throw 'Airframe data hash differs.' }
# Keep the exact Ground Units companion even if the game references changed.
$kit = Join-Path (Split-Path -Parent (Resolve-Path -LiteralPath $DataDll).Path) 'Type12RetroKit.dll'
if ((Test-Path -LiteralPath $kit) -and (Get-FileHash -LiteralPath $kit).Hash -eq $manifest.embeddedRetroKit.sha256) {
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $dest = Join-Path (Resolve-Path -LiteralPath $OutputDirectory).Path 'Type12RetroKit.dll'
    if ($dest -ne $kit) { Copy-Item -LiteralPath $kit -Destination $dest }
} else {
    & "$PSScriptRoot/RetroKit/Build.ps1" -GamePath $GamePath -CompilerPath $CompilerPath -OutputDirectory $OutputDirectory
}
if ((Get-FileHash -LiteralPath (Join-Path $OutputDirectory 'Type12RetroKit.dll')).Hash -ne $manifest.embeddedRetroKit.sha256) {throw 'RetroKit differs.'}
& "$PSScriptRoot/tools/build-baked-airframe-runtime.ps1" -GamePath $GamePath -OutputDirectory $OutputDirectory -CompilerPath $CompilerPath -Version $manifest.familyRuntimeBuildVersion -BundleFileName $bundle.name -BundleFingerprintPath $BundlePath -DataDll $DataDll
foreach ($file in ($manifest.files | Where-Object { $_.name.EndsWith('.dll') })) {
    if ((Get-FileHash -LiteralPath (Join-Path $OutputDirectory $file.name)).Hash -ne $file.sha256) {
        throw "Rebuild differs: $($file.name)"
    }
    Write-Output "BYTE_IDENTICAL $($file.name)"
}

