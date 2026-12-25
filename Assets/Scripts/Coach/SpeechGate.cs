using System;
using System.Collections.Generic;

namespace Kasrat.Coach
{
    /// <summary>
    /// Finds the moments someone is speaking in the microphone's sound, so only those are sent off, not the room. Knows how loud the room
    /// normally is; short knocks (claps, feet landing) and steady noise (a fan coming on) are not speech. Pure: 16 kHz samples in, phrases out.
    /// </summary>
    public sealed class SpeechGate
    {
        public const int Rate = 16000, Frame = Rate / 50;   // 20 ms at a time
        const float FrameSeconds = 0.02f;
        const float StartSeconds = 0.12f, BeforeSeconds = 0.25f, QuietSeconds = 0.55f, LeastVoice = 0.3f, LongestSeconds = 4f;
        /// <summary>Quieter than this is never speech, however still the room.</summary>
        const float FaintestStart = 0.004f, FaintestGoOn = 0.0028f;
        /// <summary>How far above the room's own noise a voice has to be, to begin and to go on.</summary>
        const float StartOver = 3f, GoOnOver = 2f;
        const int StartFrames = (int)(StartSeconds / FrameSeconds + 0.5f), QuietFrames = (int)(QuietSeconds / FrameSeconds + 0.5f), VoiceFrames = (int)(LeastVoice / FrameSeconds + 0.5f);
        const int KeepSamples = (int)((BeforeSeconds + StartSeconds) * Rate), LongestSamples = (int)(LongestSeconds * Rate);
        /// <summary>The quiet kept at the end of a phrase; the rest of the wait is cut off.</summary>
        const int TailFrames = 12;

        readonly float[] frame = new float[Frame];
        int filled;
        readonly List<float> sound = new(LongestSamples + Frame);
        readonly Queue<float[]> ready = new();
        float room = -1f;
        int rising, voiced, quiet;
        float softest, total;
        int heard;

        /// <summary>Someone seems to be speaking right now.</summary>
        public bool Open { get; private set; }

        /// <summary>Forgets the sound so far (the coach was talking). How loud the room is stays known.</summary>
        public void Reset() { filled = 0; sound.Clear(); ready.Clear(); rising = 0; Open = false; }

        /// <summary>Feeds the next samples, any number at a time. True when a phrase just ended; a second one in the same samples comes with the next call.</summary>
        public bool Add(float[] samples, int count, out float[] phrase)
        {
            for (int i = 0; i < count; i++)
            {
                frame[filled++] = samples[i];
                if (filled < Frame) continue;
                filled = 0;
                Step(Loudness());
            }
            return ready.TryDequeue(out phrase);
        }

        /// <summary>RMS around the frame's own middle: some microphones sit a little off zero.</summary>
        float Loudness()
        {
            double sum = 0, squares = 0;
            foreach (float x in frame) { sum += x; squares += x * (double)x; }
            return (float)Math.Sqrt(Math.Max(0, squares / Frame - sum / Frame * (sum / Frame)));
        }

        void Step(float loud)
        {
            // Exact silence is a microphone that is still starting, not a quiet room.
            if (room < 0f && loud > 1e-6f) room = Math.Min(loud, 0.01f);
            sound.AddRange(frame);
            if (!Open)
            {
                bool voice = loud > Math.Max(FaintestStart, room * StartOver);
                if (!voice && loud > 1e-6f) room += (loud - room) * (loud < room ? 0.3f : 0.03f);
                rising = voice ? rising + 1 : Math.Max(0, rising - 1);
                int extra = sound.Count - KeepSamples;
                if (extra > 0) sound.RemoveRange(0, extra);
                if (rising < StartFrames) return;
                Open = true; voiced = rising; quiet = 0; softest = loud; total = 0; heard = 0; rising = 0;
                return;
            }
            bool more = loud > Math.Max(FaintestGoOn, room * GoOnOver);
            softest = Math.Min(softest, loud); total += loud; heard++;
            if (more) { voiced++; quiet = 0; } else quiet++;
            if (quiet >= QuietFrames)
            {
                int cut = Math.Max(0, quiet - TailFrames) * Frame;
                if (voiced >= VoiceFrames) ready.Enqueue(sound.GetRange(0, sound.Count - cut).ToArray());
                Close();
            }
            else if (sound.Count >= LongestSamples)
            {
                // Speech rises and falls between words. A sound that never does is a machine: learn it as the room.
                if (softest < 0.6f * total / heard) ready.Enqueue(sound.GetRange(0, LongestSamples).ToArray());
                room = Math.Max(room, softest);
                Close();
            }
        }

        void Close() { Open = false; rising = 0; sound.Clear(); }
    }

    /// <summary>Brings a microphone's own rate down (or up) to 16 kHz, carrying on smoothly from one block of samples to the next.</summary>
    public sealed class Resampler
    {
        readonly double step;
        double at, sum, weight;
        float last;
        float[] result = new float[1024];

        public Resampler(int from, int to = SpeechGate.Rate) { step = from / (double)to; }

        /// <summary>The converted samples (a shared array, good until the next call) and how many there are.</summary>
        public int Convert(float[] samples, int count, out float[] output)
        {
            int n = 0, most = (int)(count / step) + 2;
            if (result.Length < most) result = new float[most];
            for (int i = 0; i < count; i++)
            {
                // Each new sample is the average of the old ones it covers, which also keeps high hiss from folding down into the voice.
                double left = 1;
                while (at + left >= step)
                {
                    double part = step - at;
                    sum += samples[i] * part; weight += part;
                    result[n++] = weight > 0 ? (float)(sum / weight) : last;
                    last = samples[i]; left -= part; at = 0; sum = 0; weight = 0;
                }
                at += left; sum += samples[i] * left; weight += left;
            }
            output = result;
            return n;
        }
    }
}
