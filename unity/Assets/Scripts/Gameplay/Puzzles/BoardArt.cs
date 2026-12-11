using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Drawing tools shared by the puzzle boards: the sketch palette, cached pictogram sprites,
    /// round-ended lines and small captions. Everything is placed in board pixels measured from
    /// the board's bottom-left corner, so a board lays itself out from its own width and height.
    /// </summary>
    internal static class BoardArt
    {
        public static readonly Color Paper = new(.905f, .862f, .745f, 1);
        /// <summary>Ink for drawings and writing on paper.</summary>
        public static readonly Color Sepia = new(.235f, .18f, .125f, 1);
        /// <summary>The red pencil the route is drawn with.</summary>
        public static readonly Color Pencil = new(.70f, .22f, .16f, 1);
        public static readonly Color Water = new(.38f, .68f, .82f, 1);
        public static readonly Color WaterLight = new(.78f, .92f, .98f, 1);
        /// <summary>Basin, empty slot and inset plate: a darker well in the page.</summary>
        public static readonly Color Hollow = new(.012f, .026f, .024f, .78f);
        /// <summary>The dry bed of a water channel.</summary>
        public static readonly Color Bed = new(.02f, .036f, .034f, 1);
        /// <summary>Marks drawn on a brass fill.</summary>
        public static readonly Color OnBrass = new(.11f, .09f, .05f, 1);

        private const int GlyphSize = 96;
        private static readonly Dictionary<string, Sprite> glyphs = new();
        private static Sprite capsule;

        /// <summary>Pictogram sprite by <see cref="BoardGlyphs"/> name, white with an alpha edge so any colour can tint it.</summary>
        public static Sprite Glyph(string name)
        {
            if (glyphs.TryGetValue(name, out var cached) && cached) return cached;
            var sprite = Sprite.Create(Texture(BoardGlyphs.Paint(name, GlyphSize), GlyphSize, "Board " + name),
                new Rect(0, 0, GlyphSize, GlyphSize), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return glyphs[name] = sprite;
        }

        private const int CapsuleSide = 48, CapsuleBorder = 23;

        /// <summary>A disc sliced so it stretches into a line with round ends.</summary>
        private static Sprite Capsule
        {
            get
            {
                if (capsule) return capsule;
                const int side = CapsuleSide;
                capsule = Sprite.Create(Texture(BoardGlyphs.Paint("disc", side), side, "Board capsule"), new Rect(0, 0, side, side),
                    new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(CapsuleBorder, CapsuleBorder, CapsuleBorder, CapsuleBorder));
                capsule.hideFlags = HideFlags.HideAndDontSave;
                return capsule;
            }
        }

        private static Texture2D Texture(byte[] alpha, int side, string name)
        {
            var pixels = new Color32[alpha.Length];
            for (int i = 0; i < alpha.Length; i++) pixels[i] = new Color32(255, 255, 255, alpha[i]);
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, false, true)
            { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>Rect of a given size centred on a board position.</summary>
        public static RectTransform At(Transform parent, string name, Vector2 centre, Vector2 size) =>
            MuseumKit.Place(parent, name, Vector2.zero, new Vector2(.5f, .5f), centre, size);

        /// <summary>Rect from its bottom-left corner.</summary>
        public static RectTransform Area(Transform parent, string name, float x, float y, float width, float height) =>
            MuseumKit.Place(parent, name, Vector2.zero, Vector2.zero, new Vector2(x, y), new Vector2(width, height));

        /// <summary>Pictogram centred on a board position.</summary>
        public static Image Mark(Transform parent, string glyph, Vector2 centre, float size, Color color)
        {
            var image = At(parent, "Mark " + glyph, centre, new Vector2(size, size)).gameObject.AddComponent<Image>();
            image.sprite = Glyph(glyph); image.color = color; image.raycastTarget = false;
            return image;
        }

        /// <summary>Flat rectangle with square corners (bars, levels, rules).</summary>
        public static Image Block(Transform parent, string name, float x, float y, float width, float height, Color color)
        {
            var image = Area(parent, name, x, y, width, height).gameObject.AddComponent<Image>();
            image.color = color; image.raycastTarget = false;
            return image;
        }

        /// <summary>Line with round ends between two board positions.</summary>
        public static Image Line(Transform parent, string name, Vector2 from, Vector2 to, float thickness, Color color)
        {
            var image = At(parent, name, from, Vector2.zero).gameObject.AddComponent<Image>();
            image.sprite = Capsule; image.type = Image.Type.Sliced; image.color = color; image.raycastTarget = false;
            Span(image, from, to, thickness);
            return image;
        }

        /// <summary>Re-lays a line made with <see cref="Line"/>; used to grow it while it is being drawn.</summary>
        public static void Span(Image line, Vector2 from, Vector2 to, float thickness)
        {
            // The sliced corners are scaled so each end cap is exactly half the thickness: a true round end.
            float density = CapsuleBorder * 2f / Mathf.Max(.5f, thickness);
            if (!Mathf.Approximately(line.pixelsPerUnitMultiplier, density)) line.pixelsPerUnitMultiplier = density;
            Vector2 along = to - from;
            var rect = line.rectTransform;
            rect.anchoredPosition = (from + to) * .5f;
            rect.sizeDelta = new Vector2(along.magnitude + thickness, thickness);
            rect.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg);
        }

        /// <summary>
        /// One line of text aligned in a box centred on a board position. The line is never clipped
        /// away: a tight box only positions it.
        /// </summary>
        public static Text Caption(Transform parent, string text, Vector2 centre, Vector2 size, int fontSize, Color color,
            TextAnchor anchor = TextAnchor.MiddleCenter, bool bold = false, bool display = false)
        {
            var label = MuseumKit.Label(At(parent, "Caption", centre, size), text, fontSize, color, anchor, bold, display);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        public static Color Fade(Color color, float alpha) => new(color.r, color.g, color.b, alpha);

        /// <summary>Usable size of a stage, with a sane fallback while the canvas has not been laid out yet.</summary>
        public static Vector2 Measure(RectTransform stage)
        {
            var size = stage.rect.size;
            return new Vector2(size.x >= 320 ? size.x : 880, size.y >= 120 ? size.y : 240);
        }
    }
}
