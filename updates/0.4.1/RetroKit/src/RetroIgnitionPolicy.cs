using System;

namespace Japensou.NuclearOption.Type12Retro
{
    internal struct RetroIgnitionState
    {
        internal bool Initialized, HighDrop, Deploying, Ignited;
        internal float LaunchHeight, DeployStartedAt, IgnitedAt;
    }

    // Shared by live descent and prediction. This state belongs to one release;
    // falling through a height threshold must never switch a high drop to the
    // legacy low-drop branch or return an ignited motor to coast.
    internal static class RetroIgnitionPolicy
    {
        private const double Gravity = 9.81;
        private const float IgnitionCeiling = 500f;
        private const float PrepareSeconds = 0.45f;
        private const float PrepareAge = 0.55f;
        private const float TimeTolerance = 0.000001f;

        internal static RetroDescentLaw.Burn Step(ref RetroIgnitionState state,
            float h, float vx, float vy, float vz, float totalMass, float fuel, float age, float dt)
        {
            if (!Finite(h) || h < 0f || !Finite(vx) || !Finite(vy) || !Finite(vz) ||
                !Finite(totalMass) || totalMass <= 0f || !Finite(fuel) || fuel < 0f ||
                !Finite(age) || age < 0f || !Finite(dt) || dt <= 0f)
                return default(RetroDescentLaw.Burn);

            if (!state.Initialized)
                state = new RetroIgnitionState {
                    Initialized = true, HighDrop = h > 400f, LaunchHeight = h,
                    DeployStartedAt = -1f, IgnitedAt = -1f
                };

            if (!state.HighDrop)
            {
                if (!state.Ignited && h <= IgnitionCeiling && age >= RetroDescentLaw.SeparationDelay)
                {
                    state.Ignited = true; state.Deploying = false;
                    state.DeployStartedAt = PrepareAge;
                    state.IgnitedAt = RetroDescentLaw.SeparationDelay;
                }
                else if (!state.Ignited && !state.Deploying && h <= IgnitionCeiling && age >= PrepareAge)
                { state.Deploying = true; state.DeployStartedAt = PrepareAge; }
                // Keep the original arithmetic, timing and force allocation.
                return state.Ignited ? RetroDescentLaw.Step(h, vx, vy, vz, totalMass, fuel, age, dt)
                    : default(RetroDescentLaw.Burn);
            }

            if (!state.Ignited && !state.Deploying && age >= PrepareAge && NeedsPreparation(h, vy))
            { state.Deploying = true; state.DeployStartedAt = age; }
            if (!state.Ignited && state.Deploying && h <= Ceiling(vy) && age >= RetroDescentLaw.SeparationDelay &&
                age - state.DeployStartedAt + TimeTolerance >= PrepareSeconds)
            {
                state.Ignited = true; state.Deploying = false; state.IgnitedAt = age;
            }
            if (!state.Ignited || fuel <= 0f) return default(RetroDescentLaw.Burn);

            double down = Math.Max(0.0, -(double)vy);
            double time = Math.Max(0.15, 2.0 * Math.Max(0.0, h - 0.6) / (down + 1.5));
            double horizontal = Math.Sqrt((double)vx * vx + (double)vz * vz);
            // Finish horizontal braking before the tank levels its tracks.
            double deceleration = Math.Min(22.0, horizontal / Math.Max(0.15, time - 2.5));
            double ax = horizontal > 0.0 ? -vx / horizontal * deceleration : 0.0;
            double az = horizontal > 0.0 ? -vz / horizontal * deceleration : 0.0;
            double ay = Math.Max(0.0, Gravity + (-1.5 - vy) / time);
            // A release just above the ignition ceiling can reach it with
            // little fall speed. Let it build a descent before terminal braking.
            double descentThrust = Math.Max(0.0, Gravity + (-25.0 - vy) / 0.5);
            double descentBlend = Math.Min(1.0, Math.Max(0.0, (h - 70.0) / 30.0));
            ay += (Math.Min(ay, descentThrust) - ay) * descentBlend;
            double magnitude = Math.Sqrt(ax * ax + ay * ay + az * az);
            if (magnitude > RetroDescentLaw.MaxAcceleration)
            {
                double scale = RetroDescentLaw.MaxAcceleration / magnitude;
                ax *= scale; ay *= scale; az *= scale;
                magnitude = RetroDescentLaw.MaxAcceleration;
            }
            double required = totalMass * magnitude * dt / RetroDescentLaw.ExhaustVelocity;
            double fraction = required > fuel ? fuel / required : 1.0;
            return new RetroDescentLaw.Burn {
                X = (float)(ax * fraction), Y = (float)(ay * fraction), Z = (float)(az * fraction),
                FuelUsed = (float)Math.Min(fuel, required)
            };
        }

        private static bool NeedsPreparation(float h, float vy)
        {
            // Open unpowered nozzles just before crossing the height gate.
            // The live height check still gates thrust after deployment.
            double prep = PrepareSeconds;
            double futureHeight = h + vy * prep - 0.5 * Gravity * prep * prep;
            float ceiling = Ceiling(vy);
            return h <= ceiling || futureHeight <= ceiling;
        }

        // 0.4.1: a release from well above 1.5 km AGL (Ignus Archipelago sits near sea level) reached the fixed 500 m gate
        // too fast to stop within the 32 m/s² hardware limit, so every landing site was rejected. The gate now rises with
        // the fall speed: enough height to brake with 60 % of the spare thrust, plus the opening and reaction time.
        // Below ~100 m/s of descent (every release that already worked) it stays exactly 500 m.
        internal static float Ceiling(float vy)
        {
            double down = Math.Max(0.0, -(double)vy);
            double brake = 0.6 * (RetroDescentLaw.MaxAcceleration - Gravity);
            double needed = down * down / (2.0 * brake) + down * (PrepareSeconds + 0.3);
            return (float)Math.Max(IgnitionCeiling, needed);
        }

        internal static float VisualAge(RetroIgnitionState state, float age)
        {
            if (!state.Initialized || !Finite(age)) return -1f;
            if (state.Ignited && Finite(state.IgnitedAt))
                return 1f + Math.Max(0f, age - state.IgnitedAt);
            if (state.Deploying && Finite(state.DeployStartedAt))
                return PrepareAge + Math.Min(PrepareSeconds, Math.Max(0f, age - state.DeployStartedAt));
            return -1f;
        }

        private static bool Finite(float value)
        { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
