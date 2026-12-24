using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

[assembly: System.Reflection.AssemblyFileVersion("0.4.1")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.4.1")]

namespace Japensou.NuclearOption.CurrentDamage
{
#if COURIER_BALANCED_ONLY
    public enum CourierQuality {Balanced}
    [BepInPlugin("br.japensou.nuclearoption.currentdamage", "JFD-28 Courier Structural Damage", "0.9.0")]
#else
    public enum CourierQuality {Performance,Balanced,Detailed}
    [BepInPlugin("br.japensou.nuclearoption.currentdamage", "Courier / Bastion Own Structural Damage", "0.7.1")]
#endif
    [BepInDependency("br.japensou.nuclearoption.superheavy.groundphysics")]
    public sealed class CurrentAirframeDamagePlugin:BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static CurrentAirframeDamagePlugin Instance;
        internal static ConfigEntry<bool> Enabled;
#if COURIER_BALANCED_ONLY
        internal static CourierQuality SelectedQuality=>CourierQuality.Balanced;
#else
        internal static ConfigEntry<CourierQuality> Quality;
        internal static CourierQuality SelectedQuality=>Quality.Value;
#endif
        internal static ConfigEntry<bool> DetailedFailureDiagnostics;
        internal static ConfigEntry<float> BodyResistance,WingResistance,TailResistance,EngineResistance,JointStrength,Distance;
        internal sealed class PaintAsset {internal Material Painted,Plain;}
        internal static readonly Dictionary<string,PaintAsset> Assets=new Dictionary<string,PaintAsset>();
        private void Awake()
        {
            Instance=this;Log=Logger;System.Reflection.Assembly.LoadFrom(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Info.Location),"SuperheavyAirframeData.dll"));CourierEngineUniform.Warm();FamilyView.Initialize();
#if !COURIER_BALANCED_ONLY
            Quality=Config.Bind("Courier presentation","Quality preset",CourierQuality.Balanced,"Courier visual detail and damage-work budget. Performance, Balanced and Detailed use identical native damage, joints, fuel and physical debris. Changes apply to existing aircraft. Detailed retains the original close-up interior mesh.");
            Quality.SettingChanged+=(s,e)=>CourierPresentation.ApplyToAll();
#endif
            DetailedFailureDiagnostics=Config.Bind("Diagnostics","Detailed first failure",false,"Write a full JSON snapshot of the first structural failure. Diagnostic only; synchronous reporting can add first-impact latency. Leave off during normal gameplay.");
            Enabled=Config.Bind("Integration","Enabled",true,"Enable the new independent structural damage model in single player and the mission editor. When disabled these aircraft cannot spawn through this candidate; no old damage fallback is used.");
            var range=new AcceptableValueRange<float>(.25f,4f);
            BodyResistance=Config.Bind("Native resistance","Body tolerance scale",1f,new ConfigDescription("Multiplier on the new owned body profiles, not the old aircraft damage values.",range));
            WingResistance=Config.Bind("Native resistance","Wing tolerance scale",1f,new ConfigDescription("Multiplier on the new owned wing/control profiles.",range));
            TailResistance=Config.Bind("Native resistance","Tail tolerance scale",1f,new ConfigDescription("Multiplier on the new owned tail profiles.",range));
            EngineResistance=Config.Bind("Native resistance","Engine tolerance scale",1f,new ConfigDescription("Multiplier on the new owned engine-module profiles.",range));
            JointStrength=Config.Bind("Native resistance","Joint strength scale",1f,new ConfigDescription("Multiplier on new geometry/role-based parent-joint budgets. These are provisional gameplay values.",range));
            Distance=Config.Bind("Rendering","Maximum frame distance",800f,new ConfigDescription("Damage-frame rendering distance in metres.",new AcceptableValueRange<float>(100,10000)));
            foreach(var entry in new[]{BodyResistance,WingResistance,TailResistance,EngineResistance,JointStrength})entry.SettingChanged+=(s,e)=>{foreach(var c in UnityEngine.Object.FindObjectsOfType<NativePartitionController>())if(c.Ready)c.ApplyConfiguredResistance();};
            // This guard survives feature-setup failures and never substitutes the old aircraft.
            NativePartitionIntegration.InstallSpawnGuard(new Harmony(Info.Metadata.GUID+".spawnGuard"));
            var harmony=new Harmony(Info.Metadata.GUID);
            try
            {
#if AAC29_CARRIER
                Log.LogInfo("Courier / Bastion / AAC-29 | 0.4.1 | Cold Front");
#else
                Log.LogInfo("Courier / Bastion | 0.4.1 | Cold Front");
#endif
                NativePartitionIntegration.UnavailableReason="Unsupported game build. Update the Courier package. Heavy Hangar is not required.";
                if(!GameAssemblyMatches())throw new InvalidOperationException("Unsupported game assembly. Check the Courier compatibility list and update the family together. Heavy Hangar is not required.");
                NativePartitionIntegration.UnavailableReason="Missing SuperheavyGroundPhysics.dll. Install the complete JFD/BG package.";
                if(!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("br.japensou.nuclearoption.superheavy.groundphysics",out var family))
                    throw new InvalidOperationException("SuperheavyGroundPhysics.dll is missing or not loaded.");
                NativePartitionIntegration.UnavailableReason="Mixed JFD/BG versions. Install one matching set of DLLs.";
                if(Hash(family.Location)!=CurrentDamageContract.FamilyRuntimeSha256)
                    throw new InvalidOperationException("Mismatched SuperheavyGroundPhysics.dll at "+family.Location+". Use both DLLs from the same Courier package.");
                NativePartitionIntegration.UnavailableReason="JFD/BG setup failed. Check BepInEx/LogOutput.log.";
                NativePartitionIntegration.Initialize(harmony);FreshStructureDamage.Install(harmony);CourierHangarDeparture.Install(harmony);
#if AAC29_CARRIER
                Aac29Carrier.Install(harmony);
#endif
                NativePartitionIntegration.IntegrationReady=true;
                Log.LogInfo("Own structural damage ready: explicit fresh-structure profiles; coherent native repair transactions; no old skeleton, damage thresholds, effects or 23-part fallback.");
            }
            catch(Exception e){NativePartitionIntegration.IntegrationReady=false;harmony.UnpatchSelf();Log.LogError("Own structural damage setup failed. Converted aircraft spawning is blocked; no legacy fallback: "+e);}
        }
        // A preloader can relocate Assembly-CSharp or load it from memory.
        // Accept the build used by the compiler and the audited Cold Front maintenance build.
        private static bool GameAssemblyMatches()
        {
            const string previousColdFront = "04af2c0aa7544d3f8502fb5a69d18abdcc4f261cc26978e0a2918d0fbafca915";
            string loaded = null;
            try { loaded = typeof(UnitPart).Assembly.Location; }
            catch (NotSupportedException) { }
            var managed = Path.Combine(BepInEx.Paths.ManagedPath, "Assembly-CSharp.dll");
            foreach (var path in new[] { managed, loaded }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                try
                {
                    string actual = Hash(path);
                    if (actual == CurrentDamageContract.GameAssemblySha256 || actual == previousColdFront)
                    {
                        Log.LogInfo("Verified Cold Front Assembly-CSharp SHA-256 " + actual);
                        return true;
                    }
                    Log.LogWarning("Unverified Assembly-CSharp at " + path + " (SHA-256 " + actual + ")");
                }
                catch (IOException e) { Log.LogWarning(e.Message); }
                catch (UnauthorizedAccessException e) { Log.LogWarning(e.Message); }
            }
            return false;
        }
        internal static string Hash(string path){using(var h=SHA256.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
    }
}

internal static class CourierLoadoutAccess {
    internal static CourierMountView CourierWeapons(this NuclearOption.SavedMission.Loadout load)=>new CourierMountView(load);
    internal static string CargoKey(this NuclearOption.SavedMission.SavedMount m)=>(m as NuclearOption.SavedMission.SavedWeaponMount)?.Key;
}
internal sealed class CourierMountView : System.Collections.Generic.IReadOnlyList<WeaponMount>{
    private readonly NuclearOption.SavedMission.Loadout load;
    internal CourierMountView(NuclearOption.SavedMission.Loadout l){load=l;}
    public int Count=>load.mounts.Count;
    public WeaponMount this[int i]{get=>load.mounts[i].WeaponMount;set{if(load.mounts[i].WeaponMount!=value)load.mounts[i]=NuclearOption.SavedMission.Loadout.Mount.FromWeaponMountSafe(value);}}
    public void Add(WeaponMount m)=>load.mounts.Add(NuclearOption.SavedMission.Loadout.Mount.FromWeaponMountSafe(m));
    public void AddRange(System.Collections.Generic.IEnumerable<WeaponMount> ms){foreach(var m in ms)Add(m);}
    public System.Collections.Generic.IEnumerator<WeaponMount> GetEnumerator(){foreach(var m in load.mounts)yield return m.WeaponMount;}
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()=>GetEnumerator();
}
