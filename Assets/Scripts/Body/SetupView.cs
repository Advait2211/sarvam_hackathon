using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>
    /// The points and visibilities the set-up check, the start rules and the quiet measurement need,
    /// copied out of one body tracker. A plain struct (no heap), so a second player's tracker can
    /// build its own and reuse every rule. View space: mirrored, x right, y down (0 = top of the image), image heights.
    /// </summary>
    public struct SetupView
    {
        public bool present;
        public float aspect, sw, rawSW, t;
        public Vector2 shoulderMid, hipMid, center, nose, lShoulder, rShoulder, lHip, rHip, lKnee, rKnee, lAnkle, rAnkle, lElbow, rElbow, lWrist, rWrist;
        /// <summary>The lower foot's lowest seen point (toe or heel) when both feet are in view: the floor line a jump is measured from.</summary>
        public float footY;
        public bool footV;
        public bool noseV, lShoulderV, rShoulderV, lHipV, rHipV, lKneeV, rKneeV, lAnkleV, rAnkleV, lElbowV, rElbowV, lWristV, rWristV;

        public bool ShouldersV => lShoulderV && rShoulderV;
        public bool HipsV => lHipV && rHipV;
        public bool KneesV => lKneeV && rKneeV;
        public bool AnklesV => lAnkleV && rAnkleV;
        /// <summary>Where lanes are read from: the hips, else the shoulders (same as <see cref="BodyTracker.LaneX"/>).</summary>
        public float LaneX => HipsV ? hipMid.x : shoulderMid.x;

        public static SetupView From(BodyTracker b)
        {
            var v = new SetupView
            {
                present = b.Present, aspect = b.Aspect, sw = b.SW, rawSW = b.RawSW, t = b.T,
                shoulderMid = b.ShoulderMid, hipMid = b.HipMid, center = b.Center,
                nose = b.P(J.Nose), lShoulder = b.P(J.LShoulder), rShoulder = b.P(J.RShoulder), lHip = b.P(J.LHip), rHip = b.P(J.RHip),
                lKnee = b.P(J.LKnee), rKnee = b.P(J.RKnee), lAnkle = b.P(J.LAnkle), rAnkle = b.P(J.RAnkle),
                lElbow = b.P(J.LElbow), rElbow = b.P(J.RElbow), lWrist = b.P(J.LWrist), rWrist = b.P(J.RWrist),
                noseV = b.Visible(J.Nose), lShoulderV = b.Visible(J.LShoulder), rShoulderV = b.Visible(J.RShoulder),
                lHipV = b.Visible(J.LHip), rHipV = b.Visible(J.RHip), lKneeV = b.Visible(J.LKnee), rKneeV = b.Visible(J.RKnee),
                lAnkleV = b.Visible(J.LAnkle), rAnkleV = b.Visible(J.RAnkle),
                lElbowV = b.Visible(J.LElbow), rElbowV = b.Visible(J.RElbow), lWristV = b.Visible(J.LWrist), rWristV = b.Visible(J.RWrist),
            };
            v.footY = b.FootY(out v.footV);
            return v;
        }
    }
}
