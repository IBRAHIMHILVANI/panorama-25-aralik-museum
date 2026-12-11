using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// One preparation task: the piece in hand on the left, three places to put it on the right.
    /// The workshop sorts supplies onto marked shelves, the cart takes loads by size, and the field
    /// hospital answers three spoken requests. The board draws and reports taps; the game keeps count.
    /// </summary>
    internal sealed class SupplyBoard
    {
        public static readonly string[] Titles = { "Atölye", "Ulaşım arabası", "Sahra hastanesi" };
        public static readonly string[] Briefs =
        {
            "Elindeki malzemeyi kendi işaretini taşıyan rafa koy.",
            "Her yükü kendi boyundaki bölmeye yerleştir.",
            "İsteği oku; elindeki malzemeyi ona ihtiyacı olana ulaştır."
        };
        public static readonly string[] Misses =
        {
            "Bu rafın işareti başka. Malzemenin işaretine yeniden bak.",
            "Yük bu bölmeye oturmuyor. Boyunu karşılaştır.",
            "Bu kişi başka bir şey istiyor. İstekleri yeniden oku."
        };
        private static readonly string[][] Loads =
        {
            new[] { "Su", "Alet", "Bez", "Su", "Bez", "Alet" },
            new[] { "Büyük yük", "Küçük yük", "Orta yük" },
            new[] { "Sargı", "Battaniye", "Su" }
        };
        private static readonly string[][] LoadGlyphs =
        {
            new[] { "water", "tool", "cloth", "water", "cloth", "tool" },
            new[] { "crate", "crate", "crate" },
            new[] { "bandage", "blanket", "water" }
        };
        private static readonly float[][] LoadScale =
        {
            new[] { 1f, 1f, 1f, 1f, 1f, 1f }, new[] { 1f, .56f, .78f }, new[] { 1f, 1f, 1f }
        };
        private static readonly string[][] Places =
        {
            new[] { "Su rafı", "Bez rafı", "Alet rafı" },
            new[] { "Küçük bölme", "Orta bölme", "Geniş bölme" },
            new[] { "Nöbetçi hemşire", "Hekim", "Hasta yakını" }
        };
        private static readonly string[] ShelfGlyphs = { "water", "cloth", "tool" };
        private static readonly float[] BaySize = { .56f, .78f, 1f };
        private static readonly string[] Pleas =
        {
            "“Ateşi çıktı, dudakları kurudu.”", "“Yara açıldı, yeniden sarılacak.”", "“Gece ayazı bastı, hasta titriyor.”"
        };
        private const float Pad = 58f;

        private readonly BoardMotion motion;
        private readonly int task;
        private readonly int[] plan;
        private readonly RectTransform card;
        private readonly Image held;
        private readonly Text heldName, tally, status;
        private readonly Image[] waiting = new Image[5];
        private readonly RectTransform[] slots = new RectTransform[3];
        private readonly Image[] edges = new Image[3], ticks = new Image[3];
        private readonly Image[][] pads = new Image[3][];
        private readonly int[] room = new int[3], filled = new int[3];
        private readonly float heldSize;
        private int flashed = -1;
        private float flash;

        public BoardMotion Motion => motion;

        /// <param name="plan">For each piece in order, the place it belongs to.</param>
        /// <param name="choose">Called with the tapped place.</param>
        public SupplyBoard(RectTransform stage, int task, int[] plan, Action<int> choose)
        {
            this.task = task; this.plan = plan;
            var size = BoardArt.Measure(stage);
            float w = size.x, h = size.y;
            var root = MuseumKit.Box(stage, "Supply board", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            motion = root.gameObject.AddComponent<BoardMotion>();
            motion.Frame = Frame;
            for (int k = 0; k < plan.Length; k++) room[plan[k]]++;

            // The hand: the piece to place now, what is still waiting behind it, and the running count.
            float tray = Mathf.Clamp(w * .27f, 196f, 250f);
            float cardHeight = Mathf.Min(118f, h * .48f), cardBottom = h - 24f - cardHeight;
            BoardArt.Caption(root, "ELİNDEKİ", new Vector2(tray * .5f, h - 9f), new Vector2(tray, 18f), 12, MuseumKit.Brass, TextAnchor.MiddleLeft, true);
            card = BoardArt.Area(root, "In hand", 0, cardBottom, tray, cardHeight);
            MuseumKit.Fill(card, BoardArt.Paper, 10f);
            heldSize = Mathf.Min(62f, cardHeight * .56f);
            held = BoardArt.Mark(card, "crate", new Vector2(tray * .5f, cardHeight * .6f), heldSize, BoardArt.Sepia);
            heldName = BoardArt.Caption(card, "", new Vector2(tray * .5f, 16f), new Vector2(tray - 16f, 22f), 16, BoardArt.Sepia, TextAnchor.MiddleCenter, true);
            for (int k = 0; k < waiting.Length; k++)
                waiting[k] = BoardArt.Mark(root, "crate", new Vector2(16f + k * 30f, cardBottom - 18f), 22f, BoardArt.Fade(MuseumKit.Parchment, .55f));
            tally = BoardArt.Caption(root, "", new Vector2(tray * .5f, cardBottom - 44f), new Vector2(tray, 18f), 13, MuseumKit.Pale, TextAnchor.MiddleLeft, true);
            status = MuseumKit.Label(BoardArt.Area(root, "Status", 0, 0, tray, Mathf.Max(18f, cardBottom - 56f)), "", 13, MuseumKit.Pale, TextAnchor.UpperLeft);
            status.resizeTextForBestFit = true; status.resizeTextMinSize = 10; status.resizeTextMaxSize = 13;

            float first = tray + 12f, gap = 10f, slot = (w - first - gap * 2f) / 3f;
            for (int j = 0; j < 3; j++)
            {
                int index = j;
                var button = MuseumKit.Tap(root, "Place " + Places[task][j], null, Vector2.zero, new Vector2(.5f, .5f),
                    new Vector2(first + j * (slot + gap) + slot * .5f, h * .5f), new Vector2(slot, h), () => choose(index));
                slots[j] = (RectTransform)button.transform;
                float below = h - 40f;
                if (task == 0)
                {
                    BoardArt.Mark(slots[j], ShelfGlyphs[j], new Vector2(24f, h - 21f), 22f, MuseumKit.Brass);
                    BoardArt.Caption(slots[j], Places[task][j], new Vector2(slot * .5f + 16f, h - 21f), new Vector2(slot - 52f, 20f), 15, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);
                    float shelf = below * .5f;
                    BoardArt.Block(slots[j], "Shelf", 12f, shelf - Pad * .5f - 9f, slot - 24f, 5f, BoardArt.Fade(MuseumKit.Brass, .6f));
                    pads[j] = new Image[room[j]];
                    float spread = Mathf.Min(Pad + 10f, (slot - 28f) / Mathf.Max(1, room[j]));
                    for (int p = 0; p < room[j]; p++)
                        pads[j][p] = Hollow(slots[j], new Vector2(slot * .5f + (p - (room[j] - 1) * .5f) * spread, shelf), Mathf.Min(Pad, spread - 6f));
                }
                else if (task == 1)
                {
                    BoardArt.Caption(slots[j], Places[task][j], new Vector2(slot * .5f, h - 21f), new Vector2(slot - 16f, 20f), 15, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
                    float bay = BaySize[j] * Mathf.Min(slot - 36f, below - 30f);
                    pads[j] = new[] { Hollow(slots[j], new Vector2(slot * .5f, 16f + bay * .5f), bay) };
                }
                else
                {
                    BoardArt.Caption(slots[j], Places[task][j], new Vector2(slot * .5f, h - 21f), new Vector2(slot - 16f, 20f), 15, MuseumKit.Brass, TextAnchor.MiddleCenter, true);
                    var plea = MuseumKit.Label(BoardArt.Area(slots[j], "Request", 12f, Pad + 26f, slot - 24f, Mathf.Max(30f, below - Pad - 30f)),
                        Pleas[j], 14, MuseumKit.Parchment, TextAnchor.MiddleCenter);
                    plea.fontStyle = FontStyle.Italic;
                    plea.resizeTextForBestFit = true; plea.resizeTextMinSize = 10; plea.resizeTextMaxSize = 14;
                    pads[j] = new[] { Hollow(slots[j], new Vector2(slot * .5f, 14f + Pad * .5f), Pad) };
                }
                edges[j] = MuseumKit.Outline(slots[j], Color.clear, 14f, 2.5f);
                ticks[j] = MuseumKit.Icon(slots[j], "check", 20f, MuseumKit.Success);
                // Below the name line, so a long name is never covered when the place fills.
                ticks[j].rectTransform.anchoredPosition = new Vector2(slot * .5f - 18f, h * .5f - 46f);
                ticks[j].gameObject.SetActive(false);
            }
            MuseumKit.Appear(root);
        }

        /// <summary>An empty place for one piece. The returned image is the piece itself, hidden until it is placed.</summary>
        private static Image Hollow(Transform parent, Vector2 centre, float side)
        {
            var pad = BoardArt.At(parent, "Empty place", centre, new Vector2(side, side));
            MuseumKit.Fill(pad, BoardArt.Hollow, 8f);
            MuseumKit.Outline(pad, BoardArt.Fade(MuseumKit.Pale, .32f), 8f, 1.5f);
            var piece = BoardArt.Mark(pad, "crate", new Vector2(side, side) * .5f, side * .78f, MuseumKit.Parchment);
            piece.gameObject.SetActive(false);
            return piece;
        }

        /// <summary>
        /// Redraws from the placements so far. helped marks a task that took help, which is shown
        /// apart from the mistakes; placed=true pops the piece that has just landed.
        /// </summary>
        public void Show(IReadOnlyList<int> delivery, int mistakes, bool helped, bool placed)
        {
            int done = Mathf.Min(delivery.Count, plan.Length), total = plan.Length;
            for (int j = 0; j < 3; j++)
            {
                filled[j] = 0;
                for (int p = 0; p < pads[j].Length; p++) pads[j][p].gameObject.SetActive(false);
            }
            for (int k = 0; k < done; k++)
            {
                int place = delivery[k];
                if (place < 0 || place > 2 || filled[place] >= pads[place].Length) continue;
                var piece = pads[place][filled[place]++];
                piece.sprite = BoardArt.Glyph(LoadGlyphs[task][k]);
                piece.gameObject.SetActive(true);
                if (placed && k == done - 1) MuseumKit.Pulse((RectTransform)piece.transform.parent);
            }
            for (int j = 0; j < 3; j++)
            {
                bool complete = filled[j] >= room[j];
                ticks[j].gameObject.SetActive(complete);
                if (flashed != j) edges[j].color = complete ? BoardArt.Fade(MuseumKit.Success, .9f) : Color.clear;
            }
            bool more = done < total;
            held.gameObject.SetActive(more);
            if (more)
            {
                held.sprite = BoardArt.Glyph(LoadGlyphs[task][done]);
                float side = heldSize * LoadScale[task][done];
                held.rectTransform.sizeDelta = new Vector2(side, side);
                heldName.text = Loads[task][done];
                if (placed) MuseumKit.Pulse(card);
            }
            else heldName.text = "Hepsi yerinde";
            for (int k = 0; k < waiting.Length; k++)
            {
                int item = done + 1 + k;
                waiting[k].gameObject.SetActive(item < total);
                if (item < total) waiting[k].sprite = BoardArt.Glyph(LoadGlyphs[task][item]);
            }
            // Once help is taken the bonus is settled, so the line says that instead of a mistake count; it must stay one short line.
            tally.text = helped ? $"Yerleşen {done}/{total}   ·   Yardımla" : mistakes > 0 ? $"Yerleşen {done}/{total}   ·   Hata {mistakes}" : $"Yerleşen {done}/{total}";
            tally.color = helped ? MuseumKit.Brass : mistakes > 0 ? MuseumKit.Danger : MuseumKit.Pale;
        }

        public void Say(string text, Color tone) { status.text = text; status.color = tone; }

        /// <summary>The piece does not belong there: the place shakes and flashes red.</summary>
        public void Wrong(int place)
        {
            if (flashed >= 0 && flashed != place) Settle(flashed);
            flashed = place; flash = .7f;
            edges[place].color = MuseumKit.Danger;
            MuseumKit.Shake(slots[place]);
        }

        private void Settle(int place) =>
            edges[place].color = filled[place] >= room[place] ? BoardArt.Fade(MuseumKit.Success, .9f) : Color.clear;

        private void Frame(float seconds)
        {
            if (flashed < 0) return;
            flash -= seconds;
            if (flash > 0) return;
            Settle(flashed);
            flashed = -1;
        }
    }
}
