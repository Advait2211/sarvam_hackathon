using System;
using Kinetik.Diagnostics;
using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>A compact snapshot of the body at one camera capture time, kept for lag compensation.</summary>
    public struct BodySample
    {
        public double t;
        public bool valid;
        public Vector2 shoulderMid, hipMid, lWrist, rWrist, lHand, rHand, nose;
        public float sw, torso;
        public int lane;
        public bool airborne, ducking;
        /// <summary>Upward displacement of the shoulders from standing, in torso lengths.</summary>
        public float rise;
        /// <summary>Off the ground in torso lengths from the best source seen (feet, else hips, else shoulders; round 8) and which one.</summary>
        public float lift;
        public LiftSrc liftSrc;
        /// <summary>Round 10 (Jump Rope): the foot's lift before the hips gate (<see cref="VerticalTracker.FootRaw"/>); 0 without the feet.</summary>
        public float footRaw;
        /// <summary>How far down you are (shoulders or head, whichever dropped more), in standing torso lengths, ≥ 0.</summary>
        public float drop;
        /// <summary>
        /// Round 10 (Pop Rush Sequence): this frame's pose really saw the hand tip's points: the wrist, and the index finger too while the
        /// tracker still uses it (<see cref="BodyTracker.HandTip"/>). A held point, which <c>Visible</c> keeps for 0.3 s after the camera
        /// lost it, is not "seen": its position is frozen at the last good frame, so a tip that leans on it is not trusted.
        /// </summary>
        public bool lSeen, rSeen;
    }

    /// <summary>
    /// Turns raw poses into a steady body: smoothed points, body-size units, gestures and a short
    /// history. Thresholds are in body units so they work at any distance and on any camera:
    /// SW = shoulder width, T = torso length (shoulder centre to hip centre).
    /// </summary>
    public sealed partial class BodyTracker
    {
        public const float VisibleThreshold = 0.5f;
        /// <summary>A shaky or hidden point keeps its last value this long before counting as gone.</summary>
        public const float HoldSeconds = 0.3f;
        /// <summary>Typical torso/shoulder ratio, used when the hips are out of frame.</summary>
        public const float TorsoPerShoulder = 1.45f;

        public readonly Vector2[] pos = new Vector2[PoseFrame.Count];
        public readonly Vector2[] vel = new Vector2[PoseFrame.Count];
        public readonly float[] vis = new float[PoseFrame.Count];
        readonly double[] seen = new double[PoseFrame.Count];
        readonly OneEuro2[] filters = new OneEuro2[PoseFrame.Count];
        readonly Vector2[] prevPos = new Vector2[PoseFrame.Count];
        /// <summary>Unsmoothed points: fast moves (swings, claps) read these so smoothing never delays them.</summary>
        readonly Vector2[] raw = new Vector2[PoseFrame.Count];

        public bool Present { get; private set; }
        public double LastSeen { get; private set; } = -10;
        public double Time { get; private set; }
        public float Aspect { get; private set; } = 16f / 9f;
        public float SW { get; private set; } = 0.12f;
        public float T { get; private set; } = 0.17f;
        public bool HipsVisible { get; private set; }
        public bool FeetVisible { get; private set; }
        public Vector2 ShoulderMid { get; private set; }
        public Vector2 HipMid { get; private set; }
        /// <summary>Horizontal body centre: between shoulders and hips (shoulders only when hips are hidden).</summary>
        public Vector2 Center { get; private set; }
        /// <summary>Where lanes are read from: the hips (a step moves them, a lean barely does), else the shoulders.</summary>
        public float LaneX => HipsVisible ? HipMid.x : ShoulderMid.x;
        /// <summary>Shoulder width this frame, before the side-on correction (the session log, crossed arms).</summary>
        public float RawSW { get; private set; }
        /// <summary>Capture → main thread delay of the last pose (seconds).</summary>
        public float PipelineLatency { get; private set; } = 0.06f;

        public readonly LaneTracker lanes = new LaneTracker();
        public readonly VerticalTracker vertical = new VerticalTracker();
        /// <summary>Your standing measurements, taken while you stand still (round 5).</summary>
        public readonly BodyProfile profile = new BodyProfile();
        public readonly SwingDetector swingL = new SwingDetector(J.LWrist), swingR = new SwingDetector(J.RWrist);
        public readonly ClapDetector clap = new ClapDetector();
        /// <summary>Held 1.0 s (2026-11-29: 0.6 s fired 11 times by accident); a wobbly frame or two (0.25 s) doesn't restart it.</summary>
        public const float CrossSeconds = 1.0f;
        public readonly HoldGesture crossArms = new HoldGesture(CrossSeconds, 0.25f);
        /// <summary>Bat strokes (Super Over): the downswing, timed at contact.</summary>
        public readonly BatSwing bat = new BatSwing();
        /// <summary>Overarm deliveries (Super Over's Bowling mode, round 5); off unless a game turns it on.</summary>
        public readonly BowlAction bowl = new BowlAction();

        public event Action<BodyTracker> Updated;
        public event Action<SwingEvent> Swung;
        public event Action<double> Clapped;
        public event Action CrossedArms;
        public event Action<int> LaneChanged;
        public event Action<BatStroke> BatStruck;
        public event Action<BowlRelease> Bowled;

        readonly BodySample[] history = new BodySample[240];
        int historyHead, historyCount;
        bool scaleInit;

        // Session-log only (never changes gameplay): move starts/ends, and fast hand moves that
        // didn't become a swing, with the reason, so missed swings can be explained.
        bool logAir, logDuck;
        double logAirStart, logDuckStart;
        float logMaxRise, logMinRise;
        double lastSwingT = -10;
        readonly NearSwing nearL = new NearSwing("L"), nearR = new NearSwing("R");

        sealed class NearSwing
        {
            public const float Open = 1.6f, Close = 0.8f;
            readonly string hand;
            Vector2 prev; double prevT = -1, start, peakT;
            float peak; int fast, maxFast; bool open;
            public NearSwing(string hand) { this.hand = hand; }
            public void Reset() { prevT = -1; open = false; }

            public void Update(double t, Vector2 p, float torso, bool visible, float threshold, double lastSwing)
            {
                if (!visible) { prevT = -1; open = false; return; }
                if (prevT < 0) { prev = p; prevT = t; return; }
                float dt = (float)(t - prevT);
                if (dt <= 1e-4f) return;
                float speed = (p - prev).magnitude / dt / torso;
                prev = p; prevT = t;
                if (!open)
                {
                    if (speed < Open) return;
                    open = true; start = t; peak = speed; peakT = t; fast = maxFast = 0;
                }
                if (speed > peak) { peak = speed; peakT = t; }
                fast = speed >= threshold ? fast + 1 : 0;
                maxFast = Math.Max(maxFast, fast);
                if (speed > Close && t - start < 1.0) return;
                open = false;
                if (lastSwing >= start - 0.05) return; // it was a swing
                string why = peak < threshold ? "too-slow" : maxFast < 2 ? "one-fast-frame" : "suppressed";
                SessionLog.Event("near_swing", ("hand", hand), ("peak", peak), ("peak_t", peakT), ("start_t", start),
                    ("ms", (t - start) * 1000.0), ("fast_frames", maxFast), ("threshold", threshold), ("why", why));
            }
        }

        public BodyTracker()
        {
            for (int i = 0; i < filters.Length; i++)
            {
                bool hand = i >= (int)J.LWrist && i <= (int)J.RThumb;
                filters[i] = hand ? new OneEuro2(1.6f, 1.2f) : new OneEuro2(1.2f, 0.7f);
                seen[i] = -10;
            }
        }

        public Vector2 P(J j) => pos[(int)j];
        public Vector2 V(J j) => vel[(int)j];
        public bool Visible(J j) => vis[(int)j] >= VisibleThreshold;
        /// <summary>Capture time this point was last seen clearly (it keeps its last position after that).</summary>
        public double SeenAt(J j) => seen[(int)j];

        /// <summary>Smoothed point pushed forward by the pipeline delay, for drawing (never for judging).</summary>
        public Vector2 Predicted(J j, double now)
        {
            int i = (int)j;
            float ahead = Mathf.Clamp((float)(now - Time), 0f, 0.12f);
            var step = vel[i] * ahead;
            float max = 0.15f * SW;
            if (step.sqrMagnitude > max * max) step = step.normalized * max;
            return pos[i] + step;
        }

        public void Reset()
        {
            for (int i = 0; i < filters.Length; i++) { filters[i].Reset(); seen[i] = -10; vis[i] = 0; }
            Present = false;
            scaleInit = false;
            historyCount = 0;
            lanes.Reset();
            vertical.Reset();
            profile.Reset();
            swingL.Reset(); swingR.Reset();
            nearL.Reset(); nearR.Reset();
            logAir = logDuck = false;
            clap.Reset();
            crossArms.Reset();
            bat.Reset();
            bowl.Reset();
            crossLogged = false;
        }

        public void MarkLost(double now)
        {
            if (now - LastSeen > 0.5) Present = false;
        }

        public void Ingest(PoseFrame f)
        {
            double t = f.captureTime;
            float dt = Mathf.Clamp((float)(t - Time), 1e-3f, 0.2f);
            if (!Present || t - LastSeen > 0.5)
            {
                dt = 0f; // fresh start: filters snap
                // The first poses after tracking comes back jump about; never switch lanes on them.
                lanes.HoldOff(t + 0.3);
            }
            Time = t;
            LastSeen = t;
            Present = true;
            Aspect = f.aspect;
            PipelineLatency = Mathf.Lerp(PipelineLatency, (float)(f.readyTime - f.captureTime), Ema.Rate(0.1f, dt));

            for (int i = 0; i < PoseFrame.Count; i++)
            {
                var raw = new Vector2(f.p[i].x, f.p[i].y);
                if (f.vis[i] >= VisibleThreshold) this.raw[i] = raw;
                if (f.vis[i] >= VisibleThreshold || !filters[i].HasValue)
                {
                    prevPos[i] = pos[i];
                    pos[i] = dt <= 0f ? raw : filters[i].Filter(raw, dt);
                    if (dt <= 0f) { filters[i].Reset(); filters[i].Filter(raw, 0f); prevPos[i] = raw; }
                    vel[i] = dt > 0f ? filters[i].Velocity : Vector2.zero;
                    seen[i] = t;
                    vis[i] = f.vis[i];
                }
                else
                {
                    // Confidence hold: keep the last value, let the visibility decay after HoldSeconds.
                    vel[i] *= Ema.Decay(0.5f, dt);
                    vis[i] = t - seen[i] > HoldSeconds ? f.vis[i] : Mathf.Max(f.vis[i], VisibleThreshold);
                }
            }

            ShoulderMid = (P(J.LShoulder) + P(J.RShoulder)) * 0.5f;
            HipMid = (P(J.LHip) + P(J.RHip)) * 0.5f;
            HipsVisible = Visible(J.LHip) && Visible(J.RHip);
            FeetVisible = Visible(J.LAnkle) && Visible(J.RAnkle);
            Center = HipsVisible ? (ShoulderMid + HipMid) * 0.5f : ShoulderMid;

            // Body units move slowly: distance to the camera changes slowly, joints don't.
            float sw = Vector2.Distance(P(J.LShoulder), P(J.RShoulder));
            RawSW = sw;
            // A side-on body has narrow shoulders; don't let that shrink the units.
            float torso = HipsVisible ? Vector2.Distance(ShoulderMid, HipMid) : sw * TorsoPerShoulder;
            float swFromTorso = torso / TorsoPerShoulder;
            sw = Mathf.Max(sw, swFromTorso * 0.8f);
            if (!scaleInit) { SW = sw; T = torso; scaleInit = true; }
            else
            {
                float k = dt > 0f ? 1f - Mathf.Exp(-dt / 0.8f) : 1f;
                SW = Mathf.Lerp(SW, sw, k);
                T = Mathf.Lerp(T, torso, k);
            }

            // Gestures, judged at capture time.
            if (lanes.Update(t, LaneX, SW))
            {
                SessionLog.Event("lane", ("from", lanes.PreviousLane), ("to", lanes.Lane), ("offset", lanes.Offset), ("x", LaneX),
                    ("src", HipsVisible ? "hips" : "shoulders"), ("shoulder_x", ShoulderMid.x), ("center_x", lanes.CenterX), ("sw", SW), ("cap_t", t));
                LaneChanged?.Invoke(lanes.Lane);
            }
            profile.Update(this);
            vertical.Update(t, dt, ShoulderMid.y, HipsVisible ? HipMid.y : float.NaN, T, Visible(J.Nose) ? P(J.Nose).y : float.NaN, FootY(out _));
            if (SessionLog.On) LogVertical(t);
            var sL = swingL.Update(t, raw[(int)J.LWrist], T, Visible(J.LWrist));
            var sR = swingR.Update(t, raw[(int)J.RWrist], T, Visible(J.RWrist));
            if (sL.HasValue || sR.HasValue)
            {
                var s = !sL.HasValue ? sR.Value : !sR.HasValue ? sL.Value : (sL.Value.speed >= sR.Value.speed ? sL.Value : sR.Value);
                // Two-handed swings report once.
                swingL.Suppress(t); swingR.Suppress(t);
                lastSwingT = t;
                SessionLog.Event("swing", ("cap_t", s.t), ("speed", s.speed), ("dir", s.dir), ("pos", s.pos), ("hand", s.hand.ToString()),
                    ("other_speed", s.hand == J.LWrist ? swingR.Speed : swingL.Speed), ("t_torso", T), ("sw", SW));
                Swung?.Invoke(s);
            }
            if (SessionLog.On)
            {
                nearL.Update(t, raw[(int)J.LWrist], T, Visible(J.LWrist), swingL.startSpeedT, lastSwingT);
                nearR.Update(t, raw[(int)J.RWrist], T, Visible(J.RWrist), swingR.startSpeedT, lastSwingT);
            }
            if (clap.Update(t, raw[(int)J.LWrist], raw[(int)J.RWrist], SW, Visible(J.LWrist) && Visible(J.RWrist)))
            {
                SessionLog.Event("clap", ("cap_t", t), ("hands_sw", Vector2.Distance(raw[(int)J.LWrist], raw[(int)J.RWrist]) / SW));
                Clapped?.Invoke(t);
            }
            var stroke = bat.Update(t, raw[(int)J.LWrist], raw[(int)J.RWrist], Visible(J.LWrist), Visible(J.RWrist), SW, T, ShoulderMid.y);
            if (stroke.HasValue)
            {
                var k = stroke.Value;
                SessionLog.Event("bat_stroke", ("cap_t", k.t), ("start_t", k.startT), ("speed", k.speed), ("dir", k.dir), ("pos", k.pos),
                    ("lofted", k.lofted), ("follow_up", k.followUp), ("how", k.how), ("samples", k.samples), ("hands", k.hands));
                BatStruck?.Invoke(k);
            }
            else if (bat.LastReject != null) SessionLog.Event("bat_ignored", ("cap_t", t), ("why", bat.LastReject));
            if (bowl.enabled)
            {
                var rel = bowl.Update(t, raw[(int)J.LWrist], raw[(int)J.RWrist], Visible(J.LWrist), Visible(J.RWrist), P(J.Nose),
                    P(J.LShoulder), P(J.RShoulder), T, SW);
                if (rel.HasValue)
                {
                    var d = rel.Value;
                    SessionLog.Event("bowl_release", ("cap_t", d.t), ("speed", d.speed), ("side_sw", d.side), ("pos", d.pos), ("left", d.left),
                        ("drop_t", d.drop), ("samples", d.samples), ("t_torso", T), ("sw", SW));
                    Bowled?.Invoke(d);
                }
                else if (bowl.LastReject != null) SessionLog.Event("bowl_ignored", ("cap_t", t), ("why", bowl.LastReject));
            }

            bool crossed = CrossedNow();
            if (crossed && !crossLogged) { crossLogged = true; SessionLog.Event("cross_start", ("cap_t", t)); }
            else if (!crossed && crossLogged && crossArms.Progress <= 0f) { crossLogged = false; }
            if (crossArms.Update(t, crossed)) CrossedArms?.Invoke();

            Push(new BodySample
            {
                t = t, valid = true, shoulderMid = ShoulderMid, hipMid = HipMid,
                lWrist = P(J.LWrist), rWrist = P(J.RWrist), lHand = HandTip(true), rHand = HandTip(false), nose = P(J.Nose),
                sw = SW, torso = T, lane = lanes.Lane, airborne = vertical.Airborne, ducking = vertical.Ducking,
                rise = vertical.Rise, drop = vertical.Drop, lift = vertical.Lift, liftSrc = vertical.Source, footRaw = vertical.FootRaw,
                lSeen = f.vis[(int)J.LWrist] >= VisibleThreshold && (f.vis[(int)J.LIndex] >= VisibleThreshold || !Visible(J.LIndex)),
                rSeen = f.vis[(int)J.RWrist] >= VisibleThreshold && (f.vis[(int)J.RIndex] >= VisibleThreshold || !Visible(J.RIndex)),
            });
            Updated?.Invoke(this);
        }

        bool crossLogged;

        /// <summary>
        /// Arms crossed in front of the chest: the wrists have swapped sides, both near the body's
        /// middle at chest height, shoulders facing the camera. Measured on 2026-11-21: a real cross
        /// put each wrist 0.10–0.25 shoulder widths past the middle and 0.04–0.17 torso lengths below
        /// the shoulders; a batting grip (which also swaps the wrists) sits 1.5–5 shoulder widths to one side.
        /// </summary>
        public bool CrossedNow() => CrossedPose() && ForearmsCross();

        /// <summary>
        /// The two forearms (elbow to wrist) really cross in 2D. A right hand pointing across the chest swaps the wrists
        /// too (7 of the 11 accidental pauses in the 2026-11-29 log), but its forearm doesn't meet the other one.
        /// </summary>
        public bool ForearmsCross()
        {
            if (!Visible(J.LElbow) || !Visible(J.RElbow)) return false;
            return SegmentsCross(P(J.LElbow), P(J.LWrist), P(J.RElbow), P(J.RWrist));
        }

        /// <summary>Do segments a1-a2 and b1-b2 intersect (proper crossing)?</summary>
        public static bool SegmentsCross(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2)
        {
            float d1 = Side(b1, b2, a1), d2 = Side(b1, b2, a2), d3 = Side(a1, a2, b1), d4 = Side(a1, a2, b2);
            return d1 * d2 < 0f && d3 * d4 < 0f;
        }

        static float Side(Vector2 a, Vector2 b, Vector2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

        /// <summary>The position part of crossed arms: wrists swapped near the body's middle at chest height.</summary>
        public bool CrossedPose()
        {
            if (!Visible(J.LWrist) || !Visible(J.RWrist)) return false;
            var l = P(J.LWrist); var r = P(J.RWrist);
            float mid = ShoulderMid.x, top = ShoulderMid.y - 0.3f * T, bottom = ShoulderMid.y + 0.5f * T;
            return l.x - r.x >= 0.15f * SW
                   && Mathf.Abs(l.x - mid) <= 0.8f * SW && Mathf.Abs(r.x - mid) <= 0.8f * SW
                   && l.y > top && l.y < bottom && r.y > top && r.y < bottom
                   && RawSW >= 0.6f * SW;
        }

        void LogVertical(double t)
        {
            var v = vertical;
            if (v.Airborne && !logAir) { logAir = true; logAirStart = t; logMaxRise = v.Lift; SessionLog.Event("jump_start", ("cap_t", t), ("rise", v.Rise), ("lift", v.Lift), ("lift_src", v.Source.ToString()), ("t_torso", T)); }
            else if (v.Airborne) logMaxRise = Mathf.Max(logMaxRise, v.Lift);
            else if (logAir) { logAir = false; SessionLog.Event("jump_end", ("cap_t", t), ("ms", (t - logAirStart) * 1000.0), ("max_rise", logMaxRise), ("lift_src", v.Source.ToString())); }

            if (v.Ducking && !logDuck) { logDuck = true; logDuckStart = t; logMinRise = v.Rise; SessionLog.Event("duck_start", ("cap_t", t), ("rise", v.Rise), ("drop", v.Drop), ("hips", HipsVisible)); }
            else if (v.Ducking) logMinRise = Mathf.Min(logMinRise, v.Rise);
            else if (logDuck) { logDuck = false; SessionLog.Event("duck_end", ("cap_t", t), ("ms", (t - logDuckStart) * 1000.0), ("min_rise", logMinRise)); }
        }

        /// <summary>
        /// How far a hand reaches, in shoulder widths: the judge's reach and the drawn hand orb's radius (2026-11-28),
        /// so what you see touching is what counts.
        /// </summary>
        public const float HandRadiusSW = 0.2f;

        /// <summary>A point a little past the wrist, toward the fingers: where a hand actually touches things.</summary>
        public Vector2 HandTip(bool left)
        {
            var w = P(left ? J.LWrist : J.RWrist);
            var idx = P(left ? J.LIndex : J.RIndex);
            if (!Visible(left ? J.LIndex : J.RIndex)) return w;
            return Vector2.LerpUnclamped(w, idx, 0.7f);
        }

        void Push(BodySample s)
        {
            history[historyHead] = s;
            historyHead = (historyHead + 1) % history.Length;
            if (historyCount < history.Length) historyCount++;
        }

        /// <summary>The newest sample captured at or before <paramref name="t"/>.</summary>
        public BodySample SampleAt(double t)
        {
            for (int k = 0; k < historyCount; k++)
            {
                int i = (historyHead - 1 - k + history.Length) % history.Length;
                if (history[i].t <= t) return history[i];
            }
            return default;
        }

        /// <summary>True if any sample captured in [t0, t1] passes the test (lag-compensated grace windows).</summary>
        public bool AnyBetween(double t0, double t1, Func<BodySample, bool> test)
        {
            for (int k = 0; k < historyCount; k++)
            {
                int i = (historyHead - 1 - k + history.Length) % history.Length;
                var s = history[i];
                if (s.t < t0) break;
                if (s.t <= t1 && test(s)) return true;
            }
            return false;
        }

        /// <summary>Samples captured after <paramref name="t"/>, oldest first.</summary>
        public int SamplesSince(double t, System.Collections.Generic.List<BodySample> into)
        {
            into.Clear();
            for (int k = 0; k < historyCount; k++)
            {
                int i = (historyHead - 1 - k + history.Length) % history.Length;
                if (history[i].t <= t) break;
                into.Add(history[i]);
            }
            into.Reverse();
            return into.Count;
        }

        /// <summary>Newest capture time in the history (or -inf).</summary>
        public double NewestTime => historyCount == 0 ? double.NegativeInfinity
            : history[(historyHead - 1 + history.Length) % history.Length].t;

        /// <summary>Lets synthetic or replayed input drive the same events.</summary>
        internal void RaiseSwing(SwingEvent s) => Swung?.Invoke(s);
    }
}
