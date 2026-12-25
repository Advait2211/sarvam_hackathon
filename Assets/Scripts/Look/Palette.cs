using UnityEngine;

namespace Kinetik.Look
{
    /// <summary>The Kinetik colours. Hex values are sRGB; neon uses are multiplied into HDR so bloom picks them up.</summary>
    public static class Palette
    {
        public static readonly Color Cyan = Hex(0x2EF2FF);
        public static readonly Color Magenta = Hex(0xFF3DCB);
        public static readonly Color Violet = Hex(0x8A5CFF);
        public static readonly Color Lime = Hex(0x7CFF6B);
        public static readonly Color Gold = Hex(0xFFC93D);
        public static readonly Color Orange = Hex(0xFF8A3D);
        public static readonly Color Red = Hex(0xFF3B4E);
        public static readonly Color White = Hex(0xF4F1FF);
        public static readonly Color Ink = Hex(0x07060F);

        public static Color Hex(int rgb, float a = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);

        /// <summary>Colour × intensity, keeping alpha. Intensities above 1 glow under bloom.</summary>
        public static Color Glow(Color c, float intensity) => new Color(c.r * intensity, c.g * intensity, c.b * intensity, c.a);

        public static string Css(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

        /// <summary>A deeper, readable version of a bright colour for text on white panels.</summary>
        public static Color Deep(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            return Color.HSVToRGB(h, Mathf.Min(1f, s * 1.15f + 0.1f), Mathf.Min(v, 0.78f));
        }
    }
}
