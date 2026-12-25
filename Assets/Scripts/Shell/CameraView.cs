using Kasrat.Coach;
using Kinetik.Moves;
using Kinetik.Look;
using Kinetik.Tracking;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kinetik.Shell
{
    /// <summary>
    /// The camera picture with the tracked joints drawn on it (round 8, piece 5): a small one in the
    /// corner while you play, and a large one for the Set up screen. Display only: the picture is never
    /// saved, captured or sent anywhere, and the joints are the tracker's own (never invented).
    /// App feeds every view through <see cref="Feed"/> once a frame; each view repaints only when a new pose arrived.
    /// </summary>
    public sealed class CameraView : VisualElement
    {
        public const float CornerW = 320f, CornerH = 180f, LargeW = 880f, LargeH = 495f;
        public enum Zone { None, Full, Reach, Upper }

        /// <summary>The one small view, bottom-right (made by UiRoot). Null before the UI exists.</summary>
        public static CameraView Corner { get; private set; }

        // ---- shared feed (set by App each frame) ----
        static IFrameSource source;
        static BodyTracker body;
        static bool placeholder;
        static int poseVersion;

        public static void Feed(IFrameSource src, BodyTracker tracker, bool tourPlaceholder)
        {
            if (!ReferenceEquals(body, tracker))
            {
                if (body != null) body.Updated -= OnPose;
                body = tracker;
                if (body != null) body.Updated += OnPose;
            }
            source = src; placeholder = tourPlaceholder;
        }
        static void OnPose(BodyTracker _) => poseVersion++;

        // ---- pure maths (tested in CameraViewTests) ----

        /// <summary>How to show the camera texture upright and mirrored: uv flips are in the stored frame, then a rotation.</summary>
        public struct ImageLayout { public bool flipX, flipY, sideways; public int rotateDeg; }

        public static ImageLayout LayoutFor(SourceOrientation o) => new ImageLayout
        {
            // Mirrored like the pose view; the stored picture is turned by -rotation (a mirror reverses the turn),
            // and a vertically mirrored texture is flipped back, the same inputs BlazeMath.ImageToUV uses.
            flipX = true, flipY = o.verticallyMirrored, sideways = o.Sideways, rotateDeg = -o.rotation,
        };

        public static float UprightAspect(SourceOrientation o) =>
            o.UprightHeight > 0 ? o.UprightWidth / (float)o.UprightHeight : 16f / 9f;

        /// <summary>The biggest size of this aspect that fits inside maxW x maxH.</summary>
        public static Vector2 FitSize(float aspect, float maxW, float maxH)
        {
            aspect = Mathf.Max(aspect, 0.1f);
            return maxW / maxH > aspect ? new Vector2(maxH * aspect, maxH) : new Vector2(maxW, maxW / aspect);
        }

        /// <summary>Body point (mirrored, image heights, y down) to a spot in a w x h picture.</summary>
        public static Vector2 BodyToElement(Vector2 p, float aspect, float w, float h) =>
            new Vector2(p.x / Mathf.Max(aspect, 0.01f) * w, p.y * h);

        // ---- bones ----
        static readonly J[] BoneA =
        {
            J.LShoulder, J.LShoulder, J.LElbow, J.RShoulder, J.RElbow, J.LShoulder, J.RShoulder, J.LHip, J.LHip, J.LKnee, J.RHip, J.RKnee,
        };
        static readonly J[] BoneB =
        {
            J.RShoulder, J.LElbow, J.LWrist, J.RElbow, J.RWrist, J.LHip, J.RHip, J.RHip, J.LKnee, J.LAnkle, J.RKnee, J.RAnkle,
        };
        /// <summary>Kasrat: which limb each bone belongs to, so the one being corrected turns red.</summary>
        static readonly Limb[] BoneLimb =
        {
            Limb.Torso, Limb.LArm, Limb.LArm, Limb.RArm, Limb.RArm, Limb.Torso, Limb.Torso, Limb.Torso, Limb.LLeg, Limb.LLeg, Limb.RLeg, Limb.RLeg,
        };
        static Limb wrong;
        /// <summary>Kasrat: the limbs to draw in red (None = all fine).</summary>
        public static void MarkWrong(Limb limbs) { if (limbs != wrong) { wrong = limbs; poseVersion++; } }

        static readonly Color BoneColor = Palette.Cyan;
        static readonly Color Navy = new Color(0.06f, 0.12f, 0.28f, 1f);

        // ---- instance ----
        readonly Image img;
        readonly VisualElement layer;
        float maxW, maxH;
        readonly float border;
        bool full;
        int seenVersion = -1;
        float aspect = 16f / 9f;
        SourceOrientation seenOrient;
        Texture seenTex;
        bool seenPlaceholder;
        bool zoneOn; Zone zone; Vector2 zoneMin, zoneMax; float fillL, fillR;

        CameraView(float maxW, float maxH, float border)
        {
            this.maxW = maxW; this.maxH = maxH; this.border = border;
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.overflow = Overflow.Hidden;
            style.borderTopWidth = style.borderBottomWidth = style.borderLeftWidth = style.borderRightWidth = border;
            style.borderTopColor = style.borderBottomColor = style.borderLeftColor = style.borderRightColor = Color.white;
            float rad = border * 4.5f;
            style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = rad;
            style.backgroundColor = Navy;
            style.display = DisplayStyle.None;

            img = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            img.style.position = Position.Absolute;
            Add(img);
            layer = new VisualElement { pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = layer.style.top = layer.style.right = layer.style.bottom = 0;
            layer.generateVisualContent += Draw;
            Add(layer);
            Resize(aspect);
            schedule.Execute(Tick).Every(16);
        }

        /// <summary>The small one, bottom-right. Created once by UiRoot and parented there.</summary>
        public static CameraView CreateCorner()
        {
            Corner = new CameraView(CornerW, CornerH, 6f);
            Corner.style.right = 40; Corner.style.bottom = 40;
            return Corner;
        }

        bool atTop;
        /// <summary>The corner picture sits top right on the menu screens (their buttons and cards fill the bottom) and bottom right in a game (the score fills the top).</summary>
        public void PlaceCorner(bool top)
        {
            if (top == atTop) return;
            atTop = top;
            style.top = top ? new StyleLength(40f) : new StyleLength(StyleKeyword.Auto);
            style.bottom = top ? new StyleLength(StyleKeyword.Auto) : new StyleLength(40f);
        }

        /// <summary>A large view (about 880x495) added to <paramref name="parent"/>; position it yourself. Shown while it's attached.</summary>
        public static CameraView Large(VisualElement parent)
        {
            var v = new CameraView(LargeW, LargeH, 8f);
            v.style.display = DisplayStyle.Flex;
            parent?.Add(v);
            return v;
        }

        /// <summary>
        /// Kasrat: as large as its parent allows, whatever the parent's shape. Never cropped: what you see is exactly what the coach
        /// sees, so "step back" always makes sense.
        /// </summary>
        public static CameraView Full(VisualElement parent)
        {
            var v = new CameraView(LargeW, LargeH, 0f) { full = true };
            v.style.display = DisplayStyle.Flex;
            parent.Add(v);
            parent.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (e.newRect.width < 1f || e.newRect.height < 1f) return;
                v.maxW = e.newRect.width; v.maxH = e.newRect.height;
                v.Resize(v.aspect);
            });
            return v;
        }

        public void Show(bool on) => style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        public bool Shown => resolvedStyle.display != DisplayStyle.None;

        /// <summary>
        /// Overlay hook for the Set up screen. zone: the outline the game needs (Full = head to feet,
        /// Upper = head to hips) as a box in body units (image heights, mirrored, y down). fillLeft and
        /// fillRight: 0..1 rings around the wrists (0 draws nothing).
        /// </summary>
        public void SetOverlay(Zone z, Vector2 zoneMin, Vector2 zoneMax, float fillLeft, float fillRight)
        {
            if (z == zone && zoneMin == this.zoneMin && zoneMax == this.zoneMax && fillLeft == fillL && fillRight == fillR) return;
            zone = z; zoneOn = z != Zone.None; this.zoneMin = zoneMin; this.zoneMax = zoneMax; fillL = fillLeft; fillR = fillRight;
            layer.MarkDirtyRepaint();
        }

        public void ClearOverlay() => SetOverlay(Zone.None, default, default, 0f, 0f);

        /// <summary>Is this screen point (panel units) over the view while it is shown?</summary>
        public bool Covers(Vector2 panelPoint) => Shown && worldBound.Contains(panelPoint);

        void Resize(float asp)
        {
            aspect = asp;
            var s = FitSize(asp, maxW, maxH);
            style.width = s.x + border * 2f; style.height = s.y + border * 2f;
            if (full) { style.left = (maxW - s.x) * 0.5f; style.top = (maxH - s.y) * 0.5f; }
            bool side = seenOrient.Sideways && !placeholder;
            float cw = side ? s.y : s.x, ch = side ? s.x : s.y;
            img.style.width = cw; img.style.height = ch;
            img.style.left = (s.x - cw) * 0.5f; img.style.top = (s.y - ch) * 0.5f;
        }

        void Tick()
        {
            if (style.display == DisplayStyle.None) return;
            bool ph = placeholder || source == null;
            if (ph != seenPlaceholder) { seenPlaceholder = ph; img.style.display = ph ? DisplayStyle.None : DisplayStyle.Flex; seenVersion = -1; }
            if (!ph)
            {
                var o = source.Orientation;
                float asp = UprightAspect(o);
                if (o.rotation != seenOrient.rotation || o.verticallyMirrored != seenOrient.verticallyMirrored
                    || o.textureWidth != seenOrient.textureWidth || o.textureHeight != seenOrient.textureHeight)
                {
                    seenOrient = o;
                    var l = LayoutFor(o);
                    img.uv = new Rect(l.flipX ? 1 : 0, l.flipY ? 1 : 0, l.flipX ? -1 : 1, l.flipY ? -1 : 1);
                    img.style.rotate = new Rotate(l.rotateDeg);
                    Resize(asp);
                    seenVersion = -1;
                }
                var tex = source.Texture;
                if (!ReferenceEquals(tex, seenTex)) { seenTex = tex; img.image = tex; }
            }
            else
            {
                float asp = body != null ? body.Aspect : 16f / 9f;
                if (Mathf.Abs(asp - aspect) > 0.001f || seenOrient.Sideways) { seenOrient = default; Resize(asp); }
            }
            if (seenVersion != poseVersion) { seenVersion = poseVersion; layer.MarkDirtyRepaint(); }
        }

        void Draw(MeshGenerationContext mgc)
        {
            var p = mgc.painter2D;
            float w = layer.contentRect.width, h = layer.contentRect.height;
            if (w < 2f || h < 2f) return;
            float k = Mathf.Min(Mathf.Max(w, h) / CornerW, 3f);
            if (zoneOn)
            {
                var a = BodyToElement(zoneMin, aspect, w, h); var b = BodyToElement(zoneMax, aspect, w, h);
                p.strokeColor = new Color(1f, 0.79f, 0.24f, 0.95f); p.lineWidth = Mathf.Max(3f, 3f * k * 0.5f);
                p.lineJoin = LineJoin.Round;
                p.BeginPath(); p.MoveTo(a); p.LineTo(new Vector2(b.x, a.y)); p.LineTo(b); p.LineTo(new Vector2(a.x, b.y)); p.ClosePath(); p.Stroke();
            }
            var t = body;
            if (t == null) return;
            p.lineCap = LineCap.Round; p.lineWidth = Mathf.Max(3f, 4.5f * k);
            for (int i = 0; i < BoneA.Length; i++)
            {
                float v = Mathf.Min(t.vis[(int)BoneA[i]], t.vis[(int)BoneB[i]]);
                if (v < BodyTracker.VisibleThreshold) continue; // never draw a bone we can't see
                float al = Mathf.Lerp(0.45f, 1f, Mathf.InverseLerp(BodyTracker.VisibleThreshold, 0.8f, v));
                var c = (wrong & BoneLimb[i]) != 0 ? Palette.Red : BoneColor;
                p.strokeColor = new Color(c.r, c.g, c.b, al);
                p.BeginPath(); p.MoveTo(BodyToElement(t.pos[(int)BoneA[i]], aspect, w, h)); p.LineTo(BodyToElement(t.pos[(int)BoneB[i]], aspect, w, h)); p.Stroke();
            }
            float dot = Mathf.Max(3.5f, 5f * k);
            Dot(p, t, J.Nose, w, h, dot, BoneColor);
            Dot(p, t, J.LWrist, w, h, dot * 1.25f, Color.white);
            Dot(p, t, J.RWrist, w, h, dot * 1.25f, Color.white);
            for (int j = (int)J.LShoulder; j <= (int)J.RAnkle; j++)
            {
                if (j == (int)J.LWrist || j == (int)J.RWrist || (j > (int)J.RWrist && j < (int)J.LHip)) continue;
                Dot(p, t, (J)j, w, h, dot * 0.8f, Color.white);
            }
            Ring(p, t, J.LWrist, fillL, w, h, dot * 3.2f);
            Ring(p, t, J.RWrist, fillR, w, h, dot * 3.2f);
        }

        void Dot(Painter2D p, BodyTracker t, J j, float w, float h, float r, Color c)
        {
            if (t.vis[(int)j] < BodyTracker.VisibleThreshold) return;
            p.fillColor = c; p.BeginPath(); p.Arc(BodyToElement(t.pos[(int)j], aspect, w, h), r, 0f, 360f); p.ClosePath(); p.Fill();
        }

        void Ring(Painter2D p, BodyTracker t, J j, float fill, float w, float h, float r)
        {
            if (fill <= 0f || t.vis[(int)j] < BodyTracker.VisibleThreshold) return;
            var c = BodyToElement(t.pos[(int)j], aspect, w, h);
            p.lineWidth = r * 0.28f; p.lineCap = LineCap.Butt;
            p.strokeColor = new Color(1f, 1f, 1f, 0.35f);
            p.BeginPath(); p.Arc(c, r, 0f, 360f); p.Stroke();
            p.strokeColor = Palette.Lime;
            p.BeginPath(); p.Arc(c, r, -90f, -90f + 360f * Mathf.Clamp01(fill)); p.Stroke();
        }
    }
}
