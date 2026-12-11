using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// The neighbourhood sketch: six stops joined by streets, a stream with a single bridge, and
    /// the witness notes beside it. The board only draws and reports taps; the game decides what a
    /// tap means and tells the board what to show.
    /// </summary>
    internal sealed class MapBoard
    {
        // Streets between stops (0 start, 1 bridge, 2 fountain, 3 square, 4 dead end, 5 home).
        // The bridge is the only crossing of the stream and the dead end hangs off it.
        private static readonly int[,] Streets = { { 0, 2 }, { 0, 1 }, { 2, 1 }, { 1, 3 }, { 1, 5 }, { 3, 5 }, { 1, 4 } };
        // Where each stop sits on the sheet, as fractions of the drawable area (x right, y up).
        private static readonly Vector2[] Spots =
            { new(.03f, .18f), new(.50f, .45f), new(.24f, .90f), new(.74f, .94f), new(.73f, .02f), new(.97f, .38f) };
        private static readonly string[] Glyphs = { "start", "bridge", "fountain", "square", "deadend", "house" };
        private static readonly string[] Digits = { "1", "2", "3", "4", "5", "6" };
        private static readonly Color Solved = new(.22f, .46f, .27f, 1);
        private const float RouteWidth = 6f;

        private readonly BoardMotion motion;
        private readonly RectTransform sheet;
        private readonly Vector2[] centre = new Vector2[6];
        private readonly RectTransform[] stops = new RectTransform[6];
        private readonly Image[] faces = new Image[6], marks = new Image[6];
        private readonly GameObject[] badges = new GameObject[6];
        private readonly Text[] numbers = new Text[6];
        private readonly int[] order = new int[6];
        private readonly Image[] route = new Image[5];
        private readonly Vector2[] from = new Vector2[5], to = new Vector2[5];
        private readonly RectTransform[] notes = new RectTransform[3];
        private readonly Image[] edges = new Image[3];
        private readonly Image beacon;
        private readonly Text status;
        private readonly Color idleFace;
        private int growing = -1, flagged = -1, traced, stopsShown;
        private float grown, beat, flagTime;

        /// <summary>The board's clock, for timed follow-ups.</summary>
        public BoardMotion Motion => motion;

        /// <param name="names">Six stop names.</param>
        /// <param name="witness">Three note texts; null for a note the visitor has not collected.</param>
        /// <param name="tap">Called with the stop index.</param>
        public MapBoard(RectTransform stage, string[] names, string[] witness, Action<int> tap)
        {
            var size = BoardArt.Measure(stage);
            float w = size.x, h = size.y;
            var root = MuseumKit.Box(stage, "Map board", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            motion = root.gameObject.AddComponent<BoardMotion>();
            motion.Frame = Frame;

            float notesWidth = Mathf.Clamp(w * .32f, 220f, 300f), sheetWidth = w - notesWidth - 12f;
            sheet = BoardArt.Area(root, "Sketch", 0, 0, sheetWidth, h);
            MuseumKit.Fill(sheet, BoardArt.Paper, 10f);
            MuseumKit.Outline(sheet, BoardArt.Fade(BoardArt.Sepia, .4f), 10f, 1.5f);

            float disc = h >= 215f ? 60f : 56f;
            for (int i = 0; i < 6; i++)
                centre[i] = new Vector2(46f + Spots[i].x * (sheetWidth - 92f), 56f + Spots[i].y * (h - 96f));

            // The stream runs top to bottom under the bridge.
            Vector2 bridge = centre[1];
            float above = h - 7f - bridge.y, below = bridge.y - 7f;
            Vector2[] bank =
            {
                new(bridge.x - 36f, h - 7f), new(bridge.x - 24f, bridge.y + above * .55f), new(bridge.x - 6f, bridge.y + above * .2f), bridge,
                new(bridge.x + 10f, 7f + below * .62f), new(bridge.x + 30f, 7f + below * .3f), new(bridge.x + 38f, 7f)
            };
            for (int k = 0; k < bank.Length - 1; k++)
                BoardArt.Line(sheet, "Stream", bank[k], bank[k + 1], 13f, BoardArt.Fade(BoardArt.Water, .55f));
            var stream = BoardArt.Caption(sheet, "Alleben", new Vector2(bridge.x + 14f, h - 13f), new Vector2(72f, 16f), 12,
                new Color(.2f, .42f, .55f, 1), TextAnchor.MiddleLeft);
            stream.fontStyle = FontStyle.Italic;

            for (int k = 0; k < Streets.GetLength(0); k++)
                BoardArt.Line(sheet, "Street", centre[Streets[k, 0]], centre[Streets[k, 1]], 11f, BoardArt.Fade(BoardArt.Sepia, .2f));
            for (int k = 0; k < route.Length; k++)
            {
                route[k] = BoardArt.Line(sheet, "Route", Vector2.zero, Vector2.zero, RouteWidth, BoardArt.Pencil);
                route[k].gameObject.SetActive(false);
            }

            for (int i = 0; i < 6; i++)
            {
                int index = i;
                var button = MuseumKit.Tap(sheet, "Stop " + names[i], null, Vector2.zero, new Vector2(.5f, .5f), centre[i],
                    new Vector2(disc, disc), () => tap(index));
                stops[i] = (RectTransform)button.transform;
                faces[i] = (Image)button.targetGraphic;
                marks[i] = BoardArt.Mark(stops[i], Glyphs[i], new Vector2(disc, disc) * .5f, disc * .54f, MuseumKit.Parchment);
                BoardArt.Caption(sheet, names[i], centre[i] + new Vector2(0, -disc * .5f - 10f), new Vector2(112f, 18f), 13, BoardArt.Sepia,
                    TextAnchor.MiddleCenter, true);
                var badge = BoardArt.Mark(stops[i], "disc", new Vector2(disc - 5f, disc - 5f), 24f, BoardArt.Pencil);
                numbers[i] = MuseumKit.Label(badge.transform, "", 13, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
                badges[i] = badge.gameObject;
                badges[i].SetActive(false);
            }
            idleFace = faces[0].color;
            beacon = BoardArt.Mark(sheet, "ring", Vector2.zero, disc + 16f, MuseumKit.Brass);
            beacon.gameObject.SetActive(false);

            float left = sheetWidth + 12f;
            const float head = 18f, foot = 50f, gap = 6f;
            BoardArt.Caption(root, Quest.On ? StoryScript.MapNotesHead : "TANIK NOTLARI", new Vector2(left + notesWidth * .5f, h - head * .5f), new Vector2(notesWidth, head), 12,
                MuseumKit.Brass, TextAnchor.MiddleLeft, true);
            float card = (h - head - foot - gap * 4f) / 3f;
            for (int n = 0; n < 3; n++)
            {
                bool held = witness[n] != null;
                notes[n] = BoardArt.Area(root, "Witness note", left, h - head - gap - (n + 1) * card - n * gap, notesWidth, card);
                MuseumKit.Fill(notes[n], held ? BoardArt.Paper : BoardArt.Fade(BoardArt.Paper, .16f), 6f);
                var text = MuseumKit.Label(MuseumKit.Box(notes[n], "Writing", Vector2.zero, Vector2.one, new Vector2(10, 3), new Vector2(-8, -3)),
                    held ? witness[n] : "Bu not henüz defterde yok.", 13, held ? BoardArt.Sepia : MuseumKit.Pale);
                text.resizeTextForBestFit = true; text.resizeTextMinSize = 10; text.resizeTextMaxSize = 13;
                edges[n] = MuseumKit.Outline(notes[n], Color.clear, 6f, 2f);
            }
            var plate = BoardArt.Area(root, "Status", left, 0, notesWidth, foot);
            MuseumKit.Fill(plate, BoardArt.Hollow, 8f);
            status = MuseumKit.Label(MuseumKit.Box(plate, "Writing", Vector2.zero, Vector2.one, new Vector2(10, 3), new Vector2(-8, -3)),
                "", 13, MuseumKit.Pale);
            status.resizeTextForBestFit = true; status.resizeTextMinSize = 10; status.resizeTextMaxSize = 13;
            MuseumKit.Appear(root);
        }

        /// <summary>True when a street joins two stops.</summary>
        public static bool Joined(int a, int b)
        {
            for (int k = 0; k < Streets.GetLength(0); k++)
                if ((Streets[k, 0] == a && Streets[k, 1] == b) || (Streets[k, 0] == b && Streets[k, 1] == a)) return true;
            return false;
        }

        /// <summary>
        /// Draws the route so far: numbered stops and pencil lines. <paramref name="drawn"/> is how many
        /// of its segments are already on the sheet; the rest are pencilled in one after another, each
        /// stop lighting up as the line reaches it. Pass the full count to show the route at once.
        /// </summary>
        public void Show(IReadOnlyList<int> path, int drawn)
        {
            stopsShown = Mathf.Min(path.Count, 6);
            traced = Mathf.Max(0, stopsShown - 1);
            for (int i = 0; i < 6; i++) order[i] = -1;
            for (int k = 0; k < stopsShown; k++) order[path[k]] = k;
            for (int k = 0; k < route.Length; k++)
            {
                bool on = k < traced;
                route[k].gameObject.SetActive(on);
                if (!on) continue;
                from[k] = centre[path[k]]; to[k] = centre[path[k + 1]];
                route[k].color = BoardArt.Pencil;
            }
            growing = motion.Reduced ? traced : Mathf.Clamp(drawn, 0, traced);
            grown = 0;
            for (int k = 0; k < traced; k++) BoardArt.Span(route[k], from[k], k < growing ? to[k] : from[k], RouteWidth);
            for (int i = 0; i < 6; i++) Light(i, order[i] >= 0 && order[i] <= growing);
            beacon.gameObject.SetActive(false);
        }

        /// <summary>Marks a stop as part of the route (brass, numbered) or returns it to rest.</summary>
        private void Light(int stop, bool on)
        {
            faces[stop].color = on ? MuseumKit.Brass : idleFace;
            marks[stop].color = on ? BoardArt.OnBrass : MuseumKit.Parchment;
            badges[stop].SetActive(on);
            if (on) numbers[stop].text = Digits[order[stop]];
        }

        public void Say(string text, Color tone) { status.text = text; status.color = tone; }

        /// <summary>Frames one witness note: red and shaken for a contradicted note, brass for a hint.</summary>
        public void FlagNote(int index, bool contradicted)
        {
            if (flagged >= 0) edges[flagged].color = Color.clear;
            flagged = index; flagTime = 7f;
            edges[index].color = contradicted ? MuseumKit.Danger : MuseumKit.Brass;
            if (contradicted) MuseumKit.Shake(notes[index]); else MuseumKit.Pulse(notes[index]);
        }

        /// <summary>Rings a stop until the route is next redrawn.</summary>
        public void Ring(int stop, Color color)
        {
            beacon.color = color;
            beacon.rectTransform.anchoredPosition = centre[stop];
            beacon.rectTransform.localScale = Vector3.one;
            beacon.gameObject.SetActive(true);
            beat = 0;
        }

        public void ShakeStop(int stop) => MuseumKit.Shake(stops[stop]);
        public void ShakeSheet() => MuseumKit.Shake(sheet);

        /// <summary>The finished route turns green and every stop on it pops.</summary>
        public void Celebrate()
        {
            for (int k = 0; k < route.Length; k++) route[k].color = Solved;
            for (int i = 0; i < 6; i++) if (order[i] >= 0) MuseumKit.Pulse(stops[i]);
        }

        private void Frame(float seconds)
        {
            if (growing < traced)
            {
                grown = Mathf.Min(1f, grown + seconds / .2f);
                float eased = grown * grown * (3f - 2f * grown);
                BoardArt.Span(route[growing], from[growing], Vector2.Lerp(from[growing], to[growing], eased), RouteWidth);
                if (grown >= 1f)
                {
                    // The line has reached the next stop.
                    growing++; grown = 0;
                    for (int i = 0; i < 6; i++)
                        if (order[i] == growing) { Light(i, true); MuseumKit.Pulse(stops[i]); }
                }
            }
            if (beacon.gameObject.activeSelf && !motion.Reduced)
            {
                beat += seconds;
                float swell = 1f + .07f * Mathf.Sin(beat * 6f);
                beacon.rectTransform.localScale = new Vector3(swell, swell, 1f);
            }
            if (flagged < 0) return;
            flagTime -= seconds;
            if (flagTime > 0) return;
            edges[flagged].color = Color.clear;
            flagged = -1;
        }
    }
}
