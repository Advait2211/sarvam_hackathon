using System;
using System.Collections.Generic;
using Kasrat.Coach;
using NUnit.Framework;

namespace Kasrat.Tests
{
    /// <summary>Which sounds get sent to be understood, and the sound files going out and coming back.</summary>
    public class VoiceTests
    {
        const int Rate = SpeechGate.Rate;

        /// <summary>A made-up room: quiet hiss, with sounds put on top.</summary>
        sealed class Room
        {
            public readonly List<float> sound = new();
            readonly Random random = new Random(7);
            public float hiss = 0.001f;
            float Hiss(float level) => (float)(Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble())) * level;

            public Room Quiet(double s) { for (int i = 0; i < s * Rate; i++) sound.Add(Hiss(hiss)); return this; }
            public Room Fan(double s, float level) { for (int i = 0; i < s * Rate; i++) sound.Add(Hiss(level)); return this; }
            public Room Clap(float level = 0.5f)
            {
                for (int i = 0; i < 0.07 * Rate; i++) sound.Add(Hiss(level * (float)Math.Exp(-i / (0.015 * Rate))) + Hiss(hiss));
                return this;
            }
            /// <summary>Buzzing syllables, five a second, that nearly close between each other.</summary>
            public Room Speak(double s, float level = 0.05f)
            {
                for (int i = 0; i < s * Rate; i++)
                {
                    double t = i / (double)Rate, loud = 0.08 + 0.92 * Math.Abs(Math.Sin(Math.PI * 5 * t + 0.4)), voice = 0;
                    for (int h = 1; h <= 6; h++) voice += Math.Sin(2 * Math.PI * 140 * h * t) / h;
                    sound.Add((float)(voice * loud * level) + Hiss(hiss));
                }
                return this;
            }
        }

        static List<float[]> Phrases(Room room, int chunk = 320, SpeechGate gate = null)
        {
            gate ??= new SpeechGate();
            var all = room.sound.ToArray();
            var found = new List<float[]>();
            var part = new float[chunk];
            for (int at = 0; at < all.Length; at += chunk)
            {
                int n = Math.Min(chunk, all.Length - at);
                Array.Copy(all, at, part, 0, n);
                if (gate.Add(part, n, out var p)) found.Add(p);
            }
            while (gate.Add(part, 0, out var more)) found.Add(more);
            return found;
        }

        static double Seconds(float[] p) => p.Length / (double)Rate;

        [Test]
        public void AWordIsFoundWithALittleBeforeAndAfter()
        {
            var p = Phrases(new Room().Quiet(1).Speak(0.7).Quiet(1.5));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(0.7 + 0.25 + 0.24, Seconds(p[0]), 0.12);
        }

        [TestCase(0.012f)] [TestCase(0.02f)]
        public void AQuietVoiceAcrossTheRoomIsHeard(float level) => Assert.AreEqual(1, Phrases(new Room().Quiet(1).Speak(0.8, level).Quiet(1)).Count);

        [Test]
        public void SpeechRightAfterTheMicrophoneOpensIsHeard()
        {
            var room = new Room();
            room.sound.AddRange(new float[3200]);   // microphones often begin with exact silence
            Assert.AreEqual(1, Phrases(room.Quiet(0.1).Speak(0.7).Quiet(1)).Count);
        }

        [TestCase(0.004f)] [TestCase(0.02f)] [TestCase(0.08f)]
        public void AFanIsNotSpeech(float level) => Assert.AreEqual(0, Phrases(new Room().Fan(12, level)).Count);

        [Test]
        public void AFanSwitchedOnIsLearnedAndSpeechOverItStillHeard()
        {
            var room = new Room { hiss = 0.012f };
            room.hiss = 0.001f; room.Quiet(2);
            room.hiss = 0.012f; room.Quiet(9);
            Assert.AreEqual(0, Phrases(room).Count);
            Assert.AreEqual(1, Phrases(room.Speak(0.8, 0.09f).Quiet(1.5)).Count);
        }

        [Test]
        public void ClapsAndLandingFeetAreNotSpeech()
        {
            var room = new Room().Quiet(1);
            for (int i = 0; i < 20; i++) room.Clap().Quiet(i % 3 == 0 ? 0.25 : 0.6);
            Assert.AreEqual(0, Phrases(room).Count);
        }

        [Test]
        public void TalkingForeverIsCutAtFourSeconds()
        {
            var p = Phrases(new Room().Quiet(1).Speak(9).Quiet(1.5));
            Assert.AreEqual(4.0, Seconds(p[0]), 0.03);
            foreach (var x in p) Assert.LessOrEqual(Seconds(x), 4.03);
            Assert.GreaterOrEqual(p.Count, 2);
        }

        [Test]
        public void TwoPhrasesAreTwo()
        {
            var p = Phrases(new Room().Quiet(1).Speak(0.6).Quiet(1).Speak(1.1).Quiet(1));
            Assert.AreEqual(2, p.Count);
            Assert.Greater(p[1].Length, p[0].Length);
        }

        [Test]
        public void AShortGapBetweenWordsStaysOnePhrase() => Assert.AreEqual(1, Phrases(new Room().Quiet(1).Speak(0.4).Quiet(0.3).Speak(0.4).Quiet(1)).Count);

        [TestCase(1)] [TestCase(97)] [TestCase(533)] [TestCase(4096)] [TestCase(100000)]
        public void TheSizeOfTheBlocksChangesNothing(int chunk)
        {
            var room = new Room().Quiet(1).Speak(0.6).Quiet(1).Speak(1.1).Quiet(1);
            var want = Phrases(room); var got = Phrases(room, chunk);
            Assert.AreEqual(want.Count, got.Count);
            for (int i = 0; i < want.Count; i++) CollectionAssert.AreEqual(want[i], got[i]);
        }

        [Test]
        public void ResetDropsHalfAPhraseButNotTheNextOne()
        {
            var gate = new SpeechGate();
            Assert.AreEqual(0, Phrases(new Room().Quiet(1).Speak(0.5), 320, gate).Count);
            Assert.IsTrue(gate.Open);
            gate.Reset();
            Assert.IsFalse(gate.Open);
            Assert.AreEqual(1, Phrases(new Room().Quiet(1).Speak(0.7).Quiet(1), 320, gate).Count);
        }

        [TestCase(48000)] [TestCase(44100)] [TestCase(8000)]
        public void OtherMicrophoneRatesKeepTheirPitch(int from)
        {
            var r = new Resampler(from);
            var got = new List<float>();
            var part = new float[from / 50];
            for (int b = 0; b < 50; b++)
            {
                for (int i = 0; i < part.Length; i++) part[i] = (float)Math.Sin(2 * Math.PI * 440 * (b * part.Length + i) / from);
                int n = r.Convert(part, part.Length, out var o);
                for (int i = 0; i < n; i++) got.Add(o[i]);
            }
            Assert.AreEqual(Rate, got.Count, 2);
            int up = 0;
            for (int i = 1; i < got.Count; i++) if (got[i - 1] < 0 && got[i] >= 0) up++;
            Assert.AreEqual(440, up, 1);
        }

        // ------------------------------------------------------------------ sound files
        static byte[] Ints(params int[] v) { var b = new byte[v.Length * 4]; Buffer.BlockCopy(v, 0, b, 0, b.Length); return b; }
        static float[] Ramp(int n) { var s = new float[n]; for (int i = 0; i < n; i++) s[i] = (i - n / 2) / (float)n; return s; }

        [Test]
        public void ASoundComesBackAsItWas()
        {
            var s = Ramp(500);
            s[0] = -3f; s[1] = 3f;   // too loud is held at the limit, not wrapped round to the other side
            Assert.IsTrue(Wav.Read(Wav.Write(s, 16000), out var got, out int rate, out int channels));
            Assert.AreEqual(16000, rate); Assert.AreEqual(1, channels); Assert.AreEqual(s.Length, got.Length);
            Assert.AreEqual(-1f, got[0], 0.001f); Assert.AreEqual(1f, got[1], 0.001f);
            for (int i = 2; i < s.Length; i++) Assert.AreEqual(s[i], got[i], 0.0001f);
        }

        [Test]
        public void OtherChunksAreSteppedOver()
        {
            var w = new List<byte>(Wav.Write(Ramp(100), 24000));
            w.InsertRange(36, new byte[] { (byte)'L', (byte)'I', (byte)'S', (byte)'T', 3, 0, 0, 0, 9, 9, 9, 0 });   // odd length, so one byte of padding
            w.AddRange(new byte[] { (byte)'i', (byte)'d', (byte)'3', (byte)' ', 2, 0, 0, 0, 7, 7 });
            Assert.IsTrue(Wav.Read(w.ToArray(), out var got, out int rate, out _));
            Assert.AreEqual(24000, rate); Assert.AreEqual(100, got.Length); Assert.AreEqual(-0.5f, got[0], 0.001f);
        }

        [TestCase(-1)] [TestCase(int.MaxValue)] [TestCase(0)] [TestCase(5000)]
        public void AWrongLengthReadsWhatIsThere(int length)
        {
            var w = Wav.Write(Ramp(100), 24000);
            Ints(length).CopyTo(w, 40);
            Assert.IsTrue(Wav.Read(w, out var got, out _, out _));
            Assert.AreEqual(100, got.Length);
        }

        [Test]
        public void HalfAFileOrRubbishIsRefusedNotACrash()
        {
            var w = Wav.Write(Ramp(100), 24000);
            for (int n = 0; n <= 45; n++) { var part = new byte[n]; Array.Copy(w, part, n); Assert.IsFalse(Wav.Read(part, out _, out _, out _), n + " bytes"); }
            Assert.IsFalse(Wav.Read(null, out _, out _, out _));
            var random = new Random(3);
            for (int i = 0; i < 2000; i++)
            {
                var b = (byte[])w.Clone();
                for (int k = 0; k < 6; k++) b[random.Next(12, 48)] = (byte)random.Next(256);
                Assert.DoesNotThrow(() => Wav.Read(b, out _, out _, out _));
            }
            var eightBit = (byte[])w.Clone(); eightBit[34] = 8;
            Assert.IsFalse(Wav.Read(eightBit, out _, out _, out _));
        }
    }
}
