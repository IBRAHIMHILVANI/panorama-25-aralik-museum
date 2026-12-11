using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The interface pictograms. Each one is a few geometric primitives combined on a
    /// 24-unit grid (y up) and rasterised once, anti-aliased, into a white sprite that
    /// takes any tint. Nothing depends on glyphs a device font may lack.
    /// </summary>
    internal static class MuseumIcons
    {
        private const int Grid = 24;
        private const int Pixels = 96;
        private static readonly Dictionary<string, Sprite> cache = new();

        private static readonly string[] Names =
        {
            "interact", "run", "camera", "notebook", "pause", "close", "back", "next", "check", "cross",
            "hint", "map", "water", "telegraph", "supply", "shield", "repair", "aid", "sound", "mute",
            "walk", "eye", "compass", "star", "lock", "play", "home",
            "pin", "arrow", "diamond", "warning", "clock", "person", "rosette", "talk",
            // The approved story's five: what is carried (ticket, pouch, scissors), what is seen (seal), what burns (flame).
            "ticket", "pouch", "scissors", "seal", "flame",
            // Always the last entry: an unknown name falls back to it.
            "dot"
        };

        private static readonly float[] PinTail = { 7.3f, 11.6f, 12, 3.2f, 16.7f, 11.6f };
        private static readonly float[] DropTip = { 7.2f, 12.6f, 16.8f, 12.6f, 12, 20.8f };
        private static readonly float[] HeartTip = { 5.2f, 12.6f, 12, 4.6f, 18.8f, 12.6f };
        private static readonly float[] SpeakerCone = { 7, 12, 12.8f, 18.6f, 12.8f, 5.4f };
        private static readonly float[] Needle = { 16.4f, 16.4f, 13.5f, 10.5f, 7.6f, 7.6f, 10.5f, 13.5f };
        private static readonly float[] PlayHead = { 8.5f, 5.5f, 19, 12, 8.5f, 18.5f };
        private static readonly float[] Roof = { 3.2f, 11.2f, 12, 20, 20.8f, 11.2f };
        private static readonly float[] ArrowBody = { 12, 21, 6, 4.6f, 18, 4.6f };
        private static readonly float[] ArrowNotch = { 12, 9.4f, 3, 2.4f, 21, 2.4f };
        private static readonly float[] DiamondOuter = { 12, 21, 4, 12, 12, 3, 20, 12 };
        private static readonly float[] DiamondInner = { 12, 16.2f, 7.8f, 12, 12, 7.8f, 16.2f, 12 };
        private static readonly float[] Triangle = { 3.2f, 4.6f, 20.8f, 4.6f, 12, 20.4f };
        private static readonly float[] SpeechTail = { 7.5f, 8.6f, 7.5f, 3.8f, 12.3f, 8.6f };
        private static readonly float[] StarPoints = BuildStar();
        private static readonly float[] PouchNeck = { 7.6f, 11.6f, 16.4f, 11.6f, 14.2f, 16.4f, 9.8f, 16.4f };
        private static readonly float[] FlameTongue = { 6.1f, 9.6f, 8.6f, 16.2f, 11.2f, 23.4f, 13.6f, 17f, 17.9f, 9.6f };
        private static readonly float[] FlameFlick = { 15f, 11f, 19.2f, 18.2f, 18f, 10.4f };
        private static readonly float[] FlameCore = { 9.7f, 8f, 11.4f, 14.6f, 14.3f, 8f };

        // Board glyph names already looked up: true when the board family draws something for the name.
        private static readonly Dictionary<string, bool> boardDrawn = new();

        /// <summary>True when <paramref name="name"/> is one of the interface pictograms ("dot" included).</summary>
        public static bool Has(string name) => !string.IsNullOrEmpty(name) && System.Array.IndexOf(Names, name) >= 0;

        /// <summary>
        /// The sprite for a name of either pictogram family: an interface icon first, then a board
        /// glyph (fountain, bridge, house, tool, cloth and the rest of <see cref="BoardGlyphs"/>). A name
        /// neither family knows gives the plain dot, never an empty picture.
        /// </summary>
        public static Sprite Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return Get("dot");
            if (Has(name)) return Get(name);
            if (!boardDrawn.TryGetValue(name, out bool drawn))
            {
                // A board glyph nobody drew comes back empty: paint it small once and look for ink.
                foreach (byte cover in BoardGlyphs.Paint(name, 12)) if (cover > 40) { drawn = true; break; }
                boardDrawn[name] = drawn;
            }
            return drawn ? BoardArt.Glyph(name) : Get("dot");
        }

        /// <summary>The sprite for a pictogram name. Unknown names give a plain dot rather than nothing.</summary>
        public static Sprite Get(string name)
        {
            string key = string.IsNullOrEmpty(name) ? "dot" : name;
            if (cache.TryGetValue(key, out var cached) && cached) return cached;
            int id = System.Array.IndexOf(Names, key);
            if (id < 0) id = Names.Length - 1;
            var pixels = new Color32[Pixels * Pixels];
            const float scale = Pixels / (float)Grid;
            for (int y = 0; y < Pixels; y++)
                for (int x = 0; x < Pixels; x++)
                {
                    float d = Shape(id, (x + .5f) / scale, (y + .5f) / scale);
                    pixels[y * Pixels + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(.5f - d * scale) * 255f + .5f));
                }
            // Icons are drawn at a third of their texture size and less, so they carry a mip chain.
            var texture = MuseumSprites.Texture(pixels, Pixels, Pixels, "icon " + key, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, Pixels, Pixels), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = key; sprite.hideFlags = HideFlags.HideAndDontSave;
            return cache[key] = sprite;
        }

        /// <summary>Signed distance, in grid units, from (x, y) to the pictogram's ink; negative inside.</summary>
        private static float Shape(int id, float x, float y)
        {
            switch (id)
            {
                case 0: // interact: magnifying glass
                    return Mathf.Min(Ring(x, y, 10.5f, 13.5f, 5.4f, 2f), Line(x, y, 14.8f, 9.2f, 19, 5, 1.25f));
                case 1: // run: two chevrons pointing ahead
                    return Mathf.Min(
                        Mathf.Min(Line(x, y, 6, 5.5f, 12, 11.5f, 1.2f), Line(x, y, 12, 11.5f, 18, 5.5f, 1.2f)),
                        Mathf.Min(Line(x, y, 6, 12.5f, 12, 18.5f, 1.2f), Line(x, y, 12, 18.5f, 18, 12.5f, 1.2f)));
                case 2: // camera
                    return Mathf.Min(Mathf.Min(Hollow(Box(x, y, 12, 11, 8.4f, 5.8f, 2.2f), 1.8f), Ring(x, y, 12, 11, 2.8f, 1.7f)),
                        Box(x, y, 8.6f, 17.6f, 2.4f, 1.1f, .6f));
                case 3: // notebook
                    return Mathf.Min(
                        Mathf.Min(Hollow(Box(x, y, 12.5f, 12, 6, 8, 1.6f), 1.8f), Line(x, y, 9.5f, 4.5f, 9.5f, 19.5f, .7f)),
                        Mathf.Min(Line(x, y, 12.5f, 14.5f, 15.5f, 14.5f, .8f), Line(x, y, 12.5f, 11, 15.5f, 11, .8f)));
                case 4: // pause
                    return Mathf.Min(Box(x, y, 8.5f, 12, 1.9f, 6.5f, .8f), Box(x, y, 15.5f, 12, 1.9f, 6.5f, .8f));
                case 5: // close
                case 9: // cross
                    return Mathf.Min(Line(x, y, 6.5f, 6.5f, 17.5f, 17.5f, 1.15f), Line(x, y, 6.5f, 17.5f, 17.5f, 6.5f, 1.15f));
                case 6: // back
                    return Mathf.Min(Line(x, y, 14.5f, 5.5f, 8, 12, 1.15f), Line(x, y, 8, 12, 14.5f, 18.5f, 1.15f));
                case 7: // next
                    return Mathf.Min(Line(x, y, 9.5f, 5.5f, 16, 12, 1.15f), Line(x, y, 16, 12, 9.5f, 18.5f, 1.15f));
                case 8: // check
                    return Mathf.Min(Line(x, y, 5, 12, 10, 7, 1.2f), Line(x, y, 10, 7, 19, 17, 1.2f));
                case 10: // hint: lamp bulb
                    return Mathf.Min(Ring(x, y, 12, 14, 5.2f, 2f), Mathf.Min(Box(x, y, 12, 6.6f, 2.7f, .95f, .5f), Box(x, y, 12, 4, 1.9f, .8f, .4f)));
                case 11: // map: location pin
                case 27: // pin
                    return Mathf.Max(Mathf.Min(Circle(x, y, 12, 14.5f, 5.6f), Polygon(x, y, PinTail)), -Circle(x, y, 12, 14.5f, 2.2f));
                case 12: // water: drop
                    return Mathf.Min(Circle(x, y, 12, 9.8f, 5.6f), Polygon(x, y, DropTip));
                case 13: // telegraph: dot dot dash
                    return Mathf.Min(Mathf.Min(Circle(x, y, 5.5f, 12, 1.7f), Circle(x, y, 10, 12, 1.7f)), Line(x, y, 14.2f, 12, 19, 12, 1.7f));
                case 14: // supply: crate
                    return Mathf.Min(Mathf.Min(Box(x, y, 12, 17.3f, 8, 1.6f, .7f), Hollow(Box(x, y, 12, 9.6f, 6.4f, 5.6f, 1.1f), 1.8f)),
                        Line(x, y, 10, 12.4f, 14, 12.4f, .85f));
                case 15: // shield: flat top, sides curving in to a point
                    return Mathf.Min(Box(x, y, 12, 16.2f, 6.5f, 3.3f, 1.2f),
                        Mathf.Max(Mathf.Max(Circle(x, y, 9.5f, 13, 9), Circle(x, y, 14.5f, 13, 9)), y - 13.5f));
                case 16: // repair: spanner
                    return Mathf.Min(Mathf.Max(Circle(x, y, 8.2f, 15.8f, 4.7f), -Line(x, y, 7, 17, 3.2f, 20.8f, 1.6f)),
                        Line(x, y, 10.8f, 13.2f, 18.2f, 5.8f, 1.7f));
                case 17: // aid: heart
                    return Mathf.Min(Mathf.Min(Circle(x, y, 8.7f, 14.4f, 4), Circle(x, y, 15.3f, 14.4f, 4)), Polygon(x, y, HeartTip));
                case 18: // sound
                    return Mathf.Min(Speaker(x, y), Mathf.Min(Arc(x, y, 12.5f, 12, 4.4f, 1.6f, -48, 48), Arc(x, y, 12.5f, 12, 7.8f, 1.6f, -48, 48)));
                case 19: // mute
                    return Mathf.Min(Speaker(x, y), Mathf.Min(Line(x, y, 15.5f, 9.8f, 19.9f, 14.2f, .95f), Line(x, y, 15.5f, 14.2f, 19.9f, 9.8f, .95f)));
                case 20: // walk: striding figure
                {
                    float body = Mathf.Min(Circle(x, y, 13.2f, 20, 2.1f), Line(x, y, 12.6f, 16.6f, 11.4f, 11.6f, 1.6f));
                    float front = Mathf.Min(Line(x, y, 11.4f, 11.4f, 14.2f, 7.6f, 1.25f), Line(x, y, 14.2f, 7.6f, 15.4f, 3.4f, 1.25f));
                    float rear = Mathf.Min(Line(x, y, 11.2f, 11.2f, 9.2f, 7.2f, 1.25f), Line(x, y, 9.2f, 7.2f, 6.6f, 4.2f, 1.25f));
                    float arms = Mathf.Min(Line(x, y, 12.4f, 16, 15.8f, 13.4f, 1.05f), Line(x, y, 12.2f, 16, 9, 13.6f, 1.05f));
                    return Mathf.Min(Mathf.Min(body, arms), Mathf.Min(front, rear));
                }
                case 21: // eye
                    return Mathf.Min(Hollow(Mathf.Max(Circle(x, y, 12, 4.5f, 10.5f), Circle(x, y, 12, 19.5f, 10.5f)), 1.8f), Circle(x, y, 12, 12, 2.7f));
                case 22: // compass
                    return Mathf.Min(Ring(x, y, 12, 12, 8.6f, 1.8f), Polygon(x, y, Needle));
                case 23: // star
                    return Polygon(x, y, StarPoints) - .5f;
                case 24: // lock
                    return Mathf.Min(Mathf.Min(Box(x, y, 12, 9, 6.2f, 5, 1.5f), Arc(x, y, 12, 14, 3.7f, 1.9f, 0, 180)),
                        Mathf.Min(Line(x, y, 8.3f, 14, 8.3f, 13, .95f), Line(x, y, 15.7f, 14, 15.7f, 13, .95f)));
                case 25: // play
                    return Polygon(x, y, PlayHead) - .8f;
                case 26: // home
                    return Mathf.Max(Mathf.Min(Polygon(x, y, Roof) - .6f, Box(x, y, 12, 7.6f, 5.6f, 4.2f, .6f)), -Box(x, y, 12, 5.4f, 1.7f, 3.2f, .3f));
                case 28: // arrow: pointer toward an off-screen goal, drawn pointing up
                    return Mathf.Max(Polygon(x, y, ArrowBody) - .6f, -Polygon(x, y, ArrowNotch));
                case 29: // diamond
                    return Mathf.Max(Polygon(x, y, DiamondOuter) - .6f, -Polygon(x, y, DiamondInner));
                case 30: // warning
                    return Mathf.Min(Hollow(Polygon(x, y, Triangle) - .8f, 1.9f), Mathf.Min(Line(x, y, 12, 14.6f, 12, 10.6f, 1.05f), Circle(x, y, 12, 7.5f, 1.2f)));
                case 31: // clock
                    return Mathf.Min(Ring(x, y, 12, 12, 8.2f, 1.8f), Mathf.Min(Line(x, y, 12, 12, 12, 16.4f, 1f), Line(x, y, 12, 12, 15.2f, 10.4f, 1f)));
                case 32: // person: head and shoulders
                    return Mathf.Min(Circle(x, y, 12, 16.8f, 3.4f), Mathf.Max(Box(x, y, 12, 6.5f, 6.2f, 5.5f, 5.5f), Box(x, y, 12, 8.5f, 7, 3.5f, 0)));
                case 33: // rosette: the eight-point star of Antep copperwork
                {
                    const float c = .70710678f;
                    float rx = (x - 12) * c - (y - 12) * c, ry = (x - 12) * c + (y - 12) * c;
                    return Mathf.Min(Mathf.Min(Hollow(Box(x, y, 12, 12, 6.3f, 6.3f, .5f), 1.5f), Hollow(Box(rx, ry, 0, 0, 6.3f, 6.3f, .5f), 1.5f)),
                        Circle(x, y, 12, 12, 1.9f));
                }
                case 34: // talk: speech bubble
                    return Mathf.Min(Hollow(Box(x, y, 12, 13.5f, 8, 5.5f, 2.6f), 1.8f), Polygon(x, y, SpeechTail));
                case 35: // ticket: a stub with punched sides, a printed line and a row of perforations
                {
                    float stub = Mathf.Max(Box(x, y, 12, 12, 9, 5.8f, 1.5f), -Mathf.Min(Circle(x, y, 3, 12, 2.1f), Circle(x, y, 21, 12, 2.1f)));
                    float holes = Mathf.Min(Circle(x, y, 14.6f, 14.6f, .8f), Mathf.Min(Circle(x, y, 14.6f, 12, .8f), Circle(x, y, 14.6f, 9.4f, .8f)));
                    return Mathf.Min(Mathf.Min(Hollow(stub, 1.7f), holes), Line(x, y, 7.4f, 12, 10.6f, 12, .85f));
                }
                case 36: // pouch: a tied sack with its two ears and the tag stitched on its belly
                {
                    float sack = Mathf.Min(Circle(x, y, 12, 8.6f, 6.2f), Polygon(x, y, PouchNeck));
                    float ears = Mathf.Min(Line(x, y, 10.2f, 17.6f, 8.6f, 20.8f, .95f), Line(x, y, 13.8f, 17.6f, 15.4f, 20.8f, .95f));
                    return Mathf.Min(Mathf.Min(Hollow(sack, 1.8f), Line(x, y, 9.3f, 16.6f, 14.7f, 16.6f, 1.15f)),
                        Mathf.Min(ears, Line(x, y, 10.2f, 8.6f, 13.8f, 8.6f, .85f)));
                }
                case 37: // scissors: two finger rings, two crossed blades and the pin
                    return Mathf.Min(Mathf.Min(Ring(x, y, 7.9f, 6.3f, 2.7f, 1.6f), Ring(x, y, 16.1f, 6.3f, 2.7f, 1.6f)),
                        Mathf.Min(Mathf.Min(Line(x, y, 9.5f, 8.6f, 16.6f, 20.6f, 1f), Line(x, y, 14.5f, 8.6f, 7.4f, 20.6f, 1f)), Circle(x, y, 12, 12.9f, 1.25f)));
                case 38: // seal: the hand stamp (mühür): knob, neck and block, over the line it presses
                    return Mathf.Min(Mathf.Min(Circle(x, y, 12, 18.8f, 3.1f), Box(x, y, 12, 14.2f, 1.7f, 2.6f, .6f)),
                        Mathf.Min(Box(x, y, 12, 9.6f, 7, 2.5f, 1.1f), Line(x, y, 5.4f, 4.4f, 18.6f, 4.4f, .95f)));
                case 39: // flame: the kandil's flame, a tongue leaning left with a small flick on the right and a dark heart
                {
                    float tongue = Mathf.Max(Mathf.Min(Circle(x, y, 12, 8.4f, 6f), Polygon(x, y, FlameTongue)), -Circle(x, y, 19.4f, 17.8f, 4.3f));
                    float body = Mathf.Min(tongue, Polygon(x, y, FlameFlick)) - .25f;
                    float heart = Mathf.Min(Circle(x, y, 12, 7.4f, 2.4f), Polygon(x, y, FlameCore));
                    return Mathf.Max(body, -heart);
                }
                default: // dot
                    return Circle(x, y, 12, 12, 4f);
            }
        }

        private static float Speaker(float x, float y) =>
            Mathf.Min(Box(x, y, 6.3f, 12, 2.3f, 2.9f, .6f), Polygon(x, y, SpeakerCone) - .5f);

        private static float Circle(float x, float y, float cx, float cy, float r) =>
            Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r;

        private static float Ring(float x, float y, float cx, float cy, float r, float width) =>
            Mathf.Abs(Circle(x, y, cx, cy, r)) - width * .5f;

        /// <summary>Turns a filled shape into its outline of the given width, centred on the edge.</summary>
        private static float Hollow(float distance, float width) => Mathf.Abs(distance) - width * .5f;

        /// <summary>Round-capped stroke from a to b with the given half thickness.</summary>
        private static float Line(float x, float y, float ax, float ay, float bx, float by, float r)
        {
            float px = x - ax, py = y - ay, ex = bx - ax, ey = by - ay;
            float h = Mathf.Clamp01((px * ex + py * ey) / Mathf.Max(1e-5f, ex * ex + ey * ey));
            float dx = px - ex * h, dy = py - ey * h;
            return Mathf.Sqrt(dx * dx + dy * dy) - r;
        }

        /// <summary>Box with half extents (hx, hy) measured to the outer edge and corners rounded by rad.</summary>
        private static float Box(float x, float y, float cx, float cy, float hx, float hy, float rad)
        {
            float qx = Mathf.Abs(x - cx) - (hx - rad), qy = Mathf.Abs(y - cy) - (hy - rad);
            float ox = Mathf.Max(qx, 0), oy = Mathf.Max(qy, 0);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0) - rad;
        }

        /// <summary>Arc of a circle between two angles (degrees, counter-clockwise from +x) with round ends.</summary>
        private static float Arc(float x, float y, float cx, float cy, float r, float width, float from, float to)
        {
            float angle = Mathf.Repeat(Mathf.Atan2(y - cy, x - cx) * Mathf.Rad2Deg - from, 360f);
            if (angle <= to - from) return Mathf.Abs(Circle(x, y, cx, cy, r)) - width * .5f;
            float a = from * Mathf.Deg2Rad, b = to * Mathf.Deg2Rad;
            return Mathf.Min(Circle(x, y, cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r, 0),
                Circle(x, y, cx + Mathf.Cos(b) * r, cy + Mathf.Sin(b) * r, 0)) - width * .5f;
        }

        /// <summary>Exact signed distance to a simple polygon given as x, y pairs in either winding.</summary>
        private static float Polygon(float x, float y, float[] points)
        {
            int count = points.Length / 2;
            float best = (x - points[0]) * (x - points[0]) + (y - points[1]) * (y - points[1]);
            float sign = 1f;
            for (int i = 0, j = count - 1; i < count; j = i, i++)
            {
                float ix = points[i * 2], iy = points[i * 2 + 1], jx = points[j * 2], jy = points[j * 2 + 1];
                float ex = jx - ix, ey = jy - iy, wx = x - ix, wy = y - iy;
                float h = Mathf.Clamp01((wx * ex + wy * ey) / Mathf.Max(1e-5f, ex * ex + ey * ey));
                float bx = wx - ex * h, by = wy - ey * h;
                best = Mathf.Min(best, bx * bx + by * by);
                bool above = y >= iy, below = y < jy, left = ex * wy > ey * wx;
                if ((above && below && left) || (!above && !below && !left)) sign = -sign;
            }
            return sign * Mathf.Sqrt(best);
        }

        private static float[] BuildStar()
        {
            var points = new float[20];
            for (int i = 0; i < 10; i++)
            {
                float angle = (90 + i * 36) * Mathf.Deg2Rad, radius = i % 2 == 0 ? 8.8f : 3.8f;
                points[i * 2] = 12 + Mathf.Cos(angle) * radius;
                points[i * 2 + 1] = 11.4f + Mathf.Sin(angle) * radius;
            }
            return points;
        }
    }
}
