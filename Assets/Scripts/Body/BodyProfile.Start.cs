// Part of BodyProfile: the start rules (round 7). Hands-down seen first, a 1.0 s hands-up hold, and a rolling
// quiet measurement taken while the set-up check is green and the wrists are low, so raising the hands cannot spoil it.
using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>What <see cref="BodyProfile.TakeMeasurement"/> hands back, with the facts the session log needs.</summary>
    public struct StartMeasure
    {
        public BodyProfile.Measure m;
        /// <summary>"steady" (a window within the spread limit), "loose" (the median of what was seen) or "none".</summary>
        public string source;
        public float ageMs, spreadSW, spreadTorso;
        public int n;
        public bool Valid => m.valid;
    }

    public sealed partial class BodyProfile
    {
        /// <summary>The quiet window: this many seconds of still body, all green, wrists low.</summary>
        public const float QuietSeconds = 1.0f;
        /// <summary>A steady window older than this is dropped (2026-11-29: one 12 s old sized a round); with no fresh one after this long green with the hands down, raising is allowed anyway ("loose").</summary>
        public const float SteadyMaxAge = 3f, LooseAfterSeconds = 4f, LooseWindowSeconds = 1f, HandsOutSeconds = 0.4f;

        readonly Sample[] qring = new Sample[192], qwork = new Sample[192];
        int qHead, qCount;
        bool startActive, handsDownSeen;
        double lowSince = -1, quietSince = double.NaN, qLastT = -1, lastFeedT = -1, steadyT, steadyCam, feedCam;
        float qSpeedT;
        Vector2 qLastSh, qLastHip;
        Measure steady; float steadySpreadSW, steadySpreadTorso; int steadyN;
        // Frames with the hands down and every check green (the last second of them), for a "loose" measurement.
        readonly Sample[] lowRing = new Sample[96];
        int lowHead, lowCount;
        Sample lastLow; bool hasLastLow;
        bool raiseAllowed;
        double downGreenSince = -1, raisedOutSince = -1, holdStartT = -1;

        /// <summary>
        /// Camera (capture) time at which the newest steady quiet window ended (it covers the <see cref="QuietSeconds"/> before it), or -1 when Get Ready
        /// has none. Freeze measures its noise floor over that second in the joint history.
        /// </summary>
        public double SteadyEnd => steady.valid ? steadyCam : -1.0;

        /// <summary>A fresh quiet window exists (or the player fidgeted for 4 s): only now is "Raise both hands" shown.</summary>
        public bool RaiseAllowed => raiseAllowed;
        /// <summary>How far the quiet window has got (0 to 1), for the "hold still" bar.</summary>
        public float StillProgress01 => raiseAllowed ? 1f : double.IsNaN(quietSince) ? 0f : Mathf.Clamp01((float)((lastFeedT - quietSince) / QuietSeconds));
        /// <summary>Hands up (elbows above the shoulders) with a wrist out of view for 0.4 s while everything is green.</summary>
        public bool HandsOut => raisedOutSince >= 0 && lastFeedT - raisedOutSince >= HandsOutSeconds;

        /// <summary>Both wrists were seen below the shoulders for at least 0.2 s; only then does the hands-up hold count.</summary>
        public bool HandsDownSeen => handsDownSeen;
        /// <summary>How far the 1.0 s hands-up hold has got (0 until the hands have been seen down).</summary>
        public float HoldProgress01 => handsDownSeen ? handsHold.Progress : 0f;
        public bool HandsUpDone => HandsUp;

        /// <summary>Forget the quiet window and the hands rule (a new Get Ready; <see cref="BeginGetReady"/> calls it).</summary>
        public void BeginStart()
        {
            startActive = true; qHead = qCount = 0; quietSince = double.NaN; qLastT = -1; qSpeedT = 0;
            steady = default; steadyN = 0; steadyT = 0; steadyCam = 0; steadySpreadSW = steadySpreadTorso = 0;
            lowHead = lowCount = 0; hasLastLow = false; raiseAllowed = false;
            downGreenSince = raisedOutSince = holdStartT = -1;
        }

        public void EndStart() { startActive = false; }

        /// <summary>
        /// Both wrists below the shoulders. A wrist out of view counts only when its elbow is seen below the shoulders.
        /// </summary>
        public static bool HandsLow(in SetupView v)
        {
            float y = v.shoulderMid.y;
            bool l = v.lWristV ? v.lWrist.y > y : v.lElbowV && v.lElbow.y > y;
            bool r = v.rWristV ? v.rWrist.y > y : v.rElbowV && v.rElbow.y > y;
            return l && r;
        }

        /// <summary>The shared hands rule: down for 0.2 s first, then up for 1.0 s (0.15 s dropouts forgiven).</summary>
        void StepHands(double t, bool low, bool up)
        {
            if (low)
            {
                if (lowSince < 0) lowSince = t;
                if (t - lowSince >= HandsDownSeconds) handsDownSeen = true;
            }
            else lowSince = -1;
            handsOn = up && handsDownSeen;
            if (handsHold.Update(t, handsOn)) HandsUp = true;
        }

        /// <summary>
        /// One frame of the start rules, from a <see cref="SetupView"/> (any player's tracker). <paramref name="allGreen"/> is
        /// the set-up check's answer for this frame. Does nothing before <see cref="BeginGetReady"/>.
        /// </summary>
        public void Feed(double t, in SetupView v, bool allGreen, double cameraTime = double.NaN)
        {
            if (!startActive) return;
            lastFeedT = t;
            feedCam = double.IsNaN(cameraTime) ? t : cameraTime;
            bool low = HandsLow(v);
            float T = Mathf.Max(v.t, 1e-3f);
            bool up = v.lWristV && v.rWristV && v.noseV
                      && v.lWrist.y < v.nose.y - HandsAboveT * T && v.rWrist.y < v.nose.y - HandsAboveT * T;
            StepHands(t, low, up);
            if (handsOn) AddHandArm(v);

            if (handsHold.Progress > 0f) { if (holdStartT < 0) holdStartT = t; } else holdStartT = -1;
            // A steady window that has gone stale is dropped, unless a hands-up hold is under way (it ages while the hands are up).
            if (steady.valid && t - steadyT > SteadyMaxAge && handsHold.Progress <= 0f) { steady = default; steadyN = 0; }

            float shY = v.shoulderMid.y;
            bool outNow = allGreen && handsDownSeen && v.lElbowV && v.rElbowV && v.lElbow.y < shY && v.rElbow.y < shY && (!v.lWristV || !v.rWristV);
            if (!outNow) raisedOutSince = -1; else if (raisedOutSince < 0) raisedOutSince = t;

            if (v.present && low && v.ShouldersV)
            {
                lastLow = MakeSample(t, v); hasLastLow = true;
                if (allGreen)
                {
                    lowRing[lowHead] = lastLow; lowHead = (lowHead + 1) % lowRing.Length;
                    if (lowCount < lowRing.Length) lowCount++;
                    while (lowCount > 1 && t - lowRing[(lowHead - lowCount + lowRing.Length) % lowRing.Length].t > LooseWindowSeconds) lowCount--;
                }
            }
            if (allGreen && low && handsDownSeen) { if (downGreenSince < 0) downGreenSince = t; } else downGreenSince = -1;

            QuietStep(t, v, allGreen, low, T);

            if (!raiseAllowed && allGreen && handsDownSeen)
            {
                if (steady.valid && t - steadyT <= SteadyMaxAge) raiseAllowed = true;
                else if (downGreenSince >= 0 && t - downGreenSince >= LooseAfterSeconds && lowCount >= 3) raiseAllowed = true;
            }
        }

        static Sample MakeSample(double t, in SetupView v)
        {
            bool hips = v.HipsV;
            return new Sample
            {
                t = t, sw = v.rawSW, torso = hips ? Vector2.Distance(v.shoulderMid, v.hipMid) : v.rawSW * BodyTracker.TorsoPerShoulder,
                shoulderY = v.shoulderMid.y, hipY = hips ? v.hipMid.y : float.NaN, noseY = v.nose.y, centerX = v.LaneX, hips = hips, floorY = v.footV ? v.footY : float.NaN,
            };
        }

        void QuietStep(double t, in SetupView v, bool allGreen, bool low, float T)
        {
            bool gap = qLastT < 0 || t - qLastT > 0.4;
            if (!gap && t > qLastT)
            {
                float dt = (float)(t - qLastT);
                float s = (v.shoulderMid - qLastSh).magnitude / dt / T;
                if (v.HipsV) s = Mathf.Max(s, (v.hipMid - qLastHip).magnitude / dt / T);
                qSpeedT = Mathf.Lerp(qSpeedT, s, dt > 0.2f ? 1f : 0.5f);
            }
            qLastT = t; qLastSh = v.shoulderMid; qLastHip = v.hipMid;

            bool quiet = v.present && allGreen && low && !gap && qSpeedT <= StillSpeedT;
            if (!quiet) { quietSince = double.NaN; return; }
            if (double.IsNaN(quietSince)) quietSince = t;
            qring[qHead] = MakeSample(t, v);
            qHead = (qHead + 1) % qring.Length;
            if (qCount < qring.Length) qCount++;
            while (qCount > 1 && t - qring[(qHead - qCount + qring.Length) % qring.Length].t > QuietSeconds + 0.05) qCount--;

            if (t - quietSince < QuietSeconds - 0.05) return;
            int n = CopyWindow(quietSince);
            if (n < MinSamples) return;
            float spSW = SpreadOf(n, false), spT = SpreadOf(n, true);
            if (spSW > MaxSpread || spT > MaxSpread) return;
            steady = MedianNoAlloc(n, t, true); steadyT = t; steadyCam = feedCam; steadyN = n; steadySpreadSW = spSW; steadySpreadTorso = spT;
        }

        /// <summary>
        /// The measurement for the round: the newest steady window while it is at most 3 s old (or at most 3 s older than the
        /// hands-up hold's start: it aged while the hands were up); otherwise the median of the last second of hands-down
        /// frames, marked "loose". Invalid when no hands-down green frame was ever seen.
        /// </summary>
        public StartMeasure TakeMeasurement()
        {
            StartMeasure r = default;
            double holdStart = holdStartT >= 0 ? holdStartT : lastFeedT;
            if (steady.valid && (lastFeedT - steadyT <= SteadyMaxAge || steadyT >= holdStart - SteadyMaxAge))
            {
                r.m = steady; r.source = "steady"; r.ageMs = (float)((lastFeedT - steadyT) * 1000.0);
                r.spreadSW = steadySpreadSW; r.spreadTorso = steadySpreadTorso; r.n = steadyN;
            }
            else if (lowCount >= 3)
            {
                int n = 0;
                for (int i = 0; i < lowCount; i++) qwork[n++] = lowRing[(lowHead - lowCount + i + lowRing.Length * 2) % lowRing.Length];
                double last = qwork[n - 1].t;
                r.m = MedianNoAlloc(n, last, false); r.source = "loose"; r.ageMs = (float)((lastFeedT - last) * 1000.0);
                r.spreadSW = SpreadOf(n, false); r.spreadTorso = SpreadOf(n, true); r.n = n;
            }
            else r.source = "none";
            if (r.m.valid) Taken = r.m;
            return r;
        }

        /// <summary>The last frame seen with the hands down (green or not), as a one-frame measurement: the fallback for a key start.</summary>
        public bool TryLastLowMeasure(out Measure m)
        {
            m = default;
            if (!hasLastLow) return false;
            qwork[0] = lastLow;
            m = MedianNoAlloc(1, lastLow.t, false);
            return true;
        }

        /// <summary>Arm lengths from a view (the hands-up hold), same limits as the tracker path.</summary>
        readonly float[] handArmsT = new float[64];
        int handHeadT, handCountT;

        void AddHandArm(in SetupView v)
        {
            float sw = Mathf.Max(v.sw, 1e-3f);
            float torso = v.HipsV ? Vector2.Distance(v.shoulderMid, v.hipMid) : 0f;
            void One(bool vs, Vector2 s, bool ve, Vector2 e, bool vw, Vector2 w, bool left)
            {
                if (!vs || !ve || !vw) return;
                float len = (Vector2.Distance(s, e) + Vector2.Distance(e, w)) / sw;
                if (len < 0.6f || len > 3f) return;
                if (torso > 1e-3f)
                {
                    float lt = len * sw / torso;
                    if (lt > 0.5f && lt < 2.2f)
                    {
                        handArmsT[handHeadT] = lt; handHeadT = (handHeadT + 1) % handArmsT.Length;
                        if (handCountT < handArmsT.Length) handCountT++;
                    }
                }
                handArms[handHead] = len;
                handHead = (handHead + 1) % handArms.Length;
                if (handCount < handArms.Length) handCount++;
                if (left) HandsLSeen++; else HandsRSeen++;
            }
            One(v.lShoulderV, v.lShoulder, v.lElbowV, v.lElbow, v.lWristV, v.lWrist, true);
            One(v.rShoulderV, v.rShoulder, v.rElbowV, v.rElbow, v.rWristV, v.rWrist, false);
        }

        /// <summary>Copy the ring's samples at or after <paramref name="from"/> into qwork, oldest first.</summary>
        int CopyWindow(double from)
        {
            int n = 0;
            for (int i = 0; i < qCount; i++)
            {
                var s = qring[(qHead - qCount + i + qring.Length * 2) % qring.Length];
                if (s.t >= from) qwork[n++] = s;
            }
            return n;
        }

        /// <summary>(p90 - p10) / median of torso (hips samples only) or shoulder width in qwork; same rules as the old spread.</summary>
        float SpreadOf(int n, bool torso)
        {
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                if (torso && !qwork[i].hips) continue;
                scratch[k++] = torso ? qwork[i].torso : qwork[i].sw;
            }
            if (torso && k < MinSamples) return 0f;
            if (k == 0) return 1f;
            System.Array.Sort(scratch, 0, k);
            float med = scratch[k / 2];
            if (med < 1e-5f) return 1f;
            return (scratch[Mathf.Min(k - 1, (int)(k * 0.9f))] - scratch[(int)(k * 0.1f)]) / med;
        }

        float Med(int n, int field, bool hipsOnly)
        {
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                if (hipsOnly && !qwork[i].hips) continue;
                var s = qwork[i];
                if (field == 6 && float.IsNaN(s.floorY)) continue;
                scratch[k++] = field switch { 0 => s.sw, 1 => s.torso, 2 => s.shoulderY, 3 => s.hipY, 4 => s.noseY, 5 => s.centerX, _ => s.floorY };
            }
            if (k == 0 || (field == 6 && k * 2 <= n)) return float.NaN;
            System.Array.Sort(scratch, 0, k);
            return scratch[k / 2];
        }

        Measure MedianNoAlloc(int n, double t, bool still)
        {
            int withHips = 0;
            for (int i = 0; i < n; i++) if (qwork[i].hips) withHips++;
            bool hips = withHips * 2 > n;
            return new Measure
            {
                valid = n > 0, still = still, t = t, hips = hips,
                sw = Med(n, 0, false), torso = Med(n, 1, hips),
                shoulderY = Med(n, 2, false), hipY = hips ? Med(n, 3, true) : float.NaN,
                noseY = Med(n, 4, false), centerX = Med(n, 5, false), floorY = Med(n, 6, false),
            };
        }
    }
}
