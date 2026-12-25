using UnityEngine;

namespace Kinetik.Shell
{
    /// <summary>What Kasrat remembers between launches (PlayerPrefs). The names the copied tracking code uses are kept.</summary>
    public static class Settings
    {
        const string P = "kasrat.";

        /// <summary>-1 = not timed on this device yet, 0 = lite pose model, 1 = full pose model.</summary>
        public static int FullModel
        {
            get => PlayerPrefs.GetInt(P + "model", -1);
            set => PlayerPrefs.SetInt(P + "model", value);
        }

        /// <summary>The camera picked by hand; empty = the best one for this device.</summary>
        public static string Camera
        {
            get => PlayerPrefs.GetString(P + "camera", "");
            set => PlayerPrefs.SetString(P + "camera", value);
        }

        public static bool LeftHanded
        {
            get => PlayerPrefs.GetInt(P + "lefthanded", 0) == 1;
            set => PlayerPrefs.SetInt(P + "lefthanded", value ? 1 : 0);
        }

        /// <summary>The language of the coach's lines (a file in Resources/Cues), "en" for now.</summary>
        public static string Language
        {
            get => PlayerPrefs.GetString(P + "lang", "en");
            set => PlayerPrefs.SetString(P + "lang", value);
        }

        public static void Save() => PlayerPrefs.Save();
    }
}
