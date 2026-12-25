using System.Collections.Generic;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>One overarm delivery, read from the camera.</summary>
    public struct BowlRelease
    {
        /// <summary>Capture time of the release: the top of the arm's arc.</summary>
        public double t;
        /// <summary>The wrist's top speed around the release, torso lengths per second (sets the pace).</summary>
        public float speed;
        /// <summary>
        /// The wrist at the release, sideways from the bowling arm's shoulder, in shoulder widths
        /// (view space: + is screen right, which is your own right).
        /// </summary>
        public float side;
        /// <summary>Where the release happened (view space).</summary>
        public Vector2 pos;
        /// <summary>True when it was the left arm.</summary>
        public bool left;
        /// <summary>How far the wrist dropped after the top (torso lengths), and how many camera samples covered the arc.</summary>
        public float drop;
        public int samples;
    }

    /// <summary>
    /// Bowling (round 5): an overarm action seen from the front. The bowling wrist goes over your
    /// head and comes down fast in front of you. The release is the top of that arc, timed between
    /// camera frames with a parabola through the three highest samples (like <see cref="BatSwing"/>
    /// times a bat at the bottom of its arc); the pace is the wrist's top speed.
    ///
    /// It only runs while a game turns it on (<see cref="enabled"/>), so a raised menu hand never bowls.
    /// The arm's way up can be hidden behind you, so only the top and the way down are required.
    /// </summary>
    public sealed class BowlAction
    {
        public bool enabled;
        /// <summary>The top of the arc is at least this far above the nose (torso lengths).</summary>
        public float aboveNoseT = 0.1f;
        /// <summary>After the top the wrist drops at least this far (torso lengths)...</summary>
        public float dropT = 0.7f;
        /// <summary>...within this long (s), and moves at least this fast somewhere in the action (torso lengths/s).</summary>
        public float dropWithin = 0.45f, minSpeedT = 3.5f;
        /// <summary>The wrist can go unseen right after the top (motion blur): then the first seen sample up to this much later
        /// (s, past <see cref="dropWithin"/>) still counts for the drop. 2026-11-29: two deliveries were lost to that.</summary>
        public float blurExtra = 0.35f;
        /// <summary>Samples this close to the highest (torso lengths) belong to the top: a held arm is released when it leaves.</summary>
        public float plateauT = 0.02f;
        /// <summary>One delivery at a time.</summary>
        public float refractory = 0.8f;
        /// <summary>Why the last arc over the head wasn't a delivery (session log), or null.</summary>
        public string LastReject { get; private set; }

        struct S { public double t; public Vector2 p; public bool vis; }
        readonly List<S> l = new(), r = new();
        double lastFire = -10;
        double lastRejectApex = -10;

        public void Reset() { l.Clear(); r.Clear(); lastFire = -10; lastRejectApex = -10; }

        /// <summary>Feed one pose (raw wrists, view space). Returns a delivery the moment one is complete.</summary>
        public BowlRelease? Update(double t, Vector2 lw, Vector2 rw, bool lv, bool rv, Vector2 nose,
            Vector2 lShoulder, Vector2 rShoulder, float torso, float sw)
        {
            LastReject = null;
            if (!enabled) { if (l.Count > 0) { l.Clear(); r.Clear(); } return null; }
            Add(l, t, lw, lv);
            Add(r, t, rw, rv);
            if (t - lastFire < refractory) return null;
            float T = Mathf.Max(torso, 1e-3f), SW = Mathf.Max(sw, 1e-3f);
            var a = Check(l, nose, lShoulder, T, SW, true);
            var b = Check(r, nose, rShoulder, T, SW, false);
            BowlRelease? pick = a.HasValue && b.HasValue ? (a.Value.speed >= b.Value.speed ? a : b) : a ?? b;
            if (pick.HasValue)
            {
                lastFire = t;
                l.Clear(); r.Clear();
            }
            return pick;
        }

        static void Add(List<S> list, double t, Vector2 p, bool vis)
        {
            if (list.Count > 0 && t <= list[list.Count - 1].t) list.Clear(); // time went backwards (a replay, a reset)
            list.Add(new S { t = t, p = p, vis = vis });
            while (list.Count > 0 && t - list[0].t > 1.2) list.RemoveAt(0);
        }

        BowlRelease? Check(List<S> h, Vector2 nose, Vector2 shoulder, float T, float SW, bool left)
        {
            // The highest seen sample with a seen sample on each side of it: the top of the arc.
            int top = -1;
            for (int i = 1; i < h.Count - 1; i++)
            {
                if (!h[i].vis) continue;
                if (top < 0 || h[i].p.y < h[top].p.y) top = i;
            }
            if (top < 0) return null;
            // A held arm: the release is when it leaves the top, so take the latest sample of the plateau (within 0.02 T of the highest).
            float plateauY = h[top].p.y + plateauT * T;
            // A sample at exactly the same place is the tracker holding a wrist it lost (it repeats the last value), not a hand held up.
            while (top + 2 < h.Count && h[top + 1].vis && h[top + 1].p.y <= plateauY && h[top + 1].p != h[top].p) top++;
            var apex = h[top];
            if (apex.p.y > nose.y - aboveNoseT * T) return null; // never got over the head

            // It has to come down: far enough, soon enough.
            int down = -1;
            bool blurGap = false, sawUnseen = false, gapped = false;
            float dropIn = 0f;   // the biggest drop seen inside the window (for the reject message)
            for (int i = top + 1; i < h.Count; i++)
            {
                double since = h[i].t - apex.t;
                if (!h[i].vis && since <= dropWithin) blurGap = true;
                if (since > dropWithin + (blurGap ? blurExtra : 0f)) break;
                if (!h[i].vis) { sawUnseen = true; continue; }
                float dropI = (h[i].p.y - apex.p.y) / T;
                if (since <= dropWithin) dropIn = Mathf.Max(dropIn, dropI);
                if (dropI >= dropT) { down = i; gapped = sawUnseen; break; }
                if (sawUnseen) break;   // the first sample seen after a blur gap decides: it is the only one that counts
            }
            if (down < 0)
            {
                // Still on its way down (or waiting out a blur gap), or a hand held up / lowered slowly: say so once
                // (the session log explains misses), with the drop inside the window, not wherever the hand is now.
                double wait = dropWithin + (blurGap ? blurExtra : 0f);
                if (h[h.Count - 1].t - apex.t > wait && lastRejectApex != apex.t)
                {
                    lastRejectApex = apex.t;
                    LastReject = $"too slow over the top (dropped {dropIn:F2} T in {dropWithin:F2} s)";
                }
                return null;
            }

            // Top speed from a little before the top to the drop.
            float speed = 0f;
            int n = 0;
            for (int i = 1; i < h.Count && i <= down; i++)
            {
                if (h[i].t < apex.t - 0.25) continue;
                if (!h[i].vis || !h[i - 1].vis) continue;
                float dt = (float)(h[i].t - h[i - 1].t);
                if (dt <= 1e-4f) continue;
                speed = Mathf.Max(speed, (h[i].p - h[i - 1].p).magnitude / dt / T);
                n++;
            }
            // Across a blur gap the way down wasn't seen: the drop over the time to the first seen sample is a floor for the pace.
            if (gapped) speed = Mathf.Max(speed, (h[down].p.y - apex.p.y) / T / Mathf.Max((float)(h[down].t - apex.t), 1e-3f));
            if (speed < minSpeedT)
            {
                if (lastRejectApex != apex.t) { lastRejectApex = apex.t; LastReject = $"too slow ({speed:F1} T/s, needs {minSpeedT:F1})"; }
                return null;
            }

            // Time the top between frames: the vertex of the parabola through the top and its neighbours.
            var p0 = h[top - 1]; var p2 = h[top + 1];
            double tTop = apex.t;
            Vector2 pos = apex.p;
            if (p0.vis && p2.vis)
            {
                double t0 = p0.t - apex.t, t2 = p2.t - apex.t;
                float y0 = p0.p.y - apex.p.y, y2 = p2.p.y - apex.p.y;
                // y = a t² + b t through (t0, y0), (0, 0), (t2, y2).
                double den = t0 * t2 * (t0 - t2);
                if (System.Math.Abs(den) > 1e-9)
                {
                    double qa = (y0 * t2 - y2 * t0) / den;
                    double qb = (y2 * t0 * t0 - y0 * t2 * t2) / den;
                    if (qa > 1e-9)
                    {
                        double tv = System.Math.Max(t0, System.Math.Min(t2, -qb / (2 * qa)));
                        tTop = apex.t + tv;
                        float u = tv < 0 ? (float)(tv / t0) : (float)(tv / t2);
                        pos = Vector2.Lerp(apex.p, tv < 0 ? p0.p : p2.p, u);
                    }
                }
            }
            return new BowlRelease
            {
                t = tTop, speed = speed, side = (pos.x - shoulder.x) / SW, pos = pos, left = left,
                drop = (h[down].p.y - apex.p.y) / T, samples = n,
            };
        }
    }
}
