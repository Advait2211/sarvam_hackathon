using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>
    /// A posable stand-in person that produces the same <see cref="PoseFrame"/>s the camera does.
    /// The screenshot tour and the unit tests drive the whole game with it, no camera needed.
    /// Units are view space: mirrored, image heights, y down. The person's right is screen right.
    /// </summary>
    public sealed class SyntheticBody
    {
        public float aspect = 16f / 9f;
        public float centerX = 8f / 9f;
        public float feetY = 0.94f;
        public float height = 0.8f;
        /// <summary>Lift off the floor, image heights.</summary>
        public float jump;
        /// <summary>0 = standing, 1 = deep duck.</summary>
        public float duck;
        /// <summary>Hand targets in view space; null means relaxed at the side.</summary>
        public Vector2? leftHand, rightHand;
        /// <summary>Ankle targets in view space (pose game legs); null means standing.</summary>
        public Vector2? leftFoot, rightFoot;
        /// <summary>Kasrat (high knees): each knee raised toward the camera, 0 = standing, 1 = knee level with the hips; the shin hangs straight down.</summary>
        public float leftKneeUp, rightKneeUp;
        /// <summary>Folded fingers (0..4) of each hand, as the hand model would read them (the tour's fist; menus only).</summary>
        public int leftFolded, rightFolded;
        /// <summary>Mean finger reach to publish (open about 1.3, a fist about 0.7); negative = from the folded count.</summary>
        public float handReach = -1f;
        /// <summary>The hand model can't see the hand (presence 0).</summary>
        public bool handHidden;
        public float breathe = 1f;
        /// <summary>Upper-body lean to the side (view units): shoulders, head and arms shift, hips stay.</summary>
        public float lean;
        /// <summary>Sitting at a desk: the knees sit just below the hips (thighs toward the camera) and the feet are out of view.</summary>
        public bool seated;
        /// <summary>Heels (and ankles) raised, toes on the floor: standing on tiptoes. The body above rises with it, hips by the same amount. Image heights.</summary>
        public float tiptoe;
        /// <summary>Shoulders, head and arms raised while the hips stay: a shrug. Image heights.</summary>
        public float shrug;
        /// <summary>Every foot point raised while the hips stay (a tracking glitch on the feet). Image heights.</summary>
        public float feetUp;

        // Fractions of height, measured up from the feet.
        const float Ankle = 0.04f, Knee = 0.28f, Hip = 0.53f, Shoulder = 0.82f, Nose = 0.93f, Eye = 0.945f, Mouth = 0.915f;
        const float ShoulderHalf = 0.105f, HipHalf = 0.06f, KneeHalf = 0.055f, AnkleHalf = 0.06f;
        const float UpperArm = 0.17f, Forearm = 0.15f, HandLen = 0.07f;

        public float ShoulderWidth => 2f * ShoulderHalf * height;
        public float TorsoLength => (Shoulder - Hip) * height;

        public Vector2 ShoulderPoint(bool left) => new Vector2(centerX + lean + (left ? -1 : 1) * ShoulderHalf * height,
            Y(Shoulder) + DuckShift(Shoulder));

        float Y(float frac) => feetY - jump - frac * height - tiptoe * Mathf.Clamp01(frac / Hip);
        float DuckShift(float frac) => frac > Knee ? duck * 0.22f * height * Mathf.InverseLerp(Knee, Hip, Mathf.Min(frac, Hip)) : 0f;

        public PoseFrame Make(double t, PoseFrame f)
        {
            float H = height;
            float b = Mathf.Sin((float)t * 2.1f) * 0.003f * breathe;
            void Set(J j, float x, float y)
            {
                f.p[(int)j] = new Vector3(x, y, 0f);
                bool inside = x > 0f && x < aspect && y > 0f && y < 1f;
                f.vis[(int)j] = inside ? 0.98f : 0.05f;
            }
            float upper(float frac) => Y(frac) + DuckShift(frac) + b - (frac > Hip ? shrug : 0f);

            float hx = centerX;          // hips and legs
            float cx = centerX + lean;   // head, shoulders, arms
            Set(J.Nose, cx, upper(Nose));
            Set(J.LEyeIn, cx - 0.012f * H, upper(Eye)); Set(J.LEye, cx - 0.022f * H, upper(Eye)); Set(J.LEyeOut, cx - 0.03f * H, upper(Eye));
            Set(J.REyeIn, cx + 0.012f * H, upper(Eye)); Set(J.REye, cx + 0.022f * H, upper(Eye)); Set(J.REyeOut, cx + 0.03f * H, upper(Eye));
            Set(J.LEar, cx - 0.045f * H, upper(0.935f)); Set(J.REar, cx + 0.045f * H, upper(0.935f));
            Set(J.MouthL, cx - 0.015f * H, upper(Mouth)); Set(J.MouthR, cx + 0.015f * H, upper(Mouth));

            var ls = new Vector2(cx - ShoulderHalf * H, upper(Shoulder));
            var rs = new Vector2(cx + ShoulderHalf * H, upper(Shoulder));
            Set(J.LShoulder, ls.x, ls.y); Set(J.RShoulder, rs.x, rs.y);

            float hipY = Y(Hip) + DuckShift(Hip);
            Set(J.LHip, hx - HipHalf * H, hipY); Set(J.RHip, hx + HipHalf * H, hipY);
            float kneeOut = duck * 0.05f * H;
            Set(J.LKnee, hx - KneeHalf * H - kneeOut, Y(Knee)); Set(J.RKnee, hx + KneeHalf * H + kneeOut, Y(Knee));
            float up = tiptoe + feetUp;
            Set(J.LAnkle, hx - AnkleHalf * H, Y(Ankle) - up); Set(J.RAnkle, hx + AnkleHalf * H, Y(Ankle) - up);
            Set(J.LHeel, hx - AnkleHalf * H + 0.005f, Y(0.015f) - up); Set(J.RHeel, hx + AnkleHalf * H - 0.005f, Y(0.015f) - up);
            Set(J.LFoot, hx - AnkleHalf * H - 0.03f * H, Y(0.005f) - feetUp); Set(J.RFoot, hx + AnkleHalf * H + 0.03f * H, Y(0.005f) - feetUp);
            if (seated)
            {
                Set(J.LKnee, hx - KneeHalf * H, hipY + 0.1f * H); Set(J.RKnee, hx + KneeHalf * H, hipY + 0.1f * H);
                foreach (var j in new[] { J.LAnkle, J.RAnkle, J.LHeel, J.RHeel, J.LFoot, J.RFoot }) Set(j, hx, 1.6f);
            }
            if (leftFoot.HasValue && !seated) Leg(true, new Vector2(hx - HipHalf * H, hipY), leftFoot.Value, Set);
            if (rightFoot.HasValue && !seated) Leg(false, new Vector2(hx + HipHalf * H, hipY), rightFoot.Value, Set);

            if (leftKneeUp > 0f && !seated) RaiseKnee(true, leftKneeUp, hx, hipY, Set);
            if (rightKneeUp > 0f && !seated) RaiseKnee(false, rightKneeUp, hx, hipY, Set);

            Arm(f, true, ls, leftHand, Set);
            Arm(f, false, rs, rightHand, Set);

            f.p[(int)J.AuxCenter] = new Vector3(hx, hipY, 0f);
            f.p[(int)J.AuxScale] = new Vector3(cx, upper(1.05f), 0f);
            for (int i = 35; i < PoseFrame.CountWithAux; i++) f.p[i] = f.p[(int)J.AuxCenter];
            f.presence = 1f;
            f.aspect = aspect;
            f.captureTime = t;
            f.readyTime = t + 0.05;
            f.synthetic = true;
            return f;
        }

        void Arm(PoseFrame f, bool left, Vector2 s, Vector2? target, System.Action<J, float, float> set)
        {
            float H = height, a = UpperArm * H, c = Forearm * H;
            float side = left ? -1f : 1f;
            Vector2 elbow, wrist;
            if (!target.HasValue)
            {
                elbow = s + new Vector2(side * 0.03f * H, a * 0.98f);
                wrist = elbow + new Vector2(side * 0.015f * H, c * 0.98f);
            }
            else
            {
                var tg = target.Value;
                var d = tg - s;
                float dist = Mathf.Clamp(d.magnitude, 0.05f * H, (a + c) * 0.999f);
                var dir = d.normalized;
                // Law of cosines for the shoulder angle; bend the elbow outward/down.
                float cosA = Mathf.Clamp((a * a + dist * dist - c * c) / (2f * a * dist), -1f, 1f);
                float ang = Mathf.Acos(cosA);
                var e1 = s + Rotate(dir, ang) * a;
                var e2 = s + Rotate(dir, -ang) * a;
                float score1 = side * (e1.x - s.x) + (e1.y - s.y) * 0.5f;
                float score2 = side * (e2.x - s.x) + (e2.y - s.y) * 0.5f;
                elbow = score1 >= score2 ? e1 : e2;
                wrist = s + dir * dist;
            }
            var handDir = (wrist - elbow).normalized;
            set(left ? J.LElbow : J.RElbow, elbow.x, elbow.y);
            set(left ? J.LWrist : J.RWrist, wrist.x, wrist.y);
            var idx = wrist + handDir * HandLen * H;
            set(left ? J.LIndex : J.RIndex, idx.x, idx.y);
            set(left ? J.LPinky : J.RPinky, idx.x - side * 0.01f * H, idx.y - 0.01f * H);
            set(left ? J.LThumb : J.RThumb, wrist.x - side * 0.02f * H + handDir.x * 0.03f * H, wrist.y + handDir.y * 0.03f * H);
        }

        /// <summary>A knee lifted toward the camera: seen from the front the thigh shortens and the foot rises with the knee.</summary>
        void RaiseKnee(bool left, float up, float hx, float hipY, System.Action<J, float, float> set)
        {
            float H = height, side = left ? -1f : 1f, rise = up * (Y(Knee) - hipY);
            float x = hx + side * KneeHalf * H, ankle = Y(Ankle) - rise;
            set(left ? J.LKnee : J.RKnee, x, Y(Knee) - rise);
            set(left ? J.LAnkle : J.RAnkle, x, ankle);
            set(left ? J.LHeel : J.RHeel, x, ankle + 0.025f * H);
            set(left ? J.LFoot : J.RFoot, x + side * 0.02f * H, ankle + 0.035f * H);
        }

        /// <summary>Two-bone leg: the knee bends outward to put the ankle on the target.</summary>
        void Leg(bool left, Vector2 hip, Vector2 target, System.Action<J, float, float> set)
        {
            float H = height, a = (Hip - Knee) * H, c = (Knee - Ankle) * H, side = left ? -1f : 1f;
            var d = target - hip;
            float dist = Mathf.Clamp(d.magnitude, 0.05f * H, (a + c) * 0.999f);
            var dir = d.normalized;
            float ang = Mathf.Acos(Mathf.Clamp((a * a + dist * dist - c * c) / (2f * a * dist), -1f, 1f));
            var k1 = hip + Rotate(dir, ang) * a;
            var k2 = hip + Rotate(dir, -ang) * a;
            var knee = side * (k1.x - hip.x) >= side * (k2.x - hip.x) ? k1 : k2;
            var ankle = hip + dir * dist;
            set(left ? J.LKnee : J.RKnee, knee.x, knee.y);
            set(left ? J.LAnkle : J.RAnkle, ankle.x, ankle.y);
            set(left ? J.LHeel : J.RHeel, ankle.x, ankle.y + 0.012f * H);
            set(left ? J.LFoot : J.RFoot, ankle.x + side * 0.03f * H, ankle.y + 0.02f * H);
        }

        static Vector2 Rotate(Vector2 v, float a)
        {
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Vector2(c * v.x - s * v.y, s * v.x + c * v.y);
        }
    }
}
