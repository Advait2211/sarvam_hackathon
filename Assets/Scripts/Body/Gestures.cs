using System;
using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>
    /// Three lanes, one natural side step apart (Callout DD-032), read from the hips: a step moves
    /// the hips, a lean mostly moves the shoulders (2026-11-21 log: leans moved the shoulders
    /// 1.1–1.3 shoulder widths but the hips only 0.4–0.6, and the old shoulder+hip average switched).
    /// Switching needs half a step plus a margin past the current lane's spot, so sway and small
    /// leans never flicker the lane. A leap of two lanes switches straight there. While you stand
    /// still in the middle lane, the middle slowly follows you, so drifting never adds up to a switch.
    /// </summary>
    public sealed class LaneTracker
    {
        /// <summary>Lane spacing in shoulder widths: about a 30 cm step for an adult.</summary>
        public float stepSW = 0.9f;
        /// <summary>Extra distance past the midpoint before switching, in shoulder widths (~9 cm).</summary>
        public float marginSW = 0.25f;
        /// <summary>Standing this still (shoulder widths per second) for <see cref="settleSeconds"/> re-centres the middle lane.</summary>
        public float stillSWps = 0.35f, settleSeconds = 1.5f, recentreSeconds = 2f;
        /// <summary>The middle lane only follows you this far (lane steps), so a held step to the side stays a step.</summary>
        public float recentreRange = 0.35f;

        public int Lane { get; private set; }
        /// <summary>The lane before the last switch (for the session log).</summary>
        public int PreviousLane { get; private set; }
        public float CenterX { get; private set; } = float.NaN;
        /// <summary>Body offset from the middle lane in lane steps (−1..1 at the lane spots).</summary>
        public float Offset { get; private set; }

        double holdUntil = -1, lastT = -1;
        float lastX, still;

        public void Reset() { Lane = 0; CenterX = float.NaN; Offset = 0; holdUntil = -1; lastT = -1; still = 0; }

        /// <summary>The middle lane is wherever the player stands now.</summary>
        public void Calibrate(float x) { CenterX = x; Lane = 0; Offset = 0; still = 0; }

        /// <summary>No switching before <paramref name="t"/> (tracking just came back: the first poses jump).</summary>
        public void HoldOff(double t) => holdUntil = Math.Max(holdUntil, t);

        public bool Update(double t, float x, float sw)
        {
            if (float.IsNaN(CenterX)) return false;
            float dt = lastT < 0 ? 0f : (float)(t - lastT);
            float speed = dt > 1e-4f ? Mathf.Abs(x - lastX) / dt / Mathf.Max(sw, 1e-4f) : 0f;
            lastT = t; lastX = x;

            float step = stepSW * sw;
            Offset = (x - CenterX) / step;

            // Re-centre while standing still in the middle lane.
            still = speed < stillSWps && dt > 0f ? still + dt : 0f;
            if (Lane == 0 && still > settleSeconds && Mathf.Abs(Offset) < recentreRange)
            {
                CenterX += (x - CenterX) * (1f - Mathf.Exp(-dt / recentreSeconds));
                Offset = (x - CenterX) / step;
            }

            if (t < holdUntil) return false;
            float fromSpot = (x - CenterX) - Lane * step;
            if (Mathf.Abs(fromSpot) <= step * 0.5f + marginSW * sw) return false;
            int target = Mathf.Clamp(Mathf.RoundToInt(Offset), -1, 1);
            if (target == Lane) return false;
            PreviousLane = Lane;
            Lane = target;
            still = 0;
            return true;
        }
    }

    /// <summary>
    /// Jump and duck from the shoulders against a slowly re-learned standing height (Callout DD-006).
    /// Works with the upper body only, so it also works on a laptop camera.
    ///
    /// Round 5 (2026-11-26, a tall player on a laptop camera): moves are measured in the standing
    /// torso length taken at GO (the live one shrinks when you bend or your hips leave the frame),
    /// a duck also counts from the head dropping (a forward bend drops the head ~1.5× more than
    /// the shoulders), and a standing height that was taken badly corrects itself after 2.5 s of
    /// standing still, even when it's far off (it used to only correct small errors, so a bad
    /// start left you "ducking" or unable to duck for the whole round).
    /// </summary>
    /// <summary>What the jump is read from (round 8): the feet when both are seen, else the hips, else the shoulders.</summary>
    public enum LiftSrc { Shoulders = 0, Hips = 1, Feet = 2 }

    public sealed class VerticalTracker
    {
        public float jumpRiseT = 0.22f;      // shoulders this many torso lengths above standing
        public float jumpEarlyRiseT = 0.10f; // ...or this much while still rising fast
        public float jumpEarlySpeedT = 1.2f; // torso lengths per second
        public float duckDropT = 0.35f;      // shoulders (or the head) this far below standing
        public float hipDuckDropT = 0.25f;   // or hips this far below (a squat)
        /// <summary>Round 8 (2026-11-29 log): real jumps lifted the hips 0.21-0.26 T but the smoothed shoulders only 0.15.</summary>
        public float hipJumpT = 0.16f;
        /// <summary>Feet seen: the lower foot off the floor line this far, and only if the hips rose too (tiptoes, a knee lift and a foot glitch don't).</summary>
        public float footJumpT = 0.06f, footHipsT = 0.05f;
        public float calmSpeedT = 0.35f;
        public float calmSeconds = 0.6f;
        public float relearnPerSample = 0.02f; // per 48 ms; time-based (Ema.Rate)
        /// <summary>Standing this still for this long re-learns the standing height however far off it is.</summary>
        public float stillFixSeconds = 2.5f;

        public bool Airborne { get; private set; }
        public bool Ducking { get; private set; }
        /// <summary>Shoulders above standing, in standing torso lengths (negative = lower).</summary>
        public float Rise { get; private set; }
        /// <summary>How far down you are: the shoulders' or the head's drop, whichever is more (standing torso lengths, ≥ 0).</summary>
        public float Drop { get; private set; }
        /// <summary>How far you are off the ground in standing torso lengths, from the best source seen (<see cref="Source"/>).</summary>
        public float Lift { get; private set; }
        public LiftSrc Source { get; private set; }
        /// <summary>
        /// Round 10 (Jump Rope): the lower foot's lift above the floor line in torso lengths, before the hips gate (0 when the feet are not seen). <see cref="Lift"/> holds
        /// the feet at 0 until the hips have risen 0.05 T, so a hop that small shows only here; and standing on the ground it reads the floor line's drift.
        /// </summary>
        public float FootRaw { get; private set; }
        public bool HasBaseline => !float.IsNaN(baseShoulder);
        /// <summary>Standing shoulder height (view y), for posing the avatar relative to the floor.</summary>
        public float BaseShoulder => baseShoulder;
        /// <summary>The standing torso length moves are measured in (view units; NaN before GO).</summary>
        public float StandingTorso => torso0;
        public double LastAirTime { get; private set; } = -10;
        public double LastDuckTime { get; private set; } = -10;

        float baseShoulder = float.NaN, baseHip = float.NaN, baseNose = float.NaN, baseFloor = float.NaN, torso0 = float.NaN, prevY = float.NaN, vy;
        float calm, still;

        public void Reset()
        {
            baseShoulder = baseHip = baseNose = baseFloor = torso0 = prevY = float.NaN;
            vy = 0; calm = still = 0; Airborne = Ducking = false; Rise = Drop = Lift = FootRaw = 0; Source = LiftSrc.Shoulders;
        }

        /// <summary>Round 10 (Jump Rope): moves the floor line so a foot that reads <paramref name="liftT"/> torso lengths off the ground reads 0 (the player drifted nearer or farther while hopping).</summary>
        public void ShiftFloor(float liftT)
        {
            if (!float.IsNaN(baseFloor) && !float.IsNaN(torso0)) baseFloor -= liftT * torso0;
        }

        /// <summary>Standing heights (view y) and, from the body profile, the standing torso length.</summary>
        public void Calibrate(float shoulderY, float hipY, float noseY = float.NaN, float torso = float.NaN, float floorY = float.NaN)
        {
            baseShoulder = shoulderY;
            baseHip = hipY;
            baseNose = noseY;
            baseFloor = floorY;
            if (!float.IsNaN(torso) && torso > 1e-3f) torso0 = torso;
            calm = still = 0;
        }

        /// <summary>
        /// <paramref name="footY"/> is the lower foot's lowest seen point (toe or heel; view y, NaN unless both feet are seen):
        /// the floor line is learned from it like the standing heights, and a jump is the foot leaving that line.
        /// </summary>
        public void Update(double t, float dt, float shoulderY, float hipY, float torso, float noseY = float.NaN, float footY = float.NaN)
        {
            if (float.IsNaN(baseShoulder)) Calibrate(shoulderY, hipY, noseY, float.NaN, footY);
            if (float.IsNaN(baseHip) && !float.IsNaN(hipY)) baseHip = hipY;
            if (float.IsNaN(baseNose) && !float.IsNaN(noseY)) baseNose = noseY;
            // The standing torso, allowing for stepping a little closer or further during a round.
            float T = float.IsNaN(torso0) ? torso : Mathf.Clamp(torso, torso0 * 0.85f, torso0 * 1.15f);
            T = Mathf.Max(T, 1e-3f);

            if (!float.IsNaN(prevY) && dt > 0f)
                vy = Mathf.Lerp(vy, (shoulderY - prevY) / dt, Ema.Rate(0.5f, dt));
            prevY = shoulderY;

            // View y points down: rising means y gets smaller.
            Rise = (baseShoulder - shoulderY) / T;
            float headDrop = !float.IsNaN(noseY) && !float.IsNaN(baseNose) ? (noseY - baseNose) / T : 0f;
            Drop = Mathf.Max(0f, Mathf.Max(-Rise, headDrop));
            float upSpeed = -vy / T;
            float hipRise = !float.IsNaN(hipY) && !float.IsNaN(baseHip) ? (baseHip - hipY) / T : float.NaN;
            // The floor line is first set only while calm and not airborne by the hips rule (a floor first seen mid-jump would stick).
            if (float.IsNaN(baseFloor) && !float.IsNaN(footY) && Mathf.Abs(vy) / T < calmSpeedT && !(hipRise > hipJumpT)) baseFloor = footY;
            float footLift = !float.IsNaN(footY) && !float.IsNaN(baseFloor) ? (baseFloor - footY) / T : float.NaN;
            bool feetOk = !float.IsNaN(footLift), hipsOk = !float.IsNaN(hipRise);
            FootRaw = feetOk ? footLift : 0f;
            // One airborne stretch keeps its source, so the drawn hop doesn't dip when a source drops out and comes back.
            var src = !Airborne ? (feetOk ? LiftSrc.Feet : hipsOk ? LiftSrc.Hips : LiftSrc.Shoulders)
                : (Source == LiftSrc.Feet && feetOk) || (Source == LiftSrc.Hips && hipsOk) || Source == LiftSrc.Shoulders ? Source
                : (feetOk ? LiftSrc.Feet : hipsOk ? LiftSrc.Hips : LiftSrc.Shoulders);
            if (src == LiftSrc.Feet)
            {
                // The lower foot has to leave the floor and the hips with it, so tiptoes, a raised knee and a stray foot point don't count.
                // A big hip rise alone also counts (a foot point that blurred at take-off must not hide a real jump).
                Source = LiftSrc.Feet;
                Lift = hipsOk && hipRise <= footHipsT ? Mathf.Min(footLift, 0f) : footLift;
                if (hipsOk && hipRise > hipJumpT) Lift = Mathf.Max(Lift, hipRise);
                Airborne = Lift > footJumpT;
            }
            else if (src == LiftSrc.Hips)
            {
                Source = LiftSrc.Hips;
                Lift = hipRise;
                Airborne = hipRise > hipJumpT;
            }
            else
            {
                Source = LiftSrc.Shoulders;
                Lift = Rise;
                Airborne = Rise > jumpRiseT || (Rise > jumpEarlyRiseT && upSpeed > jumpEarlySpeedT);
            }
            bool hipDrop = !float.IsNaN(hipY) && !float.IsNaN(baseHip) && (hipY - baseHip) / T > hipDuckDropT;
            Ducking = !Airborne && (Drop > duckDropT || hipDrop);
            if (Airborne) LastAirTime = t;
            if (Ducking) LastDuckTime = t;

            // Re-learn standing height only while calm, so a jump never teaches a new "standing".
            bool slow = Mathf.Abs(vy) / T < calmSpeedT;
            if (slow && !Airborne && !Ducking && Mathf.Abs(Rise) < 0.15f) calm += dt;
            else calm = 0f;
            still = slow ? still + dt : 0f;
            float k = calm > calmSeconds ? Ema.Rate(relearnPerSample, dt) : 0f;
            // Far off but standing still for a while: nobody holds a jump or a duck this long, so it's the baseline that's wrong.
            // A stuck "airborne" (the feet read off after stepping back) heals the same way.
            if (still > stillFixSeconds && (Mathf.Abs(Rise) >= 0.15f || Airborne)) k = Mathf.Max(k, 1f - Mathf.Exp(-dt / 0.6f));
            if (k > 0f)
            {
                baseShoulder += (shoulderY - baseShoulder) * k;
                if (!float.IsNaN(hipY) && !float.IsNaN(baseHip)) baseHip += (hipY - baseHip) * k;
                if (!float.IsNaN(noseY) && !float.IsNaN(baseNose)) baseNose += (noseY - baseNose) * k;
                if (!float.IsNaN(footY) && !float.IsNaN(baseFloor)) baseFloor += (footY - baseFloor) * k;
            }
        }
    }

    public struct SwingEvent
    {
        /// <summary>Capture time of the fastest point of the swing.</summary>
        public double t;
        /// <summary>Peak hand speed in torso lengths per second.</summary>
        public float speed;
        /// <summary>Direction of travel at the peak, view space (x right, y down).</summary>
        public Vector2 dir;
        public Vector2 pos;
        public J hand;
    }

    /// <summary>
    /// A swing is a peak in hand speed: speed climbs past the threshold, the fastest moment is the
    /// swing's time, and it ends when speed falls to half the peak. Works with or without a bat.
    /// </summary>
    public sealed class SwingDetector
    {
        public float startSpeedT = 3.2f;
        public float refractory = 0.4f;
        readonly J hand;
        Vector2 prev;
        double prevT = -1, suppressUntil = -10;
        float speed;
        bool active;
        int fastSamples;
        SwingEvent peak;

        public float Speed => speed;
        public SwingDetector(J hand) { this.hand = hand; }

        public void Reset() { prevT = -1; active = false; speed = 0; suppressUntil = -10; }
        public void Suppress(double t) { suppressUntil = t + refractory; active = false; }

        public SwingEvent? Update(double t, Vector2 p, float torso, bool visible)
        {
            if (!visible) { prevT = -1; active = false; fastSamples = 0; return null; }
            if (prevT < 0) { prev = p; prevT = t; return null; }
            float dt = (float)(t - prevT);
            if (dt <= 1e-4f) return null;
            var v = (p - prev) / dt / torso;
            prev = p; prevT = t;
            float rawSpeed = v.magnitude;
            speed = Mathf.Lerp(speed, rawSpeed, Ema.Rate(0.6f, dt));
            // A swing is several fast frames in a row; a one-frame jump (a tracking glitch or a
            // left/right swap) is never a swing.
            fastSamples = rawSpeed >= startSpeedT ? fastSamples + 1 : 0;
            if (t < suppressUntil) { active = false; return null; }

            if (!active)
            {
                if (fastSamples < 2) return null;
                active = true;
                peak = new SwingEvent { t = t, speed = speed, dir = v.normalized, pos = p, hand = hand };
                return null;
            }
            if (speed > peak.speed) peak = new SwingEvent { t = t, speed = speed, dir = v.normalized, pos = p, hand = hand };
            if (speed < peak.speed * 0.5f || t - peak.t > 0.3)
            {
                active = false;
                suppressUntil = t + refractory * 0.5f;
                return peak;
            }
            return null;
        }
    }

    /// <summary>Hands come together fast after being apart: one clap, timed at the moment they meet.</summary>
    public sealed class ClapDetector
    {
        public float openSW = 0.9f, closedSW = 0.45f;
        double lastOpen = -10, lastClap = -10;

        public void Reset() { lastOpen = lastClap = -10; }

        public bool Update(double t, Vector2 l, Vector2 r, float sw, bool visible)
        {
            if (!visible) return false;
            float d = Vector2.Distance(l, r) / sw;
            if (d > openSW) { lastOpen = t; return false; }
            if (d < closedSW && t - lastOpen < 0.6 && t - lastClap > 0.3)
            {
                lastClap = t;
                lastOpen = -10;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// A pose held for a while (crossed arms = pause). Fires once per hold. Short dropouts (a
    /// frame where tracking wobbles) are forgiven for <see cref="grace"/> seconds.
    /// </summary>
    public sealed class HoldGesture
    {
        readonly float seconds, grace;
        double since = -1, lastOn = -10;
        bool fired;
        public float Progress { get; private set; }
        public HoldGesture(float seconds, float grace = 0f) { this.seconds = seconds; this.grace = grace; }
        public void Reset() { since = -1; fired = false; Progress = 0; lastOn = -10; }

        public bool Update(double t, bool on)
        {
            if (on) lastOn = t;
            else if (since < 0 || t - lastOn > grace) { since = -1; fired = false; Progress = 0; return false; }
            if (since < 0) since = t;
            Progress = Mathf.Clamp01((float)(t - since) / seconds);
            if (fired || Progress < 1f) return false;
            fired = true;
            return true;
        }
    }
}
