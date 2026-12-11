using System;

namespace AntepMuseum
{
    /// <summary>
    /// Pictograms for the puzzle boards (map stops, supplies, the valve wheel), each described as a
    /// distance function and painted once into an alpha map. Plain arithmetic only, so the drawings
    /// can be rendered and inspected without the engine.
    /// </summary>
    internal static class BoardGlyphs
    {
        /// <summary>
        /// Alpha map of a pictogram, <paramref name="size"/> pixels square, bottom row first.
        /// The drawing lives in a square from -1 to 1 with y up; edges are softened over one pixel.
        /// Names: start, bridge, fountain, square, deadend, house (map stops); water, tool, cloth,
        /// crate, bandage, blanket (supplies); disc, ring (plain shapes).
        /// </summary>
        public static byte[] Paint(string name, int size)
        {
            var alpha = new byte[size * size];
            float pixel = 2f / size;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float px = (x + .5f) * pixel - 1f, py = (y + .5f) * pixel - 1f;
                    float cover = .5f - Distance(name, px, py) / pixel;
                    alpha[y * size + x] = (byte)(Math.Max(0f, Math.Min(1f, cover)) * 255f + .5f);
                }
            return alpha;
        }

        /// <summary>Signed distance to the named shape; negative inside.</summary>
        private static float Distance(string name, float x, float y)
        {
            switch (name)
            {
                case "disc": return Circle(x, y, 0, 0, .97f);
                case "ring": return Band(Circle(x, y, 0, 0, .9f), .07f);
                case "start":
                    return Math.Min(Band(Circle(x, y, 0, 0, .62f), .09f), Circle(x, y, 0, 0, .27f));
                case "bridge":
                {
                    float deck = Box(x, y, 0, .34f, .9f, .1f, .04f);
                    float arch = Math.Max(Band(Circle(x, y, 0, -.56f, .6f), .1f), -(y + .56f));
                    float posts = Math.Min(Box(x, y, -.74f, -.14f, .1f, .44f, .03f), Box(x, y, .74f, -.14f, .1f, .44f, .03f));
                    float rail = Math.Min(Line(x, y, -.5f, .44f, -.5f, .68f, .055f), Line(x, y, .5f, .44f, .5f, .68f, .055f));
                    return Math.Min(Math.Min(deck, arch), Math.Min(posts, Math.Min(rail, Line(x, y, 0, .44f, 0, .68f, .055f))));
                }
                case "fountain":
                {
                    float drop = Drop(x, y - .08f, .25f, .56f);
                    float bowl = Math.Max(Circle(x, y, 0, -.3f, .66f), y + .42f);
                    float foot = Box(x, y, 0, -.84f, .34f, .08f, .04f);
                    return Math.Min(drop, Math.Min(bowl, Math.Min(foot, Box(x, y, 0, -.74f, .1f, .14f, .02f))));
                }
                case "square":
                    return Math.Min(Band(Box(x, y, 0, 0, .66f, .66f, .12f), .09f), Circle(x, y, 0, 0, .22f));
                case "deadend":
                    return Math.Min(Line(x, y, 0, -.72f, 0, .3f, .13f), Line(x, y, -.56f, .46f, .56f, .46f, .17f));
                case "house":
                {
                    float walls = Box(x, y, 0, -.36f, .52f, .4f, .04f);
                    float roof = Triangle(x, y, -.84f, .0f, 0, .82f, .84f, .0f);
                    float door = Box(x, y, 0, -.5f, .15f, .27f, .03f);
                    return Math.Max(Math.Min(walls, roof), -door);
                }
                case "water":
                {
                    float drop = Drop(x, y + .28f, .5f, 1.02f);
                    float shine = Math.Max(Band(Circle(x, y, 0, -.28f, .3f), .055f), Math.Max(x + .02f, y + .26f));
                    return Math.Max(drop, -shine);
                }
                case "tool":
                {
                    float handle = Line(x, y, -.62f, -.7f, .16f, .14f, .11f);
                    float head = Turned(x, y, .3f, .36f, .46f, .2f, .06f);
                    return Math.Min(handle, head);
                }
                case "cloth":
                {
                    float bolt = Math.Min(Box(x, y, .14f, 0, .68f, .42f, .08f), Circle(x, y, -.5f, 0, .42f));
                    float coil = Band(Circle(x, y, -.5f, 0, .2f), .055f);
                    float seams = Math.Min(Line(x, y, .12f, .15f, .64f, .15f, .035f), Line(x, y, .12f, -.15f, .64f, -.15f, .035f));
                    return Math.Max(bolt, -Math.Min(coil, seams));
                }
                case "crate":
                {
                    float frame = Math.Max(Box(x, y, 0, 0, .72f, .72f, .08f), -Box(x, y, 0, 0, .52f, .52f, .03f));
                    float slats = Math.Min(Line(x, y, -.5f, -.5f, .5f, .5f, .075f), Line(x, y, -.5f, .5f, .5f, -.5f, .075f));
                    return Math.Min(frame, slats);
                }
                case "bandage":
                {
                    float roll = Band(Circle(x, y, -.16f, .1f, .52f), .12f);
                    float core = Circle(x, y, -.16f, .1f, .16f);
                    float tail = Line(x, y, -.16f, -.48f, .8f, -.48f, .065f);
                    float end = Line(x, y, .8f, -.48f, .8f, -.72f, .065f);
                    return Math.Min(Math.Min(roll, core), Math.Min(tail, end));
                }
                case "blanket":
                {
                    float body = Box(x, y, 0, -.2f, .76f, .42f, .12f);
                    float fold = Box(x, y, 0, .44f, .76f, .16f, .12f);
                    float stripes = Math.Min(Line(x, y, -.4f, -.52f, -.4f, .12f, .04f), Line(x, y, .4f, -.52f, .4f, .12f, .04f));
                    return Math.Min(Math.Max(body, -stripes), fold);
                }
                default: return 1f;
            }
        }

        private static float Length(float x, float y) => (float)Math.Sqrt(x * x + y * y);
        private static float Circle(float x, float y, float cx, float cy, float r) => Length(x - cx, y - cy) - r;
        /// <summary>Turns a filled shape into an outline centred on its edge.</summary>
        private static float Band(float distance, float half) => Math.Abs(distance) - half;

        private static float Box(float x, float y, float cx, float cy, float halfX, float halfY, float round)
        {
            float qx = Math.Abs(x - cx) - (halfX - round), qy = Math.Abs(y - cy) - (halfY - round);
            return Length(Math.Max(qx, 0), Math.Max(qy, 0)) + Math.Min(Math.Max(qx, qy), 0) - round;
        }

        /// <summary>Box turned 45 degrees about its own centre.</summary>
        private static float Turned(float x, float y, float cx, float cy, float halfX, float halfY, float round)
        {
            const float k = .70710678f;
            float dx = x - cx, dy = y - cy;
            return Box(dx * k - dy * k, dx * k + dy * k, 0, 0, halfX, halfY, round);
        }

        /// <summary>Line with round ends.</summary>
        private static float Line(float x, float y, float ax, float ay, float bx, float by, float r)
        {
            float px = x - ax, py = y - ay, dx = bx - ax, dy = by - ay;
            float t = Math.Max(0, Math.Min(1, (px * dx + py * dy) / (dx * dx + dy * dy)));
            return Length(px - dx * t, py - dy * t) - r;
        }

        /// <summary>Teardrop standing on the origin: a round belly of radius r tapering to a point at height h.</summary>
        private static float Drop(float x, float y, float r, float h)
        {
            const float tip = .03f;
            x = Math.Abs(x);
            float b = (r - tip) / h, a = (float)Math.Sqrt(1 - b * b);
            float k = -x * b + y * a;
            if (k < 0) return Length(x, y) - r;
            if (k > a * h) return Length(x, y - h) - tip;
            return x * a + y * b - r;
        }

        /// <summary>Filled triangle given counter-clockwise or clockwise corners.</summary>
        private static float Triangle(float x, float y, float ax, float ay, float bx, float by, float cx, float cy)
        {
            float d = Math.Max(Edge(x, y, ax, ay, bx, by), Math.Max(Edge(x, y, bx, by, cx, cy), Edge(x, y, cx, cy, ax, ay)));
            float e = Math.Max(Edge(x, y, bx, by, ax, ay), Math.Max(Edge(x, y, cx, cy, bx, by), Edge(x, y, ax, ay, cx, cy)));
            return Math.Min(d, e);
        }

        private static float Edge(float x, float y, float ax, float ay, float bx, float by)
        {
            float nx = by - ay, ny = ax - bx, length = Length(nx, ny);
            return ((x - ax) * nx + (y - ay) * ny) / length;
        }
    }
}
