using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Panels: the centred sheet, the title-screen composition and the docked exhibit card.
    /// All three share one layout: a header, a body that scrolls when it is long, and a
    /// footer that callers fill with Action, WideAction, Control, Directory, SetChoices and
    /// Stage. Every position is computed here from fixed sizes, so a rect handed out by
    /// <see cref="Stage"/> has its final size at once and nothing can overlap.
    /// </summary>
    internal sealed partial class MuseumUI
    {
        private const int KindSheet = 0, KindHero = 1, KindCard = 2;
        private const float RowHeight = 56f, Gap = 10f, ReadoutHeight = 38f, SheetWidth = 780f, BoardWidth = 944f;
        private static readonly Color BodyInk = new(.86f, .85f, .78f, 1f);
        private static readonly Color Dark = new(.012f, .022f, .02f, 1f);

        /// <summary>Everything the layout needs to remember about the open panel.</summary>
        private sealed class Sheet
        {
            public int kind;
            public string title;
            public RectTransform page, column, bodyView, stage, readout, more, thumb;
            public ScrollRect scroll;
            public float columnWidth, headerHeight, bodyHeight, photoHeight, maxHeight, pad, viewHeight;
            public int perRow, choiceColumns;
            public bool interactive, scrolls;
            public readonly List<RectTransform> wide = new(), actions = new(), controls = new(), choices = new();
            public readonly List<int> wideRow = new(), controlColumn = new();
        }

        private RectTransform blocker, sheetHost, tallHost;
        private CanvasGroup dimGroup, heroGroup;
        private Sheet sheet;
        private Action onClose;
        private bool menuOn;
        private int shownKind = -1;

        // ------------------------------------------------------------------ opening and closing

        /// <summary>
        /// Opens a panel, replacing any that is open. hero=true gives the title-screen
        /// composition over the live scene. A non-null <paramref name="close"/> adds a close
        /// button and runs after the panel is dismissed through it.
        /// </summary>
        public void Panel(string kicker, string title, string body, Texture2D photo = null, Action close = null, bool hero = false) =>
            Open(hero ? KindHero : KindSheet, kicker, title, body, photo, close);

        /// <summary>Compact exhibit card docked at the side: the hall stays visible behind it.</summary>
        public void Card(string kicker, string title, string body, Texture2D photo, Action close) =>
            Open(KindCard, kicker, title, body, photo, close);

        /// <summary>Closes the open panel and then runs its close callback.</summary>
        public void Close()
        {
            var action = onClose;
            Dismiss();
            action?.Invoke();
        }

        /// <summary>Closes the open panel without running its close callback.</summary>
        public void Dismiss()
        {
            if (sheet == null) return;
            Discard(true);
            onClose = null;
            blocker.gameObject.SetActive(false);
            ResetTouch();
            RefreshHud();
        }

        private void Open(int kind, string kicker, string title, string body, Texture2D photo, Action close)
        {
            // A puzzle redraws its panel on every move. The same view coming back must not replay
            // its entrance or lose the reader's place in the text.
            bool sameView = sheet != null && sheet.kind == kind && sheet.title == (title ?? "");
            float readingAt = sameView && sheet.scrolls ? sheet.scroll.verticalNormalizedPosition : 1f;
            if (sheet != null) Discard(false);
            ResetTouch();
            onClose = close;
            sheet = new Sheet { kind = kind, title = title ?? "" };
            if (kind == KindHero) BuildHero(kicker, title, body, photo);
            else if (kind == KindCard) BuildCard(kicker, title, body, photo);
            else BuildSheet(kicker, title, body, photo, close != null);
            LayoutSheet();
            if (readingAt < .999f && sheet.scrolls) sheet.scroll.verticalNormalizedPosition = readingAt;
            blocker.gameObject.SetActive(true);
            if (kind != KindCard && !menuOn) { menuOn = true; MuseumSound.Menu(true); }
            if (!sameView)
            {
                if (kind == KindCard)
                {
                    var group = MuseumKit.Group(sheet.page);
                    group.alpha = 0f;
                    MuseumMotion.Alpha(group, 1f, .2f);
                    MuseumMotion.Slide(sheet.page, new Vector2(40f, 0f), new Vector2(-16f, 0f), .3f);
                }
                else MuseumKit.Appear(sheet.page, .2f);
            }
            RefreshHud();
        }

        /// <summary>Removes the open panel's objects. With fade, the old page dissolves while whatever follows it appears.</summary>
        private void Discard(bool fade)
        {
            var page = sheet.page;
            sheet = null;
            if (!fade || !page.gameObject.activeInHierarchy)
            {
                page.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(page.gameObject);
                return;
            }
            var group = MuseumKit.Group(page);
            group.blocksRaycasts = group.interactable = false;
            var leaving = page.gameObject;
            MuseumMotion.Alpha(group, 0f, .12f, false, () => UnityEngine.Object.Destroy(leaving));
        }

        private void TickPanels()
        {
            // The dimmer and the sound bed follow the panel state once per frame, so closing one
            // panel and opening another in the same frame neither flickers nor ducks twice.
            int want = sheet == null ? -1 : sheet.kind;
            if (want != shownKind)
            {
                shownKind = want;
                FadeLayer(dimGroup, want == KindSheet);
                FadeLayer(heroGroup, want == KindHero);
            }
            // Checked on its own: a panel opened and closed again within one frame never shows here, but it did duck the sound.
            bool menu = want == KindSheet || want == KindHero;
            if (menu != menuOn) { menuOn = menu; MuseumSound.Menu(menu); }
            if (sheet == null || !sheet.scrolls) return;
            float at = Mathf.Clamp01(sheet.scroll.verticalNormalizedPosition);
            Show(sheet.more, at > .03f);
            float travel = sheet.viewHeight - sheet.thumb.sizeDelta.y;
            float y = -(1f - at) * travel;
            if (!Mathf.Approximately(sheet.thumb.anchoredPosition.y, y)) sheet.thumb.anchoredPosition = new Vector2(0f, y);
        }

        private static void FadeLayer(CanvasGroup group, bool on)
        {
            if (on) { group.gameObject.SetActive(true); MuseumMotion.Alpha(group, 1f, .22f); }
            else if (group.gameObject.activeSelf) MuseumMotion.Alpha(group, 0f, .18f, true);
        }

        private void OnBlockerTap()
        {
            // Only the exhibit card closes on an outside tap; sheets ask for a deliberate choice.
            if (sheet != null && sheet.kind == KindCard) { MuseumSound.Play(Cue.Tap); Close(); }
        }

        // ------------------------------------------------------------------ footer content

        /// <summary>Standard button; three to a row (two on a card), rows fill from the top.</summary>
        public void Action(string label, Action click, bool strong = false)
        {
            if (sheet == null) return;
            sheet.actions.Add(FooterButton(label, click, strong));
            LayoutSheet();
        }

        /// <summary>Full-width button stacked above the standard ones; lower row numbers sit higher.</summary>
        public void WideAction(string label, Action click, int row, bool strong = false)
        {
            if (sheet == null) return;
            int at = 0;
            while (at < sheet.wideRow.Count && sheet.wideRow[at] <= row) at++;
            sheet.wide.Insert(at, FooterButton(label, click, strong));
            sheet.wideRow.Insert(at, row);
            LayoutSheet();
        }

        /// <summary>Button in the bottom control row, placed by column.</summary>
        public void Control(string label, Action click, int column, bool strong = false)
        {
            if (sheet == null) return;
            sheet.controls.Add(FooterButton(label, click, strong));
            sheet.controlColumn.Add(Mathf.Max(0, column));
            sheet.interactive = true;
            LayoutSheet();
        }

        /// <summary>Grid of destinations, four to a row.</summary>
        public void Directory(string[] labels, Action<int> selected)
        {
            if (sheet == null || labels == null) return;
            sheet.choiceColumns = sheet.kind == KindCard ? 2 : 4;
            AddChoices(labels, labels.Length, selected);
            LayoutSheet();
        }

        /// <summary>Up to eight answer buttons, with an optional read-out of what has been chosen so far.</summary>
        public void SetChoices(string[] labels, Action<int> selected, string selection = null)
        {
            if (sheet == null || labels == null) return;
            int count = Mathf.Min(8, labels.Length);
            sheet.choiceColumns = Mathf.Clamp(count, 1, sheet.kind == KindCard ? 2 : 4);
            AddChoices(labels, count, selected);
            if (!string.IsNullOrWhiteSpace(selection))
            {
                sheet.readout = MuseumKit.Place(sheet.column, "Read-out", Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(sheet.columnWidth, ReadoutHeight));
                MuseumKit.Fill(sheet.readout, MuseumKit.Night, 10f);
                MuseumKit.Outline(sheet.readout, MuseumKit.Line, 10f, 1f);
                var text = MuseumKit.Write(MuseumKit.Box(sheet.readout, "Text", Vector2.zero, Vector2.one, new Vector2(14, 2), new Vector2(-14, -2)),
                    selection, MuseumKit.Type.Button, MuseumKit.Brass, TextAnchor.MiddleLeft, true);
                MuseumKit.Fit(text, 11);
            }
            LayoutSheet();
        }

        /// <summary>
        /// After Panel(): an empty area inside the page, below the body text, reserved for a custom
        /// widget (puzzle board, portrait). Spans the text column; height in reference pixels.
        /// </summary>
        public RectTransform Stage(float height)
        {
            if (sheet == null) Open(KindSheet, null, null, null, null, null);
            var s = sheet;
            if (s.kind == KindSheet && s.photoHeight <= 0f)
            {
                // A board wants elbow room: a sheet that hosts one widens to the screen.
                float wide = Mathf.Max(s.page.sizeDelta.x, Mathf.Min(safeRect.width - 48f, BoardWidth));
                s.page.sizeDelta = new Vector2(wide, s.page.sizeDelta.y);
                s.columnWidth = wide - s.pad * 2f;
            }
            float tallest = Mathf.Max(40f, s.maxHeight - s.headerHeight - s.pad - 8f);
            var size = new Vector2(s.columnWidth, Mathf.Clamp(height, 0f, tallest));
            if (s.stage) s.stage.sizeDelta = size;
            else s.stage = MuseumKit.Place(s.column, "Stage", Vector2.zero, Vector2.zero, Vector2.zero, size);
            s.interactive = true;
            LayoutSheet();
            return s.stage;
        }

        private void AddChoices(string[] labels, int count, Action<int> selected)
        {
            for (int i = 0; i < count; i++)
            {
                int index = i;
                sheet.choices.Add(FooterButton(labels[i], () => selected?.Invoke(index), false));
            }
            sheet.interactive = true;
        }

        private RectTransform FooterButton(string label, Action click, bool strong) =>
            (RectTransform)MuseumKit.Tap(sheet.column, "Button " + label, string.IsNullOrEmpty(label) ? " " : label, Vector2.zero, Vector2.zero,
                Vector2.zero, new Vector2(160f, RowHeight), click, strong).transform;

        // ------------------------------------------------------------------ layout

        /// <summary>
        /// Positions the footer from the bottom up, then gives the body whatever height is left.
        /// Sheets and cards grow with their content up to the screen; when there is more text
        /// than room, the body scrolls.
        /// </summary>
        private void LayoutSheet()
        {
            var s = sheet;
            if (s == null) return;
            float width = s.columnWidth, row = RowHeight;
            int controlColumns = s.perRow;
            for (int i = 0; i < s.controlColumn.Count; i++) controlColumns = Mathf.Max(controlColumns, s.controlColumn[i] + 1);
            int actionRows = (s.actions.Count + s.perRow - 1) / s.perRow;
            int choiceColumns = Mathf.Max(1, s.choiceColumns);
            int choiceRows = (s.choices.Count + choiceColumns - 1) / choiceColumns;
            int rows = (s.controls.Count > 0 ? 1 : 0) + actionRows + s.wide.Count + choiceRows;
            float bottom = s.kind == KindHero ? 0f : s.pad - 6f;
            float fixedBlocks = (s.readout ? ReadoutHeight + Gap : 0f) + (s.stage ? s.stage.sizeDelta.y + Gap : 0f);
            // Many rows on a short screen: buttons give up a little height before anything is pushed off the page.
            if (rows > 0)
                row = Mathf.Clamp((s.maxHeight - s.headerHeight - bottom - fixedBlocks - (s.bodyHeight > 0f ? 48f : 0f)) / rows - Gap, 44f, RowHeight);

            float y = bottom;
            if (s.controls.Count > 0)
            {
                float each = Mathf.Min((width - (controlColumns - 1) * Gap) / controlColumns, 240f);
                for (int i = 0; i < s.controls.Count; i++) Put(s.controls[i], s.controlColumn[i] * (each + Gap), y, each, row);
                y += row + Gap;
            }
            if (s.actions.Count > 0)
            {
                int columns = Mathf.Min(s.perRow, s.actions.Count);
                float each = Mathf.Min((width - (columns - 1) * Gap) / columns, 300f);
                for (int i = 0; i < s.actions.Count; i++)
                    Put(s.actions[i], i % s.perRow * (each + Gap), y + (actionRows - 1 - i / s.perRow) * (row + Gap), each, row);
                y += actionRows * (row + Gap);
            }
            if (s.wide.Count > 0)
            {
                float each = Mathf.Min(width, s.kind == KindHero ? 400f : 440f);
                for (int i = 0; i < s.wide.Count; i++) Put(s.wide[i], 0f, y + (s.wide.Count - 1 - i) * (row + Gap), each, row);
                y += s.wide.Count * (row + Gap);
            }
            if (s.readout) { Put(s.readout, 0f, y, width, ReadoutHeight); y += ReadoutHeight + Gap; }
            if (s.choices.Count > 0)
            {
                float each = (width - (choiceColumns - 1) * Gap) / choiceColumns;
                for (int i = 0; i < s.choices.Count; i++)
                    Put(s.choices[i], i % choiceColumns * (each + Gap), y + (choiceRows - 1 - i / choiceColumns) * (row + Gap), each, row);
                y += choiceRows * (row + Gap);
            }
            if (s.stage) { s.stage.anchoredPosition = new Vector2(0f, y); y += s.stage.sizeDelta.y + Gap; }

            bool footer = y > bottom + .5f;
            float footerTop = footer ? y - Gap : (s.kind == KindHero ? 0f : s.pad);
            float between = footer && s.bodyHeight > 0f ? (s.kind == KindHero ? 26f : 14f) : 0f;
            // Panels that are redrawn while they are used keep room for three lines of text, so a
            // message growing by a line does not move the buttons under the finger.
            float bodyWanted = s.interactive && s.bodyHeight > 0f ? Mathf.Max(s.bodyHeight, 70f) : s.bodyHeight;
            float natural = s.headerHeight + bodyWanted + between + footerTop;
            if (s.photoHeight > 0f && s.kind == KindSheet) natural = Mathf.Max(natural, s.photoHeight + s.pad * 2f);
            float height = Mathf.Min(Mathf.Ceil(natural / 8f) * 8f, s.maxHeight);

            if (s.kind != KindHero)
            {
                s.page.sizeDelta = new Vector2(s.page.sizeDelta.x, height);
                // A page keeps the width it was built with. If the screen has since become narrower
                // (a resized window, a turned device), it shrinks as a whole rather than run off the edge.
                float fit = Mathf.Min(1f, (safeRect.width - 16f) / Mathf.Max(1f, s.page.sizeDelta.x));
                s.page.localScale = new Vector3(fit, fit, 1f);
            }
            s.column.sizeDelta = new Vector2(width, height);
            s.viewHeight = Mathf.Max(0f, height - s.headerHeight - footerTop - between);
            s.bodyView.sizeDelta = new Vector2(width, s.viewHeight);
            s.scrolls = s.bodyHeight > s.viewHeight + 1f;
            s.scroll.vertical = s.scrolls;
            Show(s.more, s.scrolls);
            Show(s.thumb.parent, s.scrolls);
            if (s.scrolls)
            {
                float length = Mathf.Max(24f, s.viewHeight * s.viewHeight / s.bodyHeight);
                s.thumb.sizeDelta = new Vector2(4f, Mathf.Min(length, s.viewHeight));
            }
        }

        private static void Put(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        // ------------------------------------------------------------------ the three compositions

        private void BuildSheet(string kicker, string title, string body, Texture2D photo, bool closable)
        {
            var s = sheet;
            s.pad = 32f; s.perRow = 3; s.choiceColumns = 4;
            // Sheets may use the strip beside the home indicator: nothing interactive reaches that low.
            s.maxHeight = Mathf.Min(screen.y - 20f, 500f);
            float width = Mathf.Min(safeRect.width - 48f, photo ? 1010f : SheetWidth);
            float photoWidth = photo ? Mathf.Min(380f, width * .4f) : 0f;
            s.columnWidth = width - s.pad * 2f - (photo ? photoWidth + 30f : 0f);

            s.page = MuseumKit.Place(tallHost, "Panel", new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(width, s.maxHeight));
            MuseumKit.Fill(s.page, MuseumKit.Ink, 22f, true);
            MuseumKit.Outline(s.page, MuseumKit.Line, 22f, 1f);
            MuseumKit.Shadow(s.page, 22f, 34f, 12f, .6f);
            s.column = MuseumKit.Place(s.page, "Column", Vector2.zero, Vector2.zero, new Vector2(s.pad, 0f), new Vector2(s.columnWidth, s.maxHeight));
            s.headerHeight = Header(kicker, title, s.pad - 8f, MuseumKit.Type.Title, closable && !photo ? 54f : 0f, false);
            Body(body, MuseumKit.Type.Body, Mathf.Min(s.columnWidth - 16f, 700f), BodyInk, true);
            if (photo)
            {
                float aspect = Mathf.Clamp((float)photo.width / photo.height, .85f, 1.6f);
                s.photoHeight = Mathf.Min(photoWidth / aspect, s.maxHeight - s.pad * 2f);
                Photo(s.page, photo, new Vector2(1f, .5f), new Vector2(1f, .5f), new Vector2(-s.pad, 0f), new Vector2(photoWidth, s.photoHeight), 14f);
            }
            if (closable) CloseButton(s.page, new Vector2(-14f, -14f), photo);
        }

        /// <summary>
        /// Title screen: no box. The scene stays alive behind a scrim that darkens only the left,
        /// where the lock-up and the menu sit; the illustration becomes a tilted print on the right.
        /// </summary>
        private void BuildHero(string kicker, string title, string body, Texture2D photo)
        {
            var s = sheet;
            s.pad = 0f; s.perRow = 3; s.choiceColumns = 3;
            s.maxHeight = safeRect.height - 44f;
            s.columnWidth = Mathf.Clamp(safeRect.width * .47f, 420f, 530f);
            s.page = Full(sheetHost, "Title screen");
            s.column = MuseumKit.Place(s.page, "Lock-up", new Vector2(0f, .5f), new Vector2(0f, .5f), new Vector2(54f, 0f), new Vector2(s.columnWidth, 300f));
            s.headerHeight = Header(kicker, title, 0f, MuseumKit.Type.Hero, 0f, true);
            Body(body, MuseumKit.Type.Lead, Mathf.Min(s.columnWidth - 16f, 450f), new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .9f), false);
            if (!photo || safeRect.width < 900f) return;

            float printWidth = Mathf.Clamp(safeRect.width * .27f, 250f, 330f);
            float printHeight = printWidth / Mathf.Clamp((float)photo.width / photo.height, .9f, 1.6f);
            var print = MuseumKit.Place(s.page, "Print", new Vector2(1f, .5f), new Vector2(.5f, .5f),
                new Vector2(-(printWidth * .5f + 92f), -4f), new Vector2(printWidth + 20f, printHeight + 20f));
            MuseumKit.Fill(print, new Color(.93f, .9f, .82f, 1f), 4f);
            MuseumKit.Shadow(print, 4f, 30f, 12f, .62f);
            Photo(print, photo, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(printWidth, printHeight), 2f);
            print.localRotation = Quaternion.Euler(0f, 0f, -3.5f);
        }

        private void BuildCard(string kicker, string title, string body, Texture2D photo)
        {
            var s = sheet;
            s.pad = 24f; s.perRow = 2; s.choiceColumns = 2;
            s.maxHeight = Mathf.Min(safeRect.height - 28f, 500f);
            float width = Mathf.Min(404f, safeRect.width * .46f);
            s.columnWidth = width - s.pad * 2f;
            s.page = MuseumKit.Place(sheetHost, "Exhibit card", new Vector2(1f, .5f), new Vector2(1f, .5f), new Vector2(-16f, 0f), new Vector2(width, s.maxHeight));
            MuseumKit.Fill(s.page, MuseumKit.Ink, 22f, true);
            MuseumKit.Outline(s.page, MuseumKit.Line, 22f, 1f);
            MuseumKit.Shadow(s.page, 22f, 30f, 10f, .58f);
            s.column = MuseumKit.Place(s.page, "Column", Vector2.zero, Vector2.zero, new Vector2(s.pad, 0f), new Vector2(s.columnWidth, s.maxHeight));
            float top = s.pad - 2f;
            if (photo)
            {
                float pictureHeight = Mathf.Min(176f, s.maxHeight * .36f);
                Photo(s.page, photo, new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -12f), new Vector2(width - 24f, pictureHeight), 14f);
                top = 12f + pictureHeight + 18f;
            }
            s.headerHeight = Header(kicker, title, top, MuseumKit.Type.Heading + 3, photo ? 0f : 50f, false);
            Body(body, MuseumKit.Type.Button, s.columnWidth - 14f, BodyInk, true);
            CloseButton(s.page, new Vector2(-12f, -12f), photo);
        }

        // ------------------------------------------------------------------ shared parts

        /// <summary>Kicker, title and rule at the top of the column. Returns the distance from the column top to where the body starts.</summary>
        private float Header(string kicker, string title, float top, int size, float keepClear, bool hero)
        {
            var s = sheet;
            float width = s.columnWidth - keepClear;
            var topLeft = new Vector2(0f, 1f);
            if (!string.IsNullOrWhiteSpace(kicker))
            {
                float inset = hero ? 48f : 0f;
                if (hero) MuseumKit.Fill(MuseumKit.Place(s.column, "Kicker rule", topLeft, new Vector2(0f, .5f), new Vector2(0f, -top - 8f), new Vector2(36f, 2f)), MuseumKit.Brass, 0f);
                var label = MuseumKit.Kicker(MuseumKit.Place(s.column, "Kicker", topLeft, topLeft, new Vector2(inset, -top), new Vector2(width - inset, 16f)),
                    Tidy(kicker), MuseumKit.Brass, TextAnchor.MiddleLeft, hero ? MuseumKit.Type.Caption : MuseumKit.Type.Kicker);
                if (hero) MuseumKit.Legible(label);
                top += hero ? 30f : 22f;
            }
            if (!string.IsNullOrWhiteSpace(title))
            {
                var rect = MuseumKit.Place(s.column, "Title", topLeft, topLeft, new Vector2(0f, -top), new Vector2(width, size * 1.4f));
                var text = MuseumKit.Write(rect, title, size, MuseumKit.Parchment, TextAnchor.UpperLeft, false, true);
                // A title too long for one line steps down a size and takes two.
                bool wraps = text.preferredWidth > width;
                if (wraps) text.fontSize = Mathf.RoundToInt(size * .84f);
                float line = text.fontSize * 1.3f;
                float height = wraps ? Mathf.Min(text.preferredHeight + 2f, line * 2f + 2f) : line;
                rect.sizeDelta = new Vector2(width, height);
                MuseumKit.Fit(text, Mathf.RoundToInt(size * .6f));
                if (hero) MuseumKit.Legible(text);
                top += height + (hero ? 16f : 8f);
            }
            if (hero)
            {
                MuseumKit.Ornament(s.column, topLeft, topLeft, new Vector2(0f, -top), 230f, MuseumKit.Brass);
                return top + 16f + 20f;
            }
            MuseumKit.Fill(MuseumKit.Place(s.column, "Rule", topLeft, topLeft, new Vector2(0f, -top), new Vector2(46f, 2f)), MuseumKit.Brass, 0f);
            return top + 2f + 14f;
        }

        /// <summary>The body text in a scroll view with a slim position bar and a fade where more text waits below.</summary>
        private void Body(string body, int size, float textWidth, Color color, bool onSurface)
        {
            var s = sheet;
            var topLeft = new Vector2(0f, 1f);
            s.bodyView = MuseumKit.Place(s.column, "Body", topLeft, topLeft, new Vector2(0f, -s.headerHeight), new Vector2(s.columnWidth, 10f));
            Picture(s.bodyView, null, Color.clear).raycastTarget = true;
            s.bodyView.gameObject.AddComponent<RectMask2D>();
            var content = MuseumKit.Place(s.bodyView, "Text", topLeft, topLeft, Vector2.zero, new Vector2(textWidth, 10f));
            var text = MuseumKit.Write(content, body, size, color, TextAnchor.UpperLeft);
            text.lineSpacing = 1.22f;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            if (!onSurface) MuseumKit.Legible(text);
            s.bodyHeight = string.IsNullOrWhiteSpace(body) ? 0f : Mathf.Ceil(text.preferredHeight) + 6f;
            content.sizeDelta = new Vector2(textWidth, s.bodyHeight);

            s.scroll = s.bodyView.gameObject.AddComponent<ScrollRect>();
            s.scroll.content = content; s.scroll.viewport = s.bodyView;
            s.scroll.horizontal = false; s.scroll.movementType = ScrollRect.MovementType.Clamped;
            s.scroll.scrollSensitivity = 30f; s.scroll.decelerationRate = .1f;

            s.more = MuseumKit.Box(s.bodyView, "More below", Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(-10f, 34f));
            var veil = Picture(s.more, MuseumSprites.Rise, onSurface ? new Color(MuseumKit.Ink.r, MuseumKit.Ink.g, MuseumKit.Ink.b, 1f) : new Color(0, 0, 0, .0f));
            veil.rectTransform.localScale = new Vector3(1f, -1f, 1f);
            var chevron = MuseumKit.Icon(s.more, "next", 16f, MuseumKit.Brass).rectTransform;
            chevron.localRotation = Quaternion.Euler(0f, 0f, 90f);
            chevron.anchoredPosition = new Vector2(0f, 6f);

            var track = MuseumKit.Box(s.bodyView, "Scroll bar", new Vector2(1f, 0f), Vector2.one, new Vector2(-4f, 0f), Vector2.zero);
            MuseumKit.Fill(track, new Color(1f, 1f, 1f, .06f), 2f);
            s.thumb = MuseumKit.Place(track, "Thumb", new Vector2(.5f, 1f), new Vector2(.5f, 1f), Vector2.zero, new Vector2(4f, 30f));
            MuseumKit.Fill(s.thumb, new Color(MuseumKit.Brass.r, MuseumKit.Brass.g, MuseumKit.Brass.b, .75f), 2f);
        }

        /// <summary>Rounded frame showing a picture cropped to fill it, never stretched.</summary>
        private static RectTransform Photo(Transform parent, Texture2D picture, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size, float radius)
        {
            var frame = MuseumKit.Place(parent, "Photo", anchor, pivot, position, size);
            MuseumKit.Fill(frame, Dark, radius);
            frame.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            var image = Full(frame, "Image").gameObject.AddComponent<RawImage>();
            image.texture = picture; image.raycastTarget = false; image.color = new Color(.98f, .95f, .9f, 1f);
            float frameAspect = size.x / Mathf.Max(1f, size.y), pictureAspect = (float)picture.width / Mathf.Max(1, picture.height);
            if (pictureAspect > frameAspect)
            {
                float shown = frameAspect / pictureAspect;
                image.uvRect = new Rect((1f - shown) * .5f, 0f, shown, 1f);
            }
            else
            {
                float shown = pictureAspect / frameAspect;
                image.uvRect = new Rect(0f, (1f - shown) * .5f, 1f, shown);
            }
            MuseumKit.Outline(frame, new Color(MuseumKit.Brass.r, MuseumKit.Brass.g, MuseumKit.Brass.b, .42f), radius, 1.5f);
            return frame;
        }

        private void CloseButton(Transform parent, Vector2 position, bool overPicture)
        {
            var button = MuseumKit.Tap(parent, "Close", null, Vector2.one, Vector2.one, position, new Vector2(48f, 48f), Close, false, "close");
            if (overPicture) button.image.color = MuseumKit.Night;
        }

        /// <summary>
        /// Kickers arrive with slashes, bullets and runs of spaces used as layout; one middle dot reads cleaner.
        /// A slash between two numbers ("05 / 24") is a count and stays a slash.
        /// </summary>
        private static string Tidy(string text)
        {
            var clean = new StringBuilder(text.Length);
            bool spaced = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '•' || c == '|') c = '·';
                else if (c == '/')
                {
                    int next = i + 1;
                    while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
                    bool count = clean.Length > 0 && char.IsDigit(clean[clean.Length - 1]) && next < text.Length && char.IsDigit(text[next]);
                    if (!count) c = '·';
                }
                if (char.IsWhiteSpace(c)) { spaced = clean.Length > 0; continue; }
                if (spaced) clean.Append(' ');
                spaced = false;
                clean.Append(c);
            }
            return clean.ToString();
        }

        private void BuildPanels()
        {
            var layer = Full(root, "Panels");
            // The dimmer covers the whole screen, notch included; only the page keeps to the safe area.
            var dim = Full(layer, "Dimmer");
            Picture(dim, null, new Color(Dark.r, Dark.g, Dark.b, .78f));
            dimGroup = MuseumKit.Group(dim);
            dimGroup.alpha = 0f; dimGroup.blocksRaycasts = false;
            dim.gameObject.SetActive(false);

            var hero = Full(layer, "Title scrim");
            heroGroup = MuseumKit.Group(hero);
            heroGroup.alpha = 0f; heroGroup.blocksRaycasts = false;
            Picture(Full(hero, "Dusk"), null, new Color(Dark.r, Dark.g, Dark.b, .26f));
            Picture(MuseumKit.Box(hero, "Left", Vector2.zero, new Vector2(.74f, 1f), Vector2.zero, Vector2.zero), MuseumSprites.Fall, new Color(Dark.r, Dark.g, Dark.b, .96f));
            var floor = MuseumKit.Box(hero, "Floor", Vector2.zero, new Vector2(1f, .3f), Vector2.zero, Vector2.zero);
            Picture(floor, MuseumSprites.Rise, new Color(Dark.r, Dark.g, Dark.b, .6f));
            floor.localScale = new Vector3(1f, -1f, 1f);
            hero.gameObject.SetActive(false);

            blocker = Full(layer, "Blocker");
            var catcher = Picture(blocker, null, Color.clear);
            catcher.raycastTarget = true;
            var button = blocker.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None; button.targetGraphic = catcher;
            var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
            button.onClick.AddListener(OnBlockerTap);
            blocker.gameObject.SetActive(false);

            sheetHost = Full(layer, "Panel area");
            tallHost = Full(layer, "Sheet area");
        }
    }
}
