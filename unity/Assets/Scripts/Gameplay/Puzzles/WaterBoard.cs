using System;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// The kastel as a pipe diagram. Water leaves the spring, passes the inlet valve, can escape
    /// down a side branch, and reaches the passage basin through the outlet valve. The water is
    /// drawn where it really is for the current valves, so every one of the eight settings looks
    /// different and the player reasons from the picture.
    /// </summary>
    internal sealed class WaterBoard
    {
        // Channel sections in flow order, each fed by the one named in Feeder (-1: the spring).
        private const int Spring = 0, Main = 1, Branch = 2, Drop = 3, Spill = 4, Reach = 5, Mouth = 6, Sections = 7;
        private static readonly int[] Feeder = { -1, Spring, Main, Branch, Drop, Main, Reach };
        private const float Pipe = 18f, Full = 10f, Thin = 4.5f, Mark = .84f;

        private readonly BoardMotion motion;
        private readonly Vector2[] head = new Vector2[Sections], tail = new Vector2[Sections];
        private readonly Image[] stream = new Image[Sections];
        private readonly Image[] ripple = new Image[Sections * 2];
        private readonly float[] fill = new float[Sections], width = new float[Sections];
        private readonly bool[] wet = new bool[Sections];
        private readonly RectTransform[] wheels = new RectTransform[3], handles = new RectTransform[3];
        private readonly Image[] faces = new Image[3], bars = new Image[3];
        private readonly Text[] states = new Text[3];
        private readonly float[] turn = new float[3];
        private readonly bool[] open = new bool[3];
        private readonly RectTransform pool;
        private readonly Image poolWater;
        private readonly Image beacon;
        private readonly Text status;
        private readonly Color idleFace;
        private readonly float poolHeight;
        private float level, phase, beat;
        private bool weak, reported;

        /// <summary>Raised once when the basin has filled to its mark with the full flow.</summary>
        public Action Filled;
        public BoardMotion Motion => motion;
        /// <summary>0 dry, 1 the basin is filling but the flow is too weak, 2 full flow on its way or arrived.</summary>
        public int Flow => !open[0] || !open[2] ? 0 : open[1] ? 1 : 2;

        public WaterBoard(RectTransform stage, string[] names, Action<int> toggle)
        {
            var size = BoardArt.Measure(stage);
            float w = size.x, h = size.y;
            var root = MuseumKit.Box(stage, "Water board", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            motion = root.gameObject.AddComponent<BoardMotion>();
            motion.Frame = Frame;

            float wheel = Mathf.Clamp(h * .26f, 56f, 66f);
            float line = h * .66f, floor = 30f;
            float start = 86f, end = w - 112f;
            float inlet = Mathf.Lerp(start, end, .2f), fork = Mathf.Lerp(start, end, .5f), outlet = Mathf.Lerp(start, end, .79f);
            float side = Mathf.Lerp(floor, line, .47f);
            head[Spring] = new Vector2(start, line); tail[Spring] = new Vector2(inlet, line);
            head[Main] = tail[Spring]; tail[Main] = new Vector2(fork, line);
            // The branch leaves from just inside the main channel so its round end stays hidden in the joint.
            head[Branch] = new Vector2(fork, line - 3f); tail[Branch] = new Vector2(fork, side);
            head[Drop] = tail[Branch]; tail[Drop] = new Vector2(fork, floor);
            head[Spill] = tail[Drop]; tail[Spill] = new Vector2(fork + 84f, floor);
            head[Reach] = tail[Main]; tail[Reach] = new Vector2(outlet, line);
            head[Mouth] = tail[Reach]; tail[Mouth] = new Vector2(end + 6f, line);

            // Stone casing first, then the dark bed inside it, so joints read as one continuous channel.
            for (int s = 0; s < Sections; s++) BoardArt.Line(root, "Casing", head[s], tail[s], Pipe + 4f, BoardArt.Fade(MuseumKit.Pale, .4f));
            for (int s = 0; s < Sections; s++) BoardArt.Line(root, "Channel", head[s], tail[s], Pipe, BoardArt.Bed);
            for (int s = 0; s < Sections; s++)
            {
                stream[s] = BoardArt.Line(root, "Water", head[s], head[s], Full, BoardArt.Water);
                stream[s].gameObject.SetActive(false);
                width[s] = Full;
            }
            for (int r = 0; r < ripple.Length; r++)
            {
                ripple[r] = BoardArt.Line(root, "Ripple", Vector2.zero, new Vector2(9, 0), 2.5f, BoardArt.Fade(BoardArt.WaterLight, .85f));
                ripple[r].gameObject.SetActive(false);
            }

            // The spring: a full cistern feeding the channel.
            var cistern = BoardArt.Area(root, "Spring", 18f, line - 34f, 70f, 68f);
            MuseumKit.Fill(cistern, BoardArt.Hollow, 8f);
            MuseumKit.Fill(MuseumKit.Box(cistern, "Water", Vector2.zero, new Vector2(1, .78f), new Vector2(5, 5), new Vector2(-5, 0)), BoardArt.Water, 5f);
            MuseumKit.Outline(cistern, BoardArt.Fade(MuseumKit.Pale, .45f), 8f, 1.5f);
            BoardArt.Caption(root, "Kaynak", new Vector2(53f, line - 46f), new Vector2(90f, 18f), 13, MuseumKit.Pale, TextAnchor.MiddleCenter, true);

            // The passage basin, with the level the water has to reach.
            poolHeight = h - 34f;
            pool = BoardArt.Area(root, "Passage", end, 6f, 92f, poolHeight);
            MuseumKit.Fill(pool, BoardArt.Hollow, 8f);
            poolWater = BoardArt.Block(pool, "Water", 5f, 5f, 82f, 0f, BoardArt.Water);
            BoardArt.Block(pool, "Level mark", 0f, 5f + (poolHeight - 10f) * Mark, 92f, 2f, MuseumKit.Brass);
            MuseumKit.Outline(pool, BoardArt.Fade(MuseumKit.Pale, .45f), 8f, 1.5f);
            BoardArt.Caption(root, Quest.On ? StoryScript.WaterGoal : "GEÇİT", new Vector2(end + 46f, h - 13f), new Vector2(92f, 18f), 12, MuseumKit.Brass, TextAnchor.MiddleCenter, true);
            BoardArt.Caption(root, "Bostan arkı", new Vector2(fork + 84f + 62f, floor), new Vector2(100f, 18f), 13, MuseumKit.Pale, TextAnchor.MiddleLeft);

            Vector2[] seat = { tail[Spring], tail[Branch], tail[Reach] };
            for (int v = 0; v < 3; v++)
            {
                int index = v;
                var button = MuseumKit.Tap(root, "Valve " + names[v], null, Vector2.zero, new Vector2(.5f, .5f), seat[v],
                    new Vector2(wheel, wheel), () => toggle(index));
                wheels[v] = (RectTransform)button.transform;
                faces[v] = (Image)button.targetGraphic;
                BoardArt.Mark(wheels[v], "ring", new Vector2(wheel, wheel) * .5f, wheel * .8f, BoardArt.Fade(MuseumKit.Parchment, .28f));
                // The handle lies along the pipe when the valve is open and across it when closed.
                handles[v] = BoardArt.At(wheels[v], "Handle", new Vector2(wheel, wheel) * .5f, new Vector2(wheel, wheel));
                bars[v] = BoardArt.Line(handles[v], "Bar", new Vector2(wheel * .2f, wheel * .5f), new Vector2(wheel * .8f, wheel * .5f), 9f, MuseumKit.Parchment);
                turn[v] = Rest(v, false);
                handles[v].localRotation = Quaternion.Euler(0, 0, turn[v]);
                if (v == 1)
                {
                    BoardArt.Caption(root, names[v], seat[v] + new Vector2(-wheel * .5f - 70f, 9f), new Vector2(100f, 18f), 14, MuseumKit.Parchment, TextAnchor.MiddleRight, true);
                    states[v] = BoardArt.Caption(root, "", seat[v] + new Vector2(-wheel * .5f - 70f, -9f), new Vector2(100f, 18f), 13, MuseumKit.Pale, TextAnchor.MiddleRight);
                }
                else
                {
                    BoardArt.Caption(root, names[v], seat[v] + new Vector2(0, wheel * .5f + 12f), new Vector2(120f, 18f), 14, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
                    states[v] = BoardArt.Caption(root, "", seat[v] + new Vector2(0, -wheel * .5f - 11f), new Vector2(120f, 18f), 13, MuseumKit.Pale);
                }
            }
            idleFace = faces[0].color;
            beacon = BoardArt.Mark(root, "ring", Vector2.zero, wheel + 24f, MuseumKit.Brass);
            beacon.gameObject.SetActive(false);

            // The corner under the spring is free up to the side valve's caption; a long hint may take three lines there.
            status = MuseumKit.Label(BoardArt.Area(root, "Status", 14f, 2f, Mathf.Max(120f, fork - wheel - 30f), Mathf.Min(56f, side - 22f)), "", 13, MuseumKit.Pale, TextAnchor.LowerLeft);
            status.resizeTextForBestFit = true; status.resizeTextMinSize = 10; status.resizeTextMaxSize = 13;
            MuseumKit.Appear(root);
        }

        /// <summary>Handle angle at rest: along its pipe when open, across it when closed. The side branch runs vertically.</summary>
        private static float Rest(int valve, bool isOpen) => (valve == 1 ? 90f : 0f) + (isOpen ? 0f : 90f);

        /// <summary>Applies the valve settings; the water then finds its own way over the next moments.</summary>
        public void Set(bool[] valves)
        {
            for (int v = 0; v < 3; v++)
            {
                open[v] = valves[v];
                faces[v].color = open[v] ? MuseumKit.Brass : idleFace;
                bars[v].color = open[v] ? BoardArt.OnBrass : MuseumKit.Parchment;
                states[v].text = open[v] ? "Açık" : "Kapalı";
                states[v].color = open[v] ? MuseumKit.Brass : MuseumKit.Pale;
            }
            wet[Spring] = true;
            wet[Main] = wet[Branch] = wet[Reach] = open[0];
            wet[Drop] = wet[Spill] = open[0] && open[1];
            wet[Mouth] = open[0] && open[2];
            weak = open[1];
            beacon.gameObject.SetActive(false);
        }

        public void Say(string text, Color tone) { status.text = text; status.color = tone; }
        public void Turned(int valve) => MuseumKit.Pulse(wheels[valve]);

        /// <summary>Rings a valve until the next change.</summary>
        public void Ring(int valve)
        {
            beacon.rectTransform.anchoredPosition = wheels[valve].anchoredPosition;
            beacon.gameObject.SetActive(true);
            beat = 0;
        }

        private float Target() => wet[Mouth] ? (weak ? .4f : 1f) : 0f;

        private void Frame(float seconds)
        {
            for (int v = 0; v < 3; v++)
            {
                float rest = Rest(v, open[v]);
                if (Mathf.Approximately(turn[v], rest)) continue;
                turn[v] = motion.Reduced ? rest : Mathf.MoveTowards(turn[v], rest, seconds * 520f);
                handles[v].localRotation = Quaternion.Euler(0, 0, turn[v]);
            }
            phase = Mathf.Repeat(phase + seconds * .9f, 1f);
            for (int s = 0; s < Sections; s++)
            {
                // Water only advances into a section once the section feeding it is full; it drains at once when cut off.
                bool fed = wet[s] && (Feeder[s] < 0 || fill[Feeder[s]] >= .999f);
                fill[s] = fed ? Mathf.MoveTowards(fill[s], 1f, seconds * 3.2f) : wet[s] ? fill[s] : Mathf.MoveTowards(fill[s], 0f, seconds * 5f);
                bool thin = weak && (s == Reach || s == Mouth);
                width[s] = Mathf.MoveTowards(width[s], thin ? Thin : Full, seconds * 30f);
                bool shown = fill[s] > .01f;
                if (stream[s].gameObject.activeSelf != shown) stream[s].gameObject.SetActive(shown);
                if (shown) BoardArt.Span(stream[s], head[s], Vector2.Lerp(head[s], tail[s], fill[s]), width[s]);
                for (int k = 0; k < 2; k++)
                {
                    var mark = ripple[s * 2 + k];
                    float along = Mathf.Repeat(phase + k * .5f, 1f);
                    // Ripples travel only where water is actually moving: standing water in a blocked section is still.
                    bool moving = shown && !motion.Reduced && along < fill[s] - .06f && Moving(s);
                    if (mark.gameObject.activeSelf != moving) mark.gameObject.SetActive(moving);
                    if (!moving) continue;
                    Vector2 at = Vector2.Lerp(head[s], tail[s], along), step = (tail[s] - head[s]).normalized * 8f;
                    BoardArt.Span(mark, at, at + step, 2.5f);
                }
            }
            float target = fill[Mouth] >= .999f ? Target() : 0f;
            level = Mathf.MoveTowards(level, target, seconds * (target > level ? .85f : .5f));
            poolWater.rectTransform.sizeDelta = new Vector2(82f, (poolHeight - 10f) * level);
            if (beacon.gameObject.activeSelf && !motion.Reduced)
            {
                beat += seconds;
                float swell = 1f + .07f * Mathf.Sin(beat * 6f);
                beacon.rectTransform.localScale = new Vector3(swell, swell, 1f);
            }
            if (level < Mark) { reported = false; return; }
            if (reported || weak) return;
            reported = true;
            MuseumKit.Pulse(pool);
            Filled?.Invoke();
        }

        /// <summary>True when water in a section has somewhere to go.</summary>
        private bool Moving(int section) => section switch
        {
            Spring or Main => open[0] && (open[1] || open[2]),
            Branch or Drop or Spill => open[0] && open[1],
            _ => open[0] && open[2]
        };
    }
}
