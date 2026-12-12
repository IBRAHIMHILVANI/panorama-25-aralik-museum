using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    // Kandil, the lock chip, the short clocks, the loss notice and the
    // "canlandırma" label of the wave HUD.
    //
    // Two homes. The kandil, the chip and the label are built inside the play HUD (BuildQuestHud) and
    // hide with it. The clock and the loss notice are built above the panels (BuildQuestTop), so they
    // are seen over a board, a sheet, a card and a two-shot, where the play HUD is hidden.
    //
    // One rule for all of them: every hook in this file runs in every mode (the old story, a tour,
    // the title screen). Each piece is built hidden, is shown only by its own service call, and is
    // put away again as soon as the game is not in a story session of the approved story
    // (MuseumGame.HudStory), whatever was left showing.
    internal sealed partial class MuseumUI
    {
        // Sizes in canvas units (a 6-inch phone is about 1135 x 524 of them).
        private const float HudFlame = 32f;             // one flame's square on the status card; the flame itself is 28 high
        private const float HudFlamePitch = 26f;        // centre to centre
        private const float HudChipWidth = 270f;        // the chip never grows past this, so it clears the banner
        private const float HudChipHeight = 36f;
        private const float HudSocket = 26f, HudSocketPitch = 28f;
        private const int HudSockets = 5;               // sockets drawn; further glyph names are ignored
        private const float HudRing = 64f;              // the clock's ring
        private const float HudPlate = 70f;             // the dark disc behind it
        private const int HudDigits = 22;               // point size of the seconds
        private const float HudLossSeconds = 3.2f;
        private const float HudClockQuiet = .3f;        // a clock nobody has reported for this long is gone
        private const float HudSmallFlame = 22f;        // flames of the loss notice

        private static readonly Color HudUnlit = new(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .22f);
        private static readonly string[] HudSeconds = new string[1000];

        // Inside the play HUD.
        private RectTransform hudKandil, hudLock, hudWaveLabel;
        private readonly RectTransform[] hudFlameSlot = new RectTransform[Quest.Kandil];
        private readonly Image[] hudFlame = new Image[Quest.Kandil], hudFlameGlow = new Image[Quest.Kandil];
        private Text hudLockText;
        private readonly RectTransform[] hudSocket = new RectTransform[HudSockets];
        private readonly Image[] hudSocketDisc = new Image[HudSockets], hudSocketRim = new Image[HudSockets], hudSocketGlyph = new Image[HudSockets];
        private readonly string[] hudSocketName = new string[HudSockets];
        private bool hudKandilShown, hudLockOn, hudQuestUsed;
        private int hudKandilLit, hudKandilTotal, hudKandilPulse = -1, hudLockCount = -1;

        // Above the panels.
        private RectTransform hudTop, hudTopSafe, hudClock, hudClockPill, hudLossSlot, hudLoss;
        private CanvasGroup hudClockGroup, hudLossGroup;
        private Image hudClockRing;
        private Text hudClockText, hudClockCaption, hudLossTitle, hudLossReason;
        private readonly Image[] hudLossFlame = new Image[Quest.Kandil];
        private bool hudClockOn, hudClockCalled, hudClockLast, hudLossOn, hudLossFresh, hudLossSnap;
        private float hudClockIdle, hudLossLeft;
        private int hudClockShown = -1;

        // ------------------------------------------------------------------ services

        /// <summary>
        /// The three flames on the status card. Not shown before the film (<paramref name="shown"/> false).
        /// A change from more to fewer lit pulses the one that went out; if the play HUD is hidden at that
        /// moment (a dialogue line, a board) the pulse waits until the HUD is back.
        /// </summary>
        public void Kandil(int lit, int total, bool shown)
        {
            if (!hudKandil) return;
            total = Mathf.Clamp(total, 0, hudFlame.Length);
            lit = Mathf.Clamp(lit, 0, total);
            shown &= total > 0;
            // Only a change inside a run that was already on screen is an event; the first showing is not.
            if (hudKandilShown && shown && total == hudKandilTotal && lit != hudKandilLit) hudKandilPulse = lit < hudKandilLit ? lit : lit - 1;
            else if (!shown) hudKandilPulse = -1;
            hudKandilShown = shown; hudKandilLit = lit; hudKandilTotal = total;
            hudQuestUsed = true;
            for (int i = 0; i < hudFlame.Length; i++)
            {
                Show(hudFlameSlot[i], i < total);
                bool burning = i < lit;
                hudFlame[i].color = burning ? MuseumKit.Amber : HudUnlit;
                Show(hudFlameGlow[i], burning);
            }
            HudQuestApply();
        }

        /// <summary>
        /// The chip under the status card: the next lock and what it takes. glyphs are icon names
        /// (MuseumIcons first, then BoardGlyphs; an unknown name draws a dot), filled has one bit per
        /// glyph already held. A null caption hides it; glyphs may be null. At most five sockets are drawn.
        /// </summary>
        public void Lock(string caption, string[] glyphs, int filled)
        {
            if (!hudLock) return;
            hudLockOn = !string.IsNullOrEmpty(caption);
            if (hudLockOn)
            {
                hudQuestUsed = true;
                int count = glyphs == null ? 0 : Mathf.Min(glyphs.Length, HudSockets);
                bool resize = count != hudLockCount || hudLockText.text != caption;
                hudLockCount = count;
                hudLockText.text = caption;
                for (int i = 0; i < HudSockets; i++)
                {
                    Show(hudSocket[i], i < count);
                    if (i >= count) continue;
                    if (hudSocketName[i] != glyphs[i])
                    {
                        hudSocketName[i] = glyphs[i];
                        hudSocketGlyph[i].sprite = MuseumIcons.Find(glyphs[i]);
                    }
                    bool held = (filled & 1 << i) != 0;
                    hudSocketDisc[i].color = held ? MuseumKit.Brass : MuseumKit.Raised;
                    hudSocketGlyph[i].color = held ? MuseumKit.BrassInk : new Color(MuseumKit.Pale.r, MuseumKit.Pale.g, MuseumKit.Pale.b, .62f);
                    Show(hudSocketRim[i], !held);
                    // Sockets fill the chip's right end, the first one leftmost.
                    hudSocket[i].anchoredPosition = new Vector2(-(12f + HudSocket * .5f + (count - 1 - i) * HudSocketPitch), 0f);
                }
                if (resize)
                {
                    float sockets = count > 0 ? (count - 1) * HudSocketPitch + HudSocket + 8f : 0f;
                    float room = HudChipWidth - 34f - 12f - sockets;
                    float words = Mathf.Min(hudLockText.preferredWidth + 2f, room);
                    hudLockText.rectTransform.offsetMax = new Vector2(-(12f + sockets), -3f);
                    hudLock.sizeDelta = new Vector2(Mathf.Clamp(34f + words + sockets + 12f, 96f, HudChipWidth), HudChipHeight);
                }
            }
            HudQuestApply();
        }

        /// <summary>
        /// A short ring clock with whole seconds, built in BuildQuestTop: visible over the scene and over
        /// an open board (the play HUD is hidden there). Called every tick while a clock exists;
        /// total 0 or less (or a null caption) hides it, and so does 0.3 s without a call. An empty
        /// caption keeps the clock and leaves out only the caption under it.
        /// The last ten seconds turn red and beat once a second.
        /// </summary>
        public void Clock(string caption, float left, float total)
        {
            if (!hudClock) return;
            if (caption == null || total <= 0f || !game.HudStory) { HudClockShow(false); return; }
            hudClockCalled = true;
            hudQuestUsed = true;
            bool named = caption.Length > 0;
            if (named != hudClockPill.gameObject.activeSelf || (named && hudClockCaption.text != caption))
            {
                Show(hudClockPill, named);
                hudClockCaption.text = caption;
                if (named) hudClockPill.sizeDelta = new Vector2(Mathf.Clamp(hudClockCaption.preferredWidth + 22f, HudRing, 230f), 18f);
                HudClockPlace();
            }
            int seconds = Mathf.Clamp(Mathf.CeilToInt(left), 0, HudSeconds.Length - 1);
            bool last = seconds <= 10;
            if (seconds != hudClockShown)
            {
                // Each of the last ten seconds lands with a beat; nothing beats while the clock stands still behind a board.
                if (last && hudClockOn && seconds < hudClockShown) MuseumKit.Pulse(hudClock);
                hudClockShown = seconds;
                hudClockText.text = HudSeconds[seconds] ??= seconds.ToString();
            }
            if (last != hudClockLast || !hudClockOn)
            {
                hudClockLast = last;
                hudClockRing.color = last ? MuseumKit.Danger : MuseumKit.Brass;
                hudClockText.color = last ? MuseumKit.Danger : MuseumKit.Parchment;
            }
            hudClockRing.fillAmount = Mathf.Clamp01(left / total);
            HudClockShow(true);
        }

        /// <summary>
        /// A kandil went out: title StoryScript.KandilOut, the reason under it, and three small flames
        /// showing how many are left (from the last Kandil call). Built in BuildQuestTop, above the panels,
        /// so it is seen inside a two-shot, over a board and over the wave retry sheet. About three seconds.
        /// </summary>
        public void Loss(string reason)
        {
            if (!hudLoss || !game.HudStory) return;
            hudQuestUsed = true;
            hudLossTitle.text = StoryScript.KandilOut;
            hudLossReason.text = reason ?? "";
            bool said = !string.IsNullOrEmpty(reason);
            Show(hudLossReason, said);
            var title = hudLossTitle.rectTransform;
            title.offsetMin = new Vector2(66f, said ? 36f : 8f);
            title.offsetMax = new Vector2(-(16f + HudSmallFlame * hudLossFlame.Length + 12f), said ? -10f : -8f);
            for (int i = 0; i < hudLossFlame.Length; i++)
            {
                Show(hudLossFlame[i], i < hudKandilTotal);
                hudLossFlame[i].color = i < hudKandilLit ? MuseumKit.Amber : HudUnlit;
            }
            float words = Mathf.Max(hudLossTitle.preferredWidth, said ? hudLossReason.preferredWidth : 0f);
            float width = 66f + words + 14f + HudSmallFlame * hudLossFlame.Length + 16f;
            hudLoss.sizeDelta = new Vector2(Mathf.Clamp(width, 300f, Mathf.Min(470f, safeRect.width - 40f)), 72f);
            bool fresh = !hudLossOn;
            // A new notice appears in its place at once (and once more on the next tick, when what opens with it is known); one already up glides.
            if (fresh) { HudLossPlace(float.MaxValue); hudLossSnap = true; }
            hudLossOn = true; hudLossFresh = true;
            hudLoss.gameObject.SetActive(true);
            // A new notice drops in; one already up stays where it is and is marked again. The shake settles where it
            // starts, so a drop that is still under way is finished first.
            if (fresh) MuseumKit.Appear(hudLoss, .2f);
            else
            {
                MuseumMotion.Settle(hudLoss);
                hudLoss.anchoredPosition = Vector2.zero;
                MuseumMotion.Alpha(hudLossGroup, 1f, .1f);
                MuseumKit.Shake(hudLoss);
            }
        }

        // ------------------------------------------------------------------ hooks

        partial void BuildQuestHud()
        {
            // Kandil: three flames at the right end of the status card's lower band. The objective line gives them room.
            var corner = new Vector2(1f, 0f);
            float row = HudFlame + HudFlamePitch * (hudFlame.Length - 1);
            hudKandil = MuseumKit.Place(status, "Lamps", corner, corner, new Vector2(-10f, 6f), new Vector2(row, HudFlame + 2f));
            for (int i = 0; i < hudFlame.Length; i++)
            {
                var slot = MuseumKit.Place(hudKandil, "Lamp " + (i + 1), new Vector2(0f, .5f), new Vector2(.5f, .5f),
                    new Vector2(HudFlame * .5f + i * HudFlamePitch, 0f), new Vector2(HudFlame, HudFlame));
                hudFlameSlot[i] = slot;
                hudFlameGlow[i] = Picture(Centre(slot, "Glow", HudFlame * 1.45f), MuseumSprites.Glow, new Color(MuseumKit.Amber.r, MuseumKit.Amber.g, MuseumKit.Amber.b, .3f));
                hudFlame[i] = MuseumKit.Icon(slot, "flame", HudFlame, HudUnlit);
            }
            hudKandil.gameObject.SetActive(false);

            // The lock chip, where the unused direction chip would sit: under the status card.
            var topLeft = new Vector2(0f, 1f);
            var left = new Vector2(0f, .5f);
            hudLock = Glass(MuseumKit.Place(hud, "Lock", topLeft, topLeft, new Vector2(Edge, -106f), new Vector2(200f, HudChipHeight)), 18f);
            var shackle = MuseumKit.Icon(hudLock, "lock", 16f, MuseumKit.Brass).rectTransform;
            shackle.anchorMin = shackle.anchorMax = left; shackle.anchoredPosition = new Vector2(21f, 0f);
            hudLockText = MuseumKit.Write(MuseumKit.Box(hudLock, "Caption", Vector2.zero, Vector2.one, new Vector2(34f, 3f), new Vector2(-12f, -3f)),
                "", MuseumKit.Type.Caption, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);
            hudLockText.lineSpacing = .92f;
            MuseumKit.Fit(hudLockText, 10);
            var right = new Vector2(1f, .5f);
            for (int i = 0; i < HudSockets; i++)
            {
                var socket = MuseumKit.Place(hudLock, "Socket " + (i + 1), right, new Vector2(.5f, .5f), Vector2.zero, new Vector2(HudSocket, HudSocket));
                hudSocket[i] = socket;
                hudSocketDisc[i] = Picture(Full(socket, "Disc"), MuseumSprites.Disc, MuseumKit.Raised);
                hudSocketRim[i] = Picture(Full(socket, "Rim"), MuseumSprites.Ring(.1f), new Color(MuseumKit.Brass.r, MuseumKit.Brass.g, MuseumKit.Brass.b, .5f));
                hudSocketGlyph[i] = Picture(Centre(socket, "Glyph", 16f), MuseumIcons.Get("dot"), MuseumKit.Pale);
                socket.gameObject.SetActive(false);
            }
            hudLock.gameObject.SetActive(false);

            // The wave game stays labelled as a re-enactment. MuseumUI.Wave.cs is frozen, so the label is hung on its root from here.
            hudWaveLabel = MuseumKit.Place(waveRoot, "Reenactment", topLeft, topLeft, new Vector2(Edge, -14f), new Vector2(150f, 28f));
            MuseumKit.Fill(hudWaveLabel, MuseumKit.Night, 14f);
            MuseumKit.Outline(hudWaveLabel, MuseumKit.Line, 14f, 1f);
            var label = MuseumKit.Kicker(hudWaveLabel, StoryScript.ReenactmentLabel, MuseumKit.Brass, TextAnchor.MiddleCenter);
            // The kicker's open letter spacing is added after layout, so it is not part of the preferred width.
            hudWaveLabel.sizeDelta = new Vector2(label.preferredWidth + label.text.Length * MuseumKit.Type.Kicker * .13f + 30f, 28f);
            hudWaveLabel.gameObject.SetActive(false);
        }

        partial void BuildQuestTop()
        {
            // A canvas of its own: the ring moves every frame and must not make the panels rebuild.
            // It has no raycaster, so nothing on this layer can ever take a touch from what lies under it.
            hudTop = Full(root, "Quest top");
            hudTop.gameObject.AddComponent<Canvas>().vertexColorAlwaysGammaSpace = true;
            hudTopSafe = Full(hudTop, "Safe area");
            var top = new Vector2(.5f, 1f);
            var middle = new Vector2(.5f, .5f);

            // The clock: top centre, just under the safe-area edge; its caption ends above the banner's place (104 below the edge).
            hudClock = MuseumKit.Place(hudTopSafe, "Clock", top, top, new Vector2(0f, -8f), new Vector2(HudPlate, HudPlate));
            hudClockGroup = MuseumKit.Group(hudClock);
            hudClockGroup.alpha = 0f; hudClockGroup.blocksRaycasts = hudClockGroup.interactable = false;
            Picture(Centre(hudClock, "Shade", HudPlate * 1.5f), MuseumSprites.Glow, new Color(0f, 0f, 0f, .5f));
            Picture(Full(hudClock, "Plate"), MuseumSprites.Disc, new Color(MuseumKit.Ink.r, MuseumKit.Ink.g, MuseumKit.Ink.b, .95f));
            Picture(Full(hudClock, "Rim"), MuseumSprites.Ring(.04f), MuseumKit.Line);
            Picture(Centre(hudClock, "Track", HudRing), MuseumSprites.Ring(.15f), new Color(1f, 1f, 1f, .14f));
            hudClockRing = Picture(Centre(hudClock, "Left", HudRing), MuseumSprites.Ring(.15f), MuseumKit.Brass);
            hudClockRing.type = Image.Type.Filled; hudClockRing.fillMethod = Image.FillMethod.Radial360;
            hudClockRing.fillOrigin = (int)Image.Origin360.Top; hudClockRing.fillClockwise = false;
            hudClockText = MuseumKit.Write(Centre(hudClock, "Seconds", 46f), "", HudDigits, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
            hudClockText.horizontalOverflow = HorizontalWrapMode.Overflow;
            hudClockText.verticalOverflow = VerticalWrapMode.Overflow;
            hudClockPill = MuseumKit.Place(hudClock, "Caption", new Vector2(.5f, 0f), top, new Vector2(0f, -3f), new Vector2(110f, 18f));
            MuseumKit.Fill(hudClockPill, new Color(MuseumKit.Ink.r, MuseumKit.Ink.g, MuseumKit.Ink.b, .95f), 9f);
            MuseumKit.Outline(hudClockPill, MuseumKit.Line, 9f, 1f);
            hudClockCaption = MuseumKit.Write(MuseumKit.Box(hudClockPill, "Text", Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-8f, 0f)),
                "", MuseumKit.Type.Kicker, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
            MuseumKit.Fit(hudClockCaption, 9);
            hudClock.gameObject.SetActive(false);

            // The loss notice. The slot is moved by the tick (under the clock, beside a docked card); the notice animates inside it.
            hudLossSlot = MuseumKit.Place(hudTopSafe, "Loss slot", top, top, new Vector2(0f, -12f), new Vector2(10f, 10f));
            hudLoss = MuseumKit.Place(hudLossSlot, "Lamp out", top, top, Vector2.zero, new Vector2(360f, 72f));
            MuseumKit.Fill(hudLoss, MuseumKit.Ink, 20f);
            MuseumKit.Outline(hudLoss, new Color(MuseumKit.Danger.r, MuseumKit.Danger.g, MuseumKit.Danger.b, .8f), 20f, 1.5f);
            MuseumKit.Shadow(hudLoss, 20f, 24f, 8f, .55f);
            hudLossGroup = MuseumKit.Group(hudLoss);
            hudLossGroup.alpha = 0f; hudLossGroup.blocksRaycasts = hudLossGroup.interactable = false;
            var left = new Vector2(0f, .5f);
            var seal = MuseumKit.Place(hudLoss, "Seal", left, left, new Vector2(14f, 0f), new Vector2(40f, 40f));
            MuseumKit.Fill(seal, MuseumKit.Danger, 20f);
            MuseumKit.Icon(seal, "flame", 26f, MuseumKit.BrassInk);
            hudLossTitle = MuseumKit.Write(MuseumKit.Box(hudLoss, "Title", Vector2.zero, Vector2.one, new Vector2(66f, 36f), new Vector2(-94f, -10f)),
                "", MuseumKit.Type.Button, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);
            MuseumKit.Fit(hudLossTitle, 12);
            hudLossReason = MuseumKit.Write(MuseumKit.Box(hudLoss, "Reason", Vector2.zero, Vector2.one, new Vector2(66f, 10f), new Vector2(-94f, -38f)),
                "", MuseumKit.Type.Label, MuseumKit.Pale, TextAnchor.MiddleLeft);
            MuseumKit.Fit(hudLossReason, 11);
            var right = new Vector2(1f, .5f);
            for (int i = 0; i < hudLossFlame.Length; i++)
            {
                hudLossFlame[i] = MuseumKit.Icon(hudLoss, "flame", HudSmallFlame, HudUnlit);
                var flame = hudLossFlame[i].rectTransform;
                flame.anchorMin = flame.anchorMax = right;
                flame.anchoredPosition = new Vector2(-(16f + HudSmallFlame * .5f + (hudLossFlame.Length - 1 - i) * HudSmallFlame), 0f);
            }
            hudLoss.gameObject.SetActive(false);
        }

        partial void RefreshQuestHud(bool live, bool walking)
        {
            if (!hudKandil) return;
            bool story = game.HudStory;
            // A picture does not outlive its session: the menu, and a session start or a jump outside a scripted scene
            // that is placing the visitor, take it down here (both put the play HUD away or back through this hook).
            if (hudPictureUp && (!story || game.HudPlacing)) HudPictureClear();
            // The session has just ended (the menu puts the play HUD away through here): nothing waits for the next tick.
            if (!story && hudQuestUsed) { HudQuestClear(); return; }
            // The status card and the wave root hide themselves; these three only follow their own state.
            Show(hudKandil, story && hudKandilShown);
            Show(hudLock, story && hudLockOn && !activeWave);
            Show(hudWaveLabel, story);
            // The objective line stops short of the flames, as the place name does for the pips.
            float inset = hudKandil.gameObject.activeSelf ? 10f + hudKandil.sizeDelta.x + 6f : 14f;
            var words = objective.rectTransform;
            if (!Mathf.Approximately(words.offsetMax.x, -inset)) words.offsetMax = new Vector2(-inset, words.offsetMax.y);
            // Should the direction chip ever be used, the lock chip steps down below it.
            float y = hasDirection ? -148f : -106f;
            if (!Mathf.Approximately(hudLock.anchoredPosition.y, y)) hudLock.anchoredPosition = new Vector2(Edge, y);
            if (hudKandilPulse >= 0 && live && !activeWave && hudKandil.gameObject.activeSelf)
            {
                MuseumKit.Pulse(hudFlameSlot[Mathf.Min(hudKandilPulse, hudFlameSlot.Length - 1)]);
                hudKandilPulse = -1;
            }
        }

        partial void TickQuestHud(float now, float dt)
        {
            if (!hudTop) return;
            if (!game.HudStory)
            {
                // The title screen, a tour, the old story: nothing of the approved story may be left on screen.
                if (hudQuestUsed) HudQuestClear();
                return;
            }
            if (hudClockOn)
            {
                if (hudClockCalled) { hudClockCalled = false; hudClockIdle = 0f; }
                else if ((hudClockIdle += dt) > HudClockQuiet) HudClockShow(false);
            }
            if (!hudLossOn) return;
            if (hudLossFresh) { hudLossFresh = false; hudLossLeft = HudLossSeconds; }
            else if ((hudLossLeft -= dt) <= 0f)
            {
                hudLossOn = false;
                MuseumMotion.Alpha(hudLossGroup, 0f, .3f, true);
                return;
            }
            HudLossPlace(hudLossSnap ? float.MaxValue : dt * 700f);
            hudLossSnap = false;
        }

        partial void LayoutQuestHud()
        {
            if (!hudTop) return;
            FitSafe(hudTopSafe);
            HudClockPlace();
            // On a narrow screen the wave bar reaches the corner; the label then sits under the top row.
            hudWaveLabel.anchoredPosition = new Vector2(Edge, safeRect.width < 840f ? -80f : -14f);
        }

        // ------------------------------------------------------------------ helpers

        private void HudQuestApply() => RefreshQuestHud(hudLive, hudLive && !activeGuide && !activeWave);

        private void HudClockShow(bool on)
        {
            if (on == hudClockOn) return;
            hudClockOn = on;
            hudClockIdle = 0f;
            if (on)
            {
                hudClock.gameObject.SetActive(true);
                MuseumMotion.Alpha(hudClockGroup, 1f, .2f);
            }
            else
            {
                hudClockCalled = false;
                hudClockShown = -1;
                MuseumMotion.Alpha(hudClockGroup, 0f, .2f, true);
            }
        }

        /// <summary>
        /// The clock sits at the top centre. On a narrow screen the status card reaches that far, so the
        /// clock steps right until its caption is clear of the card (the card's right end holds the kandil).
        /// </summary>
        private void HudClockPlace()
        {
            float pill = hudClockPill.gameObject.activeSelf ? hudClockPill.sizeDelta.x : 0f;
            float clear = Edge + status.sizeDelta.x + 10f + Mathf.Max(HudPlate, pill) * .5f;
            float x = Mathf.Max(0f, clear - safeRect.width * .5f);
            if (!Mathf.Approximately(hudClock.anchoredPosition.x, x)) hudClock.anchoredPosition = new Vector2(x, -8f);
        }

        /// <summary>
        /// Where the loss notice sits. With the play HUD hidden (a dialogue line, a sheet) it has the top
        /// centre to itself. With the play controls on screen, or under a clock, it takes the banner's
        /// row, below the status card and the clock and to the right of the lock chip. While an exhibit or
        /// box card is docked at the right it is centred on the free part of the screen.
        /// <paramref name="reach"/> is how far it may move in this call.
        /// </summary>
        private void HudLossPlace(float reach)
        {
            float x = 0f, y = -12f;
            if (sheet != null && sheet.kind == KindCard && sheet.page) x = -(sheet.page.sizeDelta.x + 16f) * .5f;
            else if (hudLive || hudClockOn)
            {
                y = -104f;
                if (hudLive) x = Mathf.Max(0f, Edge + HudChipWidth + 12f + hudLoss.sizeDelta.x * .5f - safeRect.width * .5f);
            }
            // Whatever it makes room for, the notice itself stays inside the safe area (a 4:3 tablet with a docked card is the tight case).
            float room = safeRect.width * .5f - Edge - hudLoss.sizeDelta.x * .5f;
            x = room > 0f ? Mathf.Clamp(x, -room, room) : 0f;
            var place = new Vector2(x, y);
            var at = hudLossSlot.anchoredPosition;
            if (at != place) hudLossSlot.anchoredPosition = Vector2.MoveTowards(at, place, reach);
        }

        /// <summary>
        /// The session of the approved story is over: every piece goes back to its built, hidden state at once.
        /// Reached from the tick and from RefreshQuestHud; it lowers the flag first, so applying the state cannot come back here.
        /// </summary>
        private void HudQuestClear()
        {
            hudQuestUsed = false;
            hudKandilShown = false; hudKandilPulse = -1; hudLockOn = false;
            hudClockOn = hudClockCalled = false; hudClockShown = -1; hudClockIdle = 0f;
            hudLossOn = hudLossFresh = false;
            MuseumMotion.Alpha(hudClockGroup, 0f, 0f, true);
            MuseumMotion.Alpha(hudLossGroup, 0f, 0f, true);
            HudQuestApply();
        }
    }
}
