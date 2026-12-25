using System.Collections;
using System.IO;
using Kasrat.Coach;
using Kinetik.Moves;
using Kinetik.Shell;
using UnityEngine;

namespace Kasrat.Shell
{
    /// <summary>
    /// Runs the real app with the stand-in person instead of a camera: --demo ID does one set of one exercise and stays open,
    /// --tour DIR does a short set of each, saves a picture of every screen into DIR, and quits.
    /// </summary>
    public sealed class DemoPlayer : MonoBehaviour
    {
        App app;
        SyntheticBody s;

        public void Begin(App app, TrackingService tracking, string id, string shots)
        {
            this.app = app; s = tracking.Synthetic;
            s.aspect = Screen.width / (float)Screen.height;
            s.centerX = s.aspect * 0.5f;
            StartCoroutine(shots != null ? Tour(shots) : One(id, null, 99));
        }

        void Rest()
        {
            s.duck = s.jump = s.leftKneeUp = s.rightKneeUp = 0f;
            s.leftHand = s.rightHand = s.leftFoot = s.rightFoot = null;
        }

        IEnumerator One(string id, string shots, int reps)
        {
            yield return new WaitForSecondsRealtime(1f);
            app.Pick(id);
            if (app.Run == null) { Debug.LogError("[Kasrat] no exercise called " + id); yield break; }
            var ex = app.Run.exercise;
            // Sitting-height exercises are done closer to the camera.
            s.height = ex.Zone == BodyZone.Full ? (s.aspect < 1f ? 0.7f : 0.75f) : 0.82f;
            bool shot = false;
            while (app.Current is App.State.Setup or App.State.Countdown)
            {
                Rest();
                if (app.Current == App.State.Setup && app.Raise)
                {
                    float H = s.height;
                    s.leftHand = s.ShoulderPoint(true) + new Vector2(-0.02f, -0.28f) * H;
                    s.rightHand = s.ShoulderPoint(false) + new Vector2(0.02f, -0.28f) * H;
                    if (!shot) { shot = true; yield return new WaitForSecondsRealtime(0.4f); yield return Shot(shots, id + "-1-setup"); }
                }
                yield return null;
            }
            float t0 = Time.unscaledTime;
            bool mid = false;
            while (app.Current == App.State.Playing)
            {
                float u = (Time.unscaledTime - t0) / ex.DemoSeconds;
                // A hold is one long pose per leg, not a loop.
                if (ex is TreePose tree) { ex.Demo(s, tree.SecondSide ? 0.7f : 0.2f); }
                else ex.Demo(s, u);
                if (!mid && u > 2.4f) { mid = true; yield return Shot(shots, id + "-2-playing"); }
                if (u >= reps && ex.Kind != ExerciseKind.Hold) app.Finish();
                yield return null;
            }
            Rest();
            yield return new WaitForSecondsRealtime(0.5f);
            yield return Shot(shots, id + "-3-summary");
            Debug.Log($"[Kasrat] demo {id}: good {app.Run?.Good} partial {app.Run?.Partial} held {app.Run?.HeldSeconds:0.0}");
        }

        IEnumerator Tour(string dir)
        {
            Directory.CreateDirectory(dir);
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Shot(dir, "0-menu");
            foreach (var ex in ExerciseList.All())
            {
                yield return One(ex.Id, dir, 5);
                app.ToMenu();
            }
            app.OpenHistory();
            yield return new WaitForSecondsRealtime(0.5f);
            yield return Shot(dir, "9-history");
            Application.Quit(0);
        }

        static IEnumerator Shot(string dir, string name)
        {
            if (dir == null) yield break;
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            yield return null; yield return null;
        }
    }
}
