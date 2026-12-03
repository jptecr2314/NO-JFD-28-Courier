param([Parameter(Mandatory)][string]$GamePath,[Parameter(Mandatory)][string]$CompilerPath,[Parameter(Mandatory)][string]$ReleaseZip,[string]$OutputDirectory)
# Rebuilds the JFD-28 Courier 0.3.0 runtimes (SuperheavyGroundPhysics.dll and CurrentAirframeDamage.dll, Courier and
# Bastion) from this snapshot. The model bundle is taken from the release ZIP: its fingerprint enters both runtimes.
# The airframe data DLL is frozen. Windows PowerShell 5.1 or PowerShell 7.
$ErrorActionPreference='Stop'
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults, so the default folder is resolved here
if(!$OutputDirectory){$OutputDirectory=Join-Path $PSScriptRoot 'artifacts'}
New-Item -ItemType Directory -Path $OutputDirectory -Force|Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($ReleaseZip))
try{
  foreach($name in @('JFD-28 Courier_0.3.0.nobp')){
    $entry=$zip.Entries|Where-Object{$_.FullName -eq ('BepInEx/plugins/br.japensou.nuclearoption.superheavygroundtest/'+$name)}
    if(!$entry){throw "$name not found in the release ZIP"}
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $OutputDirectory $name),$true)
  }
}finally{$zip.Dispose()}
& "$PSScriptRoot/tools/build-baked-airframe-data.ps1" -GamePath $GamePath -CompilerPath $CompilerPath
if(!$?){throw 'Data build failed'}
& "$PSScriptRoot/tools/build-baked-airframe-runtime.ps1" -GamePath $GamePath -CompilerPath $CompilerPath -OutputDirectory $OutputDirectory -BalancedOnly -Version '0.3.0' -BundleFileName 'JFD-28 Courier_0.3.0.nobp'
if(!$?){throw 'Runtime build failed'}
