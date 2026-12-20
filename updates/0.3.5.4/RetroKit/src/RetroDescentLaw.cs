using System;
namespace Japensou.NuclearOption.Type12Retro
{
    // Shared by the live thrusters and their trajectory predictor. SI units.
    public static class RetroDescentLaw
    {
        public const float DryMass = 1500f, PropellantMass = 6500f;
        public const float KitMass = DryMass + PropellantMass;
        public const float ExhaustVelocity = 4500f;
        public const float MaxAcceleration = 32f;
        public const float SeparationDelay = 1f;
        public static float AngularDemand(float angleRadians, float angularVelocity)
        { return Math.Max(-3.5f, Math.Min(3.5f, angleRadians * 3f - angularVelocity * 3.5f)); }
        public struct Burn
        {
            public float X, Y, Z, FuelUsed;
        }
        public static Burn Step(float height, float vx, float vy, float vz,
            float totalMass, float fuel, float age, float dt)
        {
            Burn b = default(Burn);
            if (fuel <= 0f || age < SeparationDelay || dt <= 0f || totalMass <= 0f) return b;
            float horizontal = (float)Math.Sqrt(vx * vx + vz * vz);
            float decel = Math.Min(22f, horizontal / 2.5f);
            if (horizontal > 0.01f) { b.X = -vx / horizontal * decel; b.Z = -vz / horizontal * decel; }
            // Strictly descending target prevents indefinite hovering. Begin
            // terminal braking from stopping-distance, not a fixed last-second flare.
            float descent = Math.Min(25f, Math.Max(1.5f,
                (float)Math.Sqrt(2f * 2f * Math.Max(height - 8f, 0f))));
            b.Y = Math.Max(0f, Math.Min(MaxAcceleration, 9.81f + (-descent - vy) / 0.5f));
            float horizontalBudget = (float)Math.Sqrt(Math.Max(0f, MaxAcceleration * MaxAcceleration - b.Y * b.Y));
            if (decel > horizontalBudget && decel > 0f)
            { float k = horizontalBudget / decel; b.X *= k; b.Z *= k; }
            float magnitude = (float)Math.Sqrt(b.X * b.X + b.Y * b.Y + b.Z * b.Z);
            float required = totalMass * magnitude * dt / ExhaustVelocity;
            float fraction = required > fuel && required > 0f ? fuel / required : 1f;
            b.X *= fraction; b.Y *= fraction; b.Z *= fraction;
            b.FuelUsed = Math.Min(fuel, required);
            return b;
        }
    }
}
