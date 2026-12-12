using System;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Story presentation: the full-screen fade, letterbox bars, chapter cards, dialogue,
    /// the objective beacon, coach marks and toasts. None of these stop the game; they sit
    /// over the live scene and take themselves away.
    /// </summary>
    internal sealed partial class MuseumUI
    {
        private const float TypingSpeed = 46f;      // characters per second
        private const float BarHeight = 50f;

        private RectTransform fade, topBar, bottomBar;
        private CanvasGroup fadeGroup;
        private Action fadeThen, fadeDone;
        private bool letterboxOn;

        private RectTransform toast, chapter, hint;
        private Text bannerTitle, bannerNote, chapterKicker, chapterTitle, chapterLine, hintText;
        private float toastUntil, chapterUntil, hintUntil;
        private bool toastOn, chapterOn, hintOn;

        private RectTransform dialogueLayer, dialogueHost, dialogueBox, speakerPlate;
        private Text speakerText, lineText, nextText;
        private MuseumReveal lineReveal;
        private CanvasGroup nextGroup;
        private Action dialogueNext;
        private bool dialogueOn, lineComplete;
        private float typed;
        private int lineLength, dialogueSerial, dialogueFrame = -1;

        private RectTransform waypoint, waypointArrow;
        private CanvasGroup waypointGroup;
        private Text waypointDistance, waypointLabel;
        private Camera waypointEyes, markerEyes;
        private Vector3 waypointWorld;
        private bool waypointOn, waypointOutside;
        private int waypointMetres = -1;
        private static readonly string[] MetreText = new string[400];

        // ------------------------------------------------------------------ fade and letterbox

        /// <summary>Full-screen ink fade. alpha 0 clear … 1 opaque. <paramref name="then"/> runs when the fade completes.</summary>
        public void Fade(float alpha, float seconds, Action then = null)
        {
            alpha = Mathf.Clamp01(alpha);
            // A fade that is overtaken still owes its caller the callback, or a waiting sequence would hang.
            for (int guard = 0; fadeThen != null && guard < 4; guard++) FadeFinished();
            fadeThen = then;
            fade.gameObject.SetActive(true);
            fadeGroup.blocksRaycasts = alpha > .01f;
            MuseumMotion.Alpha(fadeGroup, alpha, seconds, alpha <= .001f, fadeDone);
        }

        private void FadeFinished()
        {
            var then = fadeThen;
            fadeThen = null;
            then?.Invoke();
        }

        /// <summary>Cinematic bars; hides the play controls while on.</summary>
        public void Letterbox(bool on)
        {
            if (on == letterboxOn) return;
            letterboxOn = on;
            if (on) ResetTouch();
            MuseumMotion.Slide(topBar, topBar.anchoredPosition, new Vector2(0f, on ? -topBar.sizeDelta.y : 0f), .5f);
            MuseumMotion.Slide(bottomBar, bottomBar.anchoredPosition, new Vector2(0f, on ? bottomBar.sizeDelta.y : 0f), .5f);
            RefreshHud();
        }

        private void BuildBars()
        {
            var bars = Full(root, "Letterbox");
            topBar = MuseumKit.Box(bars, "Top bar", new Vector2(0f, 1f), Vector2.one, Vector2.zero, Vector2.zero);
            topBar.pivot = new Vector2(.5f, 0f);
            Picture(topBar, null, Dark);
            bottomBar = MuseumKit.Box(bars, "Bottom bar", Vector2.zero, new Vector2(1f, 0f), Vector2.zero, Vector2.zero);
            bottomBar.pivot = new Vector2(.5f, 1f);
            Picture(bottomBar, null, Dark);
        }

        private void LayoutBars()
        {
            // Each bar is as tall as the cinematic band plus whatever the notch hides on its side;
            // it rests just outside the screen and slides in by its own height.
            MuseumMotion.Settle(topBar); MuseumMotion.Settle(bottomBar);
            float top = BarHeight + Mathf.Max(0f, screen.y - safeRect.yMax), bottom = BarHeight + Mathf.Max(0f, safeRect.yMin);
            topBar.sizeDelta = new Vector2(0f, top);
            bottomBar.sizeDelta = new Vector2(0f, bottom);
            topBar.anchoredPosition = new Vector2(0f, letterboxOn ? -top : 0f);
            bottomBar.anchoredPosition = new Vector2(0f, letterboxOn ? bottom : 0f);
        }

        private void BuildFade()
        {
            fade = Full(root, "Fade");
            Picture(fade, null, Dark).raycastTarget = true;
            fadeGroup = MuseumKit.Group(fade);
            fadeGroup.alpha = 0f; fadeGroup.blocksRaycasts = false;
            fade.gameObject.SetActive(false);
            fadeDone = FadeFinished;
        }

        // ------------------------------------------------------------------ toast, chapter card, coach mark

        /// <summary>Short notice at the top of the screen: a result, a save, a new entry.</summary>
        public void Banner(string title, string note)
        {
            bannerTitle.text = title ?? "";
            bannerNote.text = note ?? "";
            bool noted = !string.IsNullOrEmpty(note);
            // Text sits between the seal and the right padding; a note too long for one line takes a second.
            const float chrome = 84f;
            float widest = Mathf.Min(540f, safeRect.width - 40f), room = widest - chrome;
            float noteWidth = noted ? bannerNote.preferredWidth : 0f;
            bool wrapped = noteWidth > room;
            float width = Mathf.Clamp(Mathf.Max(bannerTitle.preferredWidth, Mathf.Min(noteWidth, room)) + chrome + 12f, 280f, widest);
            float height = !noted ? 50f : wrapped ? 86f : 66f;
            toast.sizeDelta = new Vector2(width, height);
            var titleRect = (RectTransform)bannerTitle.transform;
            titleRect.offsetMin = new Vector2(66f, noted ? height - 32f : 6f);
            titleRect.offsetMax = new Vector2(-18f, noted ? -9f : -6f);
            Show(bannerNote, noted);

            MuseumMotion.Settle(toast);
            var home = new Vector2(0f, -104f);
            toast.gameObject.SetActive(true);
            toast.SetAsLastSibling();
            MuseumMotion.Alpha(MuseumKit.Group(toast), 1f, .2f);
            MuseumMotion.Slide(toast, home + new Vector2(0f, 18f), home, .32f);
            toastUntil = Time.unscaledTime + 3.7f;
            toastOn = true;
            // A chapter card already up makes room under the banner (see ChapterHome).
            if (chapterOn)
            {
                var below = ChapterHome();
                if (chapter.anchoredPosition.y > below.y + 1f) { MuseumMotion.Settle(chapter); MuseumMotion.Slide(chapter, chapter.anchoredPosition, below, .35f); }
            }
        }

        /// <summary>
        /// where the chapter card stands. A banner and a card come together when a 1920 moment begins
        /// (the step's banner, then the moment's card) and when a clue card follows its reward banner. On a wide phone
        /// screen the banner then covered the card's kicker ("CANLANDIRMA · 1920", the frame of fiction). While a banner is
        /// up the card stands just below it, never lower than 60 units above the bottom of the safe area.
        /// </summary>
        private Vector2 ChapterHome()
        {
            float y = 34f;
            if (toastOn)
            {
                float half = chapter.sizeDelta.y * .5f;
                float clear = safeRect.height * .5f - half - (104f + toast.sizeDelta.y + 10f);
                float floor = -safeRect.height * .5f + half + 60f;
                y = Mathf.Max(floor, Mathf.Min(y, clear));
            }
            return new Vector2(0f, y);
        }

        /// <summary>Cinematic chapter card: non-modal, hides itself.</summary>
        public void Chapter(string kicker, string title, string line, float seconds = 3.2f)
        {
            chapterKicker.text = MuseumKit.Upper(string.IsNullOrEmpty(kicker) ? "" : Tidy(kicker));
            chapterTitle.text = title ?? "";
            chapterLine.text = line ?? "";
            MuseumMotion.Settle(chapter);
            var home = ChapterHome();
            var group = MuseumKit.Group(chapter);
            if (!chapterOn) group.alpha = 0f;
            chapter.gameObject.SetActive(true);
            MuseumMotion.Alpha(group, 1f, .6f);
            MuseumMotion.Slide(chapter, home + new Vector2(0f, -12f), home, 1.1f);
            chapterUntil = Time.unscaledTime + .6f + Mathf.Max(.5f, seconds);
            chapterOn = true;
        }

        private void HideChapter()
        {
            if (!chapterOn) return;
            chapterOn = false;
            MuseumMotion.Alpha(MuseumKit.Group(chapter), 0f, .2f, true);
        }

        /// <summary>One-line coach mark above the controls.</summary>
        public void Hint(string text, float seconds = 4f)
        {
            VoiceHintChanged(text);
            if (string.IsNullOrEmpty(text))
            {
                if (hintOn) { hintOn = false; MuseumMotion.Alpha(MuseumKit.Group(hint), 0f, .2f, true); }
                return;
            }
            hintText.text = text;
            float limit = Mathf.Min(620f, safeRect.width - 60f);
            float wanted = hintText.preferredWidth + 78f;
            hint.sizeDelta = new Vector2(Mathf.Clamp(wanted, 200f, limit), wanted > limit ? 66f : 46f);
            PlaceHint();
            bool fresh = !hintOn;
            hint.gameObject.SetActive(true);
            MuseumMotion.Alpha(MuseumKit.Group(hint), 1f, .22f);
            if (fresh) MuseumKit.Pulse(hint);
            hintUntil = Time.unscaledTime + Mathf.Max(.5f, seconds);
            hintOn = true;
        }

        /// <summary>True while the coach mark shows exactly this text (a caller may then take back its own line, and only its own).</summary>
        internal bool HintShows(string text) => hintOn && !string.IsNullOrEmpty(text) && hintText.text == text;

        /// <summary>The coach mark sits just above whatever controls currently occupy the bottom of the screen.</summary>
        private void PlaceHint()
        {
            float y = activeWave ? 160f : hasInteraction ? 204f : 112f;
            if (!Mathf.Approximately(hint.anchoredPosition.y, y)) { MuseumMotion.Settle(hint); hint.anchoredPosition = new Vector2(0f, y); }
        }

        private void TickNotices(float now)
        {
            FaceHintTick(now);
            if (toastOn && now > toastUntil) { toastOn = false; MuseumMotion.Alpha(MuseumKit.Group(toast), 0f, .3f, true); }
            if (chapterOn && now > chapterUntil) { chapterOn = false; MuseumMotion.Alpha(MuseumKit.Group(chapter), 0f, .7f, true); }
            if (hintOn && now > hintUntil) { hintOn = false; MuseumMotion.Alpha(MuseumKit.Group(hint), 0f, .3f, true); }
        }

        private void BuildNotices()
        {
            var top = new Vector2(.5f, 1f);
            toast = Glass(MuseumKit.Place(safe, "Toast", top, top, new Vector2(0f, -104f), new Vector2(420f, 66f)), 20f);
            var toastGroup = MuseumKit.Group(toast);
            toastGroup.blocksRaycasts = false; toastGroup.alpha = 0f;
            var seal = MuseumKit.Place(toast, "Seal", new Vector2(0f, .5f), new Vector2(0f, .5f), new Vector2(14f, 0f), new Vector2(38f, 38f));
            MuseumKit.Fill(seal, MuseumKit.Brass, 19f);
            MuseumKit.Icon(seal, "rosette", 22f, MuseumKit.BrassInk);
            bannerTitle = MuseumKit.Write(MuseumKit.Box(toast, "Title", Vector2.zero, Vector2.one, new Vector2(66f, 34f), new Vector2(-18f, -9f)),
                "", MuseumKit.Type.Button, MuseumKit.Brass, TextAnchor.MiddleLeft, true);
            MuseumKit.Fit(bannerTitle, 12);
            bannerNote = MuseumKit.Write(MuseumKit.Box(toast, "Note", Vector2.zero, Vector2.one, new Vector2(66f, 9f), new Vector2(-18f, -34f)),
                "", MuseumKit.Type.Label, MuseumKit.Parchment, TextAnchor.MiddleLeft);
            bannerNote.lineSpacing = 1f;
            MuseumKit.Fit(bannerNote, 11);
            toast.gameObject.SetActive(false);

            // The chapter card has no box: a soft pool of shadow carries the type over any hall.
            var middle = new Vector2(.5f, .5f);
            chapter = MuseumKit.Place(safe, "Chapter card", middle, middle, new Vector2(0f, 34f), new Vector2(780f, 230f));
            MuseumKit.Group(chapter).blocksRaycasts = false;
            Picture(MuseumKit.Place(chapter, "Pool", middle, middle, Vector2.zero, new Vector2(1180f, 420f)), MuseumSprites.Glow, new Color(0f, 0f, 0f, .78f));
            chapterKicker = MuseumKit.Kicker(MuseumKit.Place(chapter, "Kicker", top, top, new Vector2(0f, -22f), new Vector2(700f, 18f)),
                "", MuseumKit.Brass, TextAnchor.MiddleCenter, MuseumKit.Type.Caption);
            MuseumKit.Legible(chapterKicker);
            MuseumKit.Ornament(chapter, top, top, new Vector2(0f, -52f), 300f, MuseumKit.Brass);
            var topLeft = new Vector2(0f, 1f);
            chapterTitle = MuseumKit.Write(MuseumKit.Box(chapter, "Title", topLeft, Vector2.one, new Vector2(10f, -146f), new Vector2(-10f, -78f)),
                "", MuseumKit.Type.Hero, MuseumKit.Parchment, TextAnchor.MiddleCenter, false, true);
            MuseumKit.Fit(chapterTitle, 28);
            MuseumKit.Legible(chapterTitle);
            chapterLine = MuseumKit.Write(MuseumKit.Box(chapter, "Line", topLeft, Vector2.one, new Vector2(70f, -208f), new Vector2(-70f, -156f)),
                "", MuseumKit.Type.Lead, new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .88f), TextAnchor.UpperCenter);
            MuseumKit.Legible(chapterLine);
            chapter.gameObject.SetActive(false);

            var bottom = new Vector2(.5f, 0f);
            hint = Glass(MuseumKit.Place(safe, "Coach mark", bottom, bottom, new Vector2(0f, 112f), new Vector2(360f, 46f)), 23f);
            var hintGroup = MuseumKit.Group(hint);
            hintGroup.blocksRaycasts = false; hintGroup.alpha = 0f;
            var bulb = MuseumKit.Icon(hint, "hint", 22f, MuseumKit.Brass).rectTransform;
            bulb.anchorMin = bulb.anchorMax = new Vector2(0f, .5f); bulb.anchoredPosition = new Vector2(30f, 0f);
            hintText = MuseumKit.Write(MuseumKit.Box(hint, "Text", Vector2.zero, Vector2.one, new Vector2(54f, 4f), new Vector2(-22f, -4f)),
                "", MuseumKit.Type.Button, MuseumKit.Parchment, TextAnchor.MiddleLeft);
            hintText.lineSpacing = 1f;
            MuseumKit.Fit(hintText, 12);
            hint.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ dialogue

        /// <summary>True while a dialogue line is on screen.</summary>
        public bool DialogueOpen => dialogueOn;
        /// <summary>whose line the speech box holds, and whether it is still being typed out.</summary>
        public string DialogueSpeaker { get; private set; }
        public bool LineTyping => dialogueOn && !lineComplete;

        /// <summary>Lower-third speech box with typewriter text. Tapping it completes the line, then calls <paramref name="next"/>.</summary>
        public void Dialogue(string speaker, string line, Action next, string nextLabel = "Devam")
        {
            // A new line drops the answers of the one before it.
            ClearChoices();
            dialogueSerial++;
            dialogueFrame = Time.frameCount;
            dialogueNext = next;
            bool named = !string.IsNullOrEmpty(speaker);
            DialogueSpeaker = speaker;
            Show(speakerPlate, named);
            if (named && speakerText.text != speaker)
            {
                speakerText.text = speaker;
                speakerPlate.sizeDelta = new Vector2(Mathf.Clamp(speakerText.preferredWidth + 40f, 96f, 420f), 34f);
            }
            lineText.text = line ?? "";
            lineLength = lineText.text.Length;
            typed = MuseumMotion.Reduced ? lineLength : 0f;
            lineComplete = typed >= lineLength;
            lineReveal.Length = lineLength;
            lineReveal.Visible = lineComplete ? float.MaxValue : 0f;
            nextText.text = string.IsNullOrEmpty(nextLabel) ? "Devam" : nextLabel;
            nextGroup.alpha = lineComplete ? 1f : .5f;
            VoiceLine(speaker, line);
            FaceLine(speaker);      // the speaker's face, its mouth on the voice (MuseumUI.Face.cs)
            if (dialogueOn) return;
            dialogueOn = true;
            dialogueLayer.gameObject.SetActive(true);
            MuseumKit.Appear(dialogueBox, .22f);
            ResetTouch();
            RefreshHud();
        }

        public void HideDialogue()
        {
            if (!dialogueOn) return;
            MuseumVoice.Stop();
            ClearChoices();
            dialogueOn = false;
            dialogueFrame = Time.frameCount;
            dialogueNext = null;
            dialogueLayer.gameObject.SetActive(false);
            RefreshHud();
        }

        /// <summary>First press finishes the typing; the next one moves the conversation on.</summary>
        private void AdvanceDialogue()
        {
            if (!dialogueOn) return;
            if (!lineComplete)
            {
                typed = lineLength; lineComplete = true;
                lineReveal.Visible = float.MaxValue;
                nextGroup.alpha = 1f;
                return;
            }
            // While answers are offered, a tap elsewhere only finishes the typing: the player must choose.
            bool hold = false;
            ChoicesHold(ref hold);
            if (hold) return;
            int serial = dialogueSerial;
            var next = dialogueNext;
            dialogueNext = null;
            next?.Invoke();
            // The box stays only if the callback asked for another line.
            if (dialogueOn && serial == dialogueSerial) HideDialogue();
        }

        private void OnDialogueTap()
        {
            MuseumSound.Play(Cue.Tap, .7f);
            AdvanceDialogue();
        }

        private void TickDialogue(float dt)
        {
            if (!dialogueOn) return;
            FaceTick();
            if (!lineComplete)
            {
                typed += dt * TypingSpeed;
                VoicePace(dt);
                lineReveal.Visible = typed;
                if (typed >= lineLength) { lineComplete = true; lineReveal.Visible = float.MaxValue; nextGroup.alpha = 1f; }
            }
        }

        /// <summary>
        /// Space and Enter work like a tap on the speech box. They are read late in the frame and
        /// only if nothing has changed the conversation in that frame, so the key press that opened
        /// a line, or one the story has already acted on, is never counted twice.
        /// </summary>
        private void DialogueKeys()
        {
            if (!dialogueOn || sheet != null || dialogueFrame == Time.frameCount || fadeGroup.blocksRaycasts) return;
            if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) OnDialogueTap();
        }

        private void BuildDialogue()
        {
            dialogueLayer = Full(root, "Dialogue");
            // A tap anywhere moves the conversation on, so the catcher fills the screen; the scene stays in view.
            var catcher = Picture(Full(dialogueLayer, "Tap to continue"), null, Color.clear);
            catcher.raycastTarget = true;
            var anywhere = catcher.gameObject.AddComponent<Button>();
            anywhere.transition = Selectable.Transition.None; anywhere.targetGraphic = catcher;
            var navigation = anywhere.navigation; navigation.mode = Navigation.Mode.None; anywhere.navigation = navigation;
            anywhere.onClick.AddListener(OnDialogueTap);

            var floor = MuseumKit.Box(dialogueLayer, "Floor shade", Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 250f));
            Picture(floor, MuseumSprites.Rise, new Color(Dark.r, Dark.g, Dark.b, .62f));
            floor.localScale = new Vector3(1f, -1f, 1f);

            dialogueHost = Full(dialogueLayer, "Dialogue area");
            dialogueBox = MuseumKit.Box(dialogueHost, "Speech box", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(86f, 22f), new Vector2(-86f, 170f));
            MuseumKit.Fill(dialogueBox, new Color(MuseumKit.Ink.r, MuseumKit.Ink.g, MuseumKit.Ink.b, .93f), 20f);
            MuseumKit.Outline(dialogueBox, MuseumKit.Line, 20f, 1f);
            MuseumKit.Shadow(dialogueBox, 20f, 26f, 8f, .5f);
            MuseumKit.Fill(MuseumKit.Box(dialogueBox, "Edge", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 24f), new Vector2(3f, -24f)), MuseumKit.Brass, 0f);

            speakerPlate = MuseumKit.Place(dialogueBox, "Speaker", new Vector2(0f, 1f), new Vector2(0f, .5f), new Vector2(28f, 0f), new Vector2(140f, 34f));
            MuseumKit.Fill(speakerPlate, MuseumKit.Brass, 17f);
            MuseumKit.Shadow(speakerPlate, 17f, 10f, 3f, .4f);
            speakerText = MuseumKit.Label(speakerPlate, "", MuseumKit.Type.Label, MuseumKit.BrassInk, TextAnchor.MiddleCenter, true);
            speakerText.horizontalOverflow = HorizontalWrapMode.Overflow;

            lineText = MuseumKit.Write(MuseumKit.Box(dialogueBox, "Line", Vector2.zero, Vector2.one, new Vector2(32f, 20f), new Vector2(-176f, -30f)),
                "", MuseumKit.Type.Lead + 1, MuseumKit.Parchment, TextAnchor.UpperLeft);
            lineText.lineSpacing = 1.2f;
            MuseumKit.Fit(lineText, 14);
            lineReveal = lineText.gameObject.AddComponent<MuseumReveal>();

            var next = MuseumKit.Tap(dialogueBox, "Continue", "Devam", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-20f, 18f), new Vector2(136f, 54f),
                AdvanceDialogue, true, "next");
            nextText = next.GetComponentInChildren<Text>();
            nextGroup = MuseumKit.Group((RectTransform)next.transform);
            BuildFaces();
            dialogueLayer.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ objective beacon and site pin

        /// <summary>Objective beacon: on-screen pin with metres, or an edge arrow when off-screen. null hides it.</summary>
        public void Waypoint(Vector3? world, string label, Camera eyes)
        {
            if (world == null || !eyes)
            {
                if (!waypointOn) return;
                waypointOn = false;
                Show(waypoint, false);
                return;
            }
            waypointWorld = world.Value;
            waypointEyes = eyes;
            label ??= "";
            if (waypointLabel.text != label) waypointLabel.text = label;
            if (waypointOn) return;
            waypointOn = true;
            RefreshWaypoint();
        }

        private void RefreshWaypoint() =>
            Show(waypoint, waypointOn && hudShown && sheet == null && !dialogueOn && !letterboxOn && !activeWave && !ViewfinderOpen);

        /// <summary>
        /// Runs just before the canvas is drawn, after the camera has made its move for the
        /// frame, so pins sit exactly on their targets instead of trailing a frame behind.
        /// </summary>
        private void PlacePins()
        {
            if (markerSite && markerEyes && hudLive && !activeWave)
            {
                Vector3 point = markerEyes.WorldToScreenPoint(markerSite.Point);
                markerOn = point.z > .1f && point.x > 0f && point.x < Screen.width && point.y > 0f && point.y < Screen.height;
                Show(marker, markerOn);
                if (markerOn)
                {
                    markerScreen = point;
                    marker.anchoredPosition = new Vector2(point.x, point.y) / unit;
                }
            }
            else if (markerOn) { markerOn = false; Show(marker, false); }

            if (!waypointOn || !waypointEyes || !waypoint.gameObject.activeSelf) return;
            Vector3 eye = waypointEyes.transform.position;
            float distance = Vector3.Distance(eye, waypointWorld);
            int metres = Mathf.Clamp(Mathf.RoundToInt(distance), 0, MetreText.Length - 1);
            if (metres != waypointMetres)
            {
                waypointMetres = metres;
                waypointDistance.text = MetreText[metres] ??= metres + " m";
            }
            // Standing on the goal, the pin would only be in the way.
            float near = Mathf.InverseLerp(2.2f, 4.2f, distance);
            if (!Mathf.Approximately(waypointGroup.alpha, near)) waypointGroup.alpha = near;

            Vector3 projected = waypointEyes.WorldToScreenPoint(waypointWorld);
            var spot = new Vector2(projected.x, projected.y) / unit;
            var area = new Rect(safeRect.xMin + 76f, safeRect.yMin + 150f, safeRect.width - 152f, safeRect.height - 270f);
            Vector2 centre = area.center, away = spot - centre;
            bool behind = projected.z <= .05f;
            if (behind)
            {
                // A point behind the camera projects mirrored; flip it and push it to the nearest edge.
                away = -away;
                if (away.sqrMagnitude < 1f) away = Vector2.down;
                away = away.normalized * 10000f;
            }
            float reachX = Mathf.Abs(away.x) > .001f ? area.width * .5f / Mathf.Abs(away.x) : float.MaxValue;
            float reachY = Mathf.Abs(away.y) > .001f ? area.height * .5f / Mathf.Abs(away.y) : float.MaxValue;
            float reach = Mathf.Min(reachX, reachY);
            bool outside = behind || reach < 1f;
            if (outside) spot = centre + away * reach;
            else if (!MuseumMotion.Reduced) spot.y += Mathf.Sin(Time.unscaledTime * 2.6f) * 3f;
            waypoint.anchoredPosition = spot;
            if (outside != waypointOutside)
            {
                waypointOutside = outside;
                Show(waypointArrow, outside);
                Show(waypointLabel, !outside);
                if (!outside) waypointDistance.rectTransform.anchoredPosition = new Vector2(0f, -30f);
            }
            if (!outside) return;
            // At the edge the arrow points out toward the goal and the distance moves to the inner side, clear of it.
            Vector2 heading = away.normalized;
            waypointArrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(heading.y, heading.x) * Mathf.Rad2Deg - 90f);
            waypointArrow.anchoredPosition = heading * 30f;
            waypointDistance.rectTransform.anchoredPosition = heading * -34f;
        }

        private void BuildWaypoint()
        {
            var middle = new Vector2(.5f, .5f);
            waypoint = MuseumKit.Place(world, "Objective beacon", Vector2.zero, middle, Vector2.zero, new Vector2(64f, 64f));
            waypointGroup = MuseumKit.Group(waypoint);
            waypointGroup.blocksRaycasts = false;
            Picture(Centre(waypoint, "Shade", 96f), MuseumSprites.Glow, new Color(0f, 0f, 0f, .55f));
            Picture(Centre(waypoint, "Pin", 34f), MuseumIcons.Get("diamond"), MuseumKit.Brass);
            waypointArrow = Centre(waypoint, "Arrow", 20f);
            Picture(waypointArrow, MuseumIcons.Get("arrow"), MuseumKit.Parchment);
            waypointArrow.gameObject.SetActive(false);
            waypointDistance = MuseumKit.Write(MuseumKit.Place(waypoint, "Distance", middle, middle, new Vector2(0f, -30f), new Vector2(110f, 18f)),
                "", MuseumKit.Type.Caption, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
            waypointDistance.horizontalOverflow = HorizontalWrapMode.Overflow;
            MuseumKit.Legible(waypointDistance);
            waypointLabel = MuseumKit.Write(MuseumKit.Place(waypoint, "Label", middle, middle, new Vector2(0f, -48f), new Vector2(220f, 18f)),
                "", MuseumKit.Type.Kicker, MuseumKit.Brass, TextAnchor.MiddleCenter, true);
            waypointLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            MuseumKit.Legible(waypointLabel);
            waypoint.gameObject.SetActive(false);
        }
    }
}
