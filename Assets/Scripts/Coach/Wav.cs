using System;

namespace Kasrat.Coach
{
    /// <summary>WAV files in memory: what the microphone heard on its way out, Bulbul's voice on its way in. 16-bit only.</summary>
    public static class Wav
    {
        /// <summary>One channel, 16 bits.</summary>
        public static byte[] Write(float[] samples, int rate)
        {
            int bytes = samples.Length * 2;
            var w = new byte[44 + bytes];
            Tag(w, 0, "RIFF"); Int(w, 4, 36 + bytes); Tag(w, 8, "WAVE");
            Tag(w, 12, "fmt "); Int(w, 16, 16); Short(w, 20, 1); Short(w, 22, 1); Int(w, 24, rate); Int(w, 28, rate * 2); Short(w, 32, 2); Short(w, 34, 16);
            Tag(w, 36, "data"); Int(w, 40, bytes);
            for (int i = 0; i < samples.Length; i++)
                Short(w, 44 + i * 2, (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * 32767f));
            return w;
        }

        /// <summary>Samples come back with the channels interleaved. False when it isn't a 16-bit WAV with sound in it.</summary>
        public static bool Read(byte[] wav, out float[] samples, out int rate, out int channels)
        {
            samples = null; rate = 0; channels = 0;
            if (wav == null || wav.Length < 12 || !Is(wav, 0, "RIFF") || !Is(wav, 8, "WAVE")) return false;
            for (long p = 12; p + 8 <= wav.Length;)
            {
                int at = (int)p + 8, room = wav.Length - at;
                long size = BitConverter.ToUInt32(wav, (int)p + 4);
                if (Is(wav, (int)p, "fmt "))
                {
                    if (size < 16 || room < 16) return false;
                    int format = BitConverter.ToUInt16(wav, at);
                    channels = BitConverter.ToUInt16(wav, at + 2); rate = BitConverter.ToInt32(wav, at + 4);
                    if ((format != 1 && format != 0xFFFE) || BitConverter.ToUInt16(wav, at + 14) != 16 || channels < 1 || channels > 8 || rate < 1000 || rate > 384000) return false;
                }
                else if (Is(wav, (int)p, "data"))
                {
                    if (channels == 0) return false;
                    // A voice that was streamed has no length yet (0 or the largest number): everything that follows is sound.
                    int bytes = size == 0 || size > room ? room : (int)size;
                    int n = bytes / 2 / channels * channels;
                    if (n == 0) return false;
                    samples = new float[n];
                    for (int i = 0; i < n; i++) samples[i] = BitConverter.ToInt16(wav, at + i * 2) / 32768f;
                    return true;
                }
                p = at + size + (size & 1);
            }
            return false;
        }

        static void Tag(byte[] w, int at, string s) { for (int i = 0; i < 4; i++) w[at + i] = (byte)s[i]; }
        static bool Is(byte[] w, int at, string s) => w[at] == s[0] && w[at + 1] == s[1] && w[at + 2] == s[2] && w[at + 3] == s[3];
        static void Int(byte[] w, int at, int v) { for (int i = 0; i < 4; i++) w[at + i] = (byte)(v >> (8 * i)); }
        static void Short(byte[] w, int at, short v) { w[at] = (byte)v; w[at + 1] = (byte)(v >> 8); }
    }
}
