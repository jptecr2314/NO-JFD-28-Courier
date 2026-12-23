using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using NuclearOption.SavedMission;
using BepInEx.Configuration;

namespace Japensou.NuclearOption.Superheavy
{
    // Metres from the nose end and the port edge. List order is deployment order.
    internal sealed class DeckItem
    {
        internal UnitDefinition Unit;
        internal float X,Y;
        internal bool Retro;
        internal float L=>Unit.length;
        internal float W=>Unit.width;
        internal Rect Box=>new Rect(X,Y,L,W);
        internal float Mass=>Unit.mass+(Retro?SuperheavySpatialCargoRuntime.Kit(Unit):0);
        internal DeckItem Copy()=> (DeckItem)MemberwiseClone();
    }

    internal static class CourierManifest
    {
        internal const float Length=31.98f, Width=6.10f, Limit=200000f, Gap=.05f;
        static readonly System.Reflection.MethodInfo Filter=AccessTools.Method(typeof(CargoManagerUI),"GetUnitsThatFit");
        internal static void Catalog(UnitCargo bay,Airbase location,List<DeckItem> items,List<UnitDefinition> results)
        {
            var booked=new Dictionary<VehicleDefinition,int>();
            foreach(var row in items)if(row.Unit is VehicleDefinition v){
                booked.TryGetValue(v,out int count);booked[v]=count+1;
            }
            Filter.Invoke(null,new object[]{bay.CargoLimits,items.Sum(t=>t.Mass),location,booked,results});
            results.Sort((a,b)=>string.Compare(a.unitName,b.unitName,StringComparison.OrdinalIgnoreCase));
        }
        internal static string Check(List<DeckItem> list,UnitCargo bay,Airbase location=null,bool checkSupply=false)
        {
            float mass=0;
            var counts=new Dictionary<VehicleDefinition,int>();
            for(int i=0;i<list.Count;i++){
                var t=list[i];var u=t.Unit;
                if(!u||!(t.L>0 && t.W>0 && u.height>0 && u.mass>0)||
                    !CargoManagerUI.AllowedAndFits(bay.CargoLimits,mass,u))return $"Load {i+1} exceeds the bay limits.";
                mass+=t.Mass;
                if(!(mass<=bay.CargoLimits.massLimit))return "Payload limit reached, including retro kits.";
                if(!(t.X>=0 && t.Y>=0 && t.X+t.L<=Length+.001f && t.Y+t.W<=Width+.001f))
                    return $"Load {i+1} is outside the deck.";
                if(t.Retro && !(u is VehicleDefinition))return "Only vehicles can use retro kits.";
                if(checkSupply && GameManager.gameState!=GameState.Editor && u is VehicleDefinition v){
                    counts.TryGetValue(v,out int n); counts[v]=++n;
                    if(!location||!location.HasVehicleDepot()||!location.CurrentHQ||
                        (!location.CurrentHQ.ignoreCargoSupply&&!location.CurrentHQ.CanWithdrawVehicles(v,n)))
                        return $"Insufficient stock for load {i+1}.";
                }
                // Check the swept lane all the way aft, including a lateral
                // correction into the central five metres of the ramp.
                float target=Mathf.Clamp(t.Y,.55f,Width-.55f-t.W);
                if(t.W>5f)return $"Load {i+1} is wider than the ramp.";
                float left=Math.Min(t.Y,target),right=Math.Max(t.Y,target)+t.W;
                for(int j=i+1;j<list.Count;j++){
                    var other=list[j];
                    if(!other.Unit)return "A vehicle is missing.";
                    if(other.Y+other.W<=left+0.001f || other.Y>=right-.001f || other.X+other.L<=t.X+.001f)continue;
                    if(t.Box.Overlaps(other.Box))return $"Loads {i+1} and {j+1} overlap.";
                    return $"Load {j+1} blocks {i+1}. Move it or change release order.";
                }
            }
            return null;
        }
        // Candidate positions at edges of existing cargo. No search on the render loop.
        internal static bool Add(List<DeckItem> list,DeckItem t,UnitCargo bay)
        {
            if(t.W>5 || t.L>Length || !(t.W>0 && t.L>0) || t.Mass+list.Sum(p=>p.Mass)>Limit)return false;
            var xs=new SortedSet<float>{t.L};
            var ys=new List<float>{.55f,Width-.55f-t.W,(Width-t.W)*.5f};
            if(t.W>2.48f)ys.Reverse();
            foreach(var p in list){
                xs.Add(Length-p.X+Gap+t.L);
                ys.Add(p.Y+p.W+Gap);ys.Add(p.Y-t.W-Gap);
            }
            foreach(float fromRamp in xs){
                if(fromRamp>Length+.0001f)break;
                t.X=Mathf.Max(0,Length-fromRamp);
                foreach(float lateral in ys){
                    if(lateral<0 || lateral+t.W>Width)continue;
                    t.Y=lateral;
                    if(list.Any(p=>p.Box.Overlaps(t.Box)))continue;
                    // Preserve existing priorities when possible. Insert in front
                    // of the first blocked item only if the new lane requires it.
                    list.Add(t);
                    if(Check(list,bay)==null)return true;
                    list.RemoveAt(list.Count-1);
                    int k=list.FindIndex(a=>a.X<t.X);
                    if(k<0)continue;
                    list.Insert(k,t);
                    if(Check(list,bay)==null)return true;
                    list.RemoveAt(k);
                }
            }
            return false;
        }

        [Serializable] sealed class Row {public string id;public float x,y; public bool rk;}
        [Serializable] sealed class Layout {public Row[] rows;}
        [Serializable] sealed class Library {public List<Layout> plans=new List<Layout>();}
        static ConfigEntry<string> saved;
        static Library library;
        static Layout pending;
        internal static void Setup(ConfigFile config)
        {
            saved=config.Bind("Cargo","Organizer layouts","","Last local deck arrangement per ordered Courier manifest.");
            try{library=string.IsNullOrEmpty(saved.Value)?new Library():JsonConvert.DeserializeObject<Library>(saved.Value);}
            catch(JsonException e){Debug.LogWarning("Courier layout ignored: "+e.Message);}
            if(library?.plans==null)library=new Library();
        }
        static bool Match(Layout l,List<string> keys)=>l?.rows!=null&&l.rows.Length==keys.Count &&
            l.rows.Select(r=>r?.id).SequenceEqual(keys);
        internal static bool Commit(UnitCargo bay,List<DeckItem> list)
        {
            if(list.Count==0){bay.Clear(true);return bay.GetCargoDefinitions().Count==0;}
            var keys=list.Select(e=>e.Unit.jsonKey).ToList();
            var snapshot=new Layout{rows=list.Select(t=>new Row{id=t.Unit.jsonKey,x=t.X,y=t.Y,rk=t.Retro}).ToArray()};
            pending=snapshot;
            try{bay.SpawnFromLoadout(new Loadout.Mount(Encyclopedia.WeaponLookup["UnitCargo"],new CargoLoad(keys)));}
            finally{pending=null;}
            if(!Custom(bay)||!keys.SequenceEqual(bay.GetCargoDefinitions().Select(x=>x.jsonKey)))return false;
            if(keys.Count>0){
                library.plans.RemoveAll(x=>Match(x,keys));
                library.plans.Insert(0,snapshot);
                if(library.plans.Count>24)library.plans.RemoveRange(24,library.plans.Count-24);
                saved.Value=JsonConvert.SerializeObject(library);
            }
            return true;
        }

        sealed class State {internal List<DeckItem> rows;internal int next;internal bool loading;}
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UnitCargo,State> Bays=new System.Runtime.CompilerServices.ConditionalWeakTable<UnitCargo,State>();
        static readonly AccessTools.FieldRef<UnitCargo,List<CarriedUnit>> Live=AccessTools.FieldRefAccess<UnitCargo,List<CarriedUnit>>("carriedUnits");
        static readonly AccessTools.FieldRef<UnitCargo,List<Rect>> Placed=AccessTools.FieldRefAccess<UnitCargo,List<Rect>>("placedCargo");
        // The game's loader calls Clear(false) and TryAddUnit for every key. Redirect
        // only its packing decision, keeping stock, mesh creation and mass native.
        [HarmonyPatch(typeof(UnitCargo),nameof(UnitCargo.SpawnFromLoadout))]
        internal static class Restore
        {
            static void Prefix(UnitCargo __instance,Loadout.Mount __0)
            {
                Bays.Remove(__instance);
                if(!Applies(__instance))return;
                var keys=__0.CargoLoad.CarriedUnits;
                if(keys==null||keys.Count==0)return;
                var plan=Match(pending,keys)?pending:library.plans.FirstOrDefault(l=>Match(l,keys));
                if(plan==null)return;
                var items=new List<DeckItem>();
                foreach(var row in plan.rows){
                    if(row==null||string.IsNullOrEmpty(row.id)||!Encyclopedia.Lookup.TryGetValue(row.id,out var unit))return;
                    items.Add(new DeckItem{Unit=unit,X=row.x,Y=row.y,Retro=row.rk});
                }
                if(Check(items,__instance)!=null)return;
                Bays.Add(__instance,new State{rows=items,loading=true});
            }
            static void Finalizer(UnitCargo __instance)
            {
                if(Bays.TryGetValue(__instance,out var s)){
                    s.loading=false;
                    if(s.next!=s.rows.Count)Bays.Remove(__instance);
                }
            }
        }
        static bool Applies(UnitCargo bay)=>(GameManager.gameState==GameState.SinglePlayer||GameManager.gameState==GameState.Editor)
            &&bay.GetAircraft()?.definition?.jsonKey=="jp_superheavy_ground_test";
        [HarmonyPatch(typeof(UnitCargo),nameof(UnitCargo.Clear))]
        internal static class Clear
        {
            static void Prefix(UnitCargo __instance){if(Bays.TryGetValue(__instance,out var s)&&!s.loading)Bays.Remove(__instance);}
        }
        [HarmonyPatch(typeof(UnitCargo),nameof(UnitCargo.TryAddUnit))]
        internal static class Pack
        {
            static IEnumerable<HarmonyLib.CodeInstruction> Transpiler(IEnumerable<HarmonyLib.CodeInstruction> instructions)
            {
                var insert=AccessTools.Method(typeof(RectPacker),"Insert");
                foreach(var op in instructions){
                    if(!op.Calls(insert)){yield return op;continue;}
                    yield return new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0).MoveLabelsFrom(op);
                    yield return HarmonyLib.CodeInstruction.Call(typeof(Pack),nameof(Place));
                }
            }
            static Rect? Place(RectPacker packer,float width,float length,UnitCargo bay)
            {
                if(!Bays.TryGetValue(bay,out var s))return packer.Insert(width,length);
                if(!s.loading||s.next>=s.rows.Count)return null;
                var t=s.rows[s.next++];
                return new Rect(t.Y,Mathf.Max(0,Length-t.X-t.L),t.W,t.L);
            }
        }
        internal static bool Custom(UnitCargo bay)=>Bays.TryGetValue(bay,out _);
        internal static bool KitFor(UnitCargo bay)
            =>Bays.TryGetValue(bay,out var s)&&s.next>0&&s.next<=s.rows.Count?s.rows[s.next-1].Retro:SuperheavySpatialCargoRuntime.retro.Value;
        [HarmonyPatch(typeof(UnitCargo),"RecalcCentering")]
        internal static class Center
        {
            static bool Prefix(UnitCargo __instance,List<CarriedUnit> ___carriedUnits,List<Rect> ___placedCargo,ref Vector2 ___centeringOffset)
            {
                if(!Custom(__instance))return true;
                ___centeringOffset=Vector2.zero;
                for(int i=0;i<___carriedUnits.Count;i++){
                    var tr=___carriedUnits[i].transform;
                    var c=___placedCargo[i].center;
                    tr.localPosition=new Vector3(c.x-Width/2,tr.localPosition.y,c.y-Length/2);
                }
                return false;
            }
        }
        [HarmonyPatch(typeof(UnitCargo),"TryGetNextCarriedUnit")]
        internal static class Next
        {
            static void Postfix(UnitCargo __instance,List<CarriedUnit> ___carriedUnits,ref CarriedUnit __0,ref bool __result)
            {
                if(Custom(__instance)&&___carriedUnits.Count>0){__0=___carriedUnits[0];__result=__0!=null;}
            }
        }
        // Keep the definitions read by ReturnWeapons aligned with remaining cargo.
        [HarmonyPatch]
        internal static class Drop
        {
            static IEnumerable<System.Reflection.MethodBase> TargetMethods(){yield return AccessTools.Method(typeof(UnitCargo),nameof(UnitCargo.DeployNext));yield return AccessTools.Method(typeof(UnitCargo),nameof(UnitCargo.RemoveUnitsWithoutDeploy));}
            static void Prefix(UnitCargo __instance,out int __state)=>__state=Custom(__instance)?Live(__instance).Count:0;
            static void Postfix(UnitCargo __instance,int __state){
                if(__state==0||!Bays.TryGetValue(__instance,out var s))return;
                int n=__state-Live(__instance).Count;
                if(n<=0)return;
                s.rows.RemoveRange(0,n);
                if(Placed(__instance).Count==__state)Placed(__instance).RemoveRange(0,n);
                if(__instance.GetCargoDefinitions().Count==__state)__instance.GetCargoDefinitions().RemoveRange(0,n);
            }
        }
        internal static List<DeckItem> Read(UnitCargo bay)
        {
            if(Bays.TryGetValue(bay,out var s))return s.rows.Select(x=>x.Copy()).ToList();
            var result=new List<DeckItem>();
            foreach(var held in Live(bay)){
                var u=held.GetDefinition();var pos=held.transform.localPosition;
                result.Add(new DeckItem{Unit=u,X=Mathf.Max(0,(Length-u.length)/2-pos.z),
                    Y=Mathf.Max(0,(Width-u.width)/2+pos.x),Retro=u is VehicleDefinition&&SuperheavySpatialCargoRuntime.retro.Value});
            }
            return result.OrderByDescending(t=>t.X+t.L).ToList();
        }
    }
}
