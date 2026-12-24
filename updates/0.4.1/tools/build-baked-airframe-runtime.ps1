param([string]$GamePath='C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option',
      [string]$OutputDirectory='D:\Build\Superheavy\blueprinter-owned\candidate\BepInEx\plugins\CourierBastion',
      [switch]$IncludeCarrier,[switch]$PreserveFamilyRuntime,[switch]$CourierOnly,[switch]$BalancedOnly,
      [string]$Version='0.4.1',[string]$BundleFileName='JFD-28 Courier_0.3.0.nobp',[string]$CompilerPath,[string]$BundleFingerprintPath,[Parameter(Mandatory)][string]$DataDll)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
if($PreserveFamilyRuntime){if(!(Test-Path -LiteralPath (Join-Path $OutputDirectory 'SuperheavyGroundPhysics.dll'))){throw 'Frozen family runtime missing.'}}
else{& (Join-Path $PSScriptRoot 'build-superheavy-ground-physics.ps1') -GamePath $GamePath -OutputDirectory $OutputDirectory -BakedAirframes -IncludeCarrier:$IncludeCarrier -CourierOnly:$CourierOnly -Version $Version -BundleFileName $BundleFileName -CompilerPath $CompilerPath -BundleFingerprintPath $BundleFingerprintPath}
$taskManaged=Join-Path $GamePath 'NuclearOption_Data\Managed'
$taskData=(Resolve-Path -LiteralPath $DataDll).Path
Copy-Item -LiteralPath $taskData -Destination $OutputDirectory -Force
$taskGameHash=(Get-FileHash -LiteralPath (Join-Path $taskManaged 'Assembly-CSharp.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
$taskFamilyHash=(Get-FileHash -LiteralPath (Join-Path $OutputDirectory 'SuperheavyGroundPhysics.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
$taskContract=Join-Path $OutputDirectory 'CurrentDamageContract.g.cs'
[IO.File]::WriteAllText($taskContract,('namespace Japensou.NuclearOption.CurrentDamage { internal static class CurrentDamageContract { internal const string GameAssemblySha256="'+$taskGameHash+'"; internal const string FamilyRuntimeSha256="'+$taskFamilyHash+'"; } }'),[Text.UTF8Encoding]::new($false))
$taskRefs=@('mscorlib.dll','netstandard.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','UnityEngine.dll','UnityEngine.CoreModule.dll','UnityEngine.ImageConversionModule.dll','UnityEngine.PhysicsModule.dll','UnityEngine.AnimationModule.dll','UnityEngine.ParticleSystemModule.dll','UnityEngine.AudioModule.dll','Mirage.dll','Newtonsoft.Json.dll','UnityEngine.UI.dll','UnityEngine.UIModule.dll','UnityEngine.TextRenderingModule.dll','Unity.TextMeshPro.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@('BepInEx.dll','0Harmony.dll') | ForEach-Object {Join-Path $GamePath ('BepInEx\core\'+$_)}
$taskRefs+=Join-Path $OutputDirectory 'SuperheavyAirframeData.dll'
$taskArgs=@('/nologo','/target:library','/langversion:latest','/nostdlib+','/deterministic+',('/out:'+(Join-Path $OutputDirectory 'CurrentAirframeDamage.dll')))
$taskDefines=@();if($BalancedOnly){$taskDefines+='COURIER_BALANCED_ONLY'};if($CourierOnly){$taskDefines+='COURIER_ONLY'}
if($taskDefines.Count){$taskArgs+=('/define:'+($taskDefines -join ';'))}
$taskRefs+=Join-Path $OutputDirectory 'Type12RetroKit.dll'
$taskArgs+=$taskRefs | ForEach-Object {'/reference:'+$_}
$taskArgs+=@('CurrentAirframeDamage.cs','NativePartitionIntegration.cs','FreshDamageProfiles.cs','FreshRuptureKernel.cs','FreshStructureDamage.cs','CourierDamageVisuals.cs','CourierPresentation.cs','CourierAssemblyOwnership.cs','CurrentAirframeCompatibility.cs','CourierBlownFlaps.cs','CourierClimbOutFlaps.cs','CourierGroundPilot.cs','CourierRetroOnlyCargo.cs','CourierTurretNames.cs','CourierCiwsArt.cs','CourierDefenseCoverage.cs','CourierHandling.cs','CourierCargoRelease.cs','CourierEnglishNotices.cs','CourierDamageStatus.cs','BastionGearPaint.cs','CourierFireInterlock.cs','CourierGroundUnload.cs','CourierRampToe.cs','CourierGunSmoke.cs','CourierSpoilers.cs','CourierContainerDrop.cs','CourierEngineUniform.cs','CourierBayClearance.cs','CourierAudio.cs','CourierCargoExpansion.cs','CourierBayAndScreens.cs','CourierWaterline.cs','CourierWindscreen.cs','CourierMfdPages.cs','CourierCockpitLighting.cs','CourierCockpitMenu.cs','CourierParasiteFighter.cs','CourierFighterLoadouts.cs','CourierUnderwingOptions.cs', 'CourierDorsalLift.cs','CourierHangarDeparture.cs','CourierContactCompliance.cs') | ForEach-Object {Join-Path $taskRoot ('src\Superheavy\'+$_)}
$taskArgs+=$taskContract
$taskArgs+=Join-Path $taskRoot 'src/Superheavy/FamilyView.cs'
$taskArgs+=('/resource:'+(Join-Path $taskRoot 'FamilyLod.dat')+',Courier.FamilyLod')
$taskArgs+=Join-Path $taskRoot 'src/Shared/NativeMeshCopy.cs'
$taskArgs+=Join-Path $taskRoot 'src/Superheavy/CourierInteriorPanels.cs'
$panelVariants=@('jp_superheavy_ground_test','jp_bg280_bomber')
$panelMesh='mesh-jfd-bg.dat'
if($IncludeCarrier){
    $panelVariants+='JP_AAC29'
    $panelMesh='mesh.dat'
}
foreach($panelSet in @{WingLiners='wing-liners';FuselagePanels='fuselage-panels'}.GetEnumerator() | Sort-Object Name){
    $panelAssets=Join-Path $taskRoot ('src/Superheavy/assets/'+$panelSet.Value)
    $panelResource='Courier.'+$panelSet.Key+'.'
    $taskArgs+=('/resource:'+(Join-Path $panelAssets $panelMesh)+','+$panelResource+'Mesh')
    foreach($variant in $panelVariants){
        foreach($layer in 'base','normal','finish'){
            $name="$variant.$layer"
            $taskArgs+=('/resource:'+(Join-Path $panelAssets "$name.png")+','+$panelResource+$name)
        }
    }
}
if($IncludeCarrier){
    $taskArgs+='/define:AAC29_CARRIER'
    $taskArgs+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src/Aac29') -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName)
    $taskArgs+=('/resource:'+(Join-Path $taskRoot 'aac29-meshes.dat')+',AAC29.Meshes')
    $taskArgs+=('/resource:'+(Join-Path $taskRoot 'aac29-nose-paint.dat')+',AAC29.NosePaint')
    $taskArgs+=('/resource:'+(Join-Path $taskRoot 'src/Aac29/aac29-top-thumbnail.png')+',AAC29.TopThumbnail')
}
$taskCompiler=if($CompilerPath){[IO.Path]::GetFullPath($CompilerPath)}else{Join-Path $taskRoot '.deps\compiler\tasks\net472\csc.exe'}
$taskArgs+="/reference:$taskManaged/UnityEngine.VideoModule.dll"
foreach($name in 'Courier','Bastion'){$taskArgs+=('/resource:'+(Join-Path $taskRoot ('src/Superheavy/'+$name+'.png'))+',Startup.'+$name)}
& $taskCompiler @taskArgs
if($LASTEXITCODE -ne 0){throw 'Baked runtime compilation failed.'}
Get-ChildItem -LiteralPath $OutputDirectory -Filter '*.dll' | Get-FileHash

