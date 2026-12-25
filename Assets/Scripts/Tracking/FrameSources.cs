using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Video;

namespace Kinetik.Tracking
{
    /// <summary>Somewhere camera-like frames come from: the webcam, a video file or a still image.</summary>
    public interface IFrameSource : IDisposable
    {
        string Name { get; }
        Texture Texture { get; }
        bool IsReady { get; }
        SourceOrientation Orientation { get; }
        /// <summary>True once per new frame, with the estimated realtime the frame was captured.</summary>
        bool PollNewFrame(out double captureTime);
    }

    public sealed class WebcamSource : IFrameSource
    {
        /// <summary>Time from light hitting the sensor to the frame reaching Unity (estimated).</summary>
        public static float SensorLatency = 0.035f;

        readonly WebCamTexture tex;
        public string Name { get; }
        public bool FrontFacing { get; }
        public Texture Texture => tex;
        public bool IsReady => tex != null && tex.isPlaying && tex.width > 16;

        public SourceOrientation Orientation => new SourceOrientation
        {
            textureWidth = tex.width,
            textureHeight = tex.height,
            rotation = ((tex.videoRotationAngle % 360) + 360) % 360,
            verticallyMirrored = tex.videoVerticallyMirrored,
        };

        /// <summary>1080p gives the hand model enough pixels to read a fist from 3 m; 30 fps is what
        /// laptop and phone cameras actually deliver (asking for 60 got 28.5 on the M2 Mac).</summary>
        public const int RequestWidth = 1920, RequestHeight = 1080, RequestFps = 30;

        public WebcamSource(WebCamDevice device, int width = RequestWidth, int height = RequestHeight, int fps = RequestFps)
        {
            Name = device.name;
            FrontFacing = device.isFrontFacing;
            tex = new WebCamTexture(device.name, width, height, fps) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.Play();
        }

        public bool PollNewFrame(out double captureTime)
        {
            captureTime = Time.realtimeSinceStartupAsDouble - SensorLatency;
            return IsReady && tex.didUpdateThisFrame;
        }

        public void Dispose()
        {
            if (tex == null) return;
            tex.Stop();
            UnityEngine.Object.Destroy(tex);
        }

        /// <summary>
        /// Kasrat: you watch the screen while you exercise, so a phone uses the camera on the screen's side
        /// (Kinetik preferred the rear one, for a TV). On a laptop, the built-in camera.
        /// </summary>
        public static WebCamDevice? PickDefault(string preferredName = null)
        {
            var devices = WebCamTexture.devices;
            if (devices == null || devices.Length == 0) return null;
            if (!string.IsNullOrEmpty(preferredName))
                foreach (var d in devices) if (d.name == preferredName) return d;
            if (Application.isMobilePlatform)
            {
                var front = devices.Where(d => d.isFrontFacing).ToArray();
                foreach (var d in front) if (d.kind == WebCamKind.UltraWideAngle) return d;
                if (front.Length > 0) return front[0];
                var rear = devices.Where(d => !d.isFrontFacing).ToArray();
                foreach (var d in rear) if (d.kind == WebCamKind.UltraWideAngle) return d;
                foreach (var d in rear) if (d.kind == WebCamKind.WideAngle) return d;
                if (rear.Length > 0) return rear[0];
            }
            // Desktop: prefer a built-in camera over virtual ones (Continuity Camera etc. still work if picked in Settings).
            foreach (var d in devices)
                if (d.name.IndexOf("FaceTime", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    d.name.IndexOf("Built-in", StringComparison.OrdinalIgnoreCase) >= 0) return d;
            return devices[0];
        }
    }

    public sealed class VideoFileSource : IFrameSource
    {
        readonly VideoPlayer player;
        readonly GameObject host;
        RenderTexture rt;
        bool fresh;
        public string Name { get; }
        public Texture Texture => rt;
        public bool IsReady => rt != null && player.isPlaying;
        public SourceOrientation Orientation => new SourceOrientation
        {
            textureWidth = rt != null ? rt.width : 1, textureHeight = rt != null ? rt.height : 1,
        };
        public double PlaybackTime => player.time;
        public bool Finished { get; private set; }

        public VideoFileSource(string path, bool loop)
        {
            Name = System.IO.Path.GetFileName(path);
            host = new GameObject("VideoSource");
            UnityEngine.Object.DontDestroyOnLoad(host);
            player = host.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.source = UnityEngine.Video.VideoSource.Url;
            player.url = path.StartsWith("file://") ? path : "file://" + path;
            player.isLooping = loop;
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.skipOnDrop = true;
            player.sendFrameReadyEvents = true;
            // Test videos must keep playing on menus and pauses, whatever the game clock does.
            player.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            player.errorReceived += (_, msg) => Debug.LogWarning("[Kinetik] video error: " + msg);
            player.prepareCompleted += vp =>
            {
                Debug.Log($"[Kinetik] video ready {vp.width}x{vp.height} at {vp.frameRate:0.#} fps");
                rt = new RenderTexture((int)vp.width, (int)vp.height, 0, RenderTextureFormat.ARGB32);
                vp.targetTexture = rt;
                vp.Play();
            };
            player.frameReady += (_, _) => fresh = true;
            player.loopPointReached += _ => { if (!loop) Finished = true; };
            player.Prepare();
        }

        long lastFrame = -1;
        double nextStatus;
        int statusLeft = 10;

        public bool PollNewFrame(out double captureTime)
        {
            captureTime = Time.realtimeSinceStartupAsDouble;
            // Once a second for the first 10 s: is the video prepared and moving? (a silent stall is hard to see)
            if (statusLeft > 0 && captureTime >= nextStatus)
            {
                statusLeft--; nextStatus = captureTime + 1.0;
                Debug.Log($"[Kinetik] video status prepared={player.isPrepared} playing={player.isPlaying} frame={player.frame} time={player.time:0.00}");
            }
            // frameReady is the main signal; a frame-number change is the fallback if that event never comes.
            long f = player.frame;
            bool moved = f >= 0 && f != lastFrame && rt != null && player.isPlaying;
            if (!fresh && !moved) return false;
            fresh = false; lastFrame = f;
            return true;
        }

        public void Dispose()
        {
            if (host != null) UnityEngine.Object.Destroy(host);
            if (rt != null) rt.Release();
        }
    }

    public sealed class ImageSource : IFrameSource
    {
        readonly Texture2D tex;
        public string Name { get; }
        public Texture Texture => tex;
        public bool IsReady => tex != null;
        public SourceOrientation Orientation => new SourceOrientation { textureWidth = tex.width, textureHeight = tex.height };

        public ImageSource(string path)
        {
            Name = System.IO.Path.GetFileName(path);
            tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.LoadImage(System.IO.File.ReadAllBytes(path));
            tex.wrapMode = TextureWrapMode.Clamp;
        }

        public ImageSource(Texture2D t, string name) { tex = t; Name = name; }

        public bool PollNewFrame(out double captureTime)
        {
            captureTime = Time.realtimeSinceStartupAsDouble;
            return true;
        }

        public void Dispose() { }
    }
}
