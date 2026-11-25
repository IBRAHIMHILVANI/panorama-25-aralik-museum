using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace AntepMuseum
{
    /// <summary>
    /// Every interface shape is drawn here from a distance function the first time it is
    /// asked for, then cached: rounded nine-slice surfaces, hairline strokes, soft shadows,
    /// discs, rings and gradients. All are white with an alpha edge, so one texture serves
    /// every colour and the interface ships without image files.
    /// </summary>
    internal static class MuseumSprites
    {
        // Texture pixels per canvas unit. Phones render the canvas at about 2.5 px per unit,
        // so three keeps corner curves crisp without large textures.
        private const int Density = 3;
        // A sprite built at this many pixels per unit maps one texture pixel to 1/Density canvas units.
        private const float SharpUnit = 100f * Density;
        // Largest corner radius drawn: enough to make a round button 96 units across.
        private const int MaxRadius = 48;

        private static readonly Dictionary<int, Sprite> rounded = new();
        private static readonly Dictionary<int, Sprite> strokes = new();
        private static readonly Dictionary<int, Sprite> shadows = new();
        private static readonly Dictionary<int, Sprite> rings = new();
        private static Sprite disc, glow, rise, fall;

        /// <summary>Filled rounded rectangle, nine-sliced so it stretches to any size. A radius above half the height gives a pill.</summary>
        public static Sprite Rounded(float radius)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(radius), 2, MaxRadius);
            if (rounded.TryGetValue(r, out var cached) && cached) return cached;
            int side = (2 * r + 2) * Density;
            var pixels = new Color32[side * side];
            float half = side * .5f, corner = r * Density;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                    pixels[y * side + x] = White(.5f - Box(x + .5f - half, y + .5f - half, half, corner));
            return rounded[r] = Sliced(pixels, side, r * Density, SharpUnit, "Rounded " + r);
        }

        /// <summary>Rounded outline of the given width, drawn just inside the edge of a surface with the same radius.</summary>
        public static Sprite Stroke(float radius, float width)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(radius), 2, MaxRadius);
            int w = Mathf.Clamp(Mathf.RoundToInt(width * 2f), 1, 12);
            int key = r * 16 + w;
            if (strokes.TryGetValue(key, out var cached) && cached) return cached;
            int side = (2 * r + 2) * Density;
            var pixels = new Color32[side * side];
            float half = side * .5f, corner = r * Density, thick = w * .5f * Density;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    float d = Box(x + .5f - half, y + .5f - half, half, corner);
                    pixels[y * side + x] = White(.5f - (Mathf.Abs(d + thick * .5f) - thick * .5f));
                }
            int border = Mathf.Max(r, Mathf.CeilToInt(w * .5f) + 1) * Density;
            return strokes[key] = Sliced(pixels, side, Mathf.Min(border, side / 2 - 1), SharpUnit, "Stroke " + r + "/" + w);
        }

        /// <summary>
        /// Soft drop shadow for a surface of the given radius. It is empty where the surface
        /// itself sits, so it can be a child of the surface and still appear to lie beneath it.
        /// Stretch it <see cref="ShadowMargin"/> units beyond the surface on every side.
        /// </summary>
        public static Sprite Shadow(float radius, float blur, float drop)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(radius), 2, MaxRadius);
            int b = Mathf.Clamp(Mathf.RoundToInt(blur), 2, 40);
            int o = Mathf.Clamp(Mathf.RoundToInt(drop), 0, 20);
            int key = (r * 64 + b) * 32 + o;
            if (shadows.TryGetValue(key, out var cached) && cached) return cached;
            const int density = 2;
            int margin = b + o;
            int side = (2 * (r + margin) + 2) * density;
            var pixels = new Color32[side * side];
            float half = side * .5f, body = (r + 1) * density, corner = r * density;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    float px = x + .5f - half, py = y + .5f - half;
                    float surface = Box(px, py, body, corner);
                    float cast = Box(px, py + o * density, body, corner) / (b * density);
                    float soft = Mathf.Clamp01(1f - cast);
                    // The cut-out stops one texel inside the surface's edge, so no bright seam can open between the two.
                    pixels[y * side + x] = White(soft * soft * Mathf.Clamp01(surface + 1f));
                }
            return shadows[key] = Sliced(pixels, side, (r + margin) * density, 100f * density, "Shadow " + r + "/" + b + "/" + o);
        }

        /// <summary>How far a shadow made with the same blur and drop extends past its surface.</summary>
        public static float ShadowMargin(float blur, float drop) =>
            Mathf.Clamp(Mathf.RoundToInt(blur), 2, 40) + Mathf.Clamp(Mathf.RoundToInt(drop), 0, 20);

        /// <summary>Filled circle.</summary>
        public static Sprite Disc
        {
            get
            {
                if (disc) return disc;
                const int side = 128;
                var pixels = new Color32[side * side];
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                        pixels[y * side + x] = White(.5f - (Length(x + .5f - 64, y + .5f - 64) - 63f));
                return disc = Plain(pixels, side, side, "Disc");
            }
        }

        /// <summary>Circle outline. thickness is a fraction of the radius. Works as a radial gauge with a filled Image.</summary>
        public static Sprite Ring(float thickness)
        {
            int key = Mathf.Clamp(Mathf.RoundToInt(thickness * 100f), 2, 90);
            if (rings.TryGetValue(key, out var cached) && cached) return cached;
            const int side = 128;
            var pixels = new Color32[side * side];
            float band = 63f * key / 100f;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    float d = Length(x + .5f - 64, y + .5f - 64) - 63f;
                    pixels[y * side + x] = White(.5f - (Mathf.Abs(d + band * .5f) - band * .5f));
                }
            return rings[key] = Plain(pixels, side, side, "Ring " + key);
        }

        /// <summary>Soft round light, brightest at the centre.</summary>
        public static Sprite Glow
        {
            get
            {
                if (glow) return glow;
                const int side = 96;
                var pixels = new Color32[side * side];
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                    {
                        float t = Mathf.Clamp01(1f - Length(x + .5f - 48, y + .5f - 48) / 48f);
                        pixels[y * side + x] = White(t * t);
                    }
                return glow = Plain(pixels, side, side, "Glow");
            }
        }

        /// <summary>Vertical ramp: clear at the bottom, solid at the top.</summary>
        public static Sprite Rise
        {
            get
            {
                if (rise) return rise;
                const int w = 4, h = 64;
                var pixels = new Color32[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++) pixels[y * w + x] = White(Ease(y / (h - 1f)));
                return rise = Plain(pixels, w, h, "Rise");
            }
        }

        /// <summary>Horizontal ramp: solid at the left, clear at the right.</summary>
        public static Sprite Fall
        {
            get
            {
                if (fall) return fall;
                const int w = 64, h = 4;
                var pixels = new Color32[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++) pixels[y * w + x] = White(Ease(1f - x / (w - 1f)));
                return fall = Plain(pixels, w, h, "Fall");
            }
        }

        private static float Ease(float t) => t * t * (3f - 2f * t);
        private static float Length(float x, float y) => Mathf.Sqrt(x * x + y * y);

        /// <summary>Signed distance to a square of the given half size with rounded corners; negative inside.</summary>
        private static float Box(float x, float y, float half, float corner)
        {
            float qx = Mathf.Abs(x) - (half - corner), qy = Mathf.Abs(y) - (half - corner);
            float outside = Length(Mathf.Max(qx, 0), Mathf.Max(qy, 0));
            return outside + Mathf.Min(Mathf.Max(qx, qy), 0) - corner;
        }

        private static Color32 White(float alpha) => new(255, 255, 255, (byte)(Mathf.Clamp01(alpha) * 255f + .5f));

        /// <summary>
        /// Uploads generated pixels. <paramref name="shrinks"/> is for shapes drawn far smaller than
        /// their texture (a 10-unit pip from a 128-pixel disc): they get a mip chain, which the
        /// device's texture-quality setting must not be allowed to cut down.
        /// </summary>
        internal static Texture2D Texture(Color32[] pixels, int width, int height, string name, bool shrinks)
        {
            var flags = shrinks ? TextureCreationFlags.MipChain | TextureCreationFlags.IgnoreMipmapLimit : TextureCreationFlags.None;
            var texture = new Texture2D(width, height, GraphicsFormat.R8G8B8A8_UNorm, flags)
            {
                name = "Museum " + name, wrapMode = TextureWrapMode.Clamp,
                filterMode = shrinks ? FilterMode.Trilinear : FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            // Lean toward the sharper level: these are flat shapes, and a soft edge reads as blur.
            if (shrinks) texture.mipMapBias = -.5f;
            texture.SetPixels32(pixels);
            texture.Apply(shrinks, true);
            return texture;
        }

        private static Sprite Sliced(Color32[] pixels, int side, int border, float pixelsPerUnit, string name)
        {
            var sprite = Sprite.Create(Texture(pixels, side, side, name, false), new Rect(0, 0, side, side), new Vector2(.5f, .5f),
                pixelsPerUnit, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            sprite.name = name; sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static Sprite Plain(Color32[] pixels, int width, int height, string name)
        {
            var sprite = Sprite.Create(Texture(pixels, width, height, name, true), new Rect(0, 0, width, height), new Vector2(.5f, .5f),
                100f, 0, SpriteMeshType.FullRect);
            sprite.name = name; sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }
    }
}
