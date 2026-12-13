using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using FlyByWire = ControlsFilter.FlyByWire;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29FlightAssist
    {
        private static readonly AccessTools.FieldRef<FlyByWire, float> LoadRequest = Field("gLimitPositive");
        private static readonly AccessTools.FieldRef<FlyByWire, float> PitchRate = Field("maxPitchAngularVel");
        private static readonly AccessTools.FieldRef<FlyByWire, float> RollRate = Field("maxRollAngularVel");
        private static readonly AccessTools.FieldRef<FlyByWire, float> RollFeedback = Field("rollTightness");
        private static readonly AccessTools.FieldRef<FlyByWire, float> YawDamping = Field("yawTightness");
        private static readonly AccessTools.FieldRef<FlyByWire, float> AlphaLimit = Field("alphaLimiter");
        private static readonly AccessTools.FieldRef<FlyByWire, float> AlphaFeedback = Field("alphaLimiterStrength");
        private static readonly AccessTools.FieldRef<FlyByWire, float> PitchResponse = Field("pFactorFast");
        private static readonly AccessTools.FieldRef<FlyByWire, float> PitchDamping = Field("dFactorFast");
        private static readonly AccessTools.FieldRef<Turbofan, bool> EngineOperable =
            AccessTools.FieldRefAccess<Turbofan, bool>("operable");
        private static readonly AccessTools.FieldRef<AeroPart, float> SurfaceEffectiveness =
            AccessTools.FieldRefAccess<AeroPart, float>("wingEffectiveness");
        private static readonly ConditionalWeakTable<FlyByWire, NativeTuning> tuning =
            new ConditionalWeakTable<FlyByWire, NativeTuning>();

        internal static void Install(Harmony harmony) => harmony.CreateClassProcessor(typeof(Schedule)).Patch();

        private static AccessTools.FieldRef<FlyByWire, float> Field(string name) =>
            AccessTools.FieldRefAccess<FlyByWire, float>(name);

        private static float Authority(NativePartitionController graph, string left, string right)
        {
            if (!graph || !graph.Ready || !graph.Parts.TryGetValue(left, out var l) ||
                !graph.Parts.TryGetValue(right, out var r)) return 1f;
            return .5f * (Remaining(l) + Remaining(r));
        }

        private static float Remaining(AeroPart part) =>
            part && !part.IsDetached() ? Mathf.Clamp01(SurfaceEffectiveness(part)) : 0f;

        private static bool Working(Turbofan engine, AeroPart mount) =>
            engine && mount && !mount.IsDetached() && EngineOperable(engine);

        private sealed class NativeTuning
        {
            internal readonly float Load, Pitch, Roll, RollGain, YawGain, Alpha, AlphaGain, PitchP, PitchD;
            private List<(Turbofan Engine, AeroPart Mount, float Arm)> engines;

            internal NativeTuning(FlyByWire filter)
            {
                Load = LoadRequest(filter);
                Pitch = PitchRate(filter);
                Roll = RollRate(filter);
                RollGain = RollFeedback(filter);
                YawGain = YawDamping(filter);
                Alpha = AlphaLimit(filter);
                AlphaGain = AlphaFeedback(filter);
                PitchP = PitchResponse(filter);
                PitchD = PitchDamping(filter);
            }

            internal float FailedEngineMoment(Aircraft aircraft, NativePartitionController graph, bool carrier)
            {
                if (engines == null)
                {
                    if (!graph || !graph.Ready) return 0f;
                    var found = new List<(Turbofan Engine, AeroPart Mount, float Arm)>();
                    var seen = new HashSet<Turbofan>();
                    foreach (var part in aircraft.partLookup)
                    {
                        if (!part) continue;
                        foreach (var engine in part.GetComponentsInChildren<Turbofan>(true))
                        {
                            if (!seen.Add(engine)) continue;
                            var mount = NativePartitionIntegration.Get(engine, "part") as AeroPart;
                            var id = mount ? mount.GetComponent<NativePartitionPart>()?.Id : null;
                            if (id == null || !id.StartsWith("Engine_", System.StringComparison.Ordinal) ||
                                !graph.Parts.TryGetValue(id, out var ownMount) || ownMount != mount) continue;
                            var center = mount.CenterOfMass ? mount.CenterOfMass.position : mount.transform.position;
                            float arm = aircraft.transform.InverseTransformPoint(center).x;
                            found.Add((engine, mount, carrier ? Mathf.Sign(arm) * 12f : arm));
                        }
                    }
                    if (found.Count != (carrier ? 2 : 8)) return 0f;
                    engines = found;
                }

                float moment = 0f;
                bool failed = false;
                foreach (var engine in engines)
                {
                    if (Working(engine.Engine, engine.Mount))
                        moment += engine.Arm * engine.Engine.GetThrust();
                    else
                        failed = true;
                }
                return failed ? moment : 0f;
            }

            internal void Restore(FlyByWire filter)
            {
                LoadRequest(filter) = Load;
                PitchRate(filter) = Pitch;
                RollRate(filter) = Roll;
                RollFeedback(filter) = RollGain;
                YawDamping(filter) = YawGain;
                AlphaLimit(filter) = Alpha;
                AlphaFeedback(filter) = AlphaGain;
                PitchResponse(filter) = PitchP;
                PitchDamping(filter) = PitchD;
            }
        }

        [HarmonyPatch(typeof(FlyByWire), "Filter")]
        private static class Schedule
        {
            // Run at the native input filter so the flight model and the
            // control-surface animations consume the same commands.
            private static void Prefix(FlyByWire __instance, Aircraft __0, ControlInputs __1, bool __3, out float __state)
            {
                __state = 0f;
                if (!__0 || !__0.definition || !Aac29Carrier.Solo) return;
                bool carrier = Aac29Carrier.Is(__0);
                string key = __0.definition.jsonKey;
                if (!carrier && key != "jp_superheavy_ground_test" && key != "jp_bg280_bomber") return;
                if (!__3)
                {
                    if (tuning.TryGetValue(__instance, out var original))
                    {
                        original.Restore(__instance);
                        tuning.Remove(__instance);
                    }
                    return;
                }

                var current = tuning.GetValue(__instance, filter => new NativeTuning(filter));
                float eas = __0.speed * Mathf.Sqrt(Mathf.Max(0f, __0.airDensity) / 1.225f);
                float highSpeed = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(125f, 215f, eas));
                var graph = __0.GetComponent<NativePartitionController>();
                float pitchAuthority = Authority(graph, "Stabilizer_L", "Stabilizer_R");
                float rollAuthority = Authority(graph, "Wing_L_Mid", "Wing_R_Mid");
                // The native demand is incremental g, not total aircraft load.
                // Schedule it by pressure instead of throttle so it also holds
                // in a descent or when power is pulled back after accelerating.
                float load = carrier ? Mathf.Lerp(1.90f, 1.55f, highSpeed) : current.Load;
                float pitch = carrier ? .14f : current.Pitch;
                float roll = carrier ? Mathf.Lerp(.64f, .48f, highSpeed) : current.Roll;
                LoadRequest(__instance) = load * Mathf.Lerp(.38f, 1f, pitchAuthority);
                PitchRate(__instance) = pitch * Mathf.Lerp(.45f, 1f, pitchAuthority);
                RollRate(__instance) = roll * Mathf.Lerp(.45f, 1f, rollAuthority);
                if (carrier)
                {
                    RollFeedback(__instance) = 3.2f;
                    YawDamping(__instance) = 4.1f;
                    AlphaLimit(__instance) = 11.5f;
                    AlphaFeedback(__instance) = .075f;
                    PitchResponse(__instance) = 16f;
                    PitchDamping(__instance) = 2.4f;
                }

                // Counter asymmetric thrust with the available rudder. Leave its
                // full travel available to the pilot and fade out at low airspeeds.
                if (!__0.rb) return;
                float moment = current.FailedEngineMoment(__0, graph, carrier);
                float fade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(42f, 100f, eas));
                const float referenceMoment = 750000f * 12f;
                __state = Mathf.Clamp(moment / referenceMoment, -1f, 1f) * .40f *
                    fade * Authority(graph, "Fin_L_Root", "Fin_R_Root") * (1f - Mathf.Clamp01(Mathf.Abs(__1.yaw)));
            }

            private static void Postfix(ControlInputs __1, float __state)
            {
                if (__state != 0f) __1.yaw = Mathf.Clamp(__1.yaw + __state, -1f, 1f);
            }
        }
    }
}
