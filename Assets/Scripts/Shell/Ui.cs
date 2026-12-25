using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kasrat.Shell
{
    /// <summary>
    /// The one UI Toolkit panel: the camera picture at the back, one screen on top. Sized for a laptop lying wide or a phone standing
    /// upright, and it changes over when the phone is turned.
    /// </summary>
    public sealed class Ui : MonoBehaviour
    {
        public VisualElement Root { get; private set; }
        /// <summary>Behind every screen: the camera picture.</summary>
        public VisualElement Back { get; private set; }
        VisualElement front, screen;
        PanelSettings panel;
        bool? portrait;
        Rect safe;
        float scale;

        public static Ui Create(Transform parent)
        {
            var go = new GameObject("UI");
            go.transform.SetParent(parent, false);
            var ui = go.AddComponent<Ui>();
            ui.Build();
            return ui;
        }

        void Build()
        {
            panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/KasratTheme");
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.screenMatchMode = PanelScreenMatchMode.Expand;   // never smaller than the reference, so nothing laid out for it is cut
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            Root = doc.rootVisualElement;
            Root.styleSheets.Add(Resources.Load<StyleSheet>("UI/Kasrat"));
            Root.AddToClassList("root");
            Back = Box("layer", "night"); front = Box("layer");
            Root.Add(Back); Root.Add(front);
            Fit();
        }

        void Update() => Fit();

        void Fit()
        {
            bool tall = Screen.height > Screen.width;
            if (portrait != tall)
            {
                portrait = tall;
                panel.referenceResolution = tall ? new Vector2Int(1080, 1920) : new Vector2Int(1920, 1080);
                Root.EnableInClassList("portrait", tall);
            }
            // Keep the screens clear of the notch and the home bar; the picture may go under them.
            float k = Root.layout.width / Screen.width;
            if (float.IsNaN(k) || k <= 0f || (Screen.safeArea == safe && k == scale)) return;
            safe = Screen.safeArea; scale = k;
            front.style.left = safe.xMin * k; front.style.right = (Screen.width - safe.xMax) * k;
            front.style.bottom = safe.yMin * k; front.style.top = (Screen.height - safe.yMax) * k;
        }

        /// <summary>
        /// Changes the lettering for a language (see the font-... rules at the end of Kasrat.uss). Indian scripts join and reorder their
        /// letters, which only Unity's advanced text generator does.
        /// </summary>
        public void SetLanguage(Languages.Language l)
        {
            foreach (var x in Languages.All) if (x.font != null) Root.RemoveFromClassList("font-" + x.font);
            if (l.font != null) Root.AddToClassList("font-" + l.font);
            Shape(Root, l.font != null);
        }

        public static void Shape(VisualElement e, bool indian) => e.style.unityTextGenerator = indian ? TextGeneratorType.Advanced : new StyleEnum<TextGeneratorType>(StyleKeyword.Null);

        /// <summary>A few words at the top for a moment (what the microphone heard).</summary>
        public void Toast(string text)
        {
            toast?.RemoveFromHierarchy();
            var t = toast = Text(text, "toast");
            Root.Add(t);
            t.schedule.Execute(() => t.RemoveFromHierarchy()).StartingIn(2600);
        }
        Label toast;

        /// <summary>Replaces the screen.</summary>
        public VisualElement Show(VisualElement next)
        {
            screen?.RemoveFromHierarchy();
            screen = next;
            screen.AddToClassList("layer");
            front.Add(screen);
            return screen;
        }

        // ---- small builders ----
        public static VisualElement Box(params string[] classes)
        {
            var v = new VisualElement { pickingMode = PickingMode.Ignore };
            foreach (var c in classes) v.AddToClassList(c);
            return v;
        }

        public static Label Text(string text, params string[] classes)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }

        public static Button Button(string text, Action click, bool main = false)
        {
            var b = new Button(click) { text = text, focusable = false };   // Space and Enter belong to the app's own keys
            b.RemoveFromClassList("unity-button");
            b.AddToClassList("btn");
            if (main) b.AddToClassList("btn--main");
            return b;
        }

        public static void Shown(VisualElement e, bool on) => e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
