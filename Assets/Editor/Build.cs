using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Kasrat.EditorTools
{
    /// <summary>Builds, started by scripts/build.sh mac | android | ios. They go to $KASRAT_BUILDS (scripts/root.sh), else ./Builds.</summary>
    public static class Build
    {
        static readonly string Root = System.Environment.GetEnvironmentVariable("KASRAT_BUILDS") ?? "Builds";

        public static void Mac() => Run(BuildTarget.StandaloneOSX, Root + "/mac/Kasrat.app");
        public static void Android() { EditorUserBuildSettings.buildAppBundle = false; Run(BuildTarget.Android, Root + "/android/Kasrat.apk"); }
        public static void IOS() => Run(BuildTarget.iOS, Root + "/ios/xcode");

        static void Run(BuildTarget target, string path)
        {
            Setup.Configure();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var s = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { Setup.ScenePath }, locationPathName = path, target = target, options = BuildOptions.None,
                // Keeps the session log (body points and events, never pictures) on. Remove for a store build.
                extraScriptingDefines = new[] { "KASRAT_DEV" },
            }).summary;
            Debug.Log($"[Kasrat] build {target}: {s.result}, {s.totalSize / (1024f * 1024f):F1} MB, {s.totalTime.TotalSeconds:F0} s → {path}");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
