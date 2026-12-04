param(
 [Parameter(Mandatory)][string]$GamePath,
 [Parameter(Mandatory)][string]$CompilerPath,
 [string]$ReleaseZip,[string]$BundlePath,[string]$OutputDirectory
)
# 0.3.3 runtime source. The unchanged model retains its 0.3.0 file name.
$ErrorActionPreference='Stop'
if([bool]$ReleaseZip -eq [bool]$BundlePath){throw 'Supply exactly one of -ReleaseZip or -BundlePath'}
if(!$OutputDirectory){$OutputDirectory=Join-Path $PSScriptRoot 'artifacts'}
New-Item -ItemType Directory -Path $OutputDirectory -Force|Out-Null
$bundleName='JFD-28 Courier_0.3.0.nobp'
if($ReleaseZip){
 Add-Type -AssemblyName System.IO.Compression.FileSystem
 $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($ReleaseZip))
 try{
  $entry=$zip.Entries|Where-Object FullName -eq ('BepInEx/plugins/br.japensou.nuclearoption.superheavygroundtest/'+$bundleName)
  if(!$entry){throw 'Pinned model bundle missing from release ZIP'}
  $BundlePath=Join-Path $OutputDirectory $bundleName
  [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$BundlePath,$true)
 }finally{$zip.Dispose()}
}
$BundlePath=(Resolve-Path -LiteralPath $BundlePath).Path
if((Get-FileHash -LiteralPath $BundlePath).Hash -ne '1BAD3E1D1274DE286A190E34B50791F9E9412C11C5CE5204C59B5CA9A44DD659'){throw 'Pinned bundle fingerprint differs'}
& "$PSScriptRoot/tools/build-baked-airframe-data.ps1" -GamePath $GamePath -CompilerPath $CompilerPath
if(!$?){throw 'Data build failed'}
& "$PSScriptRoot/tools/build-baked-airframe-runtime.ps1" -GamePath $GamePath -CompilerPath $CompilerPath -OutputDirectory $OutputDirectory -BalancedOnly -Version '0.3.3' -BundleFileName $bundleName -BundleFingerprintPath $BundlePath
if(!$?){throw 'Runtime build failed'}
$validation=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VALIDATION.json') -Raw|ConvertFrom-Json
foreach($f in $validation.files|Where-Object {$_.folder -eq 'br.japensou.nuclearoption.superheavygroundtest' -and $_.name.EndsWith('.dll')}){
 if((Get-FileHash -LiteralPath (Join-Path $OutputDirectory $f.name)).Hash -ne $f.sha256){throw "Rebuild differs: $($f.name)"}
 Write-Output "BYTE_IDENTICAL $($f.name)"
}
