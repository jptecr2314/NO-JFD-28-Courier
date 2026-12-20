using System;

namespace Japensou.NuclearOption.Type12Retro
{
    internal struct RetroTouchdownSample
    {
        internal bool Supported, Water;
        internal float Height, NormalY, VerticalSpeed, HorizontalSpeed;
        internal float UprightDot, AngularSpeed, Age;
    }

    // A fresh support probe plus slow, upright motion can confirm native
    // suspension support even when Unity does not issue collision callbacks.
    internal static class RetroTouchdownPolicy
    {
        private const float ConfirmSeconds = 0.06f;
        private const float MaxStepSeconds = 0.05f;
        private const float TimeTolerance = 0.000001f;

        internal static bool Step(ref float settled, RetroTouchdownSample s, float dt)
        {
            if (!Finite(dt) || dt <= 0f || !s.Supported || s.Water ||
                !Finite(s.Height) || !Finite(s.NormalY) ||
                !Finite(s.VerticalSpeed) || !Finite(s.HorizontalSpeed) ||
                !Finite(s.UprightDot) || !Finite(s.AngularSpeed) || !Finite(s.Age) ||
                s.Height < -0.25f || s.Height > 0.20f || s.NormalY < 0.65f ||
                s.UprightDot < 0.90f || Math.Abs(s.VerticalSpeed) > 2f ||
                s.HorizontalSpeed < 0f || s.HorizontalSpeed > 4f ||
                Math.Abs(s.AngularSpeed) > 0.5f || s.Age < RetroDescentLaw.SeparationDelay)
            {
                settled = 0f;
                return false;
            }

            if (!Finite(settled) || settled < 0f) settled = 0f;
            // A delayed frame supplies at most 50 ms of evidence; a single
            // sample can never stand in for the entire confirmation period.
            settled = Math.Min(ConfirmSeconds, settled + Math.Min(dt, MaxStepSeconds));
            return settled + TimeTolerance >= ConfirmSeconds;
        }

        private static bool Finite(float value)
        { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
