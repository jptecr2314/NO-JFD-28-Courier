using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // HeavyHangar spawns immediately and then opens its leaves. A human can
    // reach them before they clear a 72 m wing, unlike the ground AI's wait.
    // Hold only this initial departure; collisions, joints and damage stay native.
    internal static class CourierHangarDeparture
    {
        private sealed class State
        {
            internal Hangar Hangar;internal Transform Spawn;internal BoxCollider[] Leaves;
            internal bool Done,Blocked;internal float Started,NextCheck,NextNotice;
        }
        private static readonly ConditionalWeakTable<Aircraft,State> States=new ConditionalWeakTable<Aircraft,State>();
        private static readonly AccessTools.FieldRef<Hangar,Transform> Spawn=AccessTools.FieldRefAccess<Hangar,Transform>("spawnTransform");
        internal static void Install(Harmony harmony)=>harmony.CreateClassProcessor(typeof(Inputs)).Patch();
        private static State Initial(Aircraft a)
        {
            var s=new State{Done=true};if(a.speed>1.5f)return s;
            var hangar=UnityEngine.Object.FindObjectsOfType<Hangar>().Where(h=>h&&h.attachedUnit?.definition?.jsonKey=="hangar_heavy"&&Spawn(h))
                .OrderBy(h=>(a.transform.position-Spawn(h).position).sqrMagnitude).FirstOrDefault();
            if(!hangar||(a.transform.position-Spawn(hangar).position).sqrMagnitude>400)return s;
            var leaves=hangar.attachedUnit.GetComponentsInChildren<BoxCollider>(true).Where(c=>c&&c.enabled&&!c.isTrigger&&c.name.StartsWith("door_",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(leaves.Length==0)return s;
            s.Done=false;s.Hangar=hangar;s.Spawn=Spawn(hangar);s.Leaves=leaves;s.Started=Time.time;
            return s;
        }
        private static bool WingPassageBlocked(Aircraft a,State s)
        {
            float halfWidth=a.definition.width*.5f+1f;
            foreach(var leaf in s.Leaves)
            {
                if(!leaf||!leaf.enabled)continue;
                var toAircraft=a.transform.worldToLocalMatrix*leaf.transform.localToWorldMatrix;
                float left=float.PositiveInfinity,right=float.NegativeInfinity;
                for(int n=0;n<8;n++)
                {
                    var v=leaf.center+Vector3.Scale(leaf.size*.5f,new Vector3((n&1)==0?-1:1,(n&2)==0?-1:1,(n&4)==0?-1:1));
                    float x=toAircraft.MultiplyPoint3x4(v).x;left=Mathf.Min(left,x);right=Mathf.Max(right,x);
                }
                if(left<halfWidth&&right>-halfWidth)return true;
            }
            return false;
        }
        [HarmonyPatch(typeof(Aircraft),nameof(Aircraft.GetInputs))]
        private static class Inputs
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(Aircraft __instance,ControlInputs __result)
            {
                var a=__instance;string key=a?.definition?.jsonKey;
                if(__result==null||(key!="jp_superheavy_ground_test"&&key!="jp_bg280_bomber")||
                    GameManager.gameState!=GameState.SinglePlayer||!a.networked||!a.LocalSim||!GameManager.IsLocalAircraft(a))return;
                var s=States.GetValue(a,Initial);if(s.Done)return;
                if(!s.Hangar||!s.Hangar.IsFunctional()||!s.Spawn||a.disabled||Time.time-s.Started>40f||
                    (a.transform.position-s.Spawn.position).sqrMagnitude>625){s.Done=true;return;}
                if(Time.time>=s.NextCheck)
                {
                    s.NextCheck=Time.time+.05f;s.Blocked=WingPassageBlocked(a,s);
                    if(!s.Blocked){s.Done=true;CurrentAirframeDamagePlugin.Log.LogInfo("Courier hangar departure: real door leaves clear the wings; controls released.");return;}
                }
                if(!s.Blocked)return;
                if(__result.throttle>.05f&&Time.time>=s.NextNotice)
                {s.NextNotice=Time.time+2f;SceneSingleton<AircraftActionsReport>.i?.ReportText("Waiting for hangar doors to clear the wings",2f);}
                __result.throttle=0f;__result.brake=Mathf.Max(__result.brake,.8f);
            }
        }
    }
}
