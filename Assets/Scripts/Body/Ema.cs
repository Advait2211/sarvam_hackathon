using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>
    /// Smoothing that doesn't depend on the pose rate. The detectors were tuned at ~21 poses a second
    /// (samples ~48 ms apart) with a fixed blend per sample; at ~30 a second the same factor would smooth
    /// less per second. <see cref="Rate"/> turns a per-sample factor into the one for the real time step,
    /// and at exactly 48 ms it gives back the original factor.
    /// </summary>
    public static class Ema
    {
        /// <summary>The step the per-sample factors were tuned at.</summary>
        public const float TunedDt = 0.048f;

        /// <summary>The blend for a sample <paramref name="dt"/> seconds after the last (clamped to 0..0.2 s):
        /// 1 - (1 - a)^(dt / 0.048). A step of 0 or less (unknown) counts as the tuned step.</summary>
        public static float Rate(float a, float dt)
        {
            if (dt <= 0f) return a;
            dt = Mathf.Min(dt, 0.2f);
            return 1f - Mathf.Pow(1f - a, dt / TunedDt);
        }

        /// <summary>The decay multiplier for a per-sample factor (e.g. 0.5 = halve each sample): m^(dt / 0.048).</summary>
        public static float Decay(float m, float dt) => dt <= 0f ? m : Mathf.Pow(m, Mathf.Min(dt, 0.2f) / TunedDt);
    }
}
