using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Procedural uGUI overlay canvas for the 3D virtual museum: responsive safe-area layout,
    /// fixed mobile virtual joystick with slide-to-sprint lock, touch look pad, dual-camera
    /// toggle, contextual exhibit marker, guided-tour transport bar, and modal panels.
    /// </summary>
    internal sealed partial class MuseumUI
    {
        private const float Edge = 18f;
        private const float StickSize = 132f, KnobSize = 58f, StickTravel = 50f;
        private static readonly Vector2 StickAt = new(126f, 118f);
        private const float StickCatch = 260f;
        private const float SprintFrom = 1.25f;
        private const float SprintCone = 1.7f;
        private const float MarkAt = 2.35f, MarkSize = 46f, MarkCatch = .62f;
        private const float LetGo = -.3f;
        private static readonly Vector2 Reference = new(1120f, 525f);
        private const float MatchHeight = .85f;

        private readonly MuseumGame game;
        private readonly Canvas canvas;
        private readonly RectTransform root, safe;

        private float unit = 1f;
        private Vector2 screen;
        private Rect safeRect;
        private int lastWidth, lastHeight, tickFrame = -1;
        private Rect lastSafe;

        private RectTransform scrims, hud, status, pips, directionChip, interact, stickBase, marker, keys, world;
        private CanvasGroup hudGroup, scrimGroup, stickGroup;
        private Text location, objective, directionText, interactText;
        private Image interactIcon, interactHalo, cameraIcon, knobImage, stickRunRing, markerHalo, sprintPlate, sprintIcon;
        private readonly Image[] pipImages = new Image[8];
        private Button notebookButton, cameraButton, jumpButton;
        private bool jumpAsked;
        private RectTransform sprintMark, sprintLock;
        private CanvasGroup sprintGroup;
        private ArchiveTouch move, look;
        private MuseumSite markerSite;
        private Camera markerEyes;
        private Vector2 markerScreen;
        private bool hudShown, hudLive, touchSeen, activeGuide, hasInteraction, hasDirection, markerOn;
        private bool sprinting, stickRun, stickLock, stickWasHeld;
        private float pipRoom;

        public bool Modal => sheet != null;
        public Vector2 Movement => HandsFree ? Vector2.up : move.Movement;
        private bool HandsFree => stickLock && !move.Held && hudLive;
        public Vector2 ReadLook() => look.TakeLook();
        public bool Looking => look.Held;
        public RectTransform Page => sheet?.page;
        public bool RunHeld => hudLive && (stickRun || stickLock);

        public bool TakeJump()
        {
            bool asked = jumpAsked && hudLive;
            jumpAsked = false;
            return asked;
        }

        public RectTransform Root => safe;

        public MuseumUI(MuseumGame owner)
        {
            game = owner;
            Input.simulateMouseWithTouches = false;
            touchSeen = Application.isMobilePlatform;

            var host = new GameObject("Gaziantep interface", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.vertexColorAlwaysGammaSpace = true;
            var scaler = host.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = Reference;
            scaler.matchWidthOrHeight = MatchHeight;
            scaler.referencePixelsPerUnit = 100f;
            if (!UnityEngine.Object.FindFirstObjectByType<EventSystem>())
                new GameObject("Museum inputs", typeof(EventSystem), typeof(StandaloneInputModule));
            root = (RectTransform)host.transform;
            Measure();
            canvas.scaleFactor = unit;

            BuildScrims();
            BuildTouch();
            BuildWorld();
            safe = Full(root, "Safe area");
            BuildHud();
            BuildGuide();
            BuildNotices();
            BuildPanels();
            BuildFade();

            host.AddComponent<MuseumUIDriver>().Bind(Tick, LateTick);
            Layout();
            hud.gameObject.SetActive(false);
            RefreshHud();
        }

        public void Resize() => Tick();

        private void Tick()
        {
            if (Time.frameCount == tickFrame) return;
            tickFrame = Time.frameCount;
            if (Screen.width != lastWidth || Screen.height != lastHeight || Screen.safeArea != lastSafe) Layout();
            float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            if (!touchSeen && Input.touchCount > 0) { touchSeen = true; RefreshHud(); }
            TickPanels();
            TickNotices(now);
            if (!hudLive) return;
            TickControls(now, dt);
        }

        private void LateTick() => PlaceMarker();

        public void ShowHud(bool show)
        {
            hudShown = show;
            ResetTouch();
            if (!show) Hint(null);
            RefreshHud();
        }

        public void ResetTouch()
        {
            move.ResetInput();
            look.ResetInput();
            stickRun = stickLock = false;
            PaintRun();
            Sprint(false);
        }

        public void Sprint(bool on)
        {
            if (on == sprinting) return;
            sprinting = on;
            knobImage.color = on ? MuseumKit.Brass : new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .92f);
            Show(stickRunRing, on);
            PaintRun();
        }

        public void Location(string name) => location.text = MuseumKit.Upper(name);

        public void Objective(string value)
        {
            value ??= "";
            if (objective.text == value) return;
            objective.text = value;
            if (hudLive) MuseumKit.Pulse(status);
        }

        public void ObjectiveProgress(int done, int total)
        {
            total = Mathf.Clamp(total, 0, pipImages.Length);
            for (int i = 0; i < pipImages.Length; i++)
            {
                Show(pipImages[i], i < total);
                if (i >= total) continue;
                pipImages[i].color = i < done ? MuseumKit.Brass : new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .22f);
                pipImages[i].rectTransform.anchoredPosition = new Vector2(-(total - 1 - i) * 15f, 0f);
            }
            pipRoom = total > 0 ? total * 15f + 8f : 0f;
            ((RectTransform)location.transform.parent).sizeDelta = new Vector2(status.sizeDelta.x - 88f - pipRoom, 18f);
        }

        public void Direction(string value)
        {
            hasDirection = !string.IsNullOrEmpty(value);
            if (hasDirection && directionText.text != value)
            {
                directionText.text = value;
                directionChip.sizeDelta = new Vector2(Mathf.Clamp(directionText.preferredWidth + 58f, 120f, 360f), 36f);
            }
            Show(directionChip, hasDirection);
        }

        public void CameraLabel(bool third) => cameraIcon.sprite = MuseumIcons.Get(third ? "person" : "eye");

        public void Interaction(string name)
        {
            bool available = name != null;
            if (available && interactText.text != name)
            {
                interactText.text = name;
                interact.sizeDelta = new Vector2(Mathf.Clamp(interactText.preferredWidth + 112f, 190f, 340f), 76f);
            }
            if (available == hasInteraction) return;
            hasInteraction = available;
            RefreshHud();
            if (available && hudLive) MuseumMotion.Scale(interact, .82f, 1f, .22f, true);
        }

        public void SetMarker(MuseumSite site, Camera eyes)
        {
            markerEyes = eyes;
            if (site == markerSite) return;
            markerSite = site;
            if (site) interactIcon.sprite = MuseumIcons.Get("interact");
        }

        private void RefreshHud()
        {
            bool live = hudShown && sheet == null;
            if (live != hudLive)
            {
                hudLive = live;
                hudGroup.blocksRaycasts = hudGroup.interactable = live;
                if (live)
                {
                    hud.gameObject.SetActive(true);
                    scrims.gameObject.SetActive(true);
                    MuseumMotion.Alpha(hudGroup, 1f, .24f);
                    MuseumMotion.Alpha(scrimGroup, 1f, .24f);
                }
                else
                {
                    MuseumMotion.Alpha(hudGroup, 0f, .14f, true);
                    MuseumMotion.Alpha(scrimGroup, 0f, .14f, true);
                    stickRun = stickLock = false;
                    PaintRun();
                }
            }
            bool stick = live && touchSeen;
            Show(look, live);
            Show(move, stick);
            Show(stickBase, stick);
            Show(cameraButton, !activeGuide);
            Show(jumpButton, !activeGuide);
            Show(notebookButton, true);
            Show(status, true);
            Show(directionChip, hasDirection);
            Show(interact, hasInteraction);
            Show(guide, activeGuide);
            Show(keys, !touchSeen && !activeGuide);
            if (hintOn) PlaceHint();
            if (!live) { markerOn = false; Show(marker, false); }
        }

        private void TickControls(float now, float dt)
        {
            float glow = move.Held || HandsFree ? 1f : .46f;
            if (!Mathf.Approximately(stickGroup.alpha, glow)) stickGroup.alpha = Mathf.MoveTowards(stickGroup.alpha, glow, dt * 6f);
            Steer(dt);
            if (!MuseumMotion.Reduced)
            {
                float wave = .5f + .5f * Mathf.Sin(now * 3.2f);
                if (interact.gameObject.activeSelf) interactHalo.canvasRenderer.SetAlpha(.15f + .55f * wave);
                if (markerOn)
                {
                    float grow = Mathf.Repeat(now * .7f, 1f);
                    markerHalo.rectTransform.localScale = Vector3.one * (1f + grow * .9f);
                    markerHalo.canvasRenderer.SetAlpha(1f - grow);
                }
            }
        }

        public void EndHandsFree()
        {
            if (!stickLock) return;
            stickLock = false;
            PaintRun();
        }

        /// <summary>
        /// Evaluates fixed-stick sprint and slide-to-lock auto-sprint gestures.
        /// Pushing forward past the outer rim sprints; sliding onto the upper sprint badge
        /// locks hands-free sprinting until pulled backward or tapped again.
        /// </summary>
        private void Steer(float dt)
        {
            Vector2 thumb = move.Held ? move.Thumb : Vector2.zero;
            bool fresh = move.Held && !stickWasHeld;
            stickWasHeld = move.Held;
            bool run = move.Held && thumb.y >= SprintFrom && thumb.y >= SprintCone * Mathf.Abs(thumb.x);
            bool locked = stickLock && !fresh;
            bool slid = move.Began.sqrMagnitude <= 1f;
            if (move.Held && thumb.y < LetGo) locked = false;
            else if (move.Held && slid && (thumb - new Vector2(0f, MarkAt)).sqrMagnitude <= MarkCatch * MarkCatch) locked = true;
            if (run && !stickRun && !locked) MuseumSound.Haptic(0);
            if (locked && !stickLock) MuseumSound.Haptic(1);
            bool changed = run != stickRun || locked != stickLock;
            stickRun = run; stickLock = locked;
            float shown = stickLock ? 1f : move.Held ? Mathf.InverseLerp(.35f, 1f, thumb.y) : 0f;
            if (!Mathf.Approximately(sprintGroup.alpha, shown)) sprintGroup.alpha = Mathf.MoveTowards(sprintGroup.alpha, shown, dt * 8f);
            if (changed) PaintRun();
        }

        private void PaintRun()
        {
            bool lit = stickRun || stickLock || sprinting;
            sprintPlate.color = lit ? MuseumKit.Brass : MuseumKit.Night;
            sprintIcon.color = lit ? MuseumKit.BrassInk : MuseumKit.Parchment;
            Show(sprintLock, stickLock);
        }

        private void OnSceneTap(Vector2 position)
        {
            if (!hudLive || !markerOn) return;
            if ((position - markerScreen).sqrMagnitude > 76f * 76f * unit * unit) return;
            MuseumSound.Play(Cue.Tap);
            MuseumSound.Haptic(0);
            game.Interact();
        }

        internal static Vector2Int ReviewScreen;

        private void Measure()
        {
            bool review = ReviewScreen.x > 0 && ReviewScreen.y > 0;
            lastWidth = review ? ReviewScreen.x : Screen.width;
            lastHeight = review ? ReviewScreen.y : Screen.height;
            lastSafe = review ? new Rect(0, 0, lastWidth, lastHeight) : Screen.safeArea;
            float w = Mathf.Max(1, lastWidth), h = Mathf.Max(1, lastHeight);
            unit = Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(w / Reference.x, 2f), Mathf.Log(h / Reference.y, 2f), MatchHeight));
            screen = new Vector2(w, h) / unit;
            safeRect = new Rect(lastSafe.x / unit, lastSafe.y / unit, lastSafe.width / unit, lastSafe.height / unit);
            if (safeRect.width < 10f || safeRect.height < 10f) safeRect = new Rect(0, 0, screen.x, screen.y);
        }

        private void Layout()
        {
            Measure();
            canvas.scaleFactor = unit;
            FitSafe(safe);
            FitSafe(sheetHost);
            tallHost.anchorMin = new Vector2(sheetHost.anchorMin.x, 0f);
            tallHost.anchorMax = new Vector2(sheetHost.anchorMax.x, 1f);

            float statusWidth = Mathf.Clamp(safeRect.width * .37f, 330f, 430f);
            status.sizeDelta = new Vector2(statusWidth, 84f);
            ((RectTransform)location.transform.parent).sizeDelta = new Vector2(statusWidth - 88f - pipRoom, 18f);

            var centre = new Vector2(safeRect.xMin + StickAt.x, safeRect.yMin + StickAt.y);
            ((RectTransform)move.transform).anchoredPosition = centre;
            move.Fix(stickBase, centre, StickTravel);

            LayoutGuide();
            LayoutSheet();
        }

        private void FitSafe(RectTransform rect)
        {
            rect.anchorMin = new Vector2(safeRect.xMin / screen.x, safeRect.yMin / screen.y);
            rect.anchorMax = new Vector2(safeRect.xMax / screen.x, safeRect.yMax / screen.y);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void BuildScrims()
        {
            scrims = Full(root, "Legibility scrims");
            scrimGroup = MuseumKit.Group(scrims);
            scrimGroup.blocksRaycasts = false; scrimGroup.alpha = 0f;
            var top = MuseumKit.Box(scrims, "Top", new Vector2(0, 1), Vector2.one, new Vector2(0, -120), Vector2.zero);
            Picture(top, MuseumSprites.Rise, new Color(0, .01f, .01f, .42f));
            var bottom = MuseumKit.Box(scrims, "Bottom", Vector2.zero, new Vector2(1, 0), Vector2.zero, new Vector2(0, 150));
            Picture(bottom, MuseumSprites.Rise, new Color(0, .01f, .01f, .46f));
            bottom.localScale = new Vector3(1, -1, 1);
            scrims.gameObject.SetActive(false);
        }

        private void BuildTouch()
        {
            var pad = Full(root, "Look pad");
            Picture(pad, null, Color.clear).raycastTarget = true;
            look = pad.gameObject.AddComponent<ArchiveTouch>();
            look.SetMode(canvas, true, null);
            look.Tapped = OnSceneTap;

            var zone = MuseumKit.Place(root, "Move zone", Vector2.zero, new Vector2(.5f, .5f), StickAt, new Vector2(StickCatch, StickCatch));
            Picture(zone, null, Color.clear).raycastTarget = true;
            move = zone.gameObject.AddComponent<ArchiveTouch>();
            move.Overflow = look;
        }

        private void BuildWorld()
        {
            world = Full(root, "World pins");
            world.gameObject.AddComponent<Canvas>().vertexColorAlwaysGammaSpace = true;

            stickBase = MuseumKit.Place(world, "Stick", Vector2.zero, new Vector2(.5f, .5f), StickAt, new Vector2(StickSize, StickSize));
            stickGroup = MuseumKit.Group(stickBase);
            stickGroup.alpha = .46f; stickGroup.blocksRaycasts = false;
            Picture(Centre(stickBase, "Plate", StickSize - 8f), MuseumSprites.Disc, new Color(.02f, .04f, .036f, .40f));
            Picture(Centre(stickBase, "Rim", StickSize - 4f), MuseumSprites.Ring(.05f), new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .72f));
            stickRunRing = Picture(Centre(stickBase, "Run rim", StickSize + 10f), MuseumSprites.Ring(.06f), MuseumKit.Brass);
            stickRunRing.gameObject.SetActive(false);

            sprintMark = MuseumKit.Place(stickBase, "Run mark", new Vector2(.5f, .5f), new Vector2(.5f, .5f), new Vector2(0f, MarkAt * StickTravel), new Vector2(MarkSize, MarkSize));
            sprintGroup = MuseumKit.Group(sprintMark);
            sprintGroup.alpha = 0f; sprintGroup.blocksRaycasts = false;
            Picture(Centre(sprintMark, "Shade", MarkSize + 22f), MuseumSprites.Glow, new Color(0, 0, 0, .45f));
            sprintPlate = Picture(Centre(sprintMark, "Plate", MarkSize), MuseumSprites.Disc, MuseumKit.Night);
            Picture(Centre(sprintMark, "Rim", MarkSize + 2f), MuseumSprites.Ring(.07f), MuseumKit.Brass);
            sprintIcon = MuseumKit.Icon(sprintMark, "run", 24, MuseumKit.Parchment);
            sprintLock = MuseumKit.Place(sprintMark, "Held", Vector2.one, new Vector2(.5f, .5f), new Vector2(-6, -6), new Vector2(22, 22));
            MuseumKit.Fill(sprintLock, MuseumKit.Ink, 11);
            MuseumKit.Outline(sprintLock, MuseumKit.Brass, 11, 1.5f);
            MuseumKit.Icon(sprintLock, "lock", 13, MuseumKit.Brass);
            sprintLock.gameObject.SetActive(false);

            var knob = Centre(stickBase, "Knob", KnobSize);
            Picture(Centre(knob, "Shade", KnobSize + 30f), MuseumSprites.Glow, new Color(0, 0, 0, .5f));
            knobImage = Picture(Centre(knob, "Cap", KnobSize), MuseumSprites.Disc, new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .92f));
            Picture(Centre(knob, "Groove", KnobSize * .6f), MuseumSprites.Ring(.08f), new Color(0, 0, 0, .16f));
            move.SetMode(canvas, false, knob);

            marker = MuseumKit.Place(world, "Site pin", Vector2.zero, new Vector2(.5f, .5f), Vector2.zero, new Vector2(44, 44));
            markerHalo = Picture(Centre(marker, "Halo", 44), MuseumSprites.Ring(.08f), MuseumKit.Brass);
            Picture(Centre(marker, "Shade", 70), MuseumSprites.Glow, new Color(0, 0, 0, .45f));
            Picture(Centre(marker, "Plate", 38), MuseumSprites.Disc, MuseumKit.Night);
            Picture(Centre(marker, "Rim", 40), MuseumSprites.Ring(.09f), MuseumKit.Brass);
            MuseumKit.Icon(marker, "rosette", 22, MuseumKit.Brass);
            marker.gameObject.SetActive(false);
        }

        private void BuildHud()
        {
            hud = Full(safe, "Play HUD");
            hudGroup = MuseumKit.Group(hud);
            hudGroup.alpha = 0f; hudGroup.blocksRaycasts = hudGroup.interactable = false;

            status = Glass(MuseumKit.Place(hud, "Status", new Vector2(0, 1), new Vector2(0, 1), new Vector2(Edge, -14), new Vector2(400, 84)), 18);
            var badge = MuseumKit.Place(status, "Badge", new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(14, 0), new Vector2(48, 48));
            MuseumKit.Fill(badge, MuseumKit.Raised, 24);
            MuseumKit.Outline(badge, MuseumKit.Line, 24, 1);
            MuseumKit.Icon(badge, "compass", 26, MuseumKit.Brass);
            location = MuseumKit.Kicker(MuseumKit.Place(status, "Location", new Vector2(0, 1), new Vector2(0, 1), new Vector2(74, -14), new Vector2(312, 18)),
                "Gaziantep", MuseumKit.Brass);
            objective = MuseumKit.Write(MuseumKit.Box(status, "Objective", Vector2.zero, Vector2.one, new Vector2(74, 10), new Vector2(-14, -36)),
                "", MuseumKit.Type.Button, MuseumKit.Parchment, TextAnchor.MiddleLeft);
            objective.lineSpacing = 1f;
            MuseumKit.Fit(objective, 12);
            pips = MuseumKit.Place(status, "Progress", Vector2.one, Vector2.one, new Vector2(-14, -18), new Vector2(120, 10));
            for (int i = 0; i < pipImages.Length; i++)
            {
                pipImages[i] = Picture(MuseumKit.Place(pips, "Pip", new Vector2(1, .5f), new Vector2(1, .5f), Vector2.zero, new Vector2(10, 10)),
                    MuseumSprites.Disc, MuseumKit.Brass);
                pipImages[i].gameObject.SetActive(false);
            }

            directionChip = Glass(MuseumKit.Place(hud, "Direction", new Vector2(0, 1), new Vector2(0, 1), new Vector2(Edge, -106), new Vector2(220, 36)), 18);
            var arrow = MuseumKit.Icon(directionChip, "compass", 18, MuseumKit.Brass).rectTransform;
            arrow.anchorMin = arrow.anchorMax = new Vector2(0, .5f); arrow.anchoredPosition = new Vector2(22, 0);
            directionText = MuseumKit.Write(MuseumKit.Box(directionChip, "Text", Vector2.zero, Vector2.one, new Vector2(40, 0), new Vector2(-14, 0)),
                "", MuseumKit.Type.Label, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);
            directionText.horizontalOverflow = HorizontalWrapMode.Overflow;
            directionChip.gameObject.SetActive(false);

            HudButton(hud, "Pause", "pause", Vector2.one, Vector2.one, new Vector2(-Edge, -14), 56, game.ShowPause);
            notebookButton = HudButton(hud, "Directory", "map", Vector2.one, Vector2.one, new Vector2(-Edge - 66, -14), 56, game.ShowDirectory);

            jumpButton = HudButton(hud, "Jump", "arrow", new Vector2(1, 0), new Vector2(.5f, .5f), new Vector2(-Edge - 40, Edge + 42), 72, () => jumpAsked = true);
            cameraButton = HudButton(hud, "Camera", "person", new Vector2(1, 0), new Vector2(.5f, .5f), new Vector2(-Edge - 122, Edge + 30), 56, game.ToggleCamera);
            cameraIcon = IconOf(cameraButton, "person");

            var action = MuseumKit.Tap(hud, "Interact", "İncele", new Vector2(1, 0), new Vector2(1, .5f), new Vector2(-Edge, Edge + 132), new Vector2(230, 76),
                game.Interact, true, "interact");
            interact = (RectTransform)action.transform;
            interactIcon = IconOf(action, "interact");
            interactIcon.rectTransform.sizeDelta = new Vector2(36, 36);
            interactIcon.rectTransform.anchoredPosition = new Vector2(24, 0);
            interactText = action.GetComponentInChildren<Text>();
            var words = interactText.rectTransform;
            words.offsetMin = new Vector2(72, 6); words.offsetMax = new Vector2(-22, -6);
            interactText.fontSize = MuseumKit.Type.Lead; interactText.alignment = TextAnchor.MiddleLeft;
            MuseumKit.Fit(interactText, 12);
            interactHalo = MuseumKit.Outline(MuseumKit.Box(interact, "Halo", Vector2.zero, Vector2.one, new Vector2(-5, -5), new Vector2(5, 5)),
                new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .7f), 19, 2);
            interact.gameObject.SetActive(false);

            BuildKeys();
        }

        private void BuildKeys()
        {
            keys = MuseumKit.Place(hud, "Key hints", Vector2.zero, Vector2.zero, new Vector2(Edge, Edge - 2), new Vector2(700, 30));
            string[] caps = { "WASD", "Shift", "E", "V", "Tab", "Esc" };
            string[] uses = { "Yürü", "Koş", "İncele", "Kamera", "Duraklar", "Duraklat" };
            float x = 0;
            for (int i = 0; i < caps.Length; i++)
            {
                var cap = MuseumKit.Place(keys, "Key " + caps[i], new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(x, 0), new Vector2(40, 26));
                MuseumKit.Fill(cap, MuseumKit.Night, 7);
                MuseumKit.Outline(cap, MuseumKit.Line, 7, 1);
                var letters = MuseumKit.Label(cap, caps[i], MuseumKit.Type.Kicker, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
                float width = Mathf.Max(28f, letters.preferredWidth + 16f);
                cap.sizeDelta = new Vector2(width, 26);
                x += width + 7f;
                var use = MuseumKit.Write(MuseumKit.Place(keys, "Use", new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(x, 0), new Vector2(90, 26)),
                    uses[i], MuseumKit.Type.Caption, MuseumKit.Parchment, TextAnchor.MiddleLeft);
                use.horizontalOverflow = HorizontalWrapMode.Overflow;
                MuseumKit.Legible(use);
                x += use.preferredWidth + 16f;
            }
            keys.sizeDelta = new Vector2(x, 30);
        }

        private static RectTransform Full(Transform parent, string name) =>
            MuseumKit.Box(parent, name, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

        private static RectTransform Centre(Transform parent, string name, float size) =>
            MuseumKit.Place(parent, name, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(size, size));

        private static Image Picture(RectTransform rect, Sprite sprite, Color color)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite; image.color = color; image.raycastTarget = false;
            return image;
        }

        private static RectTransform Glass(RectTransform rect, float radius)
        {
            MuseumKit.Fill(rect, MuseumKit.Night, radius);
            MuseumKit.Outline(rect, MuseumKit.Line, radius, 1f);
            MuseumKit.Shadow(rect, radius, 14f, 4f, .34f);
            return rect;
        }

        private static Button HudButton(Transform parent, string name, string icon, Vector2 anchor, Vector2 pivot, Vector2 position, float size, Action click)
        {
            var button = MuseumKit.Tap(parent, name, null, anchor, pivot, position, new Vector2(size, size), click, false, icon);
            button.image.color = MuseumKit.Night;
            var edge = button.transform.Find("Outline");
            if (edge) edge.GetComponent<Image>().color = MuseumKit.Line;
            return button;
        }

        private static Image IconOf(Button button, string icon) => button.transform.Find("Icon " + icon).GetComponent<Image>();

        private static void Show(Component item, bool on)
        {
            if (item && item.gameObject.activeSelf != on) item.gameObject.SetActive(on);
        }
    }
}
