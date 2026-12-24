using System;

namespace Japensou.NuclearOption.Type12Retro
{
    // Cosmetic response only. Never changes the descent controller or fuel.
    internal struct RetroEffectSample
    {
        internal float Power, Emission, Speed, Lifetime, Width, Sound;
    }
    internal static class RetroEffectEnvelope
    {
        internal static RetroEffectSample Sample(float acceleration,bool main)
        {
            if(float.IsNaN(acceleration)||float.IsInfinity(acceleration)||acceleration<=0.2f)
                return new RetroEffectSample();
            float p=Math.Min(1f,acceleration/(main?RetroDescentLaw.MaxAcceleration:20f));
            float root=(float)Math.Sqrt(p);
            return new RetroEffectSample {
                // Heavy-load braking needs a substantial plume even when the
                // main motor is only supporting weight. Side jets carry much
                // of the horizontal braking, not just small attitude nudges.
                Power=p,Emission=(main?3f:2.4f)*root,
                Speed=1.6f*(0.25f+0.75f*root),
                Lifetime=(main?1.25f:1f)*(0.45f+0.55f*root),
                Width=(main?0.9f:0.8f)*(0.45f+0.55f*root),
                Sound=p*(main?1f:0.3f)
            };
        }
    }
}
