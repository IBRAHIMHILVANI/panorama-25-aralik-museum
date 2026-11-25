using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Styled building blocks for every screen: one palette, one type scale, rounded
    /// surfaces, icons and micro-motion. Puzzle and story views are assembled from these.
    /// The look is a lantern-lit museum: night-green surfaces, brass accents, parchment text.
    /// </summary>
    internal static class MuseumKit
    {
        public static readonly Color Ink = new(.059f, .086f, .080f, .97f);
        public static readonly Color Night = new(.035f, .055f, .051f, .84f);
        public static readonly Color Brass = new(.851f, .706f, .431f, 1);
        public static readonly Color Parchment = new(.957f, .929f, .847f, 1);
        public static readonly Color Pale = new(.69f, .73f, .675f, 1);
        public static readonly Color Danger = new(.863f, .357f, .235f, 1);
        public static readonly Color Success = new(.525f, .678f, .447f, 1);

        /// <summary>Raised surface for secondary buttons and insets; readable as a shape on both Ink and Night.</summary>
        public static readonly Color Raised = new(.118f, .176f, .160f, .96f);
        /// <summary>Text and icons that sit on a brass fill.</summary>
        public static readonly Color BrassInk = new(.105f, .090f, .050f, 1);
        /// <summary>Hairline that separates a dark surface from the scene behind it.</summary>
        public static readonly Color Line = new(.851f, .706f, .431f, .26f);
        /// <summary>Caution: between calm and danger.</summary>
        public static readonly Color Amber = new(.89f, .66f, .23f, 1);

        /// <summary>The fixed type scale, in reference pixels of the 1120 x 525 canvas.</summary>
        public static class Type
        {
            public const int Hero = 50, Title = 32, Heading = 23, Lead = 18, Body = 17, Button = 16, Label = 14, Caption = 13, Kicker = 12;
        }

        /// <summary>Smallest comfortable touch target, in reference pixels.</summary>
        public const float Touch = 56f;

        private static readonly CultureInfo Turkish = new("tr-TR");
        private static Font body, display;

        /// <summary>Body face: the device's own humanist sans, which carries every Turkish letter in true bold.</summary>
        public static Font Body
        {
            get
            {
                if (body) return body;
                string[] wanted = { "Avenir Next", "SF Pro Text", "Helvetica Neue", "Roboto", "Noto Sans", "Segoe UI", "Arial" };
                string[] installed = Font.GetOSInstalledFontNames();
                bool found = false;
                for (int i = 0; i < wanted.Length && !found; i++)
                    found = Array.FindIndex(installed, name => string.Equals(name, wanted[i], StringComparison.OrdinalIgnoreCase)) >= 0;
                if (found) body = Font.CreateDynamicFontFromOSFont(wanted, Type.Body);
                if (!body) body = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return body;
            }
        }

        /// <summary>Display face: the museum's serif, for titles only.</summary>
        public static Font Display
        {
            get
            {
                if (display) return display;
                display = Resources.Load<Font>("MuseumTitle");
                return display ? display : display = Body;
            }
        }

        /// <summary>Upper case with Turkish casing rules (i becomes İ, ı becomes I).</summary>
        public static string Upper(string text) => string.IsNullOrEmpty(text) ? "" : text.ToUpper(Turkish);

        /// <summary>Stretching rect: anchors plus pixel insets.</summary>
        public static RectTransform Box(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var t = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            t.SetParent(parent, false); t.anchorMin = anchorMin; t.anchorMax = anchorMax; t.offsetMin = offsetMin; t.offsetMax = offsetMax;
            return t;
        }

        /// <summary>Fixed-size rect at an anchor point.</summary>
        public static RectTransform Place(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            var t = Box(parent, name, anchor, anchor, Vector2.zero, Vector2.zero);
            t.pivot = pivot; t.anchoredPosition = position; t.sizeDelta = size;
            return t;
        }

        /// <summary>Rounded filled surface.</summary>
        public static Image Fill(RectTransform rect, Color color, float radius = 12f, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = raycast;
            if (radius >= 1.5f) { image.sprite = MuseumSprites.Rounded(radius); image.type = Image.Type.Sliced; }
            return image;
        }

        /// <summary>Rounded hairline border as a child of <paramref name="rect"/>.</summary>
        public static Image Outline(RectTransform rect, Color color, float radius = 12f, float width = 2f)
        {
            var edge = Box(rect, "Outline", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var image = edge.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false;
            image.sprite = MuseumSprites.Stroke(radius, width); image.type = Image.Type.Sliced; image.fillCenter = false;
            return image;
        }

        /// <summary>
        /// Soft drop shadow beneath a rounded surface. It is added as the surface's first child
        /// and is empty where the surface sits, so it follows the surface when that moves or scales.
        /// </summary>
        public static Image Shadow(RectTransform rect, float radius = 12f, float blur = 18f, float drop = 6f, float strength = .5f)
        {
            float margin = MuseumSprites.ShadowMargin(blur, drop);
            var cast = Box(rect, "Shadow", Vector2.zero, Vector2.one, new Vector2(-margin, -margin), new Vector2(margin, margin));
            cast.SetAsFirstSibling();
            var image = cast.gameObject.AddComponent<Image>(); image.color = new Color(0, 0, 0, strength); image.raycastTarget = false;
            image.sprite = MuseumSprites.Shadow(radius, blur, drop); image.type = Image.Type.Sliced;
            return image;
        }

        /// <summary>Text filling its parent. display=true uses the serif title face.</summary>
        public static Text Label(Transform parent, string text, int size, Color color, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false, bool display = false) =>
            Write(Box(parent, "Label", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), text, size, color, anchor, bold, display);

        /// <summary>Text placed directly on <paramref name="rect"/>, for callers that position the rect themselves.</summary>
        public static Text Write(RectTransform rect, string text, int size, Color color, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false, bool display = false)
        {
            var label = rect.gameObject.AddComponent<Text>();
            label.font = display ? Display : Body;
            label.fontSize = size; label.color = color; label.alignment = anchor; label.text = text ?? ""; label.raycastTarget = false;
            // The serif ships in one weight that is already semi-bold; synthetic bold would smear it.
            label.fontStyle = bold && !display ? FontStyle.Bold : FontStyle.Normal;
            label.lineSpacing = display ? 1f : 1.12f;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            return label;
        }

        /// <summary>Small upper-case label with open letter spacing, used above titles and for section names. Single line.</summary>
        public static Text Kicker(Transform parent, string text, Color color, TextAnchor anchor = TextAnchor.MiddleLeft, int size = Type.Kicker)
        {
            var label = Label(parent, Upper(text), size, color, anchor, true);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.gameObject.AddComponent<MuseumTracking>().Spacing = size * .13f;
            return label;
        }

        /// <summary>Lets a single-line label shrink, down to <paramref name="smallest"/>, before it would be cut off.</summary>
        public static Text Fit(Text label, int smallest)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = label.fontSize;
            label.resizeTextMinSize = Mathf.Min(smallest, label.fontSize);
            return label;
        }

        /// <summary>Soft dark edge behind text that sits straight on the 3D scene.</summary>
        public static void Legible(Text label)
        {
            var shadow = label.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, .7f);
            shadow.effectDistance = new Vector2(0, -1.5f);
        }

        /// <summary>Styled button. icon is one of the kit's icon names or null.</summary>
        public static Button Tap(Transform parent, string name, string label, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size, Action click, bool primary = false, string icon = null)
        {
            var t = Place(parent, name, anchor, pivot, position, size);
            bool hasLabel = !string.IsNullOrEmpty(label);
            bool round = !hasLabel && Mathf.Abs(size.x - size.y) < 1f;
            float radius = round ? size.y * .5f : Mathf.Min(14f, size.y * .5f);
            var image = Fill(t, primary ? Brass : Raised, radius, true);
            // Small buttons still answer to a full-size thumb.
            float growX = Mathf.Max(0, (Touch - size.x) * .5f), growY = Mathf.Max(0, (Touch - size.y) * .5f);
            image.raycastPadding = new Vector4(-growX, -growY, -growX, -growY);
            Shadow(t, radius, primary ? 14f : 10f, primary ? 5f : 3f, primary ? .42f : .3f);
            if (primary)
            {
                // A light that falls off down the face gives the brass a struck-metal look.
                var sheen = Box(t, "Sheen", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                Fill(sheen, new Color(1, 1, 1, .2f), radius).gameObject.AddComponent<MuseumShade>();
            }
            else Outline(t, new Color(Parchment.r, Parchment.g, Parchment.b, .16f), radius, 1f);

            var button = t.gameObject.AddComponent<Button>(); button.targetGraphic = image;
            var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
            var tint = button.colors;
            tint.highlightedColor = new Color(1.0f, 1.0f, 1.0f, 1); tint.pressedColor = new Color(.84f, .84f, .84f, 1);
            tint.selectedColor = Color.white; tint.disabledColor = new Color(.6f, .6f, .6f, .45f); tint.fadeDuration = .06f;
            button.colors = tint;
            t.gameObject.AddComponent<MuseumPress>();

            var ink = primary ? BrassInk : Parchment;
            float glyph = Mathf.Min(size.y * .5f, 30f);
            if (icon != null && !hasLabel) Icon(t, icon, round ? size.y * .46f : glyph, ink);
            else if (icon != null)
            {
                var mark = Icon(t, icon, glyph, ink).rectTransform;
                mark.anchorMin = mark.anchorMax = new Vector2(0, .5f); mark.pivot = new Vector2(0, .5f);
                mark.anchoredPosition = new Vector2(Mathf.Min(16f, size.y * .28f), 0);
            }
            if (hasLabel)
            {
                float left = icon != null ? Mathf.Min(16f, size.y * .28f) + glyph + 8f : 12f;
                var text = Write(Box(t, "Label", Vector2.zero, Vector2.one, new Vector2(left, 3), new Vector2(-12, -3)),
                    label, Type.Button, ink, TextAnchor.MiddleCenter, true);
                text.lineSpacing = .95f;
                Fit(text, 11);
            }
            button.onClick.AddListener(() =>
            {
                MuseumSound.Play(Cue.Tap);
                MuseumSound.Haptic(0);
                click?.Invoke();
            });
            return button;
        }

        /// <summary>
        /// Named pictogram. Names: interact, run, camera, notebook, pause, close, back, next, check, cross,
        /// hint, map, water, telegraph, supply, shield, repair, aid, sound, mute, walk, eye, compass, star, lock, play, home.
        /// Also available: pin, arrow, diamond, warning, clock, person, rosette, talk, dot; and for the approved story
        /// ticket, pouch, scissors, seal, flame.
        /// </summary>
        public static Image Icon(Transform parent, string icon, float size, Color color)
        {
            var t = Place(parent, "Icon " + icon, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(size, size));
            var image = t.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false;
            image.sprite = MuseumIcons.Get(icon);
            return image;
        }

        /// <summary>Ornamental divider: two brass hairlines meeting at a small rosette.</summary>
        public static RectTransform Ornament(Transform parent, Vector2 anchor, Vector2 pivot, Vector2 position, float width, Color color)
        {
            var row = Place(parent, "Ornament", anchor, pivot, position, new Vector2(width, 16));
            float arm = Mathf.Max(0, width * .5f - 14f);
            var soft = new Color(color.r, color.g, color.b, color.a * .55f);
            Fill(Place(row, "Left rule", new Vector2(.5f, .5f), new Vector2(1, .5f), new Vector2(-14, 0), new Vector2(arm, 1.5f)), soft, 0);
            Fill(Place(row, "Right rule", new Vector2(.5f, .5f), new Vector2(0, .5f), new Vector2(14, 0), new Vector2(arm, 1.5f)), soft, 0);
            Icon(row, "rosette", 16, color);
            return row;
        }

        /// <summary>The fade group of a rect, added on first use.</summary>
        public static CanvasGroup Group(RectTransform rect)
        {
            var group = rect.GetComponent<CanvasGroup>();
            return group ? group : rect.gameObject.AddComponent<CanvasGroup>();
        }

        /// <summary>Brief scale pop that draws the eye (success, new objective).</summary>
        public static void Pulse(RectTransform rect) => MuseumMotion.Pulse(rect);

        /// <summary>Short horizontal shake (wrong answer).</summary>
        public static void Shake(RectTransform rect) => MuseumMotion.Shake(rect);

        /// <summary>Fade and rise into place.</summary>
        public static void Appear(RectTransform rect, float seconds = .18f) => MuseumMotion.Appear(rect, seconds);
    }
}
