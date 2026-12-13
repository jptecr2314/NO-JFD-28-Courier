using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Japensou.NuclearOption.AirframeData;
using Object=UnityEngine.Object;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class CurrentAirframeCompatibility
    {
        internal const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        // HarmonyX 2.9 AccessTools.TypeByName enumerates every type of every loaded assembly on each call
        // (~65 ms in the real game, the family assembly loads late). Resolve by full name per assembly
        // (a hash lookup) and remember found types; spawn, preview, paint and cargo paths call this repeatedly.
        private static readonly Dictionary<string,Type> FastTypes=new Dictionary<string,Type>();
        internal static Type FastType(string fullName)
        {
            if(FastTypes.TryGetValue(fullName,out var type))return type;
            foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies()){try{type=assembly.GetType(fullName,false);}catch{type=null;}if(type!=null)break;}
            if(type!=null)FastTypes[fullName]=type;return type;
        }
        internal static Type Family(string name)=>FastType("Japensou.NuclearOption.Superheavy."+name);
        internal static void Install(Harmony h)
        {
            AccessTools.Field(Family("SuperheavyArmamentCatalog"),"AuthoredNames").SetValue(null,(Func<MeshFilter,string[]>)Names);
            AccessTools.Field(Family("SuperheavyArmamentCatalog"),"AuthoredMesh").SetValue(null,(Func<MeshFilter,Mesh>)OriginalMesh);
            h.CreateClassProcessor(typeof(StopOldPaint)).Patch();h.CreateClassProcessor(typeof(Paint)).Patch();
            h.CreateClassProcessor(typeof(Cargo)).Patch();h.CreateClassProcessor(typeof(CargoLookup)).Patch();
            h.CreateClassProcessor(typeof(KeepEditorCargo)).Patch();
            h.CreateClassProcessor(typeof(PreviewLoadoutContacts)).Patch();
            h.CreateClassProcessor(typeof(PreviewWeaponContacts)).Patch();h.CreateClassProcessor(typeof(PreviewGearContacts)).Patch();
            h.CreateClassProcessor(typeof(CourierGearDebris)).Patch();
            h.CreateClassProcessor(typeof(DistantMfds)).Patch();
            h.CreateClassProcessor(typeof(RetroBridgeLookup)).Patch();h.CreateClassProcessor(typeof(OldRetroLookup)).Patch();
            CourierBlownFlaps.Install(h);
            CourierClimbOutFlaps.Install(h);
            CourierGroundPilot.Install(h);
            CourierRetroOnlyCargo.Install(h);
            CourierTurretNames.Install(h);
            CourierCiwsArt.Install(h);
            CourierDefenseCoverage.Install(h);
            CourierHandling.Install(h);
            CourierCargoRelease.Install(h);
            CourierBayAndScreens.Install(h);
            CourierMfdPages.Install(h);
            CourierParasiteFighter.Install(h);
            CourierWaterline.Install(h);
            CourierEnglishNotices.Install(h);
            CourierDamageStatus.Install(h);
            CourierFireInterlock.Install(h);
            CourierGroundUnload.Install(h);
            CourierGunSmoke.Install(h);
            CourierContainerDrop.Install(h);
            CourierCargoExpansion.Install(h);
        }
        // MFD pages are drawn on the CPU (~2.7 ms per page at 48 Hz) and one external feed camera renders every
        // frame while the Courier is the local aircraft. Beyond 60 m from the cockpit glass nobody can read them:
        // the family runtime then takes its own "glass not shown" path (power and gear lamps still update; pages
        // and feeds pause and resume on approach). Measured in Terminal Control 3, 21/11/2026.
        // The frozen family bridge looked RetroKitApi up with TypeByName on every IsRetro/Predict call (two
        // full type scans per call when the optional Type-12 mod is absent). Bind the same delegates once.
        [HarmonyPatch]
        private static class RetroBridgeLookup
        {
            private static readonly (string Field,string Method)[] Bindings={("isRetro","IsRetroCargo"),("predict","Predict"),("guided","PredictGuided"),("arm","ArmGuided")};
            private static bool Prepare()=>Family("SuperheavyRetroBridge")!=null;
            private static MethodBase TargetMethod()=>AccessTools.Method(Family("SuperheavyRetroBridge"),"Refresh");
            private static bool Prefix()
            {
                var api=FastType("Japensou.NuclearOption.Type12Retro.RetroKitApi");if(api==null)return false;
                var bridge=Family("SuperheavyRetroBridge");
                foreach(var b in Bindings)
                {
                    var field=AccessTools.Field(bridge,b.Field);if(field==null||field.GetValue(null)!=null)continue;
                    var method=AccessTools.Method(api,b.Method);if(method==null)continue;
                    try{field.SetValue(null,Delegate.CreateDelegate(field.FieldType,method));}catch{return true;}
                }
                return false;
            }
        }
        // Same for the optional original Type-12 controller probe (scanned again on each JP_RDK cargo while absent).
        [HarmonyPatch]
        private static class OldRetroLookup
        {
            private static bool Prepare()=>Family("SuperheavyAirdrop")!=null;
            private static MethodBase TargetMethod()=>AccessTools.Method(Family("SuperheavyAirdrop"),"PrepareExistingRetro");
            private static bool Prefix(MountedCargo __0,ref bool __result)
            {
                if(__0==null||(!__0.name.StartsWith("JP_RDK_",StringComparison.OrdinalIgnoreCase)&&!(__0.cargo&&__0.cargo.name.StartsWith("JP_RDK_",StringComparison.OrdinalIgnoreCase))))return true;
                if((bool)AccessTools.Field(Family("SuperheavyAirdrop"),"oldRetroPatched").GetValue(null))return true;
                if(FastType("Japensou.NuclearOption.Type12Retro.RetroLandingController")!=null)return true;
                __result=false;return false;
            }
        }
        [HarmonyPatch]
        private static class DistantMfds
        {
            private static FieldInfo glass;
            private static bool Prepare()=>Family("SuperheavyGroundMfds")!=null;
            private static MethodBase TargetMethod()=>AccessTools.Method(Family("SuperheavyGroundMfds"),"LateUpdate");
            private static void Prefix(object __instance,out MeshRenderer __state)
            {
                __state=null;if(glass==null)glass=AccessTools.Field(__instance.GetType(),"interiorGlass");
                var g=glass?.GetValue(__instance) as MeshRenderer;var cam=Camera.main;if(!g||!cam)return;
                if((cam.transform.position-g.bounds.center).sqrMagnitude<60f*60f)return;
                __state=g;glass.SetValue(__instance,null);
            }
            private static void Finalizer(object __instance,MeshRenderer __state){if(__state)glass.SetValue(__instance,__state);}
        }
        [HarmonyPatch(typeof(LandingGear),"BreakWheel")]
        private static class CourierGearDebris
        {
            private static void Prefix(LandingGear __instance,AeroPart ___attachedPart,Collider ___gearCollider)
            {if(___attachedPart&&___attachedPart.parentUnit)___attachedPart.parentUnit.GetComponent<CourierAssemblyOwnership>()?.AlignGearContact(__instance,___gearCollider);}
            private static void Postfix(LandingGear __instance,AeroPart ___attachedPart,Collider ___gearCollider)
            {
                var graph=___attachedPart&&___attachedPart.parentUnit?___attachedPart.parentUnit.GetComponent<NativePartitionController>():null;
                var ownership=graph?graph.GetComponent<CourierAssemblyOwnership>():null;
                if(graph&&graph.CourierRefit&&ownership&&___gearCollider)
                    graph.RegisterGearDebris(___gearCollider,ownership.GearSupport(__instance)??___attachedPart);
            }
        }
        [HarmonyPatch]
        private static class PreviewLoadoutContacts
        {
            private static IEnumerable<MethodBase> TargetMethods(){yield return AccessTools.Method(typeof(LoadoutSelector),"AssignAircraft");yield return AccessTools.Method(typeof(LoadoutSelector),"UpdateWeapons");}
            private static void Postfix(Aircraft ___aircraft)
            {
                PrunePreviewContacts(___aircraft);
            }
        }
        private static void PrunePreviewContacts(Aircraft a){if(!a||(a.networked&&GameManager.gameState!=GameState.Editor)||!a.GetComponent<BakedAirframe>())return;foreach(var collider in a.GetComponentsInChildren<Collider>(true))collider.enabled=collider.name=="CURRENT_EDITOR_SELECTION_CONTACT";}
        [HarmonyPatch(typeof(WeaponManager),nameof(WeaponManager.SpawnWeapons))]
        private static class PreviewWeaponContacts{private static void Postfix(Aircraft ___aircraft)=>PrunePreviewContacts(___aircraft);}
        [HarmonyPatch(typeof(Aircraft),nameof(Aircraft.SetGear),new[]{typeof(LandingGear.GearState)})]
        private static class PreviewGearContacts{private static void Postfix(Aircraft __instance)=>PrunePreviewContacts(__instance);}
        private static string[] Names(MeshFilter f)
        {
            var s=f.GetComponent<NativePartitionSurface>();if(s)return SurfaceNames(s.SourceOriginal,s.PartId,s.Fresh);
            var data=f.GetComponentInParent<BakedAirframe>(true);int i=data&&data.SurfaceFilters!=null?Array.IndexOf(data.SurfaceFilters,f):-1;
            return i<0?new[]{f.name}:SurfaceNames(data.SurfaceSources[i],data.SurfaceParts[i],data.SurfaceFresh[i]);
        }
        private static string[] SurfaceNames(string original,string part,bool fresh)=>((fresh&&!original.StartsWith("SHGT_FuelGeometry__",StringComparison.Ordinal)?"SHGT_Structure_"+part+"\n":"")+original).Split('\n');
        private static Mesh OriginalMesh(MeshFilter f)
        {
            var s=f.GetComponent<NativePartitionSurface>();if(s)return s.PlanningOriginal?s.PlanningOriginal:s.Original;
            var data=f.GetComponentInParent<BakedAirframe>(true);var presentation=data?data.GetComponent<CourierPresentationData>():null;int row=presentation&&presentation.Filters!=null?Array.IndexOf(presentation.Filters,f):-1;
            if(row>=0&&presentation.PlanningSources!=null&&presentation.PlanningSources.Length==presentation.Filters.Length&&presentation.PlanningSources[row])return presentation.PlanningSources[row];
            int i=data&&data.SurfaceFilters!=null?Array.IndexOf(data.SurfaceFilters,f):-1;return i<0?null:data.SurfaceOriginals[i];
        }
        [HarmonyPatch]
        private static class StopOldPaint
        {
            private static MethodBase TargetMethod()=>Family("SuperheavyGroundLiveries").GetNestedType("NativeLiveryPatch",All).GetMethod("Postfix",All);
            private static bool Prefix(Aircraft __0)=>!__0||!__0.GetComponent<NativePartitionController>();
        }
        [HarmonyPatch(typeof(LiveryBehaviour),"SetLivery")]
        private static class Paint
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(Aircraft ___aircraft,LiveryData livery)
            {
                if(!___aircraft||!___aircraft.GetComponent<NativePartitionController>()||!livery||!livery.Texture)return;
                var own=___aircraft.GetComponent<OwnedAirframePaint>()??___aircraft.gameObject.AddComponent<OwnedAirframePaint>();own.Apply(livery);
            }
        }
        private sealed class CargoState {internal readonly Dictionary<int,object> Loads=new Dictionary<int,object>();internal string Signature;}
        [HarmonyPatch]
        private static class KeepEditorCargo
        {
            private static MethodBase TargetMethod()=>Family("SuperheavySpatialCargoRuntime").GetNestedType("RestorePreviewPatch",All).GetMethod("Postfix",All);
            private static bool Prefix(Aircraft __1)=>GameManager.gameState!=GameState.Editor||!__1||__1.definition?.jsonKey!="jp_superheavy_ground_test";
        }
        private static readonly ConditionalWeakTable<Aircraft,CargoState> Recovered=new ConditionalWeakTable<Aircraft,CargoState>();
        private static object WeakGet(object table,object key)
        {var args=new[]{key,null};return (bool)table.GetType().GetMethod("TryGetValue").Invoke(table,args)?args[1]:null;}
        private static object Call(Type t,string method,params object[] args)=>AccessTools.Method(t,method).Invoke(null,args);
        [HarmonyPatch]
        private static class Cargo
        {
            private static MethodBase TargetMethod()=>Family("SuperheavySpatialCargoRuntime").GetNestedType("ApplyAnchorsPatch",All).GetMethod("Prefix",All);
            private static bool Prefix(WeaponManager __0,Aircraft __1)
            {
                if(!__1||__1.definition?.jsonKey!="jp_superheavy_ground_test"||(GameManager.gameState!=GameState.SinglePlayer&&GameManager.gameState!=GameState.Editor))return true;
                var runtime=Family("SuperheavySpatialCargoRuntime");var args=new object[]{__0,null};if(!(bool)Call(runtime,"TryGetAnchors",args))return true;var anchors=args[1];
                var loadout=__1.loadout;if(loadout?.weapons==null)return false;
                var layout=WeakGet(AccessTools.Field(runtime,"AircraftLayouts").GetValue(null),__1)??WeakGet(AccessTools.Field(runtime,"LoadoutLayouts").GetValue(null),loadout);
                if(layout==null||!(bool)Call(runtime,"Matches",loadout,layout))
                {var restore=new object[]{__1,null};layout=(bool)Call(runtime,"TryRestore",restore)&& (bool)Call(runtime,"Matches",loadout,restore[1])?restore[1]:null;}
                if(layout!=null)
                {
                    Call(runtime,"Bind",__1,layout);anchors.GetType().GetMethod("Apply",All).Invoke(anchors,new[]{layout});Recovered.Remove(__1);return false;
                }
                Call(runtime,"Bind",__1,null);anchors.GetType().GetMethod("Apply",All).Invoke(anchors,new object[]{null});
                var signature=string.Join("|",loadout.weapons.Select(w=>w?w.jsonKey:""));
                if(Recovered.TryGetValue(__1,out var previous)&&previous.Signature==signature){ApplyRecovered(anchors,previous);return false;}
                Recovered.Remove(__1);
                var indices=Enumerable.Range(0,Math.Min(16,loadout.weapons.Count)).Where(i=>(i<3||i>=7)&&loadout.weapons[i]&&loadout.weapons[i].Cargo).ToList();
                if(indices.Count==0)return false;
                if (GameManager.gameState == GameState.SinglePlayer && indices.Where((slot, index) => slot != (index < 3 ? index : index + 4)).Any())
                {
                    var retained = new CargoState { Signature = signature };
                    if ((bool)Call(runtime, "RestoreSlotGaps", __1, loadout, retained.Loads))
                    {
                        Recovered.Add(__1, retained);
                        ApplyRecovered(anchors, retained);
                        return false;
                    }
                }
                var plan=Family("SuperheavySpatialCargoPlan");var aryx=(string[])AccessTools.Field(runtime,"AryxCargoKeys").GetValue(null);
                // Ordinary native bay stores keep their established discrete
                // anchors, including mounts which are not spatial singletons.
                if(indices.All(i=>i<3&&!(bool)Call(runtime,"IsFrontOnly",loadout.weapons[i])&&!aryx.Contains((string)Call(plan,"SourceCargoKey",loadout.weapons[i].jsonKey))&&!(bool)Call(Family("SuperheavyQolStores"),"IsOptionalCargo",(string)Call(plan,"SourceCargoKey",loadout.weapons[i].jsonKey))))return true;
                // Tester 01/12/2026 (flight-hangarai1-20261201-225222): the game's random AI loadout (WeaponManager.SelectAIAircraftWeapons)
                // can pick cargo that does not fit the hold. This used to throw out of Hangar.SpawnAircraft after the Courier existed but
                // before the hangar recorded it: an AI Courier sat in the HeavyHangar without leaving, the hangar stayed available and
                // the next spawn landed inside it. Cargo that does not fit is now left off (last slot first) instead of thrown.
                var itemType=Family("CargoItem");var loadType=Family("SpatialCargoLoad");var ctor=loadType.GetConstructors(All).Single();
                var dropped=new List<string>();CargoState state=null;
                while(indices.Count>0&&state==null)
                {
                    var items=Array.CreateInstance(itemType,indices.Count);int bad=-1;
                    for(int n=0;n<indices.Count&&bad<0;n++){var measure=new object[]{loadout.weapons[indices[n]],null};if(!(bool)Call(plan,"TryMeasure",measure))bad=n;else items.SetValue(measure[1],n);}
                    if(bad>=0){dropped.Add(loadout.weapons[indices[bad]].jsonKey+" (cannot be measured)");loadout.weapons[indices[bad]]=null;indices.RemoveAt(bad);continue;}
                    var pack=new object[]{items,null};
                    if(!(bool)Call(Family("SuperheavyCargoPacking"),"TryPack",pack)){int last=indices.Count-1;dropped.Add(loadout.weapons[indices[last]].jsonKey+" (does not fit)");loadout.weapons[indices[last]]=null;indices.RemoveAt(last);continue;}
                    var loads=Array.CreateInstance(loadType,indices.Count);var trial=new CargoState();int at=0;
                    foreach(var placement in(Array)pack[1])
                    {
                        var t=placement.GetType();int n=(int)t.GetField("ItemIndex").GetValue(placement);var mount=loadout.weapons[indices[n]];
                        var load=ctor.Invoke(new[]{(object)mount,items.GetValue(n),t.GetField("X").GetValue(placement),t.GetField("Y").GetValue(placement)});
                        loads.SetValue(load,at++);trial.Loads.Add(indices[n],load);
                    }
                    var validate=new object[]{loads,null};
                    if(!(bool)Call(plan,"TryValidate",validate)){int last=indices.Count-1;dropped.Add(loadout.weapons[indices[last]].jsonKey+" (cannot be released safely: "+validate[1]+")");loadout.weapons[indices[last]]=null;indices.RemoveAt(last);continue;}
                    state=trial;
                }
                if(dropped.Count>0)CurrentAirframeDamagePlugin.Log.LogWarning($"OWN_CARGO_TRIMMED {__1.name}: {dropped.Count} selected cargo left off so the rest fits the hold: {string.Join(", ",dropped)}.");
                if(state==null)return false;
                state.Signature=string.Join("|",loadout.weapons.Select(w=>w?w.jsonKey:""));
                Recovered.Add(__1,state);ApplyRecovered(anchors,state);
                CurrentAirframeDamagePlugin.Log.LogInfo("OWN_CARGO_RECOVERED "+indices.Count+" selected mounts; original slot IDs preserved.");return false;
            }
        }
        private static void ApplyRecovered(object anchors,CargoState state)
        {
            var points=(Transform[])AccessTools.Field(anchors.GetType(),"Anchors").GetValue(anchors);var plan=Family("SuperheavySpatialCargoPlan");
            foreach(var pair in state.Loads)points[pair.Key<3?pair.Key:pair.Key-4].localPosition=(Vector3)Call(plan,"GetAnchor",pair.Value);
        }
        [HarmonyPatch]
        private static class CargoLookup
        {
            private static MethodBase TargetMethod()=>AccessTools.Method(Family("SuperheavySpatialCargoRuntime"),"TryGetLoad");
            private static bool Prefix(object[] __args,ref bool __result)
            {
                if(!(__args[0]is Aircraft aircraft)||!Recovered.TryGetValue(aircraft,out var state))return true;
                var cargo=__args[1];var hardpoint=AccessTools.Field(typeof(Weapon),"hardpoint").GetValue(cargo);int index=(int)AccessTools.Field(hardpoint.GetType(),"HardpointIndex").GetValue(hardpoint);
                __result=state.Loads.TryGetValue(index,out var load);__args[2]=load;return false;
            }
        }
    }
    public sealed class OwnedAirframePaint:MonoBehaviour
    {
        private static readonly Lazy<Func<MonoBehaviour,MeshFilter,Mesh,Mesh>> ExteriorDoorPaint =
            new Lazy<Func<MonoBehaviour,MeshFilter,Mesh,Mesh>>(() =>
            {
                var type=CurrentAirframeCompatibility.Family("SuperheavyGearDoorSeals");
                var method=type==null?null:AccessTools.Method(type,"PaintedExterior");
                return method==null?null:(Func<MonoBehaviour,MeshFilter,Mesh,Mesh>)Delegate.CreateDelegate(typeof(Func<MonoBehaviour,MeshFilter,Mesh,Mesh>),method);
            });
        private NativePartitionSurface[] surfaces;
        private BakedAirframe paintData;
        public LiveryData Current;public int Channel;
        public void Apply(LiveryData livery)
        {
            Current=livery;Channel=livery.name=="SHGT_Livery_bdf-matte"||livery.name=="SHGT_Livery_bdf-digital"?1:livery.name=="SHGT_Livery_bdf-forest"?2:0;
            Refresh();var damage=GetComponent<FreshStructureDamage>();if(damage)damage.ApplyPaint(Channel);
            var family=CurrentAirframeCompatibility.Family("SuperheavyGroundLiveries");var state=GetComponent(family)??gameObject.AddComponent(family);
            AccessTools.Property(family,"CurrentLivery").SetValue(state,livery);AccessTools.Property(family,"CurrentChannel").SetValue(state,Channel);
            var defense=CurrentAirframeCompatibility.Family("SuperheavyGroundDefense");var aircraft=GetComponent<Aircraft>();
            foreach(var turret in GetComponentsInChildren(defense,true).Concat(aircraft.partLookup.OfType<AeroPart>().SelectMany(p=>p.GetComponentsInChildren(defense,true))).Distinct())AccessTools.Method(turret.GetType(),"ApplyLivery").Invoke(turret,new object[]{livery,Channel});
            CurrentAirframeDamagePlugin.Log.LogInfo("OWN_PAINT_APPLIED "+livery.name+" UV"+Channel+" surfaces="+surfaces.Length);
        }
        private List<KeyValuePair<MeshRenderer,int[]>> sharedSlots;
        internal void RefreshAttachedVisuals()
        {
            sharedSlots=null;
            Refresh();
        }
        private List<KeyValuePair<MeshRenderer,int[]>> SharedLiveryRenderers()
        {
            var aircraft=GetComponent<Aircraft>();var result=new List<KeyValuePair<MeshRenderer,int[]>>();
            foreach(var r in GetComponentsInChildren<MeshRenderer>(true).Concat(aircraft.partLookup.OfType<AeroPart>().SelectMany(p=>p.GetComponentsInChildren<MeshRenderer>(true))).Distinct())
            {
                if(!r||r.GetComponent<NativePartitionSurface>())continue;var m=r.sharedMaterials;var slots=new List<int>();
                for(int s=0;s<m.Length;s++)if(m[s]&&m[s].name=="SHGT_LiveryPaintTwoSided")slots.Add(s);
                if(slots.Count>0)result.Add(new KeyValuePair<MeshRenderer,int[]>(r,slots.ToArray()));
            }
            return result;
        }
        public void Refresh()
        {
            if(!Current)return;if(surfaces==null){var aircraft=GetComponent<Aircraft>();surfaces=GetComponentsInChildren<NativePartitionSurface>(true).Concat(aircraft.partLookup.OfType<AeroPart>().SelectMany(p=>p.GetComponentsInChildren<NativePartitionSurface>(true))).Where(s=>s.Painted).Distinct().ToArray();}
            var nosePaint=GetComponent<Aac29NosePaint>();
            var paintTexture=nosePaint?nosePaint.Select(Current.Texture):Current.Texture;
            var block=new MaterialPropertyBlock();
            foreach(var surface in surfaces)
            {
                if(!surface)continue;var filter=surface.GetComponent<MeshFilter>();var renderer=surface.GetComponent<MeshRenderer>();
                if(!filter.sharedMesh.name.StartsWith("OWN "))
                {
                    filter.sharedMesh=Channel==0?surface.Original:Channel==1?surface.Paint1:surface.Paint2;
                    if(!filter.sharedMesh)throw new InvalidOperationException("Baked livery chart missing: "+surface.SourceOriginal);
                }
                renderer.GetPropertyBlock(block);block.SetTexture("_BaseMap",paintTexture);block.SetColor("_BaseColor",Color.white);block.SetFloat("_Smoothness",Current.Glossiness);renderer.SetPropertyBlock(block);
            }
            // Livery-only shells outside the damage graph (GE-87 nacelles/pylons).
            // Their three UV channels are identical charts, so only the texture
            // changes; per-slot blocks leave their unpainted metal slots alone.
            if(sharedSlots==null)sharedSlots=SharedLiveryRenderers();
            foreach(var pair in sharedSlots)
            {
                if(!pair.Key)continue;
                // Shells whose charts differ per channel ship one renderer per channel ("... UV0/1/2"):
                // only the selected layout draws.
                var n=pair.Key.name;if(n.Length>4&&n[n.Length-4]==' '&&n[n.Length-3]=='U'&&n[n.Length-2]=='V'&&char.IsDigit(n[n.Length-1]))pair.Key.enabled=n[n.Length-1]-'0'==Channel;
                foreach(int slot in pair.Value){block.Clear();pair.Key.GetPropertyBlock(block,slot);block.SetTexture("_BaseMap",paintTexture);block.SetColor("_BaseColor",Color.white);block.SetFloat("_Smoothness",Current.Glossiness);pair.Key.SetPropertyBlock(block,slot);}
            }
            if(!paintData)paintData=GetComponent<BakedAirframe>();
            if(GetComponent<Aircraft>()?.definition?.jsonKey=="jp_bg280_bomber")
                (GetComponent<BastionGearPaint>()??gameObject.AddComponent<BastionGearPaint>()).Apply(Current,Channel);
            var filters=paintData?paintData.DetailPaintFilters:null;
            if(filters==null||filters.Length==0)return;
            if(paintData.DetailPaintOriginals?.Length!=filters.Length||paintData.DetailPaint1?.Length!=filters.Length||paintData.DetailPaint2?.Length!=filters.Length||paintData.DetailPaintSlotMasks?.Length!=filters.Length)throw new InvalidOperationException("Baked detail paint bindings differ.");
            for(int i=0;i<filters.Length;i++)
            {
                var filter=filters[i];if(!filter)continue;
                Mesh paint=Channel==0?paintData.DetailPaintOriginals[i]:Channel==1?paintData.DetailPaint1[i]:paintData.DetailPaint2[i];
                if(!paint)throw new InvalidOperationException("Baked detail paint chart missing.");
                var exterior=filter.name.StartsWith("SHGT_GearDoor_",StringComparison.Ordinal)?ExteriorDoorPaint.Value:null;
                filter.sharedMesh=exterior==null?paint:exterior(this,filter,paint);
                var renderer=filter.GetComponent<MeshRenderer>();int mask=paintData.DetailPaintSlotMasks[i];
                for(int slot=0;slot<renderer.sharedMaterials.Length;slot++)if((mask&(1<<slot))!=0)
                {block.Clear();renderer.GetPropertyBlock(block,slot);block.SetTexture("_BaseMap",paintTexture);block.SetColor("_BaseColor",Color.white);block.SetFloat("_Smoothness",Current.Glossiness);renderer.SetPropertyBlock(block,slot);}
            }
        }
    }
}
