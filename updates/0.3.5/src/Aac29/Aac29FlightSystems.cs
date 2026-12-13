using HarmonyLib;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29FlightSystems
    {
        private static readonly System.Type FamilyDynamics = CurrentAirframeCompatibility.Family("SuperheavyFlightDynamics");

        internal static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(FlightSystems)).Patch();
            harmony.CreateClassProcessor(typeof(ReplaceDonorAero)).Patch();
            Aac29FlightAssist.Install(harmony);
        }

        [HarmonyPatch]
        private static class FlightSystems
        {
            private static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(
                CurrentAirframeCompatibility.Family("SuperheavyGroundPhysicsPlugin"), "IsPrototype");

            private static void Postfix(Aircraft __0, ref bool __result)
            {
                if (Aac29Carrier.Is(__0) && __0.networked && Aac29Carrier.Solo)
                    __result = true;
            }
        }

        [HarmonyPatch(typeof(AeroPart), "UpdateJobFields")]
        private static class ReplaceDonorAero
        {
            private struct Surface
            {
                internal bool Active;
                internal float WingArea, DragArea;
            }

            // The flight model owns lift and drag only while its native part is attached.
            private static void Prefix(AeroPart __instance, out Surface __state)
            {
                __state = default;
                if (!(__instance.parentUnit is Aircraft aircraft) || !Aac29Carrier.Is(aircraft) ||
                    __instance.IsDetached() || !aircraft.GetComponent(FamilyDynamics)) return;

                __state = new Surface { Active = true, WingArea = __instance.GetWingArea(), DragArea = __instance.dragArea };
                __instance.SetWingArea(0);
                __instance.dragArea = 0;
            }

            private static void Finalizer(AeroPart __instance, Surface __state)
            {
                if (!__state.Active) return;
                __instance.SetWingArea(__state.WingArea);
                __instance.dragArea = __state.DragArea;
            }
        }
    }
}
