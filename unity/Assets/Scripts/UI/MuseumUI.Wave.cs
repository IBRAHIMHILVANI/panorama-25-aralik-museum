using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// The two modes that replace the walking controls: the guided-tour transport bar and
    /// the panorama defence HUD (four neighbourhood cards, the aid reserve, wave and time,
    /// and three orders). The defence HUD reads the running game every frame, so bars and
    /// countdowns move smoothly, but text is rewritten only when a number actually changes.
    /// </summary>
    internal sealed partial class MuseumUI
    {
        // The three orders, indexed by PanoramaGame.Shelter, Mend and Relief.
        private static readonly int[] OrderCost = { PanoramaGame.ShelterCost, PanoramaGame.RepairCost, PanoramaGame.AidCost };
        private static readonly string[] OrderName = { "Sığınak", "Onar", "Yardım yolla" };
        private static readonly string[] OrderIcon = { "shield", "repair", "aid" };
        private static readonly string[] WaveHints = { "Bir yön seç, uyarıları izle", "Bu mahalle destek bekliyor", "Sığınak hazır" };
        private static readonly string[] Numbers = new string[100];
        private static readonly string[] Countdown = new string[16];

        private RectTransform guide, waveRoot, waveHint;
        private Image guideIcon;
        private Text guideState, guideSpeedText, waveHintText;
        // the bar has a speed button now; it stands clear of the stick, which stays on screen during the ride.
        private const float GuideWidth = 604f, GuideStickGap = 14f;

        private Text waveLabel, waveSeconds, reserveText;
        private Image waveRing;
        private readonly Image[] wavePips = new Image[3];

        private readonly RectTransform[] sectorCard = new RectTransform[4];
        private readonly RectTransform[] sectorFill = new RectTransform[4], sectorFuse = new RectTransform[4];
        private readonly Image[] sectorFillImage = new Image[4], sectorChosen = new Image[4], sectorAlarm = new Image[4], sectorBadge = new Image[4];
        private readonly Text[] sectorName = new Text[4], sectorHealth = new Text[4], sectorState = new Text[4];
        private readonly int[] shownHealth = new int[4], shownState = new int[4], shownLeft = new int[4];
        private readonly float[] fuseSpan = new float[4];
        private readonly RectTransform[] orderTile = new RectTransform[3];
        private readonly CanvasGroup[] orderGroup = new CanvasGroup[3];
        private readonly bool[] orderReady = new bool[3];

        private PanoramaGame waveData;
        private int waveSector, shownSector, shownSeconds, shownReserve, shownWave, shownHint;
        private bool badgeRoom = true;

        // ------------------------------------------------------------------ guided tour

        /// <summary>Swaps the walking controls for the guided-tour bar.</summary>
        public void SetGuide(bool on)
        {
            activeGuide = on;
            if (on) ResetTouch();
            RefreshHud();
        }

        /// <summary>Shows whether the guided tour is paused.</summary>
        public void GuidePause(bool paused)
        {
            guideIcon.sprite = MuseumIcons.Get(paused ? "play" : "pause");
            guideState.text = paused ? "Duraklatıldı" : "Rehber yürüyor";
        }

        /// <summary>The guided ride's speed on its button: "Hız 1×", "Hız 2×" …</summary>
        public void GuideSpeed(float times) => guideSpeedText.text = "Hız " + times.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "×";

        /// <summary>
        /// in a tour the notebook button opens the stops of the museum (MuseumGame.ShowNotebook), so it shows
        /// the map there; in a story it is the notebook.
        /// </summary>
        public void TourMap(bool tour) => IconOf(notebookButton, "notebook").sprite = MuseumIcons.Get(tour ? "map" : "notebook");

        private void BuildGuide()
        {
            var bottom = new Vector2(.5f, 0f);
            var left = new Vector2(0f, .5f);
            guide = Glass(MuseumKit.Place(hud, "Guided tour", bottom, bottom, new Vector2(0f, Edge), new Vector2(GuideWidth, 76f)), 38f);
            MuseumKit.Tap(guide, "Previous stop", null, left, left, new Vector2(10f, 0f), new Vector2(56f, 56f), () => game.GuideAdvance(-1), false, "back");
            var toggle = MuseumKit.Tap(guide, "Pause or resume", null, left, left, new Vector2(76f, 0f), new Vector2(60f, 60f), game.GuideToggle, true, "pause");
            guideIcon = IconOf(toggle, "pause");
            MuseumKit.Tap(guide, "Next stop", null, left, left, new Vector2(146f, 0f), new Vector2(56f, 56f), () => game.GuideAdvance(1), false, "next");
            MuseumKit.Kicker(MuseumKit.Place(guide, "Caption", left, left, new Vector2(214f, 11f), new Vector2(120f, 16f)), "Rehberli tur", MuseumKit.Brass);
            guideState = MuseumKit.Write(MuseumKit.Place(guide, "State", left, left, new Vector2(214f, -11f), new Vector2(120f, 22f)),
                "Rehber yürüyor", MuseumKit.Type.Label, MuseumKit.Parchment, TextAnchor.MiddleLeft);
            MuseumKit.Fit(guideState, 11);
            // One tap goes round the speeds; the label says the one in force.
            var speed = MuseumKit.Tap(guide, "Speed", "Hız 1×", left, left, new Vector2(344f, 0f), new Vector2(84f, 56f), () => game.GuideFaster(0), false);
            guideSpeedText = speed.GetComponentInChildren<Text>();
            var right = new Vector2(1f, .5f);
            MuseumKit.Tap(guide, "Walk freely", "Serbest gez", right, right, new Vector2(-10f, 0f), new Vector2(156f, 56f), game.SwitchTour, false, "walk");
            guide.gameObject.SetActive(false);
        }

        /// <summary>
        /// The guide bar at the bottom, moved right as far as it must to keep clear of the stick at the bottom left; on a screen too
        /// narrow for both side by side (a 4:3 tablet) it stands centred just above the stick instead.
        /// </summary>
        private void LayoutGuide()
        {
            float clear = StickAt.x + StickSize * .5f + GuideStickGap + GuideWidth * .5f - safeRect.width * .5f;
            float room = (safeRect.width - GuideWidth) * .5f - Edge;
            guide.anchoredPosition = clear <= room ? new Vector2(Mathf.Max(0f, clear), Edge) : new Vector2(0f, StickAt.y + StickSize * .5f + GuideStickGap);
        }

        // ------------------------------------------------------------------ panorama defence

        /// <summary>Switches the panorama defence HUD on or off.</summary>
        public void Wave(bool active)
        {
            activeWave = active;
            if (active)
            {
                // Forget what was on screen so the first reading of the new wave repaints everything.
                shownSector = shownSeconds = shownReserve = shownWave = shownHint = -1;
                for (int i = 0; i < 4; i++) { shownHealth[i] = shownState[i] = shownLeft[i] = -1; fuseSpan[i] = 1f; }
                for (int i = 0; i < 3; i++) { orderReady[i] = true; orderGroup[i].alpha = 1f; }
            }
            else waveData = null;
            RefreshHud();
        }

        /// <summary>Hands the HUD the running wave and the neighbourhood the visitor is facing.</summary>
        public void WaveData(PanoramaGame data, int sector)
        {
            waveData = data;
            waveSector = sector;
            if (activeWave) TickWave(Time.unscaledTime, 0f);
        }

        private void TickWave(float now, float dt)
        {
            var data = waveData;
            if (data == null) return;

            int seconds = Mathf.Clamp(Mathf.CeilToInt(data.Duration - data.Time), 0, Numbers.Length - 1);
            if (seconds != shownSeconds) { shownSeconds = seconds; waveSeconds.text = Numbers[seconds] ??= seconds.ToString(); }
            waveRing.fillAmount = Mathf.Clamp01(1f - data.Time / Mathf.Max(1f, data.Duration));
            if (data.Wave != shownWave)
            {
                shownWave = data.Wave;
                waveLabel.text = "DALGA " + data.Wave + " / 3";
                for (int i = 0; i < wavePips.Length; i++)
                    wavePips[i].color = i < data.Wave - 1 ? MuseumKit.Brass : i == data.Wave - 1 ? MuseumKit.Parchment : new Color(1f, 1f, 1f, .16f);
            }
            if (data.Reserve != shownReserve)
            {
                bool spent = shownReserve >= 0;
                shownReserve = data.Reserve;
                reserveText.text = data.Reserve.ToString();
                if (spent) MuseumKit.Pulse((RectTransform)reserveText.transform);
            }

            bool sectorChanged = waveSector != shownSector;
            shownSector = waveSector;
            float breath = MuseumMotion.Reduced ? 1f : .45f + .55f * Mathf.Abs(Mathf.Sin(now * 5.5f));
            for (int i = 0; i < 4; i++)
            {
                int health = data.Health[i];
                if (health != shownHealth[i])
                {
                    bool first = shownHealth[i] < 0, hit = !first && health < shownHealth[i];
                    shownHealth[i] = health;
                    sectorHealth[i].text = Numbers[Mathf.Clamp(health, 0, Numbers.Length - 1)] ??= health.ToString();
                    sectorFillImage[i].color = health > 60 ? MuseumKit.Success : health > 30 ? MuseumKit.Amber : MuseumKit.Danger;
                    if (hit) { MuseumKit.Shake(sectorCard[i]); MuseumSound.Haptic(1); }
                    if (first) sectorFill[i].localScale = new Vector3(Mathf.Clamp01(health / 100f), 1f, 1f);
                }
                float fill = sectorFill[i].localScale.x, target = Mathf.Clamp01(health / 100f);
                if (!Mathf.Approximately(fill, target)) sectorFill[i].localScale = new Vector3(Mathf.MoveTowards(fill, target, dt * .9f), 1f, 1f);

                bool warned = data.Deadline[i] >= 0f, sheltered = warned && data.Prepared(i);
                int state = !warned ? 0 : sheltered ? 2 : 1;
                float left = warned ? Mathf.Max(0f, data.Deadline[i] - data.Time) : 0f;
                int leftSeconds = Mathf.Clamp(Mathf.CeilToInt(left), 0, Countdown.Length - 1);
                if (state != shownState[i] || leftSeconds != shownLeft[i] || sectorChanged)
                {
                    // A new warning sets the length of the fuse; it then burns down to the moment of impact.
                    if (warned && shownState[i] <= 0) fuseSpan[i] = Mathf.Max(left, .5f);
                    shownState[i] = state; shownLeft[i] = leftSeconds;
                    sectorState[i].text = state == 0 ? "Sakin" : state == 2 ? "Sığınak hazır" : Countdown[leftSeconds] ??= "Uyarı · " + leftSeconds + " sn";
                    sectorState[i].color = state == 0 ? MuseumKit.Pale : state == 2 ? MuseumKit.Success : MuseumKit.Danger;
                    Show(sectorAlarm[i], state == 1);
                    Show(sectorFuse[i], warned);
                    Show(sectorBadge[i], warned && badgeRoom);
                    if (warned)
                    {
                        sectorBadge[i].sprite = MuseumIcons.Get(sheltered ? "shield" : "warning");
                        sectorBadge[i].color = sheltered ? MuseumKit.Success : MuseumKit.Danger;
                    }
                    bool chosen = i == waveSector;
                    Show(sectorChosen[i], chosen);
                    sectorName[i].color = chosen ? MuseumKit.Brass : MuseumKit.Parchment;
                }
                if (!warned) continue;
                sectorFuse[i].localScale = new Vector3(Mathf.Clamp01(left / fuseSpan[i]), 1f, 1f);
                if (state == 1) sectorAlarm[i].canvasRenderer.SetAlpha(breath);
            }

            // An order the rules would turn down right now is dimmed, but still answers a press so the game can say why.
            bool inRange = waveSector >= 0 && waveSector < 4;
            bool threatened = inRange && data.Deadline[waveSector] >= 0f;
            for (int order = 0; order < orderTile.Length; order++) SetOrder(order, data.Can(order, waveSector));

            int hintIndex = !threatened ? 0 : data.Prepared(waveSector) ? 2 : 1;
            if (hintIndex != shownHint)
            {
                shownHint = hintIndex;
                waveHintText.text = WaveHints[hintIndex];
                waveHint.sizeDelta = new Vector2(waveHintText.preferredWidth + 62f, 36f);
            }
        }

        private void SetOrder(int index, bool ready)
        {
            if (orderReady[index] == ready) return;
            orderReady[index] = ready;
            orderGroup[index].alpha = ready ? 1f : .42f;
        }

        private void LayoutWave()
        {
            // Four cards on the left and three orders on the right share the bottom band; both give way on narrow screens.
            float tile = safeRect.width < 880f ? 86f : 100f;
            float orders = tile * 3f + 16f;
            float card = Mathf.Clamp((safeRect.width - Edge * 2f - orders - 22f - 24f) / 4f, 92f, 152f);
            // A narrow card has no room for the warning badge beside the name; its red frame, state line and fuse still say it.
            badgeRoom = card >= 124f;
            for (int i = 0; i < 4; i++)
            {
                // A card caught mid-shake would otherwise be put back where the shake began.
                MuseumMotion.Settle(sectorCard[i]);
                sectorCard[i].anchoredPosition = new Vector2(Edge + i * (card + 8f), Edge);
                sectorCard[i].sizeDelta = new Vector2(card, 90f);
                sectorName[i].rectTransform.offsetMax = new Vector2(badgeRoom ? -64f : -46f, -9f);
                if (!badgeRoom) Show(sectorBadge[i], false);
            }
            for (int i = 0; i < 3; i++)
            {
                MuseumMotion.Settle(orderTile[i]);
                orderTile[i].anchoredPosition = new Vector2(-Edge - (2 - i) * (tile + 8f), Edge);
                orderTile[i].sizeDelta = new Vector2(tile, 90f);
            }
        }

        private void BuildWave()
        {
            waveRoot = Full(hud, "Panorama defence");
            var top = new Vector2(.5f, 1f);
            var left = new Vector2(0f, .5f);

            // Top centre: time left, which wave this is, and what remains in the reserve.
            var bar = Glass(MuseumKit.Place(waveRoot, "Wave status", top, top, new Vector2(0f, -14f), new Vector2(452f, 60f)), 30f);
            var clock = MuseumKit.Place(bar, "Time", left, left, new Vector2(9f, 0f), new Vector2(44f, 44f));
            Picture(Full(clock, "Track"), MuseumSprites.Ring(.16f), new Color(1f, 1f, 1f, .14f));
            waveRing = Picture(Full(clock, "Left"), MuseumSprites.Ring(.16f), MuseumKit.Brass);
            waveRing.type = Image.Type.Filled; waveRing.fillMethod = Image.FillMethod.Radial360;
            waveRing.fillOrigin = (int)Image.Origin360.Top; waveRing.fillClockwise = false;
            waveSeconds = MuseumKit.Label(clock, "", MuseumKit.Type.Label, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
            waveLabel = MuseumKit.Kicker(MuseumKit.Place(bar, "Wave", left, left, new Vector2(66f, 9f), new Vector2(150f, 16f)), "", MuseumKit.Brass);
            for (int i = 0; i < wavePips.Length; i++)
                wavePips[i] = MuseumKit.Fill(MuseumKit.Place(bar, "Wave pip", left, left, new Vector2(66f + i * 30f, -12f), new Vector2(24f, 5f)), Color.white, 2.5f);
            MuseumKit.Fill(MuseumKit.Place(bar, "Divider", left, left, new Vector2(232f, 0f), new Vector2(1f, 32f)), MuseumKit.Line, 0f);
            var crate = MuseumKit.Icon(bar, "supply", 24f, MuseumKit.Brass).rectTransform;
            crate.anchorMin = crate.anchorMax = left; crate.anchoredPosition = new Vector2(264f, 0f);
            MuseumKit.Kicker(MuseumKit.Place(bar, "Reserve caption", left, left, new Vector2(288f, 11f), new Vector2(150f, 16f)), "Yardım stoku", MuseumKit.Pale);
            reserveText = MuseumKit.Write(MuseumKit.Place(bar, "Reserve", left, left, new Vector2(288f, -10f), new Vector2(120f, 26f)),
                "", MuseumKit.Type.Heading - 1, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);

            waveHint = Glass(MuseumKit.Place(waveRoot, "Wave hint", Vector2.zero, Vector2.zero, new Vector2(Edge, Edge + 100f), new Vector2(280f, 36f)), 18f);
            var bulb = MuseumKit.Icon(waveHint, "hint", 18f, MuseumKit.Brass).rectTransform;
            bulb.anchorMin = bulb.anchorMax = left; bulb.anchoredPosition = new Vector2(24f, 0f);
            waveHintText = MuseumKit.Write(MuseumKit.Box(waveHint, "Text", Vector2.zero, Vector2.one, new Vector2(42f, 0f), new Vector2(-16f, 0f)),
                "", MuseumKit.Type.Label, MuseumKit.Parchment, TextAnchor.MiddleLeft);
            waveHintText.horizontalOverflow = HorizontalWrapMode.Overflow;

            for (int i = 0; i < 4; i++) BuildSector(i);
            for (int i = 0; i < 3; i++) BuildOrder(i);
            waveRoot.gameObject.SetActive(false);
        }

        /// <summary>One neighbourhood: name, strength bar, state line, and a fuse that burns while a warning is live.</summary>
        private void BuildSector(int index)
        {
            var card = MuseumKit.Place(waveRoot, "Sector " + PanoramaGame.Names[index], Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(150f, 90f));
            sectorCard[index] = card;
            var face = MuseumKit.Fill(card, MuseumKit.Night, 16f, true);
            MuseumKit.Outline(card, MuseumKit.Line, 16f, 1f);
            MuseumKit.Shadow(card, 16f, 14f, 4f, .34f);
            sectorChosen[index] = MuseumKit.Outline(card, MuseumKit.Brass, 16f, 2.5f);
            sectorAlarm[index] = MuseumKit.Outline(MuseumKit.Box(card, "Alarm", Vector2.zero, Vector2.one, new Vector2(-4f, -4f), new Vector2(4f, 4f)), MuseumKit.Danger, 20f, 2.5f);
            var button = card.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
            card.gameObject.AddComponent<MuseumPress>();
            button.onClick.AddListener(() =>
            {
                MuseumSound.Play(Cue.Tap);
                MuseumSound.Haptic(0);
                game.SetSector(index);
            });

            var topLeft = new Vector2(0f, 1f);
            sectorName[index] = MuseumKit.Write(MuseumKit.Box(card, "Name", topLeft, Vector2.one, new Vector2(13f, -32f), new Vector2(-64f, -9f)),
                PanoramaGame.Names[index], MuseumKit.Type.Button, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);
            MuseumKit.Fit(sectorName[index], 12);
            sectorHealth[index] = MuseumKit.Write(MuseumKit.Place(card, "Strength", Vector2.one, Vector2.one, new Vector2(-12f, -9f), new Vector2(34f, 23f)),
                "", MuseumKit.Type.Button, MuseumKit.Parchment, TextAnchor.MiddleRight, true);
            sectorBadge[index] = MuseumKit.Icon(card, "warning", 18f, MuseumKit.Danger);
            var badge = sectorBadge[index].rectTransform;
            badge.anchorMin = badge.anchorMax = Vector2.one; badge.anchoredPosition = new Vector2(-56f, -21f);

            var track = MuseumKit.Box(card, "Strength bar", Vector2.zero, new Vector2(1f, 0f), new Vector2(13f, 36f), new Vector2(-13f, 44f));
            MuseumKit.Fill(track, new Color(1f, 1f, 1f, .12f), 4f);
            sectorFill[index] = Full(track, "Level");
            sectorFill[index].pivot = new Vector2(0f, .5f);
            sectorFillImage[index] = MuseumKit.Fill(sectorFill[index], MuseumKit.Success, 4f);
            sectorState[index] = MuseumKit.Write(MuseumKit.Box(card, "State", Vector2.zero, new Vector2(1f, 0f), new Vector2(13f, 12f), new Vector2(-13f, 32f)),
                "Sakin", MuseumKit.Type.Caption, MuseumKit.Pale, TextAnchor.MiddleLeft, true);
            MuseumKit.Fit(sectorState[index], 10);
            var fuse = MuseumKit.Box(card, "Fuse", Vector2.zero, new Vector2(1f, 0f), new Vector2(16f, 6f), new Vector2(-16f, 9f));
            // The fuse shrinks toward its left end, so it pivots there; the insets are restated because moving the pivot shifts them.
            fuse.pivot = new Vector2(0f, .5f);
            fuse.offsetMin = new Vector2(16f, 6f); fuse.offsetMax = new Vector2(-16f, 9f);
            MuseumKit.Fill(fuse, MuseumKit.Danger, 1.5f);
            sectorFuse[index] = fuse;

            sectorChosen[index].gameObject.SetActive(false);
            sectorAlarm[index].gameObject.SetActive(false);
            sectorBadge[index].gameObject.SetActive(false);
            fuse.gameObject.SetActive(false);
        }

        /// <summary>One order: pictogram, name and what it costs from the reserve.</summary>
        private void BuildOrder(int index)
        {
            bool main = index == 2;
            var corner = new Vector2(1f, 0f);
            var tile = MuseumKit.Place(waveRoot, "Order " + OrderName[index], corner, corner, Vector2.zero, new Vector2(100f, 90f));
            orderTile[index] = tile;
            orderGroup[index] = MuseumKit.Group(tile);
            var face = MuseumKit.Fill(tile, main ? MuseumKit.Brass : MuseumKit.Night, 16f, true);
            if (!main) MuseumKit.Outline(tile, MuseumKit.Line, 16f, 1f);
            MuseumKit.Shadow(tile, 16f, 14f, 4f, .36f);
            var button = tile.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
            tile.gameObject.AddComponent<MuseumPress>();
            button.onClick.AddListener(() =>
            {
                MuseumSound.Play(Cue.Tap);
                MuseumSound.Haptic(0);
                game.WaveOrder(index);
            });

            var ink = main ? MuseumKit.BrassInk : MuseumKit.Parchment;
            MuseumKit.Icon(tile, OrderIcon[index], 30f, main ? MuseumKit.BrassInk : MuseumKit.Brass).rectTransform.anchoredPosition = new Vector2(0f, 21f);
            var name = MuseumKit.Write(MuseumKit.Box(tile, "Name", Vector2.zero, new Vector2(1f, 0f), new Vector2(5f, 26f), new Vector2(-5f, 46f)),
                OrderName[index], MuseumKit.Type.Caption, ink, TextAnchor.MiddleCenter, true);
            MuseumKit.Fit(name, 10);
            var price = MuseumKit.Place(tile, "Cost", new Vector2(.5f, 0f), new Vector2(.5f, 0f), new Vector2(0f, 7f), new Vector2(50f, 18f));
            MuseumKit.Fill(price, main ? new Color(0f, 0f, 0f, .16f) : new Color(1f, 1f, 1f, .08f), 9f);
            var crate = MuseumKit.Icon(price, "supply", 12f, ink).rectTransform;
            crate.anchoredPosition = new Vector2(-11f, 0f);
            MuseumKit.Write(MuseumKit.Box(price, "Amount", Vector2.zero, Vector2.one, new Vector2(22f, 0f), new Vector2(-4f, 0f)),
                OrderCost[index].ToString(), MuseumKit.Type.Kicker, ink, TextAnchor.MiddleLeft, true);
        }
    }
}
