using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// Counts one movement from a single number: 0 = resting position, 1 = the full movement.
    /// A rep starts when the number leaves <see cref="rest"/>, and is judged when it comes back: reached <see cref="full"/> = good,
    /// reached <see cref="partial"/> = fell short, less than that = just swaying. Pure (the caller passes the clock).
    ///  - It must see you at rest before the first rep, so starting halfway never counts.
    ///  - A hole in the tracking longer than <see cref="GapSeconds"/> cancels the rep under way: what happened in it is unknown.
    ///  - The full position needs two readings, so one glitchy frame is never a rep.
    /// </summary>
    public sealed class RepCounter
    {
        public enum Result { None, Good, Partial }

        public const double GapSeconds = 0.25;
        /// <summary>Quicker than this from rest to rest is a tracking glitch, not a movement.</summary>
        public const double MinSeconds = 0.25;
        /// <summary>A second reading this close to full confirms the first one.</summary>
        const float Near = 0.9f;

        public readonly float full, partial, rest;
        bool armed, moving;
        int nearFull;
        double startT, lastT = -1;
        float low;

        public RepCounter(float full, float partial, float rest) { this.full = full; this.partial = partial; this.rest = rest; Reset(); }

        /// <summary>The highest value of the movement under way (or of the last one).</summary>
        public float Peak { get; private set; }
        public bool Moving => moving;
        /// <summary>Full position reached in the movement under way.</summary>
        public bool Reached => moving && Peak >= full && nearFull >= 2;
        /// <summary>True for one step: went up to full, came only part of the way back, and went up again.</summary>
        public bool Bounced { get; private set; }

        public void Reset() { armed = moving = Bounced = false; nearFull = 0; Peak = 0f; lastT = -1; low = 1f; }

        /// <summary>Forget the movement under way; you have to be at rest again before the next one.</summary>
        public void Cancel() { armed = moving = Bounced = false; nearFull = 0; }

        public Result Step(double t, float x)
        {
            Bounced = false;
            if (float.IsNaN(x)) return Result.None;                 // not seen: the gap rule below decides once it is back
            if (lastT >= 0 && t - lastT > GapSeconds) Cancel();
            lastT = t;

            if (!moving)
            {
                if (x <= rest) { armed = true; return Result.None; }
                if (!armed) return Result.None;
                moving = true; startT = t; Peak = x; nearFull = 0; low = 1f;
            }
            if (x > Peak) Peak = x;
            if (x >= full * Near) nearFull++;
            if (Reached)
            {
                low = Mathf.Min(low, x);
                if (x >= full && low < full * 0.7f) { Bounced = true; low = x; }
            }
            if (x > rest) return Result.None;

            moving = false;
            if (t - startT < MinSeconds) return Result.None;
            if (Peak >= full && nearFull >= 2) return Result.Good;
            return Peak >= partial ? Result.Partial : Result.None;
        }
    }

    /// <summary>One mistake to watch for. Fires once when it has lasted <see cref="hold"/> seconds, and again only after it was put right.</summary>
    public sealed class FormRule
    {
        public readonly string cue;
        public readonly Limb limb;
        public readonly int priority;
        public readonly float hold;
        double since = -1;
        bool fired;

        public FormRule(string cue, Limb limb, int priority = 1, float hold = 0.3f)
        {
            this.cue = cue; this.limb = limb; this.priority = priority; this.hold = hold;
        }

        /// <summary>The mistake is being made right now (for colouring the limb).</summary>
        public bool Active => fired;

        public void Reset() { since = -1; fired = false; }

        /// <summary>True on the step where the mistake has lasted long enough to mention.</summary>
        public bool Step(double t, bool wrong)
        {
            if (!wrong) { Reset(); return false; }
            if (since < 0) since = t;
            if (fired || t - since < hold) return false;
            fired = true;
            return true;
        }
    }
}
