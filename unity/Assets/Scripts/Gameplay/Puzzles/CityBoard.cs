using System;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// The briefing between panorama waves: how each neighbourhood stands, what is left in the
    /// reserve, and what the three orders do. Tapping a worn neighbourhood spends an aid box on it.
    /// </summary>
    internal sealed class CityBoard
    {
        private readonly RectTransform[] tiles = new RectTransform[4];
        private readonly Text[] values = new Text[4];
        private readonly Image[] bars = new Image[4];
        private readonly Text reserveLine, boxLine;
        private readonly float barWidth;

        /// <param name="orders">Three rows of (icon, heading, explanation) for shelter, repair and aid.</param>
        /// <param name="aid">Called with the tapped neighbourhood.</param>
        public CityBoard(RectTransform stage, string[] names, (string icon, string heading, string note)[] orders, Action<int> aid)
        {
            var size = BoardArt.Measure(stage);
            float w = size.x, h = size.y;
            var root = MuseumKit.Box(stage, "City board", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            float left = w * .55f, gap = 8f, tile = (left - gap * 3f) / 4f, tileHeight = Mathf.Clamp(h - 70f, 64f, 104f);
            barWidth = tile - 20f;
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                var button = MuseumKit.Tap(root, "Neighbourhood " + names[i], null, Vector2.zero, new Vector2(.5f, .5f),
                    new Vector2(i * (tile + gap) + tile * .5f, h - tileHeight * .5f), new Vector2(tile, tileHeight), () => aid(index));
                tiles[i] = (RectTransform)button.transform;
                BoardArt.Caption(tiles[i], names[i], new Vector2(tile * .5f, tileHeight - 16f), new Vector2(tile - 12f, 18f), 14, MuseumKit.Pale, TextAnchor.MiddleCenter, true);
                values[i] = BoardArt.Caption(tiles[i], "", new Vector2(tile * .5f, tileHeight * .5f + 1f), new Vector2(tile - 12f, 30f), 26, MuseumKit.Parchment, TextAnchor.MiddleCenter, false, true);
                BoardArt.Block(tiles[i], "Track", 10f, 11f, barWidth, 7f, BoardArt.Hollow);
                bars[i] = BoardArt.Block(tiles[i], "Strength", 10f, 11f, barWidth, 7f, MuseumKit.Success);
            }
            float below = h - tileHeight;
            var crate = MuseumKit.Icon(root, "supply", 22f, MuseumKit.Brass).rectTransform;
            crate.anchorMin = crate.anchorMax = Vector2.zero;
            crate.anchoredPosition = new Vector2(13f, below - 24f);
            reserveLine = BoardArt.Caption(root, "", new Vector2(32f + (left - 32f) * .5f, below - 24f), new Vector2(left - 32f, 22f), 16, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);
            boxLine = MuseumKit.Label(BoardArt.Area(root, "Aid boxes", 0, 0, left, Mathf.Max(18f, below - 42f)), "", 13, MuseumKit.Pale, TextAnchor.UpperLeft);
            boxLine.resizeTextForBestFit = true; boxLine.resizeTextMinSize = 10; boxLine.resizeTextMaxSize = 13;

            float right = left + 18f, rowGap = 6f, row = (h - rowGap * 2f) / 3f, rowWidth = w - right;
            for (int r = 0; r < 3; r++)
            {
                var plate = BoardArt.Area(root, "Order", right, h - (r + 1) * row - r * rowGap, rowWidth, row);
                MuseumKit.Fill(plate, BoardArt.Hollow, 8f);
                var mark = MuseumKit.Icon(plate, orders[r].icon, 26f, MuseumKit.Brass).rectTransform;
                mark.anchorMin = mark.anchorMax = new Vector2(0, .5f);
                mark.anchoredPosition = new Vector2(26f, 0);
                BoardArt.Caption(plate, orders[r].heading, new Vector2(52f + (rowWidth - 62f) * .5f, row - 16f), new Vector2(rowWidth - 62f, 18f), 15, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);
                var note = MuseumKit.Label(BoardArt.Area(plate, "Note", 52f, 4f, rowWidth - 62f, Mathf.Max(16f, row - 30f)), orders[r].note, 13, MuseumKit.Pale, TextAnchor.UpperLeft);
                note.resizeTextForBestFit = true; note.resizeTextMinSize = 10; note.resizeTextMaxSize = 13;
            }
            MuseumKit.Appear(root);
        }

        /// <summary>Fills in the current numbers. helped pops the neighbourhood that has just received a box (-1 for none).</summary>
        public void Show(int[] health, string reserve, string boxes, int helped = -1)
        {
            for (int i = 0; i < 4; i++)
            {
                values[i].text = health[i].ToString();
                bars[i].rectTransform.sizeDelta = new Vector2(barWidth * Mathf.Clamp01(health[i] / 100f), 7f);
                bars[i].color = health[i] >= 60 ? MuseumKit.Success : health[i] >= 35 ? MuseumKit.Brass : MuseumKit.Danger;
            }
            reserveLine.text = reserve;
            boxLine.text = boxes;
            if (helped >= 0) MuseumKit.Pulse(tiles[helped]);
        }

        public void Refuse(int tile) => MuseumKit.Shake(tiles[tile]);
    }
}
