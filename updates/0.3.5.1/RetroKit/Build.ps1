param([Parameter(Mandatory)][string]$GamePath,[Parameter(Mandatory)][string]$CompilerPath,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler=[IO.Path]::GetFullPath($CompilerPath)
$managed=Join-Path $GamePath 'NuclearOption_Data\Managed'
$bepin=Join-Path $GamePath 'BepInEx\core'
$output=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$refs=@('mscorlib.dll','netstandard.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','UnityEngine.dll','UnityEngine.CoreModule.dll','UnityEngine.PhysicsModule.dll','UnityEngine.ParticleSystemModule.dll','UnityEngine.AudioModule.dll','UnityEngine.ImageConversionModule.dll','Mirage.dll') | ForEach-Object {Join-Path $managed $_}
$refs+=@('BepInEx.dll','0Harmony.dll') | ForEach-Object {Join-Path $bepin $_}
$arguments=@('/nologo','/deterministic+','/target:library','/langversion:latest','/nostdlib+',('/out:'+(Join-Path $output 'Type12RetroKit.dll')))
$arguments+=$refs | ForEach-Object {'/reference:'+$_}
$arguments+='/resource:'+(Join-Path $root 'assets\type12-retro\retro-kit-v3.mesh')+',Type12RetroKit.model.mesh'
$arguments+='/resource:'+(Join-Path $root 'assets\type12-retro\atlas-albedo.png')+',Type12RetroKit.atlas.albedo.png'
$arguments+='/resource:'+(Join-Path $root 'assets\type12-retro\atlas-normal.png')+',Type12RetroKit.atlas.normal.png'
$arguments+=@('MountedCargo.cs','Type12RetroKitPlugin.cs','OptionalTypeCache.cs','RetroLandingController.cs','RetroGuidancePolicy.cs','RetroKitSizing.cs','RetroIgnitionPolicy.cs','RetroTouchdownPolicy.cs','RetroKitRelease.cs','RetroKitVisual.cs','RetroKitModel.cs','RetroDescentLaw.cs','RetroKitEffects.cs','RetroEffectEnvelope.cs','RetroKitAudio.cs') | ForEach-Object {Join-Path $root ('src\'+$_)}
& $compiler @arguments
if($LASTEXITCODE -ne 0){throw 'Type12 Retro Kit compile failed.'}
Get-FileHash -LiteralPath (Join-Path $output "Type12RetroKit.dll")

