param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$CompilerPath,
    [Parameter(Mandatory)][string]$DataDll,
    [Parameter(Mandatory)][string]$FamilyDll
)
$ErrorActionPreference = 'Stop'
$taskRoot = $PSScriptRoot
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
if ((Get-FileHash -LiteralPath $DataDll).Hash -ne '7C725E0057D11EE2FBDDF5E940663AAF2DC7AEB8A147A923346A094955ECC1A4') { throw 'Unexpected airframe data.' }
if ((Get-FileHash -LiteralPath $FamilyDll).Hash -ne '7C87F62653FC900911A4659C562D47AF9C87D27AEA7B3A2A154584100EFAE8D0') { throw 'Unexpected family runtime.' }
Copy-Item -LiteralPath $FamilyDll -Destination (Join-Path $OutputDirectory 'SuperheavyGroundPhysics.dll') -Force
$taskManaged=Join-Path $GamePath 'NuclearOption_Data\Managed'
$taskData=$DataDll
Copy-Item -LiteralPath $taskData -Destination (Join-Path $OutputDirectory 'SuperheavyAirframeData.dll') -Force
$taskGameHash=(Get-FileHash -LiteralPath (Join-Path $taskManaged 'Assembly-CSharp.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
$taskFamilyHash=(Get-FileHash -LiteralPath (Join-Path $OutputDirectory 'SuperheavyGroundPhysics.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
$taskContract=Join-Path $OutputDirectory 'CurrentDamageContract.g.cs'
[IO.File]::WriteAllText($taskContract,('namespace Japensou.NuclearOption.CurrentDamage { internal static class CurrentDamageContract { internal const string GameAssemblySha256="'+$taskGameHash+'"; internal const string FamilyRuntimeSha256="'+$taskFamilyHash+'"; } }'),[Text.UTF8Encoding]::new($false))
$taskRefs=@('mscorlib.dll','netstandard.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','UnityEngine.dll','UnityEngine.CoreModule.dll','UnityEngine.PhysicsModule.dll','UnityEngine.AnimationModule.dll','UnityEngine.ParticleSystemModule.dll','UnityEngine.AudioModule.dll','Mirage.dll','Newtonsoft.Json.dll','UnityEngine.UI.dll','UnityEngine.UIModule.dll','UnityEngine.TextRenderingModule.dll','Unity.TextMeshPro.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@('BepInEx.dll','0Harmony.dll') | ForEach-Object {Join-Path $GamePath ('BepInEx\core\'+$_)}
$taskRefs+=Join-Path $OutputDirectory 'SuperheavyAirframeData.dll'
$taskArgs=@('/nologo','/target:library','/langversion:latest','/nostdlib+','/deterministic+',('/out:'+(Join-Path $OutputDirectory 'CurrentAirframeDamage.dll')))
$taskArgs+=$taskRefs | ForEach-Object {'/reference:'+$_}
$taskArgs+=@('CurrentAirframeDamage.cs','NativePartitionIntegration.cs','FreshDamageProfiles.cs','FreshRuptureKernel.cs','FreshStructureDamage.cs','CourierDamageVisuals.cs','CourierPresentation.cs','CourierAssemblyOwnership.cs','CurrentAirframeCompatibility.cs','CourierBlownFlaps.cs','CourierClimbOutFlaps.cs','CourierGroundPilot.cs','CourierRetroOnlyCargo.cs','CourierTurretNames.cs','CourierCiwsArt.cs','CourierDefenseCoverage.cs','CourierHandling.cs','CourierCargoRelease.cs','CourierEnglishNotices.cs','CourierDamageStatus.cs','BastionGearPaint.cs','CourierFireInterlock.cs','CourierGroundUnload.cs','CourierRampToe.cs','CourierGunSmoke.cs','CourierSpoilers.cs','CourierContainerDrop.cs','CourierEngineUniform.cs','CourierBayClearance.cs','CourierAudio.cs','CourierCargoExpansion.cs','CourierBayAndScreens.cs','CourierWaterline.cs','CourierWindscreen.cs','CourierMfdPages.cs','CourierCockpitLighting.cs','CourierCockpitMenu.cs','CourierParasiteFighter.cs','CourierUnderwingOptions.cs', 'CourierDorsalLift.cs','CourierHangarDeparture.cs','CourierContactCompliance.cs') | ForEach-Object {Join-Path $taskRoot ('src\Superheavy\'+$_)}
$taskArgs+=$taskContract
$taskArgs+='/define:AAC29_CARRIER'
$taskArgs+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src/Aac29') -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName)
$taskArgs+=('/resource:'+(Join-Path $taskRoot 'aac29-meshes.dat')+',AAC29.Meshes')
$taskArgs+=('/resource:'+(Join-Path $taskRoot 'aac29-nose-paint.dat')+',AAC29.NosePaint')
$taskCompiler=[IO.Path]::GetFullPath($CompilerPath)
& $taskCompiler @taskArgs
if($LASTEXITCODE -ne 0){throw 'Baked runtime compilation failed.'}
Get-ChildItem -LiteralPath $OutputDirectory -Filter '*.dll' | Get-FileHash
