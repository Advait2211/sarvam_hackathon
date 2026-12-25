using System.Runtime.InteropServices;
using UnityEngine;

namespace Kinetik.Shell
{
    /// <summary>
    /// How hot the device is: 0 nominal, 1 fair, 2 serious, 3 critical.
    /// iPhone: NSProcessInfo.thermalState (Plugins/iOS/KinetikThermal.mm).
    /// Android 10+: PowerManager.getCurrentThermalStatus, folded into the same 0..3 scale.
    /// Elsewhere: 0.
    /// </summary>
    public static class Thermal
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int KinetikThermalState();
#endif
        static float nextPoll;
        static int cached;

        public static int State
        {
            get
            {
                if (Time.unscaledTime < nextPoll) return cached;
                nextPoll = Time.unscaledTime + 2f;
                cached = Read();
                return cached;
            }
        }

        static int Read()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try { return KinetikThermalState(); } catch { return 0; }
#elif UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                if (version.GetStatic<int>("SDK_INT") < 29) return 0;
                using var pm = activity.Call<AndroidJavaObject>("getSystemService", "power");
                int s = pm.Call<int>("getCurrentThermalStatus"); // 0 none .. 6 shutdown
                return s <= 1 ? 0 : s == 2 ? 1 : s == 3 ? 2 : 3;
            }
            catch { return 0; }
#else
            return 0;
#endif
        }

        public static string Label(int s) => s switch { 0 => "cool", 1 => "warm", 2 => "hot", _ => "very hot" };
    }
}
