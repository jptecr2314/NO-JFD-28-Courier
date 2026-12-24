using System;

namespace Japensou.NuclearOption.Type12Retro
{
    internal static class RetroGuidancePolicy
    {
        internal const float MaximumSeconds = 480f;

        // Same position/velocity feedback in prediction and live flight.
        // Keep the vertical braking allocation; steer with the remaining thrust.
        internal static void Guide(float dx, float dz, float vx, float vz, float height,
            ref float ax, ref float ay, ref float az)
        {
            float distance = (float)Math.Sqrt((double)dx * dx + (double)dz * dz);
            // Do not force lateral speed to zero solely because the vehicle is
            // low: that strands it short of the planned clearing. Position
            // feedback itself brings both error and speed to zero.
            // ...but never arrive at the ground still travelling: the horizontal speed is also capped by the height left
            // (Courier 0.1.9 test: a light fuel container reached 12 m at 29 m/s and was destroyed). The predictor runs
            // this same policy, so a target that cannot be reached this way is rejected before release.
            float speed = Math.Min(Math.Min(38f, distance / 1.5f), 3f + .5f * Math.Max(0f, height));
            float tx = distance > .001f ? dx / distance * speed : 0f;
            float tz = distance > .001f ? dz / distance * speed : 0f;
            ax = (tx - vx) / .45f; az = (tz - vz) / .45f;
            float available = Math.Min(22f, (float)Math.Sqrt(Math.Max(0f, 32f * 32f - ay * ay)));
            float demand = (float)Math.Sqrt((double)ax * ax + (double)az * az);
            if (demand > available && demand > 0f) { ax *= available / demand; az *= available / demand; }
        }
    }
}
