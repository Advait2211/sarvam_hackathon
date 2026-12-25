using Kasrat.Coach;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kasrat.Shell
{
    /// <summary>A stick figure doing the exercise over and over, drawn from the same movement the tests count, so it can't show a wrong rep.</summary>
    public sealed class DemoFigure : VisualElement
    {
        static readonly Color Body = new Color(1f, 1f, 1f, 0.95f), Accent = new Color(1f, 0.62f, 0.18f, 1f);
        readonly Exercise ex;
        readonly SyntheticBody s = new SyntheticBody { feetY = 0.97f, height = 0.8f, breathe = 0f };
        readonly PoseFrame f = new PoseFrame();
        readonly float offset;

        public DemoFigure(Exercise ex, float offset = 0f)
        {
            this.ex = ex; this.offset = offset;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            schedule.Execute(MarkDirtyRepaint).Every(33);
        }

        void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (r.width < 4f || r.height < 4f) return;
            s.aspect = r.width / r.height; s.centerX = s.aspect * 0.5f;
            ex.Demo(s, Time.unscaledTime / ex.DemoSeconds + offset);
            s.Make(0, f);
            var p = mgc.painter2D;
            float H = r.height;
            Vector2 At(J j) => new Vector2(f.p[(int)j].x, f.p[(int)j].y) * H;
            p.lineCap = LineCap.Round; p.lineJoin = LineJoin.Round; p.lineWidth = H * 0.032f;
            void Line(Color c, params J[] js)
            {
                p.strokeColor = c; p.BeginPath(); p.MoveTo(At(js[0]));
                for (int i = 1; i < js.Length; i++) p.LineTo(At(js[i]));
                p.Stroke();
            }
            Line(Body, J.LShoulder, J.RShoulder, J.RHip, J.LHip, J.LShoulder);
            Line(Body, J.LHip, J.LKnee, J.LAnkle); Line(Body, J.RHip, J.RKnee, J.RAnkle);
            Line(Accent, J.LShoulder, J.LElbow, J.LWrist); Line(Accent, J.RShoulder, J.RElbow, J.RWrist);
            p.fillColor = Body; p.BeginPath(); p.Arc(At(J.Nose), H * 0.055f, 0f, 360f); p.ClosePath(); p.Fill();
        }
    }
}
