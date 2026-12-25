// Part of Body: a 10 s history of the upper-body joints (round 10, built for Freeze; Jump Rope and Dodge reuse it).
using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>
    /// The last 10 s of eight joints (shoulders, elbows, wrists, hips), one entry per camera frame, in a ring that never allocates after
    /// construction. <see cref="BodySample"/> only keeps the wrists and the body centres; games that judge how much the whole body moves
    /// need the rest. Entries carry the camera's capture time, and a per-joint "seen" flag: seen means the pose really saw the joint in
    /// that frame (<c>SeenAt(j) == Time</c>), not <c>Visible</c>, which keeps a lost joint for 0.3 s at its last position.
    /// Positions are the tracker's smoothed view-space points; shoulder width and torso length are stored per entry for speeds in SW/s.
    /// </summary>
    public sealed class JointHistory
    {
        public const float Seconds = 10f;
        public const int MaxSlots = 32;

        /// <summary>Freeze's eight: shoulders, elbows, wrists, hips (the default set).</summary>
        public static readonly J[] Upper8 = { J.LShoulder, J.RShoulder, J.LElbow, J.RElbow, J.LWrist, J.RWrist, J.LHip, J.RHip };
        /// <summary>Dodge's seventeen: nose, ears, shoulders, elbows, wrists, index fingers, hips, knees, ankles.</summary>
        public static readonly J[] Body17 =
        {
            J.Nose, J.LEar, J.REar, J.LShoulder, J.RShoulder, J.LElbow, J.RElbow, J.LWrist, J.RWrist, J.LIndex, J.RIndex,
            J.LHip, J.RHip, J.LKnee, J.RKnee, J.LAnkle, J.RAnkle,
        };

        /// <summary>Slot order: the joint each slot holds (what was passed to the constructor).</summary>
        public readonly J[] Joints;
        /// <summary>How many joints each entry holds.</summary>
        public int Slots => Joints.Length;

        /// <summary>The slot of a joint, or -1 when this history doesn't keep it.</summary>
        public int SlotOf(J j)
        {
            for (int i = 0; i < Joints.Length; i++) if (Joints[i] == j) return i;
            return -1;
        }

        readonly int cap;
        readonly double[] times;
        readonly Vector2[] pts;
        readonly int[] seen, stable;
        readonly double[] since;
        bool lastGap;
        readonly float[] sws, torsos;
        int head, count;
        BodyTracker attached;

        /// <summary>Freeze's eight joints (<see cref="Upper8"/>).</summary>
        public static JointHistory Upper(int capacity = 600) => new JointHistory(Upper8, capacity);

        /// <summary>Dodge's seventeen joints (<see cref="Body17"/>).</summary>
        public static JointHistory Body(int capacity = 600) => new JointHistory(Body17, capacity);

        /// <param name="joints">Which joints each entry holds, in slot order (1 to <see cref="MaxSlots"/>, no repeats).</param>
        /// <param name="capacity">Entries kept at most (600 holds 10 s at 60 camera frames a second).</param>
        public JointHistory(J[] joints, int capacity = 600)
        {
            if (joints == null || joints.Length == 0 || joints.Length > MaxSlots) throw new System.ArgumentException("1 to " + MaxSlots + " joints");
            Joints = (J[])joints.Clone();
            cap = Mathf.Max(2, capacity);
            times = new double[cap]; pts = new Vector2[cap * Joints.Length]; seen = new int[cap]; stable = new int[cap]; since = new double[Joints.Length]; System.Array.Fill(since, double.NaN); sws = new float[cap]; torsos = new float[cap];
        }

        /// <summary>The default: Freeze's eight joints.</summary>
        public JointHistory(int capacity = 600) : this(Upper8, capacity) { }

        public int Count => count;
        public int Capacity => cap;
        public double Oldest => count > 0 ? times[Phys(0)] : double.NaN;
        public double Newest => count > 0 ? times[Phys(count - 1)] : double.NaN;

        /// <summary>
        /// A joint just seen again after being lost (or after a gap in the frames) counts as seen only after this long (seconds), because the
        /// tracker's filter glides it to its new place on frames that are marked seen. 0 (default) = off. Freeze sets 0.2.
        /// </summary>
        public float SettleSeconds;
        /// <summary>Frames further apart than this (a tracking drop-out) are never interpolated as seen.</summary>
        public const double MaxGap = 0.25;

        public void Clear() { head = 0; count = 0; System.Array.Fill(since, double.NaN); }

        /// <summary>Starts recording every camera frame of <paramref name="b"/> (call <see cref="Detach"/> when the game ends).</summary>
        public void Attach(BodyTracker b)
        {
            Detach();
            attached = b;
            Clear();
            b.Updated += Record;
        }

        public void Detach()
        {
            if (attached != null) attached.Updated -= Record;
            attached = null;
        }

        /// <summary>One entry from the tracker's current frame (what <see cref="Attach"/> subscribes).</summary>
        public void Record(BodyTracker b)
        {
            int w = Begin(b.Time, b.SW, b.T);
            if (w < 0) return;
            int mask = 0, n = Joints.Length;
            for (int s = 0; s < n; s++)
            {
                var j = Joints[s];
                pts[w * n + s] = b.pos[(int)j];
                if (b.SeenAt(j) == b.Time) mask |= 1 << s;
            }
            Finish(w, mask, b.Time);
        }

        /// <summary>One entry made by hand (tests, replays). <paramref name="p"/> has <see cref="Slots"/> points; bit s of <paramref name="seenMask"/> = slot s was seen.</summary>
        public void Push(double t, float sw, float torso, Vector2[] p, int seenMask)
        {
            int w = Begin(t, sw, torso);
            if (w < 0) return;
            int n = Joints.Length;
            for (int s = 0; s < n; s++) pts[w * n + s] = p[s];
            Finish(w, seenMask, t);
        }

        // Records the raw seen flags and the "stable" ones (seen, and for at least SettleSeconds without a loss or a gap before).
        void Finish(int w, int mask, double t)
        {
            seen[w] = mask;
            int st = 0;
            for (int s = 0; s < Joints.Length; s++)
            {
                if ((mask >> s & 1) == 0) { since[s] = double.NaN; continue; }
                if (double.IsNaN(since[s]) || lastGap) since[s] = t;
                if (t - since[s] >= SettleSeconds - 1e-9) st |= 1 << s;
            }
            stable[w] = st;
        }

        // The ring slot for a new entry, or -1 for a repeated time. A clock that jumped back by more than a second (a new recording) starts over.
        int Begin(double t, float sw, float torso)
        {
            if (count > 0)
            {
                double newest = times[Phys(count - 1)];
                if (t <= newest) { if (t < newest - 1.0) Clear(); else return -1; }
            }
            lastGap = count > 0 && t - times[Phys(count - 1)] > MaxGap;
            int w = head;
            head = (head + 1) % cap;
            if (count < cap) count++;
            times[w] = t; sws[w] = sw; torsos[w] = torso;
            while (count > 1 && t - times[Phys(0)] > Seconds) count--;
            return w;
        }

        int Phys(int i) => (head - count + i + cap) % cap;

        // ------------------------------------------------------------------ reading (i = 0 is the oldest entry, Count - 1 the newest)
        public double TimeAt(int i) => times[Phys(i)];
        public Vector2 PosAt(int i, int slot) => pts[Phys(i) * Joints.Length + slot];
        public bool SeenAt(int i, int slot) => (seen[Phys(i)] >> slot & 1) != 0;
        /// <summary>Seen, and settled (see <see cref="SettleSeconds"/>): what <see cref="Sample"/> reports as seen.</summary>
        public bool StableAt(int i, int slot) => (stable[Phys(i)] >> slot & 1) != 0;
        public float SwAt(int i) => sws[Phys(i)];
        public float TorsoAt(int i) => torsos[Phys(i)];

        /// <summary>The newest entry at or before <paramref name="t"/>, or -1 when t is before the oldest one.</summary>
        public int IndexAtOrBefore(double t)
        {
            int lo = 0, hi = count - 1, best = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (times[Phys(mid)] <= t) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return best;
        }

        /// <summary>
        /// A joint's position at any camera time inside the history, interpolated between the two entries around it. <paramref name="seen"/>
        /// is true only when both of them saw the joint. False (nothing written) outside the recorded span: it never extrapolates.
        /// </summary>
        public bool Sample(int slot, double t, out Vector2 pos, out bool seen)
        {
            pos = default; seen = false;
            int i = IndexAtOrBefore(t);
            if (i < 0 || t > Newest) return false;
            if (i == count - 1 || times[Phys(i)] == t)
            {
                pos = PosAt(i, slot); seen = StableAt(i, slot);
                return true;
            }
            double t0 = times[Phys(i)], t1 = times[Phys(i + 1)];
            float u = (float)((t - t0) / (t1 - t0));
            pos = Vector2.Lerp(PosAt(i, slot), PosAt(i + 1, slot), u);
            seen = StableAt(i, slot) && StableAt(i + 1, slot) && t1 - t0 <= MaxGap;
            return true;
        }

        /// <summary>Shoulder width (view units) at a camera time, interpolated; NaN outside the history.</summary>
        public float SwAtTime(double t)
        {
            int i = IndexAtOrBefore(t);
            if (i < 0 || t > Newest) return float.NaN;
            if (i == count - 1 || times[Phys(i)] == t) return SwAt(i);
            double t0 = times[Phys(i)], t1 = times[Phys(i + 1)];
            return Mathf.Lerp(SwAt(i), SwAt(i + 1), (float)((t - t0) / (t1 - t0)));
        }
    }
}
