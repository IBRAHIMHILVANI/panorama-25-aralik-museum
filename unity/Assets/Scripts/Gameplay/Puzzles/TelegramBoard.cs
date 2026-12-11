using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// The telegraph desk: the two paper strips found earlier, four number wheels to compose the
    /// code, and the sending key. The board draws and reports; the game owns the digits.
    /// </summary>
    internal sealed class TelegramBoard
    {
        private static readonly string[] Digits = { "–", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
        private readonly BoardMotion motion;
        private readonly RectTransform dials;
        private readonly RectTransform[] windows = new RectTransform[4], reels = new RectTransform[4];
        private readonly Text[] above = new Text[4], shown = new Text[4], below = new Text[4];
        private readonly float[] slip = new float[4];
        private readonly Image[] rims = new Image[4];
        private readonly Image lamp;
        private readonly Text status;
        private readonly float pitch;

        public BoardMotion Motion => motion;

        /// <param name="code">The four-digit answer, used only to print the halves the strips carry.</param>
        /// <param name="strips">How many strips the visitor holds (0 to 2).</param>
        /// <param name="turn">Called with wheel index and direction (+1 up, -1 down).</param>
        public TelegramBoard(RectTransform stage, int[] code, int strips, Action<int, int> turn, Action send)
        {
            var size = BoardArt.Measure(stage);
            float w = size.x, h = size.y;
            var root = MuseumKit.Box(stage, "Telegram board", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            motion = root.gameObject.AddComponent<BoardMotion>();
            motion.Frame = Frame;

            const float foot = 26f;
            float deskHeight = h - foot;
            // Strips on the left, the sending key on the right; the four wheels share what is left between
            // them, so nothing overlaps on a narrow (4:3) screen.
            float stripWidth = Mathf.Clamp(w * .32f, 196f, 300f), stripHeight = Mathf.Min(62f, deskHeight * .34f);
            float keyWidth = Mathf.Clamp(w * .19f, 112f, 168f);
            for (int s = 0; s < 2; s++)
            {
                var strip = BoardArt.At(root, "Paper strip", new Vector2(stripWidth * .5f + 8f, foot + deskHeight * (s == 0 ? .72f : .28f)),
                    new Vector2(stripWidth, stripHeight));
                strip.localRotation = Quaternion.Euler(0, 0, s == 0 ? -2.2f : 1.6f);
                bool held = s < strips;
                MuseumKit.Fill(strip, held ? BoardArt.Paper : BoardArt.Fade(BoardArt.Paper, .14f), 4f);
                if (!held)
                {
                    MuseumKit.Label(strip, "Şerit henüz bulunmadı", 13, MuseumKit.Pale, TextAnchor.MiddleCenter);
                    continue;
                }
                // Feed holes along the top edge, as on telegraph tape.
                for (int hole = 0; hole < 9; hole++)
                    BoardArt.Mark(strip, "disc", new Vector2(18f + hole * (stripWidth - 36f) / 8f, stripHeight - 8f), 5f, BoardArt.Fade(BoardArt.Sepia, .35f));
                BoardArt.Caption(strip, s == 0 ? "1. ŞERİT" : "2. ŞERİT", new Vector2(40f, stripHeight * .5f - 4f), new Vector2(60f, 14f), 10,
                    BoardArt.Fade(BoardArt.Sepia, .7f), TextAnchor.MiddleLeft, true);
                float cell = (stripWidth - 78f) / 4f;
                for (int d = 0; d < 4; d++)
                {
                    bool printed = d / 2 == s;
                    var at = new Vector2(66f + cell * (d + .5f), stripHeight * .5f - 4f);
                    if (printed) BoardArt.Caption(strip, Digits[Mathf.Clamp(code[d], 0, 9)], at, new Vector2(cell, stripHeight - 18f), 30, BoardArt.Sepia, TextAnchor.MiddleCenter, false, true);
                    else BoardArt.Line(strip, "Blank", at + new Vector2(-cell * .26f, -9f), at + new Vector2(cell * .26f, -9f), 2.5f, BoardArt.Fade(BoardArt.Sepia, .55f));
                }
            }

            // Four wheels, each with a thumb-sized key above and below its window.
            float key = Mathf.Clamp((deskHeight - 70f) * .5f, 44f, 58f), gap = 10f;
            float between = w - (stripWidth + 8f) - (keyWidth + 8f);
            float column = Mathf.Clamp((between - 32f - gap * 3f) / 4f, 52f, 70f);
            float window = deskHeight - key * 2f - 12f;
            pitch = window * .52f;
            float bank = column * 4f + gap * 3f;
            float left = stripWidth + 8f + (between - bank) * .5f;
            dials = BoardArt.Area(root, "Wheels", left, foot, bank, deskHeight);
            for (int d = 0; d < 4; d++)
            {
                int index = d;
                float x = d * (column + gap) + column * .5f;
                var up = MuseumKit.Tap(dials, "Wheel up " + d, null, Vector2.zero, new Vector2(.5f, .5f), new Vector2(x, deskHeight - key * .5f),
                    new Vector2(column, key), () => turn(index, 1));
                Chevron(up.transform, column, key, true);
                var down = MuseumKit.Tap(dials, "Wheel down " + d, null, Vector2.zero, new Vector2(.5f, .5f), new Vector2(x, key * .5f),
                    new Vector2(column, key), () => turn(index, -1));
                Chevron(down.transform, column, key, false);
                windows[d] = BoardArt.At(dials, "Wheel window", new Vector2(x, key + 6f + window * .5f), new Vector2(column, window));
                MuseumKit.Fill(windows[d], BoardArt.Paper, 6f);
                windows[d].gameObject.AddComponent<RectMask2D>();
                reels[d] = BoardArt.At(windows[d], "Reel", new Vector2(column, window) * .5f, new Vector2(column, window));
                var middle = new Vector2(column, window) * .5f;
                int large = Mathf.RoundToInt(Mathf.Min(40f, window * .5f)), small = large / 2;
                above[d] = BoardArt.Caption(reels[d], "", middle + new Vector2(0, pitch), new Vector2(column, pitch), small, BoardArt.Fade(BoardArt.Sepia, .38f), TextAnchor.MiddleCenter, false, true);
                shown[d] = BoardArt.Caption(reels[d], "", middle, new Vector2(column, pitch), large, BoardArt.Sepia, TextAnchor.MiddleCenter, false, true);
                below[d] = BoardArt.Caption(reels[d], "", middle - new Vector2(0, pitch), new Vector2(column, pitch), small, BoardArt.Fade(BoardArt.Sepia, .38f), TextAnchor.MiddleCenter, false, true);
                // Shading at the top and bottom of the window rounds the wheel.
                BoardArt.Block(windows[d], "Upper shade", 0, window - 9f, column, 9f, BoardArt.Fade(BoardArt.Sepia, .22f));
                BoardArt.Block(windows[d], "Lower shade", 0, 0, column, 9f, BoardArt.Fade(BoardArt.Sepia, .22f));
                rims[d] = MuseumKit.Outline(windows[d], Color.clear, 6f, 3f);
            }

            float keyX = w - keyWidth * .5f - 8f, keyY = foot + deskHeight * .42f;
            MuseumKit.Tap(root, "Send key", "Gönder", Vector2.zero, new Vector2(.5f, .5f), new Vector2(keyX, keyY), new Vector2(keyWidth, 64f), send, true, "telegraph");
            lamp = BoardArt.Mark(root, "disc", new Vector2(keyX - 22f, keyY + 60f), 14f, BoardArt.Fade(MuseumKit.Pale, .5f));
            BoardArt.Caption(root, "Hat", new Vector2(keyX + 14f, keyY + 60f), new Vector2(50f, 18f), 13, MuseumKit.Pale, TextAnchor.MiddleLeft, true);

            status = MuseumKit.Label(BoardArt.Area(root, "Status", 8f, 0f, w - 16f, foot - 4f), "", 13, MuseumKit.Pale);
            MuseumKit.Appear(root);
        }

        private static void Chevron(Transform key, float width, float height, bool up)
        {
            float tip = height * .5f + (up ? 6f : -6f), wing = height * .5f + (up ? -5f : 5f);
            BoardArt.Line(key, "Chevron", new Vector2(width * .5f - 12f, wing), new Vector2(width * .5f, tip), 4f, MuseumKit.Parchment);
            BoardArt.Line(key, "Chevron", new Vector2(width * .5f + 12f, wing), new Vector2(width * .5f, tip), 4f, MuseumKit.Parchment);
        }

        /// <summary>Shows the wheels. rolled is the wheel that just turned (-1 for none) and direction the way it went.</summary>
        public void Show(IReadOnlyList<int> digits, int rolled = -1, int direction = 0)
        {
            for (int d = 0; d < 4; d++)
            {
                int value = d < digits.Count ? Mathf.Clamp(digits[d], 0, 9) : 0;
                shown[d].text = Digits[value];
                above[d].text = Digits[value <= 1 ? 9 : value - 1];
                below[d].text = Digits[value == 0 || value == 9 ? 1 : value + 1];
            }
            if (rolled >= 0 && !motion.Reduced) slip[rolled] = -direction * pitch;
            for (int d = 0; d < 4; d++) rims[d].color = Color.clear;
            lamp.color = BoardArt.Fade(MuseumKit.Pale, .5f);
        }

        /// <summary>Rolls every set wheel into place, left to right, when the desk opens with digits already on it.</summary>
        public void Settle(IReadOnlyList<int> digits)
        {
            if (motion.Reduced) return;
            for (int d = 0; d < 4 && d < digits.Count; d++)
                if (digits[d] != 0) slip[d] = -pitch * (1.2f + d * .9f);
        }

        public void Say(string text, Color tone) { status.text = text; status.color = tone; }

        /// <summary>The line refused the message: the wheels shake and the lamp turns red.</summary>
        public void Refuse()
        {
            lamp.color = MuseumKit.Danger;
            MuseumKit.Shake(dials);
        }

        /// <summary>The message went through.</summary>
        public void Accept()
        {
            lamp.color = MuseumKit.Success;
            for (int d = 0; d < 4; d++) MuseumKit.Pulse(windows[d]);
        }

        /// <summary>Frames one wheel in brass until the next change.</summary>
        public void Ring(int dial)
        {
            rims[dial].color = MuseumKit.Brass;
            MuseumKit.Pulse(windows[dial]);
        }

        private void Frame(float seconds)
        {
            for (int d = 0; d < 4; d++)
            {
                if (slip[d] == 0f) continue;
                slip[d] = Mathf.MoveTowards(slip[d], 0f, seconds * pitch * 9f);
                reels[d].anchoredPosition = new Vector2(reels[d].anchoredPosition.x, windows[d].sizeDelta.y * .5f + slip[d]);
            }
        }
    }
}
