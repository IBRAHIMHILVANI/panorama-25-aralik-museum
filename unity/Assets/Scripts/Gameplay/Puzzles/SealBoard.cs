using System;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// The three locks of the tin box, side by side, each marked with the sign and the name of its
    /// key. The whole board is one touch target: a tap puts the next key into its lock, in the order
    /// the game gives. Nothing here can fail. The board only draws and reports the tap; the game
    /// counts the keys and decides when the box is open.
    ///     /// </summary>
    internal sealed class SealBoard
    {
        private const float Spring = .26f;      // seconds a bow takes to jump open
        private const float Gap = 14f, Foot = 28f;

        private readonly BoardMotion motion;
        private readonly int count;
        private readonly string[] names;
        private readonly RectTransform[] plates, bows;
        private readonly Image[] faces, signs, limbs, edges;
        private readonly Text[] labels, numbers;
        private readonly float[] sprung;        // 0 shut … 1 open, per lock
        private readonly Text status;
        private readonly float reach, height, rise, thickness;
        private int filled;
        private float beat;

        /// <summary>The board's clock, for timed follow-ups.</summary>
        public BoardMotion Motion => motion;

        /// <param name="icons">One pictogram name per lock: a board glyph (fountain, bridge, house) or an interface icon.</param>
        /// <param name="names">The key each lock takes, in the same order.</param>
        /// <param name="tap">Called for a tap anywhere on the board.</param>
        public SealBoard(RectTransform stage, string[] icons, string[] names, Action tap)
        {
            var size = BoardArt.Measure(stage);
            float w = size.x, h = size.y;
            count = Mathf.Min(icons.Length, names.Length);
            this.names = names;
            plates = new RectTransform[count]; bows = new RectTransform[count];
            faces = new Image[count]; signs = new Image[count]; limbs = new Image[count]; edges = new Image[count];
            labels = new Text[count]; numbers = new Text[count];
            sprung = new float[count];

            var root = MuseumKit.Box(stage, "Seal board", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            motion = root.gameObject.AddComponent<BoardMotion>();
            motion.Frame = Frame;
            // One target as large as the board: the next key goes in wherever the finger lands.
            var catcher = root.gameObject.AddComponent<Image>();
            catcher.color = Color.clear; catcher.raycastTarget = true;
            var button = root.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None; button.targetGraphic = catcher;
            var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
            button.onClick.AddListener(() => tap?.Invoke());

            float plateHeight = h - Foot, plateWidth = Mathf.Min((w - Gap * Mathf.Max(0, count - 1)) / Mathf.Max(1, count), 240f);
            float left = (w - (plateWidth * count + Gap * Mathf.Max(0, count - 1))) * .5f;
            // The lock takes its size from the height it is given: a body with a bow over it.
            float body = Mathf.Clamp(plateHeight * .46f, 60f, 88f), bodyHeight = body * .8f, bodyFoot = 36f;
            reach = body * .27f; height = body * .46f; rise = body * .2f;
            thickness = Mathf.Max(7f, body * .13f);
            var bowColour = BoardArt.Fade(MuseumKit.Parchment, .82f);
            for (int i = 0; i < count; i++)
            {
                plates[i] = BoardArt.Area(root, "Lock " + (i + 1), left + i * (plateWidth + Gap), Foot, plateWidth, plateHeight);
                MuseumKit.Fill(plates[i], BoardArt.Hollow, 10f);
                edges[i] = MuseumKit.Outline(plates[i], Color.clear, 10f, 2f);
                float middle = plateWidth * .5f, top = bodyFoot + bodyHeight;

                // The bow first, so the body hides where its limbs enter. It is drawn about the point where it meets the body.
                bows[i] = BoardArt.At(plates[i], "Bow", new Vector2(middle, top), Vector2.zero);
                BoardArt.Line(bows[i], "Fixed limb", new Vector2(-reach, -rise - 8f), new Vector2(-reach, height), thickness, bowColour);
                BoardArt.Line(bows[i], "Arch", new Vector2(-reach, height), new Vector2(reach, height), thickness, bowColour);
                limbs[i] = BoardArt.Line(bows[i], "Free limb", new Vector2(reach, height), new Vector2(reach, -8f), thickness, bowColour);

                var face = BoardArt.At(plates[i], "Body", new Vector2(middle, bodyFoot + bodyHeight * .5f), new Vector2(body, bodyHeight));
                faces[i] = MuseumKit.Fill(face, MuseumKit.Raised, 12f);
                MuseumKit.Outline(face, BoardArt.Fade(MuseumKit.Parchment, .2f), 12f, 1.5f);
                signs[i] = Sign(face, icons[i], new Vector2(body, bodyHeight) * .5f, bodyHeight * .66f, MuseumKit.Parchment);

                numbers[i] = BoardArt.Caption(plates[i], (i + 1).ToString(), new Vector2(16f, plateHeight - 15f), new Vector2(20f, 18f), 13, MuseumKit.Pale, TextAnchor.MiddleCenter, true);
                labels[i] = MuseumKit.Label(BoardArt.Area(plates[i], "Key", 8f, 6f, plateWidth - 16f, 24f), names[i], 14, MuseumKit.Pale, TextAnchor.MiddleCenter, true);
                MuseumKit.Fit(labels[i], 10);
                Pose(i);
            }
            status = BoardArt.Caption(root, "", new Vector2(w * .5f, Foot * .5f - 2f), new Vector2(w, 20f), 13, MuseumKit.Pale);
            MuseumKit.Appear(root);
        }

        /// <summary>
        /// Shows how many keys are in their locks, counted from the first. With <paramref name="turned"/>
        /// the last of them has just gone in: its lock springs and pops; otherwise the board is simply
        /// drawn in that state. The lock whose key is next is framed in brass and named on the line below.
        /// </summary>
        public void Show(int keys, bool turned)
        {
            filled = Mathf.Clamp(keys, 0, count);
            beat = 0;
            for (int i = 0; i < count; i++)
            {
                bool open = i < filled, next = i == filled;
                if (!turned || i != filled - 1 || motion.Reduced) { sprung[i] = open ? 1f : 0f; Pose(i); }
                faces[i].color = open ? MuseumKit.Brass : MuseumKit.Raised;
                signs[i].color = open ? BoardArt.OnBrass : MuseumKit.Parchment;
                labels[i].color = open ? MuseumKit.Brass : next ? MuseumKit.Parchment : MuseumKit.Pale;
                numbers[i].color = open || next ? MuseumKit.Brass : MuseumKit.Pale;
                edges[i].color = next ? MuseumKit.Brass : open ? BoardArt.Fade(MuseumKit.Brass, .38f) : BoardArt.Fade(MuseumKit.Pale, .2f);
            }
            if (turned && filled > 0) MuseumKit.Pulse(plates[filled - 1]);
            status.color = MuseumKit.Pale;
            status.text = filled < count ? names[filled] + "  ·  " + (filled + 1) + "/" + count : "";
        }

        public void Say(string text, Color tone) { status.text = text ?? ""; status.color = tone; }

        /// <summary>Every lock is open: the three pop together.</summary>
        public void Celebrate()
        {
            for (int i = 0; i < count; i++) MuseumKit.Pulse(plates[i]);
        }

        private void Frame(float seconds)
        {
            for (int i = 0; i < count; i++)
            {
                float goal = i < filled ? 1f : 0f;
                if (Mathf.Approximately(sprung[i], goal)) continue;
                sprung[i] = motion.Reduced ? goal : Mathf.MoveTowards(sprung[i], goal, seconds / Spring);
                Pose(i);
            }
            if (filled >= count || motion.Reduced) return;
            // The frame of the waiting lock breathes, so the eye finds where the next key goes.
            beat += seconds;
            edges[filled].color = BoardArt.Fade(MuseumKit.Brass, .72f + .28f * Mathf.Cos(beat * 5f));
        }

        /// <summary>A shut bow sits in the body with both limbs; an open one has jumped up and its free limb hangs clear.</summary>
        private void Pose(int index)
        {
            float t = sprung[index], eased = t * t * (3f - 2f * t);
            var face = (RectTransform)faces[index].transform;
            float top = face.anchoredPosition.y + face.sizeDelta.y * .5f;
            bows[index].anchoredPosition = new Vector2(face.anchoredPosition.x, top + rise * eased);
            // Shut, the free limb reaches into the body; open, it ends above it.
            BoardArt.Span(limbs[index], new Vector2(reach, height), new Vector2(reach, Mathf.Lerp(-8f, height * .42f - rise, eased)), thickness);
        }

        /// <summary>A key's pictogram: a board glyph when the name is one, else the interface icon of that name (an unknown name is a dot).</summary>
        private static Image Sign(Transform parent, string icon, Vector2 centre, float size, Color color)
        {
            if (BoardGlyph(icon)) return BoardArt.Mark(parent, icon, centre, size, color);
            var image = BoardArt.At(parent, "Sign " + icon, centre, new Vector2(size, size)).gameObject.AddComponent<Image>();
            image.sprite = MuseumIcons.Get(icon); image.color = color; image.raycastTarget = false;
            return image;
        }

        /// <summary>True when the board glyphs know the name: a name they do not know paints nothing.</summary>
        private static bool BoardGlyph(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (byte alpha in BoardGlyphs.Paint(name, 8)) if (alpha != 0) return true;
            return false;
        }
    }
}
