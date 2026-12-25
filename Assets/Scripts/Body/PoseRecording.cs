using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>
    /// Body-point recordings: one JSON object per line, small enough to keep as test fixtures.
    /// Recorded with --record during real play, replayed by the tests and by --replay.
    /// </summary>
    public static class PoseRecording
    {
        [Serializable]
        class Line
        {
            public double t;
            public float a;
            public float[] p;
            public float[] v;
        }

        public static string ToLine(PoseFrame f)
        {
            var l = new Line { t = f.captureTime, a = f.aspect, p = new float[PoseFrame.CountWithAux * 3], v = new float[PoseFrame.CountWithAux] };
            for (int i = 0; i < PoseFrame.CountWithAux; i++)
            {
                l.p[i * 3] = R(f.p[i].x); l.p[i * 3 + 1] = R(f.p[i].y); l.p[i * 3 + 2] = R(f.p[i].z);
                l.v[i] = R(f.vis[i]);
            }
            return JsonUtility.ToJson(l);
        }

        static float R(float x) => Mathf.Round(x * 100000f) / 100000f;

        public static List<PoseFrame> Parse(string text)
        {
            var list = new List<PoseFrame>();
            foreach (var raw in text.Split('\n'))
            {
                var s = raw.Trim();
                if (s.Length == 0) continue;
                var l = JsonUtility.FromJson<Line>(s);
                var f = new PoseFrame { captureTime = l.t, readyTime = l.t + 0.05, aspect = l.a, presence = 1f };
                for (int i = 0; i < PoseFrame.CountWithAux && i * 3 + 2 < l.p.Length; i++)
                {
                    f.p[i] = new Vector3(l.p[i * 3], l.p[i * 3 + 1], l.p[i * 3 + 2]);
                    f.vis[i] = i < l.v.Length ? l.v[i] : 0f;
                }
                list.Add(f);
            }
            return list;
        }

        /// <summary>Appends frames to a file as they arrive.</summary>
        public sealed class Writer : IDisposable
        {
            readonly StreamWriter w;
            public Writer(string path)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                w = new StreamWriter(path, false, new UTF8Encoding(false));
            }
            public void Add(PoseFrame f) => w.WriteLine(ToLine(f));
            public void Dispose() => w.Dispose();
        }
    }
}
