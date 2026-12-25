namespace Kinetik.Moves
{
    /// <summary>
    /// Calms the Set up screen (2026-11-29 log: a body sitting on a limit flipped the checks 9 times and the hint 6 times in 1.5 s).
    /// A tick changes only after its new raw state has held for 0.3 s; the hint line after 0.5 s (0.3 s for "Step into view").
    /// "Step back" also survives short losses: up close the camera loses you again and again, and "Step into view" is wrong while you
    /// are standing there (2026-12-08). <see cref="AllGreen"/> comes from the shown ticks. Pure: the caller passes the clock. No allocation.
    /// </summary>
    public sealed class SetupDebounce
    {
        public const float TickSeconds = 0.3f, HintSeconds = 0.5f;

        /// <summary>After "Step back", nobody in view must last this long before the hint says so. The tracker itself waits 0.5 s before it reports you gone, so about 2 s in all.</summary>
        public const float TooCloseLostSeconds = 1.5f;

        struct Flag
        {
            public bool shown, raw; public double since;
            public void Step(double t, bool value, float hold)
            {
                if (value != raw) { raw = value; since = t; }
                if (raw != shown && t - since >= hold) shown = raw;
            }
        }

        // you, head, shoulders, hips, kneesFeet, centred, plus "the rest of the check is good" (come closer, stand up ...).
        readonly Flag[] f = new Flag[7];
        bool hintInit;
        HintKind rawHint, shownHint, lastProblem = HintKind.NoOne;
        double hintSince, goneSince = -1;

        public void Reset()
        {
            for (int i = 0; i < f.Length; i++) f[i] = default;
            hintInit = false; lastProblem = HintKind.NoOne; goneSince = -1;
        }

        public bool Tick(int i) => f[i].shown;
        public bool AllGreen { get; private set; }

        /// <summary>The hint to show: steady, and never "Good" while something is still red.</summary>
        public HintKind Hint { get; private set; }

        public void Step(double t, in SetupCheck c)
        {
            f[0].Step(t, c.you, TickSeconds); f[1].Step(t, c.head, TickSeconds); f[2].Step(t, c.shoulders, TickSeconds);
            f[3].Step(t, c.hips, TickSeconds); f[4].Step(t, c.kneesFeet, TickSeconds); f[5].Step(t, c.centred, TickSeconds);
            f[6].Step(t, c.allGreen, TickSeconds);
            AllGreen = f[0].shown && f[1].shown && f[2].shown && f[3].shown && f[4].shown && f[5].shown && f[6].shown;

            var k = c.kind;
            if (k != HintKind.NoOne) goneSince = -1;
            else
            {
                if (goneSince < 0) goneSince = t;
                // Only the hint waits: the "you" tick above still goes off after 0.3 s, so nothing can start while you are lost.
                if (hintInit && shownHint == HintKind.StepBack && t - goneSince < TooCloseLostSeconds) k = HintKind.StepBack;
            }
            if (!hintInit) { hintInit = true; rawHint = shownHint = k; hintSince = t; }
            if (k != rawHint) { rawHint = k; hintSince = k == HintKind.NoOne ? goneSince : t; }   // the wait above counts as part of the 0.3 s
            if (rawHint != shownHint && t - hintSince >= (rawHint == HintKind.NoOne ? TickSeconds : HintSeconds)) shownHint = rawHint;
            if (shownHint != HintKind.Good) lastProblem = shownHint;
            Hint = AllGreen ? HintKind.Good : (shownHint != HintKind.Good ? shownHint : rawHint != HintKind.Good ? rawHint : lastProblem);
        }
    }
}
