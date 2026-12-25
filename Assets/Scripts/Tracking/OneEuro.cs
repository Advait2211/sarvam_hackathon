using UnityEngine;

namespace Kinetik.Tracking
{
    /// <summary>
    /// One Euro filter: smooth when still, responsive when moving fast.
    /// Port of Callout's OneEuro.swift (same maths and defaults).
    /// </summary>
    public struct OneEuro
    {
        public float minCutoff, beta, dCutoff;
        float x, dx;
        bool has;

        public OneEuro(float minCutoff = 1.5f, float beta = 0.6f, float dCutoff = 1f)
        {
            this.minCutoff = minCutoff; this.beta = beta; this.dCutoff = dCutoff;
            x = 0; dx = 0; has = false;
        }

        static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * cutoff);
            return 1f / (1f + tau / dt);
        }

        public void Reset() { has = false; dx = 0; }
        public bool HasValue => has;
        public float Value => x;
        /// <summary>Filtered rate of change (units per second).</summary>
        public float Velocity => dx;

        public float Filter(float value, float dt)
        {
            if (!has || dt <= 0f) { x = value; has = true; return value; }
            float d = (value - x) / dt;
            dx += Alpha(dCutoff, dt) * (d - dx);
            float cutoff = minCutoff + beta * Mathf.Abs(dx);
            x += Alpha(cutoff, dt) * (value - x);
            return x;
        }
    }

    public struct OneEuro2
    {
        OneEuro fx, fy;
        public OneEuro2(float minCutoff, float beta) { fx = new OneEuro(minCutoff, beta); fy = new OneEuro(minCutoff, beta); }
        public void Reset() { fx.Reset(); fy.Reset(); }
        public bool HasValue => fx.HasValue;
        public Vector2 Value => new Vector2(fx.Value, fy.Value);
        public Vector2 Velocity => new Vector2(fx.Velocity, fy.Velocity);
        public Vector2 Filter(Vector2 v, float dt) => new Vector2(fx.Filter(v.x, dt), fy.Filter(v.y, dt));
    }
}
