using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// The whole interface, built in code on one overlay canvas: the play HUD and touch
    /// controls (this file), panels and exhibit cards (MuseumUI.Panels.cs), story
    /// presentation such as fades, chapter cards, dialogue and the objective beacon
    /// (MuseumUI.Story.cs), and the guided-tour bar and panorama defence HUD
    /// (MuseumUI.Wave.cs). The game talks only to the public members; every size is in
    /// reference pixels of a 1120 x 525 canvas.
    ///
    /// Layers, back to front: legibility scrims, touch zones, world pins and the stick,
    /// letterbox bars, the safe-area HUD and notices, dialogue, panels, and the fade.
    /// </summary>
    internal sealed partial class MuseumUI
    {
        private const float Edge = 18f;
        // Fixed bottom-left virtual joystick with upper-rim sprint latch for comfortable
        // one-handed mobile play. The stick stands at the bottom left (it was 172 across and
        // jumped to wherever the thumb landed in the lower-left 44 % of the screen); a thumb pushed up beyond its rim runs,
        // and one slid on onto the run mark above holds the run, also after it lifts, until the stick is pulled back or touched
        // again (Steer).
        private const float StickSize = 132f, KnobSize = 58f, StickTravel = 50f;
        private static readonly Vector2 StickAt = new(126f, 118f);       // the stick's centre from the safe area's bottom-left corner
        private const float StickCatch = 260f;                            // a touch that starts in this square around it takes the stick
        private const float SprintFrom = 1.25f;                           // thumb beyond the rim, in travels, that runs …
        private const float SprintCone = 1.7f;                            // … while it points this close to straight up (forward over sideways)
        private const float MarkAt = 2.35f, MarkSize = 46f, MarkCatch = .62f;   // the run mark: travels above the centre, size, catch radius in travels
        private const float LetGo = -.3f;                                 // pulling back this far lets a held run go
        private static readonly Vector2 Reference = new(1120f, 525f);
        private const float MatchHeight = .85f;

        private readonly MuseumGame game;
        private readonly Canvas canvas;
        private readonly RectTransform root, safe;

        // Screen metrics, refreshed whenever the resolution or the safe area changes.
        private float unit = 1f;        // screen pixels per canvas unit
        private Vector2 screen;         // canvas size in units
        private Rect safeRect;          // safe area in canvas units, measured from the canvas' bottom-left corner
        private int lastWidth, lastHeight, tickFrame = -1;
        private Rect lastSafe;

        // Play HUD.
        private RectTransform scrims, hud, status, pips, directionChip, interact, stickBase, marker, keys, world;
        private CanvasGroup hudGroup, scrimGroup, stickGroup;
        private Text location, objective, directionText, interactText;
        private Image interactIcon, interactHalo, cameraIcon, knobImage, stickRunRing, markerHalo, sprintPlate, sprintIcon;
        private readonly Image[] pipImages = new Image[8];
        private Button notebookButton, cameraButton, jumpButton, skipStreet;
        private bool jumpAsked;
        private RectTransform sprintMark, sprintLock;
        private CanvasGroup sprintGroup;
        private ArchiveTouch move, look;
        private MuseumSite markerSite;
        private Vector2 markerScreen;
        private bool hudShown, hudLive, touchSeen, activeGuide, activeWave, hasInteraction, hasDirection, markerOn;
        private bool sprinting, stickRun, stickLock, runLocked, stickWasHeld;
        private float runIdle, pipRoom;

        /// <summary>True while a panel or an exhibit card is open.</summary>
        public bool Modal => sheet != null;
        /// <summary>Stick deflection: x right, y forward, length 0 to 1. A run held on the mark with the thumb lifted runs straight ahead.</summary>
        public Vector2 Movement => HandsFree ? Vector2.up : move.Movement;
        /// <summary>the run is held on its mark and the thumb has let go of the stick (hands-free auto-sprint lock).</summary>
        private bool HandsFree => stickLock && !move.Held && hudLive;
        /// <summary>Degrees of camera turn gathered from the look pad since the last call: x right, y up.</summary>
        public Vector2 ReadLook() => look.TakeLook();
        /// <summary>True while a finger rests on the look pad, moving or not.</summary>
        public bool Looking => look.Held;
        /// <summary>The open panel's page, or null.</summary>
        public RectTransform Page => sheet?.page;
        /// <summary>The stick pushed up beyond its rim or slid onto the run mark, or a run the story holds on.</summary>
        public bool RunHeld => hudLive && (stickRun || stickLock || runLocked);
        /// <summary>True once for each press of the jump button while the play HUD is live.</summary>
        public bool TakeJump()
        {
            bool asked = jumpAsked && hudLive;
            jumpAsked = false;
            return asked;
        }
        /// <summary>Safe-area root for custom full-screen widgets.</summary>
        public RectTransform Root => safe;

        public MuseumUI(MuseumGame owner)
        {
            game = owner;
            // Touches must not double as mouse buttons: a second finger would otherwise read as a right click.
            Input.simulateMouseWithTouches = false;
            touchSeen = Application.isMobilePlatform;

            var host = new GameObject("Gaziantep interface", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // The palette is authored in sRGB; this keeps tints true in the project's linear colour space.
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
            // Set now rather than on the scaler's first update, so text measured during start-up wraps as it will on screen.
            canvas.scaleFactor = unit;

            BuildScrims();
            BuildTouch();
            BuildWorld();
            BuildBars();
            safe = Full(root, "Safe area");
            BuildHud();
            BuildGuide();
            BuildWave();
            BuildQuestHud();
            BuildNotices();
            BuildPhoto();
            BuildPicture();
            BuildDialogue();
            BuildChoices();
            BuildPanels();
            BuildQuestTop();
            BuildFade();
            BuildFlash();

            host.AddComponent<MuseumUIDriver>().Bind(Tick, LateTick);
            Layout();
            hud.gameObject.SetActive(false);
            RefreshHud();
        }

        /// <summary>Per-frame upkeep. The game calls this at the top of its update; the interface also ticks itself if the game does not.</summary>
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
            TickDialogue(dt);
            TickQuestHud(now, dt);
            TickPicture(now, dt);
            TickPhoto(now, dt);
            if (!hudLive) return;
            TickControls(now, dt);
            if (activeWave) TickWave(now, dt);
        }

        /// <summary>After every script and coroutine has had its turn this frame, and after the camera has moved.</summary>
        private void LateTick()
        {
            DialogueKeys();
            PlacePins();
        }

        // ------------------------------------------------------------------ HUD state

        /// <summary>Shows the play HUD for a running session, or puts it away when the session ends.</summary>
        public void ShowHud(bool show)
        {
            hudShown = show;
            ResetTouch();
            // Notices that belong to the session must not linger behind the menu that follows it.
            if (!show) { Hint(null); HideChapter(); }
            RefreshHud();
        }

        public void ResetTouch()
        {
            move.ResetInput();
            look.ResetInput();
            stickRun = stickLock = runLocked = false;
            PaintRun();
            Sprint(false);
        }

        /// <summary>The game reports whether the visitor is actually running; the stick and its run mark light up.</summary>
        public void Sprint(bool on)
        {
            if (on == sprinting) return;
            sprinting = on;
            knobImage.color = on ? MuseumKit.Brass : new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .92f);
            Show(stickRunRing, on);
            PaintRun();
        }

        public void OfferShortcut(bool visible) => Show(skipStreet, visible);

        public void Location(string name) => location.text = MuseumKit.Upper(name);

        public void Objective(string value)
        {
            value ??= "";
            if (objective.text == value) return;
            objective.text = value;
            if (hudLive && !activeWave) MuseumKit.Pulse(status);
        }

        /// <summary>Progress pips beside the objective. total 0 hides them.</summary>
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
            // Pips are right-aligned; the place name gives up exactly the room they need.
            pipRoom = total > 0 ? total * 15f + 8f : 0f;
            ((RectTransform)location.transform.parent).sizeDelta = new Vector2(status.sizeDelta.x - 88f - pipRoom, 18f);
        }

        /// <summary>Short secondary line under the status card; null or empty hides it.</summary>
        public void Direction(string value)
        {
            hasDirection = !string.IsNullOrEmpty(value);
            if (hasDirection && directionText.text != value)
            {
                directionText.text = value;
                directionChip.sizeDelta = new Vector2(Mathf.Clamp(directionText.preferredWidth + 58f, 120f, 360f), 36f);
            }
            Show(directionChip, hasDirection && !activeWave);
        }

        /// <summary>Shows which view the camera button will leave: shoulder view or the visitor's own eyes.</summary>
        public void CameraLabel(bool third) => cameraIcon.sprite = MuseumIcons.Get(third ? "person" : "eye");

        /// <summary>Names the action available right now on the contextual button; null removes the button.</summary>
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
            if (available && hudLive && !activeWave) MuseumMotion.Scale(interact, .82f, 1f, .22f, true);
        }

        /// <summary>
        /// Pins the selected site in the world. The pin is drawn only and never takes a touch;
        /// tapping the scene beside it works like the contextual button.
        /// </summary>
        public void SetMarker(MuseumSite site, Camera eyes)
        {
            markerEyes = eyes;
            if (site == markerSite) return;
            markerSite = site;
            if (site) interactIcon.sprite = MuseumIcons.Get(ActionIcon(site.action));
        }

        private static string ActionIcon(SiteAction action) => action switch
        {
            SiteAction.Arrive => "walk",
            SiteAction.Diary => "notebook",
            SiteAction.Clue => "talk",
            SiteAction.Map => "map",
            SiteAction.Water => "water",
            SiteAction.Telegram => "telegraph",
            SiteAction.Supply => "supply",
            SiteAction.Panorama => "eye",
            SiteAction.Keeper => "talk",
            _ => "interact"
        };

        /// <summary>
        /// The single place that decides what is on screen. Play controls show only while the
        /// HUD is wanted and nothing covers it (panel, card, dialogue or letterbox); the guided
        /// tour and the panorama defence each swap in their own controls.
        /// </summary>
        private void RefreshHud()
        {
            bool live = hudShown && sheet == null && !dialogueOn && !letterboxOn;
            if (live != hudLive)
            {
                hudLive = live;
                hudGroup.blocksRaycasts = hudGroup.interactable = live;
                if (live)
                {
                    hud.gameObject.SetActive(true); scrims.gameObject.SetActive(true);
                    MuseumMotion.Alpha(hudGroup, 1f, .24f);
                    MuseumMotion.Alpha(scrimGroup, 1f, .24f);
                }
                else
                {
                    MuseumMotion.Alpha(hudGroup, 0f, .14f, true);
                    MuseumMotion.Alpha(scrimGroup, 0f, .14f, true);
                    stickRun = stickLock = runLocked = false;
                    PaintRun();
                }
            }
            bool walking = live && !activeGuide && !activeWave;
            Show(look, live);
            // With a mouse there is no stick: the whole scene is the look pad and the keys do the walking.
            // the stick stays in its place during the guided ride; pushing it takes the walk over (MuseumGame.Advance).
            bool stick = (walking || live && activeGuide && !activeWave) && touchSeen;
            Show(move, stick);
            Show(stickBase, stick);
            Show(cameraButton, !activeGuide && !activeWave);
            Show(jumpButton, !activeGuide && !activeWave);
            Show(notebookButton, !activeWave);
            Show(status, !activeWave);
            Show(directionChip, hasDirection && !activeWave);
            Show(interact, hasInteraction && !activeWave);
            Show(guide, activeGuide && !activeWave);
            Show(waveRoot, activeWave);
            // no key reminders there, so the screen reads the same as on a phone.
            Show(keys, !touchSeen && !activeGuide && !activeWave && !MuseumEdition.TourOnly);
            if (hintOn) PlaceHint();
            if (!live || activeWave) { markerOn = false; Show(marker, false); }
            RefreshWaypoint();
            RefreshQuestHud(live, walking);
            RefreshPhoto(live, walking);
        }

        private void TickControls(float now, float dt)
        {
            // The stick waits dimmed in its place and lights up when held.
            float glow = move.Held || HandsFree ? 1f : .46f;
            if (!Mathf.Approximately(stickGroup.alpha, glow)) stickGroup.alpha = Mathf.MoveTowards(stickGroup.alpha, glow, dt * 6f);
            Steer(dt);

            // A run the story holds on lets go once the visitor has stopped for a moment.
            if (runLocked)
            {
                runIdle = move.Held ? 0f : runIdle + dt;
                if (runIdle > 1.4f) { runLocked = false; PaintRun(); }
            }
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

        /// <summary>
        /// Holds the run on, or lets it go: the story's one run against a clock leaves the thumbs free to steer and turn.
        /// It lets go by itself once the visitor stands still.
        /// </summary>
        public void LockRun(bool on)
        {
            runLocked = on; runIdle = 0f;
            PaintRun();
        }

        /// <summary>Lets go of a run held on the mark (a scripted moment takes the controls, or the session pauses).</summary>
        public void EndHandsFree()
        {
            if (!stickLock) return;
            stickLock = false;
            PaintRun();
        }

        /// <summary>
        /// The stick's run (auto-sprint lock): the thumb pushed up beyond the rim runs while it stays there. A thumb that started on
        /// the stick and slid on onto the run mark holds the run: it steers anywhere meanwhile, and once it lifts the visitor
        /// runs on hands-free toward where the view looks. Pulling the stick back, or a new touch on it, ends the held run.
        /// (review: a touch that landed on the mark locked at once, and lifting the thumb dropped the run,
        /// keeping sprint latched).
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
            // The mark shows itself as the thumb pushes forward, and stays while it holds the run.
            float shown = stickLock || runLocked ? 1f : move.Held ? Mathf.InverseLerp(.35f, 1f, thumb.y) : 0f;
            if (!Mathf.Approximately(sprintGroup.alpha, shown)) sprintGroup.alpha = Mathf.MoveTowards(sprintGroup.alpha, shown, dt * 8f);
            if (changed) PaintRun();
        }

        private void PaintRun()
        {
            bool lit = stickRun || stickLock || runLocked || sprinting;
            sprintPlate.color = lit ? MuseumKit.Brass : MuseumKit.Night;
            sprintIcon.color = lit ? MuseumKit.BrassInk : MuseumKit.Parchment;
            Show(sprintLock, stickLock || runLocked);
        }

        private void OnSceneTap(Vector2 position)
        {
            if (!hudLive || !markerOn || activeWave) return;
            if ((position - markerScreen).sqrMagnitude > 76f * 76f * unit * unit) return;
            MuseumSound.Play(Cue.Tap);
            MuseumSound.Haptic(0);
            game.Interact();
        }

        // ------------------------------------------------------------------ metrics and layout

        /// <summary>
        /// Review tools draw the interface outside play mode, into a picture of a size of their choosing
        /// (Assets/Editor/FaceProbe.cs). Never set in the game: the screen is measured as before.
        /// </summary>
        internal static Vector2Int ReviewScreen;

        private void Measure()
        {
            bool review = ReviewScreen.x > 0 && ReviewScreen.y > 0;
            lastWidth = review ? ReviewScreen.x : Screen.width;
            lastHeight = review ? ReviewScreen.y : Screen.height;
            lastSafe = review ? new Rect(0, 0, lastWidth, lastHeight) : Screen.safeArea;
            float w = Mathf.Max(1, lastWidth), h = Mathf.Max(1, lastHeight);
            // The same blend of width and height scaling the canvas scaler applies.
            unit = Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(w / Reference.x, 2f), Mathf.Log(h / Reference.y, 2f), MatchHeight));
            screen = new Vector2(w, h) / unit;
            safeRect = new Rect(lastSafe.x / unit, lastSafe.y / unit, lastSafe.width / unit, lastSafe.height / unit);
            if (safeRect.width < 10f || safeRect.height < 10f) safeRect = new Rect(0, 0, screen.x, screen.y);
        }

        /// <summary>Fits every layer to the current screen and notch. Runs at start and whenever either changes.</summary>
        private void Layout()
        {
            Measure();
            canvas.scaleFactor = unit;
            FitSafe(safe); FitSafe(dialogueHost); FitSafe(sheetHost);
            // Sheets keep clear of the notch at the sides but may use the full height.
            tallHost.anchorMin = new Vector2(sheetHost.anchorMin.x, 0f);
            tallHost.anchorMax = new Vector2(sheetHost.anchorMax.x, 1f);

            chapter.sizeDelta = new Vector2(Mathf.Min(780f, safeRect.width - 32f), chapter.sizeDelta.y);
            float statusWidth = Mathf.Clamp(safeRect.width * .37f, 330f, 430f);
            status.sizeDelta = new Vector2(statusWidth, 84f);
            ((RectTransform)location.transform.parent).sizeDelta = new Vector2(statusWidth - 88f - pipRoom, 18f);

            // The stick stands in one place at the bottom left of the safe area; a touch that starts around it takes it.
            var centre = new Vector2(safeRect.xMin + StickAt.x, safeRect.yMin + StickAt.y);
            ((RectTransform)move.transform).anchoredPosition = centre;
            move.Fix(stickBase, centre, StickTravel);

            LayoutBars();
            LayoutWave();
            LayoutGuide();
            LayoutSheet();
            LayoutQuestHud();
            LayoutPicture();
            LayoutPhoto();
        }

        private void FitSafe(RectTransform rect)
        {
            rect.anchorMin = new Vector2(safeRect.xMin / screen.x, safeRect.yMin / screen.y);
            rect.anchorMax = new Vector2(safeRect.xMax / screen.x, safeRect.yMax / screen.y);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        // ------------------------------------------------------------------ construction

        private void BuildScrims()
        {
            // Faint gradients at the top and bottom keep the HUD readable over bright halls without boxing it in.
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
            // The look pad lies under everything, so any touch that misses a control turns the view.
            var pad = Full(root, "Look pad");
            Picture(pad, null, Color.clear).raycastTarget = true;
            look = pad.gameObject.AddComponent<ArchiveTouch>();
            look.SetMode(canvas, true, null);
            look.Tapped = OnSceneTap;

            // The left thumb's stick: a touch that starts in the square around it takes it (Layout puts both in place).
            var zone = MuseumKit.Place(root, "Move zone", Vector2.zero, new Vector2(.5f, .5f), StickAt, new Vector2(StickCatch, StickCatch));
            Picture(zone, null, Color.clear).raycastTarget = true;
            move = zone.gameObject.AddComponent<ArchiveTouch>();
            // With the stick already held, another finger in this zone turns the view instead of being lost.
            move.Overflow = look;
        }

        private void BuildWorld()
        {
            // Things that move every frame live on their own canvas, so they never force the HUD to rebuild.
            world = Full(root, "World pins");
            world.gameObject.AddComponent<Canvas>().vertexColorAlwaysGammaSpace = true;

            stickBase = MuseumKit.Place(world, "Stick", Vector2.zero, new Vector2(.5f, .5f), StickAt, new Vector2(StickSize, StickSize));
            stickGroup = MuseumKit.Group(stickBase);
            stickGroup.alpha = .46f; stickGroup.blocksRaycasts = false;
            Picture(Centre(stickBase, "Plate", StickSize - 8f), MuseumSprites.Disc, new Color(.02f, .04f, .036f, .40f));
            // A clear rim: the edge the thumb pushes past to run.
            Picture(Centre(stickBase, "Rim", StickSize - 4f), MuseumSprites.Ring(.05f), new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .72f));
            stickRunRing = Picture(Centre(stickBase, "Run rim", StickSize + 10f), MuseumSprites.Ring(.06f), MuseumKit.Brass);
            stickRunRing.gameObject.SetActive(false);
            // The run mark above the stick, where a thumb pushed on up slides to hold the run.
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

            BuildWaypoint();
        }

        private void BuildHud()
        {
            hud = Full(safe, "Play HUD");
            hudGroup = MuseumKit.Group(hud);
            hudGroup.alpha = 0f; hudGroup.blocksRaycasts = hudGroup.interactable = false;

            // Top-left: where you are and what to do next.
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

            // Top-right: the two things reached for least often during play.
            HudButton(hud, "Pause", "pause", Vector2.one, Vector2.one, new Vector2(-Edge, -14), 56, game.ShowPause);
            notebookButton = HudButton(hud, "Notebook", "notebook", Vector2.one, Vector2.one, new Vector2(-Edge - 66, -14), 56, game.ShowNotebook);

            // Bottom-right: the right thumb's cluster. The jump sits in the corner (where the run button was before the run
            // moved onto the stick,), the camera toggle beside it, and the contextual action appears just
            // above, where the thumb already rests.
            // the jump (Space on a keyboard).
            skipStreet = MuseumKit.Tap(hud, "Skip street", "Müze girişine geç", Vector2.one, Vector2.one,
                new Vector2(-Edge, -84), new Vector2(196, 48), game.SkipStreet, false, "next");
            skipStreet.gameObject.SetActive(false);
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

        /// <summary>Compact key reminders for desktop review; they disappear for good at the first touch.</summary>
        private void BuildKeys()
        {
            keys = MuseumKit.Place(hud, "Key hints", Vector2.zero, Vector2.zero, new Vector2(Edge, Edge - 2), new Vector2(700, 30));
            string[] caps = { "WASD", "Shift", "E", "V", "Tab", "Esc" };
            string[] uses = { "Yürü", "Koş", "İncele", "Kamera", "Defter", "Duraklat" };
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

        // ------------------------------------------------------------------ small builders shared by every part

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

        /// <summary>Translucent night surface with a brass hairline and soft shadow: the HUD's standard backing.</summary>
        private static RectTransform Glass(RectTransform rect, float radius)
        {
            MuseumKit.Fill(rect, MuseumKit.Night, radius);
            MuseumKit.Outline(rect, MuseumKit.Line, radius, 1f);
            MuseumKit.Shadow(rect, radius, 14f, 4f, .34f);
            return rect;
        }

        /// <summary>Round icon button in the HUD's glass style.</summary>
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
