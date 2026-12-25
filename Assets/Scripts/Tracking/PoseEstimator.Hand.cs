// Part of PoseEstimator: the pointer hand (menus only). MediaPipe's hand-landmark model runs on a
// crop placed from this pose's wrist, index and pinky points, like MediaPipe Holistic; it reads a fist.
using System;
using UnityEngine;

namespace Kinetik.Tracking
{
    public sealed partial class PoseEstimator
    {
        /// <summary>
        /// Where to look for the pointer hand next frame (image pixels): centred a little past the
        /// wrist toward the knuckles, turned so the fingers point up, big enough for an open hand.
        /// </summary>
        void PlaceHandCrop(PoseFrame f, int w, int h)
        {
            var imagePts = slots[0].imagePts;
            J wj = HandIsLeft ? J.LWrist : J.RWrist, ij = HandIsLeft ? J.LIndex : J.RIndex, pj = HandIsLeft ? J.LPinky : J.RPinky;
            if (f.vis[(int)wj] < 0.5f) { haveHandRoi = false; prevWristT = -1; return; }
            var wrist = imagePts[(int)wj];
            float swPx = Vector2.Distance(imagePts[(int)J.LShoulder], imagePts[(int)J.RShoulder]);
            handRoi = HandCrop(wrist, imagePts[(int)ij], imagePts[(int)pj], swPx);
            handKnucklePx = Vector2.Distance(imagePts[(int)ij], imagePts[(int)pj]);
            handCropOff = CropOffImage(handRoi, w, h);
            handWristSpeed = prevWristT > 0 && f.captureTime > prevWristT ? Vector2.Distance(wrist, prevWristPx) / (float)(f.captureTime - prevWristT) : 0f;
            // The crop is pushed along the way the wrist is moving when it is used (HandCropLed, at schedule time), by the
            // real time between this pose and the frame it is used on (round 5: the hand model lost a moving hand).
            handVel = prevWristT > 0 && f.captureTime > prevWristT && f.captureTime - prevWristT < 0.25
                ? (wrist - prevWristPx) / (float)(f.captureTime - prevWristT) : Vector2.zero;
            handRoiT = f.captureTime;
            prevWristPx = wrist; prevWristT = f.captureTime;
            haveHandRoi = handRoi.size > 8f;
        }

        float handKnucklePx, handCropOff, handWristSpeed;
        Vector2 handVel;
        double handRoiT;

        /// <summary>The crop pushed along the wrist's motion by <paramref name="dt"/> seconds (capped at 0.15 s and at 0.4 of the crop size).</summary>
        public static Roi LeadCrop(Roi roi, Vector2 velocityPx, float dt)
        {
            var lead = velocityPx * Mathf.Clamp(dt, 0f, 0.15f);
            if (lead.magnitude > roi.size * 0.4f) lead = lead.normalized * roi.size * 0.4f;
            roi.center += lead;
            return roi;
        }

        /// <summary>The fraction of the crop's box (by its size) that lies outside the image: 0 inside, 1 all outside.</summary>
        public static float CropOffImage(Roi r, int w, int h)
        {
            float half = r.size * 0.5f;
            float ix = Mathf.Max(0f, Mathf.Min(r.center.x + half, w) - Mathf.Max(r.center.x - half, 0f));
            float iy = Mathf.Max(0f, Mathf.Min(r.center.y + half, h) - Mathf.Max(r.center.y - half, 0f));
            return r.size > 1e-3f ? 1f - Mathf.Clamp01(ix * iy / (r.size * r.size)) : 0f;
        }

        Vector2 prevWristPx;
        double prevWristT = -1;

        /// <summary>The hand crop from the pose's wrist, index and pinky points (image pixels).</summary>
        public static Roi HandCrop(Vector2 wrist, Vector2 index, Vector2 pinky, float shoulderPx)
        {
            var knuckles = (index + pinky) * 0.5f;
            var d = knuckles - wrist;
            float len = d.magnitude;
            var dir = len > 1e-3f ? d / len : new Vector2(0, -1); // fingers up when unknown
            float size = Mathf.Clamp(5.1f * len, 0.45f * shoulderPx, 1.3f * shoulderPx); // a little roomier than MediaPipe's, for a moving hand
            var r = BlazeMath.FromPoints(wrist, wrist + dir);
            r.center = wrist + dir * Mathf.Max(0.7f * len, 0.12f * size);
            r.size = size;
            return r;
        }

        static readonly int[] Tips = { 8, 12, 16, 20 }, Pips = { 6, 10, 14, 18 };

        /// <summary>Hand model output (63 landmark values, then presence) → a reading.</summary>
        public static void ReadHand(ReadOnlySpan<float> o, double captureTime, HandReading r)
        {
            r.seq++;
            r.captureTime = captureTime;
            float p = o[63];
            r.presence = p < 0f || p > 1f ? BlazeMath.Sigmoid(p) : p; // some exports give the raw logit
            for (int i = 0; i < 63; i++) r.points[i] = o[i];
            r.folded = FoldedFingers(r.points, r.reach);
        }

        /// <summary>
        /// A finger is folded when its tip is closer to the wrist than its middle joint is: an open
        /// finger reaches past its middle joint, a curled one comes back toward the palm.
        /// </summary>
        public static int FoldedFingers(float[] pts, float[] reach)
        {
            var wrist = new Vector3(pts[0], pts[1], pts[2]);
            int folded = 0;
            for (int f = 0; f < 4; f++)
            {
                int t = Tips[f] * 3, m = Pips[f] * 3;
                float dt = Vector3.Distance(new Vector3(pts[t], pts[t + 1], pts[t + 2]), wrist);
                float dm = Vector3.Distance(new Vector3(pts[m], pts[m + 1], pts[m + 2]), wrist);
                float k = dm > 1e-3f ? dt / dm : 1f;
                if (reach != null) reach[f] = k;
                if (k < 1f) folded++;
            }
            return folded;
        }
    }
}
