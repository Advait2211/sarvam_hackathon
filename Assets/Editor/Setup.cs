using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Kasrat.EditorTools
{
    /// <summary>
    /// Project settings from code, run before every build (or by hand: scripts/unity.sh configure -executeMethod
    /// Kasrat.EditorTools.Setup.Configure). Safe to run again. Cut down from Kinetik's.
    /// </summary>
    public static class Setup
    {
        public const string Product = "Kasrat", Bundle = "com.advait.kasrat", ScenePath = "Assets/Scenes/Boot.unity";
        const string SettingsDir = "Assets/Settings";
        const string CameraWhy = "Kasrat watches your body through the camera to count your exercise and correct your form. Video never leaves your phone.";

        const string MicWhy = "When you turn voice commands on, Kasrat listens for words like start and stop. Sarvam turns them into commands.";

        [MenuItem("Kasrat/Configure Project")]
        public static void Configure()
        {
            Player();
            Rendering();
            Scene();
            AssetDatabase.SaveAssets();
            Debug.Log("[Kasrat] project configured");
        }

        static void Player()
        {
            PlayerSettings.companyName = "Advait Desai";
            PlayerSettings.productName = Product;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            // A phone can stand upright or lie on its side.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = PlayerSettings.allowedAutorotateToPortraitUpsideDown = true;
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.bundleVersion = "0.1.0";
            foreach (var t in new[] { NamedBuildTarget.Android, NamedBuildTarget.iOS, NamedBuildTarget.Standalone })
                PlayerSettings.SetApplicationIdentifier(t, Bundle);

            // The voice helper is a small server on your own computer, reached over plain http on your own network.
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;

            // Android: 64-bit, Vulkan for running the pose model on the GPU (GLES 3.1 compute as the fallback).
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            if ((int)PlayerSettings.Android.minSdkVersion < 26) PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.Android.renderOutsideSafeArea = true;
            PlayerSettings.Android.forceInternetPermission = true;

            // iPhone: the signing team comes from the environment, so it isn't in the repository.
            PlayerSettings.iOS.cameraUsageDescription = CameraWhy;
            PlayerSettings.iOS.microphoneUsageDescription = MicWhy;
            PlayerSettings.iOS.targetOSVersionString = "16.0";
            var team = System.Environment.GetEnvironmentVariable("APPLE_TEAM_ID");
            if (!string.IsNullOrEmpty(team)) PlayerSettings.iOS.appleDeveloperTeamID = team;
            PlayerSettings.iOS.appleEnableAutomaticSigning = true;

            // Mac: Mono builds fast.
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;

            // No Unity analytics, ads or crash reports: camera and body data stay on the device.
            UnityEditor.Analytics.AnalyticsSettings.enabled = false;
            UnityEditor.CrashReporting.CrashReportingSettings.enabled = false;
            PlayerSettings.enableCrashReportAPI = false;

            // Both input systems on: the new one for keys and touch, the old one stays harmless.
            var ps = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset").FirstOrDefault();
            if (ps == null) return;
            var so = new SerializedObject(ps);
            var p = so.FindProperty("activeInputHandler");
            if (p != null) { p.intValue = 2; so.ApplyModifiedPropertiesWithoutUndo(); }
        }

        static void Rendering()
        {
            Directory.CreateDirectory(SettingsDir);
            const string rendererPath = SettingsDir + "/KasratRenderer.asset", urpPath = SettingsDir + "/KasratURP.asset";
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (renderer == null)
            {
                // URP's own creator fills in its resources; it is internal, so it is called by reflection.
                var create = typeof(UniversalRenderPipelineAsset).GetMethod("CreateRendererAsset", BindingFlags.NonPublic | BindingFlags.Static);
                renderer = (UniversalRendererData)create.Invoke(null, new object[] { rendererPath, RendererType.UniversalRenderer, false, "Renderer" });
            }
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(urpPath);
            if (urp == null) { urp = UniversalRenderPipelineAsset.Create(renderer); AssetDatabase.CreateAsset(urp, urpPath); }
            GraphicsSettings.defaultRenderPipeline = urp;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = urp;
                QualitySettings.vSyncCount = 0;
            }
            QualitySettings.SetQualityLevel(current, false);
        }

        static void Scene()
        {
            Directory.CreateDirectory("Assets/Scenes");
            // Empty on purpose: App starts itself and builds everything in code.
            if (!File.Exists(ScenePath)) EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single), ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}
