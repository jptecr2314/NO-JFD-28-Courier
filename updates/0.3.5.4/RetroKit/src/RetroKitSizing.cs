using System;

namespace Japensou.NuclearOption.Type12Retro
{
    internal readonly struct RetroKitSizing
    {
        internal readonly float Scale;
        internal readonly float DryMass;
        internal readonly float PropellantMass;
        internal readonly float KitMass;
        internal readonly float CostMillions;
        internal readonly float AttitudeLever;

        private RetroKitSizing(float scale)
        {
            Scale = scale;
            DryMass = RetroDescentLaw.DryMass * scale;
            PropellantMass = RetroDescentLaw.PropellantMass * scale;
            KitMass = RetroDescentLaw.KitMass * scale;
            CostMillions = (12000f / 1000000f) * scale;
            AttitudeLever = 1.5f * (float)Math.Pow(scale, 1.0 / 3.0);
        }

        internal static RetroKitSizing ForMass(float baseMass, bool preserveType12)
        {
            if (!FinitePositive(baseMass)) throw new ArgumentOutOfRangeException(nameof(baseMass));
            return FromScale(preserveType12 ? 1f : baseMass / 59000f);
        }

        internal static RetroKitSizing FromScale(float scale)
        {
            if (!FinitePositive(scale) || !FinitePositive(RetroDescentLaw.KitMass * scale))
                throw new ArgumentOutOfRangeException(nameof(scale));
            return new RetroKitSizing(scale);
        }

        private static bool FinitePositive(float value)
        {
            return value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
