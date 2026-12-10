using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// The custom areas of the notebook and settings panels, assembled from the interface kit
    /// inside the stage a panel reserves. Layout is proportional to the stage, so it follows
    /// whatever width the panel gives it.
    /// </summary>
    internal static class StoryViews
    {
        /// <summary>One settings tile: a name, the current value as text, and what a tap does.</summary>
        public readonly struct Setting
        {
            public readonly string Name;
            public readonly Func<string> Value;
            public readonly Action Change;
            public Setting(string name, Func<string> value, Action change) { Name = name; Value = value; Change = change; }
        }

        // The smallest comfortable touch target, in reference pixels.
        private const float TileHeight = 56f;
        private static readonly Color Sunken = new(.02f, .035f, .032f, .55f);
        private static readonly Color Faint = new(MuseumKit.Pale.r, MuseumKit.Pale.g, MuseumKit.Pale.b, .5f);
        private static readonly Color Unlit = new(MuseumKit.Pale.r, MuseumKit.Pale.g, MuseumKit.Pale.b, .2f);

        /// <summary>
        /// The three notebook sections side by side: witness notes, telegraph strips, museum cards.
        /// A strip passed as null is still locked and shows <paramref name="lockedStrip"/> instead.
        /// </summary>
        public static void Notebook(RectTransform stage, int heard, string[] notes, string firstStrip, string secondStrip,
            string lockedStrip, ExhibitLog cards)
        {
            var witness = Section(stage, "Witness notes", 0f, .38f, "TANIK NOTLARI");
            for (int i = 0; i < notes.Length; i++)
            {
                bool known = (heard & 1 << i) != 0;
                var row = MuseumKit.Box(witness, "Note " + i, new Vector2(0, 1 - (i + 1) / (float)notes.Length),
                    new Vector2(1, 1 - i / (float)notes.Length), new Vector2(0, 1), new Vector2(0, -1));
                Shrink(MuseumKit.Label(row, known ? notes[i] : "—   Henüz dinlenmedi", 14, known ? MuseumKit.Parchment : Faint), 10);
            }

            var strips = Section(stage, "Telegraph strips", .40f, .69f, "TELGRAF ŞERİTLERİ");
            Strip(strips, 0, "Birinci şerit", firstStrip, lockedStrip);
            Strip(strips, 1, "İkinci şerit", secondStrip, lockedStrip);

            var collection = Section(stage, "Museum cards", .71f, 1f, $"MÜZE KARTLARI   {cards.Count}/{ExhibitLog.Total}");
            // Rounded up: once the count becomes Quest.CardCount (27), a last short row still lies inside the grid.
            const int columns = 8, rows = (ExhibitLog.Total + columns - 1) / columns;
            var grid = MuseumKit.Box(collection, "Cards", new Vector2(0, .26f), Vector2.one, Vector2.zero, Vector2.zero);
            for (int i = 0; i < ExhibitLog.Total; i++)
            {
                int column = i % columns, line = i / columns;
                var pip = MuseumKit.Box(grid, "Card " + i, new Vector2(column / (float)columns, 1 - (line + 1) / (float)rows),
                    new Vector2((column + 1) / (float)columns, 1 - line / (float)rows), new Vector2(2, 2), new Vector2(-2, -2));
                MuseumKit.Fill(pip, cards.Has(i) ? MuseumKit.Brass : Unlit, 4f);
            }
            var caption = MuseumKit.Box(collection, "Caption", Vector2.zero, new Vector2(1, .24f), Vector2.zero, Vector2.zero);
            Shrink(MuseumKit.Label(caption, cards.Count >= ExhibitLog.Total ? "Bütün kartlar toplandı."
                : "İşaretli sergilere yaklaş, kartını aç.", 12, MuseumKit.Pale), 9);
        }

        /// <summary>
        /// A two-column grid of setting tiles. Tapping a tile applies the change and rewrites
        /// its value in place, so the panel never rebuilds while the player adjusts things.
        /// </summary>
        public static void Settings(RectTransform stage, Setting[] settings)
        {
            const float gap = 8f;
            float width = stage.rect.width > 120f ? stage.rect.width : 560f;
            float tileWidth = (width - gap) * .5f;
            for (int i = 0; i < settings.Length; i++)
            {
                var setting = settings[i];
                Text value = null;
                Button tile = null;
                tile = MuseumKit.Tap(stage, "Setting " + setting.Name, "", Vector2.up, Vector2.up,
                    new Vector2(i % 2 * (tileWidth + gap), -(i / 2) * (TileHeight + gap)), new Vector2(tileWidth, TileHeight), () =>
                    {
                        setting.Change();
                        value.text = setting.Value();
                        MuseumKit.Pulse((RectTransform)tile.transform);
                    });
                var name = MuseumKit.Box(tile.transform, "Name", Vector2.zero, new Vector2(.56f, 1), new Vector2(16, 0), Vector2.zero);
                Shrink(MuseumKit.Label(name, setting.Name, 15, MuseumKit.Parchment), 11);
                var state = MuseumKit.Box(tile.transform, "Value", new Vector2(.56f, 0), Vector2.one, Vector2.zero, new Vector2(-16, 0));
                value = Shrink(MuseumKit.Label(state, setting.Value(), 15, MuseumKit.Brass, TextAnchor.MiddleRight, true), 11);
            }
        }

        /// <summary>
        /// A centred row of three stars, <paramref name="earned"/> of them brass and the rest dim, inside a
        /// stage about 64 units high. Used by the level result and the credits.
        /// </summary>
        public static void Stars(RectTransform stage, int earned)
        {
            if (!stage) return;
            float height = stage.rect.height > 8f ? stage.rect.height : 64f;
            float size = Mathf.Clamp(height * .78f, 28f, 56f), pitch = size + 14f;
            var middle = new Vector2(.5f, .5f);
            for (int i = 0; i < 3; i++)
            {
                bool won = i < earned;
                var star = MuseumKit.Place(stage, "Star " + (i + 1), middle, middle, new Vector2((i - 1) * pitch, 0f), new Vector2(size, size));
                if (won)
                {
                    var glow = MuseumKit.Place(star, "Glow", middle, middle, Vector2.zero, new Vector2(size * 1.7f, size * 1.7f)).gameObject.AddComponent<Image>();
                    glow.sprite = MuseumSprites.Glow; glow.raycastTarget = false;
                    glow.color = new Color(MuseumKit.Brass.r, MuseumKit.Brass.g, MuseumKit.Brass.b, .22f);
                }
                MuseumKit.Icon(star, "star", size, won ? MuseumKit.Brass : Unlit);
            }
        }

        // ------------------------------------------------------------------ the notebook of the approved story

        /// <summary>The four pages of <see cref="Book"/>, in the order of StoryScript.NotebookHeads.</summary>
        public const int BookRoute = 0, BookQuestions = 1, BookSeen = 2, BookKept = 3;

        /// <summary>
        /// The notebook of the approved story inside a panel's stage: a head line (the objective and the
        /// device's museum cards as a count of Quest.CardCount), a row of four tabs with the headings
        /// StoryScript.NotebookHeads, and the page chosen. Every word comes from StoryScript; a state that
        /// has no words there (nothing yet, answered, open, closed) is drawn, not written.
        /// <paramref name="see"/> is called when a page shows a source that the rules count as read: the
        /// water note on "Gördüklerim" once the jug is held, the pouch's tag when its note is shown.
        /// <paramref name="turned"/> is told the page a tab was pressed for.
        /// </summary>
        public static void Book(RectTransform stage, Journey story, string objective, int cards, int page, Action<SourceId> see, Action<int> turned)
        {
            if (!stage || story == null) return;
            new BookView(stage, story, see, turned).Build(objective, cards, Mathf.Clamp(page, BookRoute, BookKept));
        }

        private sealed class BookView
        {
            // Every control of the notebook is at least this high; tabs and tiles are wider than that.
            private const float TabHeight = 56f, HeadHeight = 28f, TileHeight = 72f, TileWidth = 84f, MemberWidth = 64f, NoteHeight = 64f, Gap = 8f;
            // How far, in canvas units, a finger may travel on a tile and still be a tap (the look pad's own tap allows the same).
            private const float TapSlop = 14f;
            private static readonly string[] TabIcons = { "map", "talk", "eye", "pouch" };
            // The pictogram of each item by ItemId, as the blueprint fixes them; used while StoryScript.Items still names none.
            private static readonly string[] ItemIcons =
            {
                "ticket", "camera", "fountain", "bridge", "house", "pouch", "notebook", "telegraph", "telegraph", "water",
                "scissors", "tool", "cloth", "hint", "hint", "hint", "seal", "notebook", "map"
            };
            private static readonly Vector2 TopLeft = new(0f, 1f), Middle = new(.5f, .5f), Left = new(0f, .5f);

            private readonly RectTransform stage;
            private readonly Journey story;
            private readonly Action<SourceId> see;
            private readonly Action<int> turned;
            private readonly Button[] tabs = new Button[4];
            private readonly Text[] tabWords = new Text[4];
            private readonly Image[] tabIcons = new Image[4];
            private readonly System.Collections.Generic.List<(int item, GameObject ring)> tiles = new();
            private RectTransform holder;
            private float width, pageHeight;
            private Image noteIcon;
            private Text noteName, noteText;
            private Canvas canvas;              // the root canvas: its scale turns a finger's travel into canvas units
            private ScrollRect listScroll;      // the scrolling list of the page on show, if it has one

            public BookView(RectTransform stage, Journey story, Action<SourceId> see, Action<int> turned)
            { this.stage = stage; this.story = story; this.see = see; this.turned = turned; }

            public void Build(string objective, int cards, int page)
            {
                width = stage.rect.width > 240f ? stage.rect.width : 880f;
                float height = stage.rect.height > 160f ? stage.rect.height : 336f;
                canvas = stage.GetComponentInParent<Canvas>();
                if (canvas) canvas = canvas.rootCanvas;

                // Head: what to do next, and how many museum cards the device holds.
                var head = MuseumKit.Place(stage, "Head", TopLeft, TopLeft, Vector2.zero, new Vector2(width, HeadHeight));
                var compass = MuseumKit.Icon(head, "compass", 18f, MuseumKit.Brass).rectTransform;
                compass.anchorMin = compass.anchorMax = Left; compass.anchoredPosition = new Vector2(11f, 0f);
                Shrink(MuseumKit.Label(MuseumKit.Box(head, "Objective", Vector2.zero, Vector2.one, new Vector2(30f, 0f), new Vector2(-128f, 0f)),
                    objective, 15, MuseumKit.Parchment), 10);
                var count = MuseumKit.Place(head, "Cards", new Vector2(1f, .5f), new Vector2(1f, .5f), Vector2.zero, new Vector2(112f, 26f));
                MuseumKit.Fill(count, Sunken, 13f);
                var rosette = MuseumKit.Icon(count, "rosette", 15f, MuseumKit.Brass).rectTransform;
                rosette.anchorMin = rosette.anchorMax = Left; rosette.anchoredPosition = new Vector2(19f, 0f);
                MuseumKit.Label(MuseumKit.Box(count, "Count", Vector2.zero, Vector2.one, new Vector2(34f, 0f), new Vector2(-12f, 0f)),
                    cards + " / " + Quest.CardCount, 14, MuseumKit.Brass, TextAnchor.MiddleRight, true);

                // Tabs: one per page, the chosen one in brass.
                var heads = StoryScript.NotebookHeads;
                float tabWidth = (width - Gap * 3f) / 4f;
                for (int i = 0; i < tabs.Length; i++)
                {
                    int turnTo = i;
                    string icon = tabWidth >= 190f ? TabIcons[i] : null;
                    tabs[i] = MuseumKit.Tap(stage, "Tab " + (i + 1), i < heads.Length ? heads[i] : " ", TopLeft, TopLeft,
                        new Vector2(i * (tabWidth + Gap), -(HeadHeight + Gap)), new Vector2(tabWidth, TabHeight), () => Turn(turnTo, true), false, icon);
                    tabWords[i] = tabs[i].GetComponentInChildren<Text>();
                    var mark = icon != null ? tabs[i].transform.Find("Icon " + icon) : null;
                    tabIcons[i] = mark ? mark.GetComponent<Image>() : null;
                }

                float top = HeadHeight + Gap + TabHeight + Gap + 2f;
                pageHeight = height - top;
                holder = MuseumKit.Place(stage, "Page", TopLeft, TopLeft, new Vector2(0f, -top), new Vector2(width, pageHeight));
                Turn(page, false);
            }

            private void Turn(int page, bool byHand)
            {
                for (int i = 0; i < tabs.Length; i++)
                {
                    bool chosen = i == page;
                    tabs[i].image.color = chosen ? MuseumKit.Brass : MuseumKit.Raised;
                    var ink = chosen ? MuseumKit.BrassInk : MuseumKit.Parchment;
                    if (tabWords[i]) tabWords[i].color = ink;
                    if (tabIcons[i]) tabIcons[i].color = ink;
                }
                for (int i = holder.childCount - 1; i >= 0; i--) Remove(holder.GetChild(i).gameObject);
                tiles.Clear();
                noteIcon = null; noteName = noteText = null;
                listScroll = null;
                var body = MuseumKit.Place(holder, "Body", TopLeft, TopLeft, Vector2.zero, new Vector2(width, pageHeight));
                switch (page)
                {
                    case BookRoute: Route(body); break;
                    case BookQuestions: Questions(body); break;
                    case BookSeen: Seen(body); break;
                    default: Kept(body); break;
                }
                if (byHand) turned?.Invoke(page);
            }

            // ---- page 1: the grandfather's route, once the page from the film is held

            private void Route(RectTransform body)
            {
                bool held = Quest.Has(story, ItemId.RoutePage);
                var notes = StoryScript.RouteNotes;
                for (int i = 0; i < notes.Length; i++)
                {
                    var row = Row(body, i, notes.Length);
                    var badge = Disc(row, held ? MuseumKit.Brass : Unlit, 30f);
                    MuseumKit.Label(badge, (i + 1).ToString(), 15, held ? MuseumKit.BrassInk : Faint, TextAnchor.MiddleCenter, true);
                    if (held)
                        Shrink(MuseumKit.Label(MuseumKit.Box(row, "Note", Vector2.zero, Vector2.one, new Vector2(58f, 6f), new Vector2(-14f, -6f)),
                            notes[i], 15, MuseumKit.Parchment), 10);
                    else Waiting(row);
                }
            }

            // ---- page 2: the three questions of the door in hand, each with its state and its hint

            private void Questions(RectTransform body)
            {
                var keeper = story.level == 2 ? KeeperId.Meryem : KeeperId.Nuri;
                // Nobody has asked anything before the film.
                bool asking = Quest.Done(story, StepId.Film);
                int[] asked = Quest.Asked(story, keeper);
                for (int i = 0; i < asked.Length; i++)
                {
                    var row = Row(body, i, asked.Length);
                    int q = asked[i];
                    if (!asking || q < 0 || q >= StoryScript.Questions.Length)
                    {
                        MuseumKit.Icon(Disc(row, Unlit, 34f), "talk", 18f, Faint);
                        Waiting(row);
                        continue;
                    }
                    var text = StoryScript.Questions[q];
                    bool answered = Quest.Answered(story, q), open = Quest.CanAsk(story, q);
                    // Answered: a tick and the answer. Open: a lamp and where to look, loosely. Closed by a wrong guess: a lock and the exact place.
                    var state = Disc(row, answered ? MuseumKit.Success : open ? MuseumKit.Raised : MuseumKit.Danger, 34f);
                    if (!answered && open) MuseumKit.Outline(state, MuseumKit.Line, 17f, 1f);
                    MuseumKit.Icon(state, answered ? "check" : open ? "hint" : "lock", 18f, answered || !open ? MuseumKit.BrassInk : MuseumKit.Brass);
                    Shrink(MuseumKit.Label(MuseumKit.Box(row, "Question", new Vector2(0f, .44f), Vector2.one, new Vector2(60f, 0f), new Vector2(-14f, -6f)),
                        text.Ask, 15, MuseumKit.Parchment, TextAnchor.MiddleLeft, true), 10);
                    string under = answered ? (text.Answers != null && text.Answers.Length > 0 ? text.Answers[0] : "") : open ? text.Loose : text.Exact;
                    Shrink(MuseumKit.Label(MuseumKit.Box(row, "Hint", Vector2.zero, new Vector2(1f, .44f), new Vector2(60f, 6f), new Vector2(-14f, 0f)),
                        under, 14, answered ? MuseumKit.Success : open ? MuseumKit.Pale : MuseumKit.Amber, TextAnchor.MiddleLeft, !answered && !open), 10);
                }
            }

            // ---- page 3: the lettering of every panel that was read

            private void Seen(RectTransform body)
            {
                // The note about water is on this page: with the jug held, showing the page is reading it.
                if (Quest.Has(story, ItemId.Jug)) Tell(SourceId.WaterNote);
                var list = Scroll(body, out float inner);
                float y = 0f;
                for (int i = 0; i < Quest.SourceCount && i < StoryScript.Sources.Length; i++)
                {
                    if ((story.seen & 1 << i) == 0) continue;
                    var entry = MuseumKit.Place(list, "Source " + (SourceId)i, TopLeft, TopLeft, new Vector2(0f, -y), new Vector2(inner, 40f));
                    MuseumKit.Fill(entry, Sunken, 10f);
                    var eye = MuseumKit.Icon(entry, "eye", 18f, MuseumKit.Brass).rectTransform;
                    eye.anchorMin = eye.anchorMax = TopLeft; eye.anchoredPosition = new Vector2(22f, -20f);
                    var words = MuseumKit.Write(MuseumKit.Place(entry, "Text", TopLeft, TopLeft, new Vector2(44f, -10f), new Vector2(inner - 60f, 20f)),
                        StoryScript.Sources[i], 14, MuseumKit.Parchment, TextAnchor.UpperLeft);
                    words.verticalOverflow = VerticalWrapMode.Overflow;
                    float tall = Mathf.Max(40f, Mathf.Ceil(words.preferredHeight) + 20f);
                    entry.sizeDelta = new Vector2(inner, tall);
                    words.rectTransform.sizeDelta = new Vector2(inner - 60f, tall - 20f);
                    y += tall + 6f;
                }
                if (y <= 0f) Nothing(body, "eye");
                Settle(body, list, y - 6f, pageHeight);
            }

            // ---- page 4: what is carried; a tap shows an item's note

            private void Kept(RectTransform body)
            {
                float gridHeight = pageHeight - NoteHeight - Gap;
                var grid = MuseumKit.Place(body, "Grid", TopLeft, TopLeft, Vector2.zero, new Vector2(width, gridHeight));
                var list = Scroll(grid, out float inner);
                const float pitch = TileHeight + 10f, groupWidth = MemberWidth * 3f + 4f + 8f;
                float x = 0f, y = 4f;
                int first = -1;
                for (int i = 0; i < Quest.ItemCount && i < StoryScript.Items.Length; i++)
                {
                    int bit = 1 << i;
                    int group = (Quest.Keys & bit) != 0 ? Quest.Keys : (Quest.Clues & bit) != 0 ? Quest.Clues : 0;
                    if (group == 0)
                    {
                        if ((story.items & bit) == 0) continue;
                        if (x > 0f && x + TileWidth > inner) { x = 0f; y += pitch; }
                        Tile(list, i, x, y, TileWidth, true);
                        if (first < 0) first = i;
                        x += TileWidth + Gap;
                        continue;
                    }
                    // Keys and clues are read as a group of three: the group appears with its first member and keeps empty places for the others.
                    if ((group & bit - 1) != 0 || (story.items & group) == 0) continue;
                    if (x > 0f && x + groupWidth > inner) { x = 0f; y += pitch; }
                    var frame = MuseumKit.Place(list, "Group " + (ItemId)i, TopLeft, TopLeft, new Vector2(x, -(y - 3f)), new Vector2(groupWidth, TileHeight + 6f));
                    MuseumKit.Fill(frame, Sunken, 16f);
                    MuseumKit.Outline(frame, MuseumKit.Line, 16f, 1f);
                    float at = x + 4f;
                    for (int member = i; member < Quest.ItemCount; member++)
                    {
                        if ((group & 1 << member) == 0) continue;
                        bool held = (story.items & 1 << member) != 0;
                        Tile(list, member, at, y, MemberWidth, held);
                        if (held && first < 0) first = member;
                        at += MemberWidth + 2f;
                    }
                    x += groupWidth + Gap;
                }
                float used = tiles.Count > 0 ? y + TileHeight + 4f : 0f;
                Settle(grid, list, used, gridHeight);
                if (first < 0) { Nothing(body, "pouch"); return; }

                var note = MuseumKit.Place(body, "Note", Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(width, NoteHeight));
                MuseumKit.Fill(note, Sunken, 10f);
                noteIcon = MuseumKit.Icon(note, "dot", 30f, MuseumKit.Brass);
                var mark = noteIcon.rectTransform;
                mark.anchorMin = mark.anchorMax = Left; mark.anchoredPosition = new Vector2(30f, 0f);
                noteName = Shrink(MuseumKit.Label(MuseumKit.Box(note, "Name", new Vector2(0f, .58f), Vector2.one, new Vector2(60f, 0f), new Vector2(-14f, -7f)),
                    "", 15, MuseumKit.Brass, TextAnchor.MiddleLeft, true), 11);
                noteText = Shrink(MuseumKit.Label(MuseumKit.Box(note, "Text", Vector2.zero, new Vector2(1f, .58f), new Vector2(60f, 6f), new Vector2(-14f, 0f)),
                    "", 13, MuseumKit.Parchment, TextAnchor.UpperLeft), 10);
                Pick(first);
            }

            private void Tile(RectTransform list, int item, float x, float y, float tileWidth, bool held)
            {
                var button = MuseumKit.Tap(list, "Item " + (ItemId)item, null, TopLeft, TopLeft, new Vector2(x, -y), new Vector2(tileWidth, TileHeight), () => Pick(item));
                var rect = (RectTransform)button.transform;
                var top = new Vector2(.5f, 1f);
                var icon = MuseumKit.Place(rect, "Pictogram", top, top, new Vector2(0f, -8f), new Vector2(28f, 28f)).gameObject.AddComponent<Image>();
                icon.sprite = IconOf(item); icon.raycastTarget = false;
                icon.color = held ? MuseumKit.Brass : Unlit;
                var name = Shrink(MuseumKit.Label(MuseumKit.Box(rect, "Name", Vector2.zero, new Vector2(1f, 0f), new Vector2(4f, 5f), new Vector2(-4f, 34f)),
                    held ? StoryScript.Items[item].Name : "", 12, MuseumKit.Parchment, TextAnchor.MiddleCenter), 9);
                name.lineSpacing = .92f;
                if (!held)
                {
                    // An empty place of a group: seen, but nothing to press.
                    button.interactable = false;
                    button.image.color = new Color(MuseumKit.Raised.r, MuseumKit.Raised.g, MuseumKit.Raised.b, .4f);
                    return;
                }
                var ring = MuseumKit.Outline(rect, MuseumKit.Brass, 14f, 2f).gameObject;
                ring.SetActive(false);
                tiles.Add((item, ring));
                Through(button);
            }

            /// <summary>
            /// A tile inside the scrolling list stays a tap when the finger moves a little. Were the list the drag
            /// handler, Unity would cancel the press after its drag threshold of a few pixels (a fraction of a
            /// millimetre on a phone) and the tap would be lost. The tile takes the drag itself, hands it on to the
            /// list, and gives up the tap only once the finger has travelled further than a tap may.
            /// </summary>
            private void Through(Button tile)
            {
                var scroll = listScroll;
                if (!scroll || !tile) return;
                var trigger = tile.gameObject.AddComponent<EventTrigger>();
                float travel = 0f;
                void On(EventTriggerType type, Action<PointerEventData> act)
                {
                    var entry = new EventTrigger.Entry { eventID = type };
                    entry.callback.AddListener(data => { if (scroll && data is PointerEventData pointer) act(pointer); });
                    trigger.triggers.Add(entry);
                }
                On(EventTriggerType.InitializePotentialDrag, e => { travel = 0f; scroll.OnInitializePotentialDrag(e); });
                On(EventTriggerType.BeginDrag, e => scroll.OnBeginDrag(e));
                On(EventTriggerType.Drag, e =>
                {
                    travel += e.delta.magnitude / Mathf.Max(.01f, canvas ? canvas.scaleFactor : 1f);
                    if (travel > TapSlop) e.eligibleForClick = false;
                    scroll.OnDrag(e);
                });
                On(EventTriggerType.EndDrag, e => scroll.OnEndDrag(e));
                On(EventTriggerType.Scroll, e => scroll.OnScroll(e));
            }

            /// <summary>Shows an item's name and note under the grid. The pouch's note is its tag: showing it is reading it.</summary>
            private void Pick(int item)
            {
                if (!noteName || item < 0 || item >= StoryScript.Items.Length) return;
                foreach (var tile in tiles) if (tile.ring) tile.ring.SetActive(tile.item == item);
                var text = StoryScript.Items[item];
                bool noted = !string.IsNullOrEmpty(text.Note);
                noteIcon.sprite = IconOf(item);
                noteName.text = text.Name ?? "";
                noteText.text = text.Note ?? "";
                // A name with no note under it sits in the middle of the strip. The label fills its box; the box is what moves.
                var nameBox = (RectTransform)noteName.rectTransform.parent;
                nameBox.anchorMin = new Vector2(0f, noted ? .58f : 0f);
                nameBox.offsetMin = new Vector2(60f, noted ? 0f : 7f);
                if (item == (int)ItemId.Pouch) Tell(SourceId.PouchTag);
            }

            /// <summary>
            /// Reports a source as read, but only when that changes something: it was not seen before, or a
            /// question it answers is shut. Showing a page again must not write the save again for nothing.
            /// </summary>
            private void Tell(SourceId source)
            {
                bool news = (story.seen & Quest.Bit(source)) == 0;
                for (int q = 0; q < Quest.Questions.Length && !news; q++)
                    news = (story.closed & 1 << q) != 0 && (Quest.Questions[q].Source == source || Quest.Questions[q].Other == (int)source);
                if (news) see?.Invoke(source);
            }

            // ---- parts

            private Sprite IconOf(int item)
            {
                string name = StoryScript.Items[item].Icon;
                if ((string.IsNullOrEmpty(name) || name == "dot") && item < ItemIcons.Length) name = ItemIcons[item];
                return MuseumIcons.Find(name);
            }

            /// <summary>One of <paramref name="count"/> equal rows that fill the page.</summary>
            private RectTransform Row(RectTransform body, int index, int count)
            {
                float each = (pageHeight - Gap * (count - 1)) / Mathf.Max(1, count);
                var row = MuseumKit.Place(body, "Row " + (index + 1), TopLeft, TopLeft, new Vector2(0f, -index * (each + Gap)), new Vector2(width, each));
                MuseumKit.Fill(row, Sunken, 10f);
                return row;
            }

            private static RectTransform Disc(RectTransform row, Color color, float size)
            {
                var disc = MuseumKit.Place(row, "State", Left, Left, new Vector2(14f, 0f), new Vector2(size, size));
                MuseumKit.Fill(disc, color, size * .5f);
                return disc;
            }

            /// <summary>A row with nothing to read yet: a small lock and a faint rule where the words will be.</summary>
            private static void Waiting(RectTransform row)
            {
                var hold = MuseumKit.Icon(row, "lock", 16f, Faint).rectTransform;
                hold.anchorMin = hold.anchorMax = Left; hold.anchoredPosition = new Vector2(70f, 0f);
                MuseumKit.Fill(MuseumKit.Place(row, "Rule", Left, Left, new Vector2(90f, 0f), new Vector2(Mathf.Min(260f, row.sizeDelta.x * .4f), 2f)), Unlit, 0f);
            }

            /// <summary>A page with nothing on it yet: its own pictogram, faint, in the middle.</summary>
            private static void Nothing(RectTransform body, string icon)
            {
                var mark = MuseumKit.Place(body, "Nothing yet", Middle, Middle, Vector2.zero, new Vector2(64f, 64f));
                MuseumKit.Fill(mark, Sunken, 32f);
                MuseumKit.Icon(mark, icon, 30f, Faint);
            }

            /// <summary>Makes <paramref name="area"/> a vertical scroll view and returns the rect its entries go into; a strip at the right is kept for the position bar.</summary>
            private RectTransform Scroll(RectTransform area, out float inner)
            {
                inner = area.sizeDelta.x - 10f;
                var catcher = area.gameObject.AddComponent<Image>();
                catcher.color = Color.clear; catcher.raycastTarget = true;
                area.gameObject.AddComponent<RectMask2D>();
                var content = MuseumKit.Place(area, "Content", TopLeft, TopLeft, Vector2.zero, new Vector2(inner, 10f));
                var scroll = area.gameObject.AddComponent<ScrollRect>();
                scroll.content = content; scroll.viewport = area;
                scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped;
                scroll.scrollSensitivity = 30f; scroll.decelerationRate = .1f;
                listScroll = scroll;
                return content;
            }

            /// <summary>
            /// Gives the scroll content its final height. Only a list taller than its view scrolls, with a slim bar
            /// for the place; a list that fits has its scroll switched off, so nothing on it can take a drag.
            /// </summary>
            private static void Settle(RectTransform area, RectTransform content, float used, float view)
            {
                content.sizeDelta = new Vector2(content.sizeDelta.x, Mathf.Max(0f, used));
                var scroll = area.GetComponent<ScrollRect>();
                scroll.vertical = true;
                scroll.enabled = used > view + 1f;
                if (!scroll.enabled) return;
                var track = MuseumKit.Box(area, "Scroll bar", new Vector2(1f, 0f), Vector2.one, new Vector2(-4f, 0f), Vector2.zero);
                MuseumKit.Fill(track, new Color(1f, 1f, 1f, .06f), 2f);
                var thumb = MuseumKit.Place(track, "Thumb", new Vector2(.5f, 1f), new Vector2(.5f, 1f), Vector2.zero, new Vector2(4f, Mathf.Clamp(view * view / used, 24f, view)));
                MuseumKit.Fill(thumb, new Color(MuseumKit.Brass.r, MuseumKit.Brass.g, MuseumKit.Brass.b, .75f), 2f);
                float travel = view - thumb.sizeDelta.y;
                scroll.onValueChanged.AddListener(at => { if (thumb) thumb.anchoredPosition = new Vector2(0f, -(1f - Mathf.Clamp01(at.y)) * travel); });
            }

            private static void Remove(GameObject gone)
            {
                gone.SetActive(false);
                if (Application.isPlaying) UnityEngine.Object.Destroy(gone); else UnityEngine.Object.DestroyImmediate(gone);
            }
        }

        /// <summary>Height of a settings grid with <paramref name="count"/> tiles.</summary>
        public static float SettingsHeight(int count) => (count + 1) / 2 * (TileHeight + 8f) - 8f;

        private static RectTransform Section(RectTransform stage, string name, float from, float to, string heading)
        {
            var box = MuseumKit.Box(stage, name, new Vector2(from, 0), new Vector2(to, 1), Vector2.zero, Vector2.zero);
            MuseumKit.Fill(box, Sunken, 10f);
            var head = MuseumKit.Box(box, "Heading", new Vector2(0, 1), Vector2.one, new Vector2(12, -30), new Vector2(-10, -8));
            Shrink(MuseumKit.Label(head, heading, 12, MuseumKit.Brass, TextAnchor.MiddleLeft, true), 9);
            return MuseumKit.Box(box, "Content", Vector2.zero, Vector2.one, new Vector2(12, 10), new Vector2(-10, -36));
        }

        private static void Strip(RectTransform parent, int index, string caption, string digits, string locked)
        {
            var row = MuseumKit.Box(parent, "Strip " + index, new Vector2(0, index == 0 ? .5f : 0), new Vector2(1, index == 0 ? 1 : .5f),
                new Vector2(0, 2), new Vector2(0, -2));
            var title = MuseumKit.Box(row, "Caption", new Vector2(0, .64f), Vector2.one, Vector2.zero, Vector2.zero);
            Shrink(MuseumKit.Label(title, caption, 12, MuseumKit.Pale), 9);
            var paper = MuseumKit.Box(row, "Paper", Vector2.zero, new Vector2(1, .64f), Vector2.zero, Vector2.zero);
            bool known = digits != null;
            MuseumKit.Fill(paper, known ? MuseumKit.Parchment : Unlit, 5f);
            Shrink(MuseumKit.Label(paper, known ? digits : locked, known ? 17 : 12, known ? MuseumKit.Ink : Faint, TextAnchor.MiddleCenter, known), 9);
        }

        private static Text Shrink(Text label, int smallest)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = label.fontSize;
            label.resizeTextMinSize = Mathf.Min(smallest, label.fontSize);
            return label;
        }
    }
}
