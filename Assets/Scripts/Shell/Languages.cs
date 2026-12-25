using UnityEngine;

namespace Kasrat.Shell
{
    /// <summary>
    /// The languages the coach speaks: words in Resources/Cues, voice in Resources/Voice. Each is listed by its own name, so you can find
    /// yours without reading English. The same list, with Sarvam's codes and voices, is in sarvam/languages.py.
    /// </summary>
    public static class Languages
    {
        public readonly struct Language
        {
            /// <summary>font: for scripts the app's own fonts don't have (null = they do).</summary>
            public readonly string code, name, font;
            public Language(string code, string name, string font) { this.code = code; this.name = name; this.font = font; }
        }

        public static readonly Language[] All =
        {
            new Language("en", "English", null),
            new Language("hi", "हिन्दी", "Baloo2-Bold"),
            new Language("mr", "मराठी", "Baloo2-Bold"),
            new Language("ta", "தமிழ்", "BalooThambi2-Bold"),
            new Language("te", "తెలుగు", "BalooTammudu2-Bold"),
            new Language("kn", "ಕನ್ನಡ", "BalooTamma2-Bold"),
            new Language("bn", "বাংলা", "BalooDa2-Bold"),
        };

        public static Language Find(string code)
        {
            foreach (var l in All) if (l.code == code) return l;
            return All[0];
        }

        /// <summary>The device's language when the coach speaks it, else English.</summary>
        public static string OfDevice => Application.systemLanguage switch
        {
            SystemLanguage.Hindi => "hi",
            _ => "en",
        };
    }
}
