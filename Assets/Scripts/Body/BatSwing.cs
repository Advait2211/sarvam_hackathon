using System.Collections.Generic;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>One bat stroke, timed at the moment the bat would meet the ball.</summary>
    public struct BatStroke
    {
        /// <summary>Capture time of contact: the lowest point of the hands' downswing.</summary>
        public double t;
        /// <summary>Capture time the stroke started (hands moving fast, not upward).</summary>
        public double startT;
        /// <summary>Peak hand speed in torso lengths per second.</summary>
        public float speed;
        /// <summary>Direction of travel at the peak (view space, x right, y down).</summary>
        public Vector2 dir;
        /// <summary>Where the hands were at contact (view space).</summary>
        public Vector2 pos;
        /// <summary>The hands went on upward fast after contact: a lofted shot.</summary>
        public bool lofted;
        /// <summary>Upward hand speed right after contact, torso lengths per second.</summary>
        public float followUp;
        /// <summary>How contact was found: "lowest-point" or "peak-speed" (for the session log).</summary>
        public string how;
        public int samples;
        /// <summary>"both" when the hands were together on the bat, else the wrist used.</summary>
        public string hands;
        /// <summary>Where the shoulders were (view y) when the stroke ended; contact below it is a real swing.</summary>
        public float shoulderY;
    }

    /// <summary>
    /// Finds bat swings the way a batter makes them: a backlift (hands go up), a fast downswing,
    /// contact near the bottom of the arc, then a follow-through (hands go up again).
    /// Only the downswing is a stroke, and it is timed at its lowest point, which is contact.
    ///
    /// Why: the old swing detector (any fast hand move) caught the backlift as the swing, 100–230 ms
    /// early, and its refractory time then hid the real downswing (2026-11-21 session log, balls 2–5).
    /// Upward movement never starts a stroke here and never blocks one.
    /// </summary>
    public sealed class BatSwing
    {
        /// <summary>A stroke starts on one sample this fast (T/s), not moving upward...</summary>
        public float startFastT = 3.0f;
        /// <summary>...or when it stays this fast for <see cref="startHold"/> seconds.</summary>
        public float startT = 2.4f;
        /// <summary>Round 8: "two fast samples in a row" was 96 ms at 21 poses a second and 67 ms at 30, so it is a time now:
        /// a hair under one tuned step (48 ms), which is two samples at 21/s and three at 30/s.</summary>
        public float startHold = 0.045f;
        /// <summary>Speed is the move over this long (s), whatever the pose rate: the same jitter reads the same at 21 and 30
        /// poses a second (per-sample speed read it 1.45x faster at 30). Slower rates use their own step.</summary>
        public float speedWindow = Ema.TunedDt;
        /// <summary>Both wrists unseen for up to this long (s) does not end a stroke in progress.</summary>
        public float handGap = 0.1f;
        /// <summary>A stroke this soon after the last contact...</summary>
        public float recoveryWithin = 0.9f;
        /// <summary>...that peaks below this share of the last one's peak speed is the recovery, not a swing.</summary>
        public float recoveryShare = 0.75f;
        /// <summary>The stroke has died once speed falls below this (T/s).</summary>
        public float endT = 1.0f;
        /// <summary>Moving up faster than this (T/s) after the low point ends the stroke: the follow-through.</summary>
        public float turnUpT = 0.8f;
        /// <summary>Hands must travel this far (torso lengths) for a stroke, so jitter never swings.</summary>
        public float minPathT = 0.35f;
        public float maxStroke = 0.5f;
        public float refractory = 0.35f;
        /// <summary>Hands closer than this (shoulder widths) hold one bat: use their midpoint.</summary>
        public float gripSW = 0.8f;
        /// <summary>Faster than this is a tracking glitch, not a hand (T/s).</summary>
        public float glitchT = 30f;

        struct S { public double t; public Vector2 p; public Vector2 v; public float speed; }
        struct H { public double t; public Vector2 l, r; public bool lv, rv; }

        const int HistN = 8;
        readonly H[] hist = new H[HistN];
        int histCount, histHead;

        readonly List<S> stroke = new();
        Vector2 prevL, prevR;
        bool prevLv, prevRv;
        double prevT = -1, quietUntil = -10, fastSince = -1, lastContactT = -10, lastHandT = -10;
        float lastPeak;
        bool active, prevFast, havePrevS;
        S prevS;
        float path;
        string hands = "";

        /// <summary>Why the last fast move didn't become a stroke (session log), or null.</summary>
        public string LastReject { get; private set; }
        public bool InStroke => active;

        public void Reset() { prevT = -1; active = false; prevFast = false; havePrevS = false; stroke.Clear(); quietUntil = -10; histCount = 0; lastContactT = -10; fastSince = -1; lastHandT = -10; }

        void Push(double t, Vector2 l, Vector2 r, bool lv, bool rv)
        {
            histHead = (histHead + 1) % HistN;
            hist[histHead] = new H { t = t, l = l, r = r, lv = lv, rv = rv };
            if (histCount < HistN) histCount++;
        }

        /// <summary>The wrist's point <paramref name="back"/> seconds before <paramref name="t"/>, from the two samples around it
        /// (false if either has no wrist). Samples are newest first at index 0 = the one before the current.</summary>
        bool Back(bool left, double t, double back, Vector2 now, out Vector2 p)
        {
            double tRef = t - back;
            p = now;
            double tNewer = t; Vector2 pNewer = now; bool newerOk = true;
            for (int i = 0; i < histCount; i++)
            {
                var h = hist[(histHead - i + HistN) % HistN];
                bool ok = left ? h.lv : h.rv;
                var ph = left ? h.l : h.r;
                // A sample up to 5 ms after the reference still serves as its start (a 21/s step is rarely exactly 48 ms).
                if (h.t <= tRef + 0.005)
                {
                    if (!ok || !newerOk) return false;
                    double span = tNewer - h.t;
                    float u = span > 1e-6 ? (float)((tRef - h.t) / span) : 0f;
                    p = Vector2.Lerp(ph, pNewer, Mathf.Clamp01(u));
                    return true;
                }
                tNewer = h.t; pNewer = ph; newerOk = ok;
            }
            return false;
        }

        static bool Upward(Vector2 v, float speed) => speed > 1e-4f && v.y / speed < -0.3f;

        public BatStroke? Update(double t, Vector2 l, Vector2 r, bool lv, bool rv, float sw, float torso, float shoulderY = float.NaN)
        {
            LastReject = null;
            if (prevT < 0 || t - prevT > 0.25)
            {
                prevL = l; prevR = r; prevLv = lv; prevRv = rv; prevT = t; active = false; prevFast = false; havePrevS = false; stroke.Clear();
                histCount = 0; fastSince = -1; Push(t, l, r, lv, rv);
                return null;
            }
            float dt = (float)(t - prevT);
            if (dt <= 1e-4f) return null;
            torso = Mathf.Max(torso, 1e-4f);

            // One hand point. Both hands on the bat: their midpoint (steady, and a left/right swap
            // glitch cancels out). Hands apart: the faster wrist. Velocity always comes from the same
            // wrists' own previous points, so changing grip never looks like a jump.
            // Round 8: the speed is the move over a fixed ~48 ms (or the sample step when slower), not over one sample.
            double window = System.Math.Max(speedWindow, dt);
            Vector2 backL = l, backR = r;
            bool haveL = lv && prevLv && Back(true, t, window, l, out backL);
            bool haveR = rv && prevRv && Back(false, t, window, r, out backR);
            Vector2 vL = haveL ? (l - backL) / (float)window / torso : Vector2.zero;
            Vector2 vR = haveR ? (r - backR) / (float)window / torso : Vector2.zero;
            Push(t, l, r, lv, rv);
            Vector2 p, v;
            if (haveL && haveR && Vector2.Distance(l, r) < gripSW * sw) { p = (l + r) * 0.5f; v = (vL + vR) * 0.5f; hands = "both"; }
            else if (haveL && (!haveR || vL.sqrMagnitude >= vR.sqrMagnitude)) { p = l; v = vL; hands = "L"; }
            else if (haveR) { p = r; v = vR; hands = "R"; }
            else
            {
                prevL = l; prevR = r; prevLv = lv; prevRv = rv; prevT = t;
                // Both wrists lost: a stroke in progress waits out a short gap (motion blur) instead of dying at once.
                if (active && t - lastHandT <= handGap) return null;
                active = false; havePrevS = false; stroke.Clear();
                return null;
            }
            lastHandT = t;
            prevL = l; prevR = r; prevLv = lv; prevRv = rv; prevT = t;

            float speed = v.magnitude;
            if (speed > glitchT) { active = false; stroke.Clear(); prevFast = false; havePrevS = false; LastReject = "glitch"; return null; }
            bool up = Upward(v, speed);
            var s = new S { t = t, p = p, v = v, speed = speed };

            if (!active)
            {
                bool fast = !up && speed >= startT;
                if (fast) { if (!prevFast) fastSince = t; } else fastSince = -1;
                bool start = t >= quietUntil && !up && (speed >= startFastT || (fast && prevFast && t - fastSince >= startHold - 1e-6));
                prevFast = fast;
                var before = prevS; bool hadBefore = havePrevS;
                prevS = s; havePrevS = true;
                if (!start) return null;
                active = true;
                stroke.Clear();
                path = 0f;
                // The sample before the start is kept too, so a low point on the first fast sample
                // still has a neighbour on each side.
                if (hadBefore) { stroke.Add(before); path = (s.p - before.p).magnitude / torso; }
                stroke.Add(s);
                return null;
            }
            prevS = s; havePrevS = true;

            path += (p - stroke[stroke.Count - 1].p).magnitude / torso;
            stroke.Add(s);
            bool turnedUp = up && speed >= turnUpT;
            bool died = speed < endT;
            bool tooLong = t - stroke[0].t > maxStroke;
            if (!turnedUp && !died && !tooLong) return null;

            active = false;
            prevFast = false;
            if (path < minPathT) { LastReject = $"short ({path:F2} T)"; return null; }
            var result = Contact(turnedUp ? speed : 0f);
            result.shoulderY = shoulderY;
            // Round 8 (2026-11-29 log: second strokes ~0.5 s after the swing were recoveries): contact above the shoulders
            // is not a swing, and a stroke just after the last that is slower than it is the recovery.
            if (!float.IsNaN(shoulderY) && result.pos.y < shoulderY) { LastReject = "high"; return null; }
            if (result.t - lastContactT < recoveryWithin && result.speed < recoveryShare * lastPeak) { LastReject = "recovery"; return null; }
            quietUntil = result.t + refractory;
            lastContactT = result.t; lastPeak = result.speed;
            return result;
        }

        BatStroke Contact(float followUp)
        {
            // The low point (largest y: view y points down), refined between its neighbours.
            int lo = 0, peak = 0;
            for (int i = 1; i < stroke.Count; i++)
            {
                if (stroke[i].p.y > stroke[lo].p.y) lo = i;
                if (stroke[i].speed > stroke[peak].speed) peak = i;
            }
            double t;
            string how;
            if (lo > 0 && lo < stroke.Count - 1)
            {
                t = Vertex(stroke[lo - 1], stroke[lo], stroke[lo + 1]);
                how = "lowest-point";
            }
            else
            {
                // A flat stroke (a pull or a cut) has no low point: contact comes just after the hands' peak speed.
                t = stroke[peak].t + 0.04;
                how = "peak-speed";
            }
            var pk = stroke[peak];
            return new BatStroke
            {
                t = t, startT = stroke[0].t, speed = pk.speed, dir = pk.speed > 1e-4f ? pk.v / pk.speed : Vector2.zero,
                pos = stroke[lo].p, followUp = followUp, lofted = followUp >= 0.45f * pk.speed && followUp >= 2.2f,
                how = how, samples = stroke.Count, hands = hands,
            };
        }

        /// <summary>Time of the parabola's vertex through three (t, y) samples, kept between the outer two.</summary>
        static double Vertex(S a, S b, S c)
        {
            double t0 = a.t, t1 = b.t, t2 = c.t;
            double y0 = a.p.y, y1 = b.p.y, y2 = c.p.y;
            double d = (t0 - t1) * (t0 - t2) * (t1 - t2);
            if (System.Math.Abs(d) < 1e-12) return t1;
            double A = (t2 * (y1 - y0) + t1 * (y0 - y2) + t0 * (y2 - y1)) / d;
            double B = (t2 * t2 * (y0 - y1) + t1 * t1 * (y2 - y0) + t0 * t0 * (y1 - y2)) / d;
            if (A >= 0) return t1; // not a peak in y
            double tv = -B / (2 * A);
            return System.Math.Max(t0, System.Math.Min(t2, tv));
        }
    }
}
