using UnityEngine;

namespace Kinetik.Tracking
{
    /// <summary>BlazePose landmark indices. L/R are the person's own left and right.</summary>
    public enum J
    {
        Nose = 0, LEyeIn, LEye, LEyeOut, REyeIn, REye, REyeOut, LEar, REar, MouthL, MouthR,
        LShoulder = 11, RShoulder, LElbow, RElbow, LWrist, RWrist, LPinky, RPinky, LIndex, RIndex,
        LThumb, RThumb, LHip = 23, RHip, LKnee, RKnee, LAnkle, RAnkle, LHeel, RHeel, LFoot, RFoot,
        // Auxiliary points the landmark model adds for tracking: body centre and the scale point.
        AuxCenter = 33, AuxScale = 34,
    }

    /// <summary>
    /// One pose from one camera frame.
    /// Positions are in view space: mirrored like a mirror, x right and y down, both in units of
    /// the image height (x runs 0..aspect, y 0..1). z is the model's relative depth in the same units.
    /// </summary>
    public sealed class PoseFrame
    {
        public const int Count = 33;
        public const int CountWithAux = 39;

        public readonly Vector3[] p = new Vector3[CountWithAux];
        public readonly float[] vis = new float[CountWithAux];
        public float presence;
        /// <summary>Realtime (seconds) the camera captured the frame.</summary>
        public double captureTime;
        /// <summary>Realtime the pose became available on the main thread.</summary>
        public double readyTime;
        /// <summary>Image width / height.</summary>
        public float aspect = 16f / 9f;
        /// <summary>True for frames made by <see cref="SyntheticBody"/> (tour and tests).</summary>
        public bool synthetic;

        public Vector2 P(J j) => p[(int)j];
        public float V(J j) => vis[(int)j];

        public void CopyFrom(PoseFrame o)
        {
            System.Array.Copy(o.p, p, CountWithAux);
            System.Array.Copy(o.vis, vis, CountWithAux);
            presence = o.presence;
            captureTime = o.captureTime;
            readyTime = o.readyTime;
            aspect = o.aspect;
            synthetic = o.synthetic;
        }
    }

    /// <summary>The 33-point skeleton as bone pairs, used by the avatar and debug drawings.</summary>
    public static class Skeleton
    {
        public static readonly (J a, J b)[] Bones =
        {
            (J.LShoulder, J.RShoulder), (J.LShoulder, J.LElbow), (J.LElbow, J.LWrist),
            (J.RShoulder, J.RElbow), (J.RElbow, J.RWrist), (J.LShoulder, J.LHip), (J.RShoulder, J.RHip),
            (J.LHip, J.RHip), (J.LHip, J.LKnee), (J.LKnee, J.LAnkle), (J.RHip, J.RKnee), (J.RKnee, J.RAnkle),
            (J.LAnkle, J.LFoot), (J.RAnkle, J.RFoot), (J.LWrist, J.LIndex), (J.RWrist, J.RIndex),
        };
    }
}
