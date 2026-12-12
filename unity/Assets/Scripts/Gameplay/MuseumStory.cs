using System;
using System.Collections;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Story presentation on top of the core loop: the opening ride, coach marks, the waypoint,
    /// encounters with the witnesses and helpers, chapter cards and the ending.
    /// The rules live in <see cref="Journey"/>; this file only decides how each step is staged.
    ///
    /// A "moment" is a short scripted scene that may lock the controls, borrow the camera,
    /// show cinematic bars or dim the screen. Exactly one runs at a time, and whatever ends it
    /// (its own last line, a pause, a station jump, the menu) goes through
    /// <see cref="ReleaseStage"/>, so the player always gets everything back.
    /// </summary>
    public sealed partial class MuseumGame
    {
        // Route samples that anchor scripted moments.
        private const int PlatformEnd = MuseumRoute.Exit;   // first paving stones beyond the platform ramp
        private const int StationEnd = 2700;   // last stretch of street before the museum corner
        private const int MuseumFoot = 2786;   // foot of the museum entrance stairs
        private const int MuseumDoor = 2853;   // top of those stairs; the arrival chapter ends here
        private const int CinemaView = 4184;   // faces the cinema screen
        private const int MapView = 4574, WaterView = 6175, TelegramView = 6610, PanoramaView = 8134;
        private static readonly int[] WitnessViews = { 5063, 5102, 5390 };
        private static readonly int[] SupplyViews = { 7319, 7382, 7438 };
        // Four stands on the viewing ring, each already aimed at a neighbourhood of the canvas.
        private static readonly int[] ClosingViews = { 8042, 8419, 8791, 8929 };
        private const int Halls = 9;
        private const Chapter Unshown = (Chapter)(-1);

        private ExhibitLog exhibits;
        private Vector3[] doorPoints;   // [from * Halls + to]: a point just inside hall "to", seen from hall "from"
        private int[] hallHops;         // [from * Halls + goal]: the next hall to walk into, or -1
        private int[] doorSamples;      // [from * Halls + to]: the route sample behind each door point
        private string stairsFor, stairsShown;
        private bool stairsDown;

        private Coroutine momentRoutine;
        private int momentSerial;     // which moment is the current one: a stopped one, if Unity lets it run on, sees it is not
        private Action momentAfter, lineAdvance;
        private VisitorWalk stagedGuide;
        private bool momentActive, stageBars, stageFaded, stageSpeech;
        private string talkSpeaker, talkOpener, talkLastLabel;
        private string[] talkLines;
        private readonly string[] talkSingle = new string[1];
        private int talkIndex;
        private VisitorGesture talkGesture;
        private bool calm;              // the player asked for reduced motion

        private bool opening, openingBars, openingCard;
        private bool openingFiction;    // the notice of fiction has been shown in this opening
        private bool travelled;         // the cut from the station to the museum has been made in this session
        private float openingStarted, openingIdle;

        private Chapter shownChapter = Chapter.Complete;
        private float cardDue;
        private int arrivalStage = -1;

        private int coach;              // 0 none, 1 move, 2 look, 3 run
        private bool coachShown;
        private float coachSince;
        private Vector3 coachFrom;
        private string[] coachLines;

        private Vector3 waypointPoint;
        private string waypointLabel;
        private bool waypointSet, waypointOn;
        private float guidanceDue;
        private int tourStop = -1;
        private int helpersMet;         // helpers who have already explained their task in this session

        // ------------------------------------------------------------------ hooks

        partial void StoryAwake()
        {
            ReadyStory();
            PrepareShowcase();
        }

        private void ReadyStory()
        {
            if (hallHops != null) return;
            lineAdvance = TalkAdvance;
            coachLines = Application.isMobilePlatform ? StoryScript.CoachTouch : StoryScript.CoachKeys;
            MapDoors();
        }

        partial void StorySessionStarted(bool isTour, int sample)
        {
            ReadyStory();
            AbandonStory();
            calm = PlayerPrefs.GetInt("antep-reduce-motion", 0) == 1;
            coachShown = false; guidanceDue = 0; tourStop = -1; arrivalStage = -1;
            helpersMet = 0;
            travelled = false;
            launching = false;
            bool firstRide = !isTour && story != null && !replaying && sample == 0 && story.chapter == Chapter.Arrival;
            // Every session opens out of ink, so the cut from the menu is never a hard one.
            ui.Fade(1, 0);
            ui.Fade(0, calm ? .3f : firstRide ? 1.4f : .7f);
            RefreshObjective();
            if (isTour || story == null)
            {
                shownChapter = Chapter.Complete;
                // Off the tram the controls are taught first; anywhere else the tour says at once what there is to do.
                if (!guiding && !arrival) ui.Hint(StoryScript.TourHint, 5f);
                return;
            }
            // A replayed chapter announces itself; a resumed save does not repeat its card.
            shownChapter = replaying ? Unshown : story.chapter;
            if (firstRide) BeginOpening();
            if (questOn) QuestSessionStarted(sample);
        }

        partial void StoryRoomEntered(int room)
        {
            // The doorway pin now belongs to the next hall along the way; work it out at once.
            guidanceDue = 0;
        }

        partial void StoryArrivalFinished()
        {
            if (opening) EndOpening();
            else if (tour && !guiding)
            {
                // on a computer: no keyboard lessons; the tour says at once what there is to do.
                if (MuseumEdition.TourOnly && !Application.isMobilePlatform) ui.Hint(StoryScript.TourHint, 5f);
                else BeginCoach();
            }
        }

        partial void StoryTick(float seconds, bool modalOpen)
        {
            float now = Time.unscaledTime;
            // A panel that opens over a scripted moment ends it; nothing stays locked behind a panel.
            if (momentActive && modalOpen) StopMoment();
            if (opening) TickOpening(now, modalOpen);
            bool free = !momentActive && !modalOpen && !busy && wave == null && !arrival && !opening;
            if (tour) { if (free && guiding) TickTour(); }
            else if (story != null)
            {
                if (story.chapter == Chapter.Arrival) TickArrival(free);
                // The arrival may just have started a moment of its own.
                free &= !momentActive;
                if (free) { if (questOn) QuestCards(now); else TickChapter(now); }
            }
            free &= !momentActive;
            if (free && coach != 0) TickCoach(now);
            if (questOn && !tour && story != null)
            {
                // One step for every clock of the approved story, capped like the rest of the game.
                float tick = Mathf.Min(seconds, .1f);
                // Each tick may start a scene, open a panel or begin a jump: the ones after it see that (moments' request).
                GatesTick(tick, modalOpen, free);
                free &= !momentActive && !ui.Modal && !busy && wave == null;
                QuestTick(tick, modalOpen, free);
                free &= !momentActive && !ui.Modal && !busy && wave == null;
                KeepersTick(tick, modalOpen, free);
                free &= !momentActive && !ui.Modal && !busy && wave == null;
                MomentsTick(tick, modalOpen, free);
                free &= !momentActive && !ui.Modal && !busy && wave == null;
                FinaleTick(tick, modalOpen, free);
                free &= !momentActive && !ui.Modal && !busy && wave == null;
                LivesTick(tick, modalOpen, free);
                free &= !momentActive;
            }
            ui.OfferShortcut(free && CanSkipStreet);
            TickWaypoint(now, free);
        }

        // ------------------------------------------------------------------ moments

        private void StartMoment(IEnumerator script)
        {
            StopMoment();
            momentActive = true;
            HideWaypoint();
            int serial = ++momentSerial;
            momentRoutine = StartCoroutine(MomentRoutine(script, serial));
        }

        private IEnumerator MomentRoutine(IEnumerator script, int serial)
        {
            // The scene runs FLAT inside this one coroutine: a nested IEnumerator (MomentTalk, MeetScene, MomentChoice …)
            // is stepped here on a stack instead of being handed to Unity as a child coroutine. Stopping momentRoutine
            // (StopMoment) therefore stops every part of the scene at once; a child left running by Unity would keep
            // writing to the shared speech state and close the next scene's speech box (film's request, MERGE-LOG).
            // Timing is the same as Unity's nesting: a child starts and a parent resumes in the frame the other ends.
            // A scene that throws ends like a scene cut short: no outcome, the stage handed back.
            var nested = new System.Collections.Generic.Stack<IEnumerator>();
            nested.Push(script);
            while (nested.Count > 0)
            {
                var top = nested.Peek();
                bool more;
                object current = null;
                try { more = top.MoveNext(); if (more) current = top.Current; }
                catch (Exception e) { Debug.LogException(e); momentAfter = null; break; }
                // Stopped (or replaced) during that step: nothing more of this scene runs, and its ending is not ours to play.
                if (serial != momentSerial) yield break;
                if (!more) { nested.Pop(); continue; }
                if (current is IEnumerator inner) { nested.Push(inner); continue; }
                yield return current;
            }
            if (serial != momentSerial) yield break;
            momentActive = false;
            momentRoutine = null;
            ReleaseStage();
            var after = momentAfter;
            momentAfter = null;
            after?.Invoke();
        }

        /// <summary>Ends the moment in progress without its outcome: the player can simply start it again.</summary>
        private void StopMoment()
        {
            momentSerial++;
            if (momentRoutine != null) StopCoroutine(momentRoutine);
            momentRoutine = null;
            momentActive = false;
            momentAfter = null;
            ReleaseStage();
        }

        /// <summary>Hands back the controls, the camera, the bars, the speech box and the screen.</summary>
        private void ReleaseStage()
        {
            controlLocked = false;
            // Behind ink the camera returns at once; in view it glides back.
            if (rig.InCinematic) rig.Release(calm || stageFaded ? 0f : .45f);
            if (stageBars) { ui.Letterbox(false); stageBars = false; }
            if (stageSpeech) { ui.HideDialogue(); stageSpeech = false; }
            talkLines = null;
            if (stageFaded) { ui.Fade(0, .3f); stageFaded = false; }
            if (stagedGuide)
            {
                avatar.LookAt(null);
                stagedGuide.LookAt(null);
                stagedGuide.Engage(false, transform.position);
                stagedGuide = null;
            }
        }

        /// <summary>Pause, a jump or the menu: stop the moment and drop the opening's bars as well.</summary>
        private void InterruptStory()
        {
            StopMoment();
            if (openingBars) { ui.Letterbox(false); openingBars = false; }
            HideWaypoint();
        }

        /// <summary>The session is over (menu) or the visitor is about to be placed elsewhere.</summary>
        private void AbandonStory()
        {
            InterruptStory();
            if (opening) { opening = false; avatar.SetSeated(false); }
            coach = 0;
            cardDue = 0;
        }

        /// <summary>A fresh tap, click or confirm key this frame. Touches are read directly: they are not mirrored as mouse clicks.</summary>
        private static bool MomentTap()
        {
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)) return true;
            for (int i = 0; i < Input.touchCount; i++)
                if (Input.GetTouch(i).phase == TouchPhase.Began) return true;
            return false;
        }

        /// <summary>Waits on unscaled time. A skippable wait ends on the next tap.</summary>
        private IEnumerator MomentHold(float seconds, bool skippable = false)
        {
            float end = Time.unscaledTime + seconds;
            // The tap that started the moment must not also skip it.
            yield return null;
            while (Time.unscaledTime < end)
            {
                TendStage();
                if (skippable && MomentTap()) yield break;
                yield return null;
            }
        }

        /// <summary>
        /// Speaks lines in order through the speech box. A tap (or Space, or Enter, which the box
        /// reads itself) finishes the typing and then moves on. The next line is requested from
        /// inside that tap, so the box stays up between lines instead of closing and reopening.
        /// <paramref name="opener"/> names a different speaker for the first line only.
        /// </summary>
        private IEnumerator MomentTalk(string speaker, string[] lines, string lastLabel, string opener = null)
        {
            talkSpeaker = speaker; talkOpener = opener; talkLines = lines; talkLastLabel = lastLabel; talkIndex = 0;
            stageSpeech = true;
            ShowTalkLine();
            yield return null;
            int line = 0;
            float shown = Time.unscaledTime;
            while (talkIndex < lines.Length)
            {
                if (talkIndex != line)
                {
                    line = talkIndex; shown = Time.unscaledTime;
                    // The speaker's own gesture lands on the second line, once the visitor is listening.
                    if (line == 1 && stagedGuide) stagedGuide.Play(talkGesture);
                }
                TendStage();
                // Unattended playback reads at a steady pace instead of waiting for a tap.
                if (demo && Time.unscaledTime > shown + (FilmVisit && talkAuto != null ? 13f : Mathf.Max(2.6f, lines[line].Length * .055f))) TalkAdvance();
                // a line that its own clip says moves on when the clip is over; a tap still moves on sooner.
                else if (talkAuto != null && talkAuto()) TalkAdvance();
                yield return null;
            }
            talkLines = null;
            ui.HideDialogue();
            stageSpeech = false;
        }

        /// <summary>Set around a talk whose line ends by itself (the film's clips); null everywhere else.</summary>
        private Func<bool> talkAuto;

        private void TalkAdvance()
        {
            if (talkLines == null || talkIndex >= talkLines.Length) return;
            if (++talkIndex < talkLines.Length) ShowTalkLine();
        }

        private void ShowTalkLine() =>
            ui.Dialogue(talkIndex == 0 && talkOpener != null ? talkOpener : talkSpeaker, talkLines[talkIndex], lineAdvance,
                talkIndex == talkLines.Length - 1 ? talkLastLabel : "Devam");

        /// <summary>Keeps an encounter alive between lines: the speaker faces the visitor and the visitor turns to listen.</summary>
        /// <summary>
        /// whether the person the scene is staged with is saying something right now. Their hands talk
        /// with their voice; without a voice (the switch off, or a line that has none) with the line as it is typed.
        /// </summary>
        private bool GuideSpeaks()
        {
            if (!ui.DialogueOpen) return false;
            string who = ui.DialogueSpeaker;
            if (string.IsNullOrEmpty(who) || (stagedName != null && who != stagedName)) return false;
            return MuseumVoice.Speaking ? MuseumVoice.Speaker == who : ui.LineTyping;
        }

        private string stagedName;      // the speaker name of the person the scene is staged with, when they are a keeper

        private void TendStage()
        {
            if (!stagedGuide) return;
            stagedGuide.Engage(true, transform.position);
            stagedGuide.Speak(GuideSpeaks());
            Vector3 toward = stagedGuide.transform.position - transform.position;
            toward.y = 0;
            if (toward.sqrMagnitude > .04f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(toward), Time.unscaledDeltaTime * 300f);
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The first minute: the tram ride behind cinematic bars, the visitor seated, the chapter card over the approach.</summary>
        private void BeginOpening()
        {
            opening = true; openingBars = true; openingCard = false; openingFiction = false;
            openingStarted = Time.unscaledTime; openingIdle = 0;
            ui.Letterbox(true);
            avatar.SetSeated(true);
        }

        private void TickOpening(float now, bool modalOpen)
        {
            if (!openingCard && now >= openingStarted + .9f && !modalOpen)
            {
                openingCard = true;
                var card = StoryScript.Chapters[(int)Chapter.Arrival];
                MuseumSound.Play(Cue.Chapter);
                ui.Chapter(card.Kicker, card.Title, card.Line, 3.6f);
            }
            // in the approved story the notice of fiction is the opening card (the team's frame,
            // step 1): it follows the level card on the tram, before any card speaks of the family or of the museum.
            // The notice at the museum door stays as a reminder (QuestCards).
            if (openingCard && !openingFiction && now >= openingStarted + 5.1f && !modalOpen) OpeningFiction();
            if (arrival)
            {
                openingIdle = 0;
                // A tap skips the ride; the doors open at once.
                if (tram && !tram.CanBoard && !modalOpen && now > openingStarted + 1.2f && MomentTap())
                {
                    tram.SkipArrival();
                    MuseumSound.Play(Cue.Doors);
                }
                return;
            }
            // Control normally arrives through StoryArrivalFinished. If the ride never ran, do not hold the bars.
            openingIdle += Time.unscaledDeltaTime;
            if (openingIdle > 2.5f) EndOpening();
        }

        /// <summary>the notice of fiction, once per opening of a story of the approved story.</summary>
        private void OpeningFiction()
        {
            if (openingFiction) return;
            openingFiction = true;
            if (!questOn || tour || story == null || replaying) return;
            var notice = StoryScript.Fiction;
            ui.Chapter(notice.Kicker, notice.Title, notice.Line, 4.5f);
        }

        private void EndOpening()
        {
            // a ride skipped by a tap before the notice still shows it, as the doors open.
            if (opening && openingCard && !openingFiction) OpeningFiction();
            opening = false;
            avatar.SetSeated(false);
            if (openingBars) { ui.Letterbox(false); openingBars = false; }
            BeginCoach();
            guidanceDue = 0;
            RefreshObjective();
        }

        /// <summary>Starts the three coach marks: move, look, run.</summary>
        private void BeginCoach()
        {
            coach = 1; coachShown = false;
        }

        // ------------------------------------------------------------------ pacing

        private bool CanSkipStreet => running && !busy && !tour && !replaying && !travelled && !guiding &&
            !arrival && !opening && !momentActive && !ui.Modal && story?.chapter == Chapter.Arrival &&
            currentRoom == 0 && stable >= PlatformEnd && stable < 2450;

        public void SkipStreet()
        {
            if (CanSkipStreet) StartMoment(TravelScene());
        }

        private void AnnounceEntrance()
        {
            if (travelled) return;
            travelled = true;
            MuseumSound.Play(Cue.Arrive);
            ui.Chapter(StoryScript.Museum.Kicker, StoryScript.Museum.Title, StoryScript.Museum.Line, 3.6f);
        }

        /// <summary>Keep the whole street playable. Only the unattended showcase takes the shortcut automatically.</summary>
        private void TickArrival(bool free)
        {
            int stage = arrival || opening ? 0 : currentRoom == 0 && stable < PlatformEnd ? 1 : currentRoom == 0 && stable < 2450 ? 2 : 3;
            if (stage != arrivalStage)
            {
                arrivalStage = stage;
                RefreshObjective();
            }
            if (!free) return;
            if (stable > MuseumDoor - 3 && (guiding || ThroughEntrance(transform.position) || currentRoom==1 && transform.position.z< -10f))
            {
                if (story.Arrive()) { if (questOn) QuestArrived(); Save(); }
                return;
            }
            if (!travelled && !replaying && currentRoom == 0 && stable >= PlatformEnd && stable < StationEnd && demoPlaying && !FilmVisit)
                StartMoment(TravelScene());
            else if (!travelled && !replaying && stable >= StationEnd) AnnounceEntrance();
        }

        private IEnumerator TravelScene()
        {
            controlLocked = true;
            coach = 0;
            ui.Hint(null, 0);
            ui.Fade(1, calm ? .25f : .6f); stageFaded = true;
            yield return MomentHold(calm ? .3f : .7f);
            while (busy) yield return null;
            Jump(MuseumFoot);
            yield return null;
            while (busy) yield return null;
            ui.Fade(0, calm ? .3f : .9f); stageFaded = false;
            // If the courtyard could not be opened the visitor is still at the station, and walks.
            if (currentRoom != route.samples[MuseumFoot].room) yield break;
            AnnounceEntrance();
            yield return MomentHold(.5f);
        }

        /// <summary>Presents a chapter the story has moved into, a beat after whatever caused the move.</summary>
        private void TickChapter(float now)
        {
            if (story.chapter == shownChapter) { cardDue = 0; return; }
            if (cardDue <= 0) cardDue = now + .7f;
            if (now < cardDue) return;
            cardDue = 0;
            var previous = shownChapter;
            shownChapter = story.chapter;
            guidanceDue = 0;
            RefreshObjective();
            switch (story.chapter)
            {
                case Chapter.Diary when previous == Chapter.Arrival:
                    // The museum's own card has only just played on the steps; a light note is enough here.
                    MuseumSound.Play(Cue.Confirm);
                    Banner("Müze avlusu", "Sinevizyon salonuna in; defterin ilk sayfası orada.");
                    break;
                case Chapter.Supply:
                    StartMoment(SecondPartScene());
                    break;
                case Chapter.Farewell:
                case Chapter.Complete:
                    break;
                default:
                    var card = StoryScript.Chapters[(int)story.chapter];
                    MuseumSound.Play(Cue.Chapter);
                    ui.Chapter(card.Kicker, card.Title, card.Line);
                    break;
            }
        }

        /// <summary>The hand-over to the second part: through ink, with the card on the way back.</summary>
        private IEnumerator SecondPartScene()
        {
            controlLocked = true;
            ui.Fade(1, calm ? .25f : .5f); stageFaded = true;
            yield return MomentHold(calm ? .3f : .6f);
            var card = StoryScript.Chapters[(int)Chapter.Supply];
            MuseumSound.Play(Cue.Chapter);
            MuseumSound.Haptic(2);
            ui.Fade(0, calm ? .3f : 1.1f); stageFaded = false;
            ui.Chapter(card.Kicker, card.Title, card.Line, 3.8f);
            yield return MomentHold(2.4f, true);
        }

        private void TickCoach(float now)
        {
            if (!coachShown)
            {
                coachShown = true; coachSince = now;
                coachFrom = transform.position; lookTurned = 0f;
                ui.Hint(coachLines[coach - 1], 8f);
                return;
            }
            bool done = coach switch
            {
                1 => (transform.position - coachFrom).sqrMagnitude > 1.6f * 1.6f,
                // only the look controls count; the view's own follow of a sideways push does not.
                2 => lookTurned > 24f,
                _ => (ui.RunHeld || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                     (transform.position - coachFrom).sqrMagnitude > 1f
            };
            // Each mark stays long enough to be read, and gives way once the player has done it.
            if (!(done && now > coachSince + 1.6f) && now < coachSince + 9f) return;
            coachShown = false;
            if (++coach <= 3) return;
            coach = 0;
            ui.Hint(tour ? StoryScript.TourHint : StoryScript.CoachDone, tour ? 5f : 4f);
        }

        /// <summary>Guided tour: a caption as the dolly reaches each stop of the directory.</summary>
        private void TickTour()
        {
            int stop = Stops.Length - 1;
            while (stop > 0 && Stops[stop].index > stable) stop--;
            if (stop == tourStop) return;
            tourStop = stop;
            Banner(Stops[stop].title, StoryScript.TourStops[stop]);
        }

        // ------------------------------------------------------------------ guidance

        private void TickWaypoint(float now, bool free)
        {
            if (!free || tour || story == null || story.chapter == Chapter.Complete) { HideWaypoint(); return; }
            if (now >= guidanceDue)
            {
                guidanceDue = now + .3f;
                ResolveWaypoint();
            }
            if (!waypointSet) { HideWaypoint(); return; }
            // The pin is re-projected every frame; the label only changes when the goal does.
            ui.Waypoint(waypointPoint, waypointLabel, eyes);
            waypointOn = true;
        }

        private void HideWaypoint()
        {
            if (!waypointOn) return;
            waypointOn = false;
            ui.Waypoint(null, null, eyes);
        }

        /// <summary>
        /// One goal at a time. In another hall the pin sits in the doorway that leads toward the
        /// goal and carries that hall's name; in the right hall it sits on the thing itself.
        /// </summary>
        private void ResolveWaypoint()
        {
            waypointSet = false;
            if (questOn && story.chapter != Chapter.Arrival) { QuestWaypoint(); return; }
            int hall, view, number = 0;
            string label;
            var action = SiteAction.Arrive;
            switch (story.chapter)
            {
                case Chapter.Arrival:
                    if (currentRoom == 0 && stable < PlatformEnd) { SetWaypoint(RoutePoint(PlatformEnd), StoryScript.GoalPlatform); return; }
                    // Lead across the junction via the paving instead of pointing through the channel.
                    if (StreetDestination(out var entry)) { SetWaypoint(entry, StoryScript.GoalMuseum); return; }
                    if (currentRoom == 0 && stable < 2630)
                    {
                        int mark = stable < 1110 ? 1150 : stable < 1600 ? 1640 : stable < 2160 ? 2200 : stable < 2490 ? 2530 : 2670;
                        SetWaypoint(RoutePoint(mark), stable < 1600 ? "İstasyon Caddesi" : "Derekenarı Caddesi");
                        return;
                    }
                    hall = 1; view = MuseumDoor; label = StoryScript.GoalMuseum;
                    break;
                case Chapter.Diary:
                    hall = 8; view = CinemaView; label = StoryScript.GoalDiary; action = SiteAction.Diary;
                    break;
                case Chapter.Voices:
                    number = FirstOpen(story.clues);
                    hall = 3; view = WitnessViews[number]; label = StoryScript.GoalWitness; action = SiteAction.Clue;
                    break;
                case Chapter.Map:
                    hall = 2; view = MapView; label = StoryScript.GoalMap; action = SiteAction.Map;
                    break;
                case Chapter.Water:
                    hall = 4; view = WaterView; label = StoryScript.GoalWater; action = SiteAction.Water;
                    break;
                case Chapter.Telegram:
                    hall = 4; view = TelegramView; label = StoryScript.GoalTelegram; action = SiteAction.Telegram;
                    break;
                case Chapter.Supply:
                    number = FirstOpen(story.supply);
                    hall = 6; view = SupplyViews[number]; label = StoryScript.GoalSupply[number]; action = SiteAction.Supply;
                    break;
                default:
                    hall = 7; view = PanoramaView; label = StoryScript.GoalPanorama; action = SiteAction.Panorama;
                    break;
            }
            if (currentRoom != hall && currentRoom >= 0 && currentRoom < Halls)
            {
                int next = hallHops[currentRoom * Halls + hall];
                if (next >= 0)
                {
                    int door = currentRoom * Halls + next;
                    SetWaypoint(OnMyFloor(doorPoints[door], doorSamples[door], RoomTitles[next], out string doorName), doorName);
                    return;
                }
            }
            Vector3 point = RoutePoint(view);
            if (action != SiteAction.Arrive)
            {
                for (int i = 0; i < sites.Count; i++)
                {
                    var site = sites[i];
                    if (!site || site.action != action || site.number != number) continue;
                    point = site.Point;
                    break;
                }
                // At arm's length the site's own marker and action button take over.
                Vector3 gap = point - transform.position;
                gap.y = 0;
                if (currentRoom == hall && gap.sqrMagnitude < 2.4f * 2.4f) return;
            }
            SetWaypoint(OnMyFloor(point, view, label, out string goalName), goalName);
        }

        /// <summary>
        /// A pin on another floor is drawn through the slab and tells the visitor nothing about how
        /// to get there. When the goal is a storey above or below, the pin moves to where the walked
        /// route leaves the visitor's own floor (the head or the foot of the stairs) and says which way.
        /// </summary>
        private Vector3 OnMyFloor(Vector3 point, int sample, string label, out string shown)
        {
            shown = label;
            float feet = transform.position.y, goal = point.y - 1.25f;
            if (Mathf.Abs(goal - feet) < 1.3f) return point;
            var samples = route.samples;
            for (int reach = 1; reach < 1600; reach++)
            {
                int back = sample - reach, ahead = sample + reach;
                int found = back >= 0 && Mathf.Abs(samples[back].Eye.y - route.eyeHeight - feet) < .35f ? back
                    : ahead < samples.Length && Mathf.Abs(samples[ahead].Eye.y - route.eyeHeight - feet) < .35f ? ahead : -1;
                if (found < 0) continue;
                Vector3 gap = samples[found].Eye - transform.position;
                gap.y = 0;
                // Already on the stairs: the goal itself is the better pin.
                if (gap.sqrMagnitude < 2.5f * 2.5f) return point;
                // Resolved a few times a second: the wording is rebuilt only when it changes.
                bool down = goal < feet;
                if (stairsFor != label || stairsDown != down)
                {
                    stairsFor = label; stairsDown = down;
                    stairsShown = label + (down ? "  ·  merdivenden in" : "  ·  merdivenden çık");
                }
                shown = stairsShown;
                return RoutePoint(found);
            }
            return point;
        }

        private void SetWaypoint(Vector3 point, string label)
        {
            waypointPoint = point; waypointLabel = label; waypointSet = true;
        }

        private Vector3 RoutePoint(int sample) => route.samples[sample].Eye - Vector3.up * (route.eyeHeight - 1.25f);

        private static int FirstOpen(int bits) => (bits & 1) == 0 ? 0 : (bits & 2) == 0 ? 1 : 2;

        /// <summary>
        /// Reads the doorways out of the route: wherever consecutive samples change hall there is a
        /// door between those two halls. The halls form a tree, so one table of "next hall toward
        /// the goal" answers every guidance question without searching at run time.
        /// </summary>
        private void MapDoors()
        {
            var samples = route.samples;
            doorPoints = new Vector3[Halls * Halls];
            doorSamples = new int[Halls * Halls];
            hallHops = new int[Halls * Halls];
            var linked = new bool[Halls * Halls];
            for (int i = 0; i < hallHops.Length; i++) hallHops[i] = -1;
            for (int i = 1; i < samples.Length; i++)
            {
                int from = samples[i - 1].room, to = samples[i].room;
                if (from == to || from < 0 || to < 0 || from >= Halls || to >= Halls) continue;
                // A couple of metres past the threshold on either side, so the pin reads as "through here".
                doorSamples[from * Halls + to] = Beyond(i, 1);
                doorSamples[to * Halls + from] = Beyond(i - 1, -1);
                doorPoints[from * Halls + to] = RoutePoint(doorSamples[from * Halls + to]);
                doorPoints[to * Halls + from] = RoutePoint(doorSamples[to * Halls + from]);
                linked[from * Halls + to] = linked[to * Halls + from] = true;
            }
            var queue = new int[Halls];
            for (int goal = 0; goal < Halls; goal++)
            {
                int head = 0, tail = 0;
                queue[tail++] = goal;
                hallHops[goal * Halls + goal] = goal;
                while (head < tail)
                {
                    int near = queue[head++];
                    for (int far = 0; far < Halls; far++)
                    {
                        if (!linked[far * Halls + near] || hallHops[far * Halls + goal] >= 0) continue;
                        hallHops[far * Halls + goal] = near;
                        queue[tail++] = far;
                    }
                }
            }
        }

        /// <summary>
        /// The sample about two metres along the route from <paramref name="start"/>, forward or back,
        /// without leaving the hall it starts in. Measured in metres because the recorded walk
        /// lingers on some thresholds: a fixed count of samples would stay on the doorstep.
        /// </summary>
        private int Beyond(int start, int step)
        {
            var samples = route.samples;
            int at = start;
            while (at + step >= 0 && at + step < samples.Length && samples[at + step].room == samples[start].room &&
                   (samples[at].Eye - samples[start].Eye).sqrMagnitude < 2.1f * 2.1f) at += step;
            return at;
        }

        // ------------------------------------------------------------------ encounters

        /// <summary>The diary in the cinema: the screen, three lines, and the notebook changes hands.</summary>
        private IEnumerator DiaryScene()
        {
            controlLocked = true;
            ui.Letterbox(true); stageBars = true;
            // The reviewed view from the back of the aisle: the lit screen and the rows before it.
            // (The walked route passes this spot facing the other way, so it cannot supply the shot.)
            var position = new Vector3(-52.15f, -2.38f, -.11f);
            var screen = new Vector3(-44.6f, -2.5f, .14f);
            rig.Cinematic(position, Quaternion.LookRotation(screen - position, Vector3.up), 54f, calm ? 0f : .9f);
            MuseumSound.Play(Cue.Open);
            yield return MomentHold(.6f);
            yield return MomentTalk(StoryScript.DiaryPage, StoryScript.Diary, "Defteri al", StoryScript.DiaryVoice);
            avatar.Play(VisitorGesture.PickUp);
            MuseumSound.Play(Cue.Pickup);
            yield return MomentHold(.7f);
            momentAfter = TakeDiary;
        }

        private void TakeDiary()
        {
            if (story != null && story.Read()) Complete("Defter alındı", "Arşivde üç tanık seni bekliyor.");
        }

        /// <summary>A witness of the diary: a framed two-shot, three lines, and the note drops into the notebook.</summary>
        private IEnumerator WitnessScene(MuseumSite site)
        {
            int number = Mathf.Clamp(site.number, 0, StoryScript.Witnesses.Length - 1);
            var voice = StoryScript.Witnesses[number];
            yield return MeetScene(site);
            talkGesture = voice.Gesture;
            yield return MomentTalk(voice.Speaker, voice.Lines, "Not al");
            if (stagedGuide) stagedGuide.Play(VisitorGesture.Give);
            avatar.Play(VisitorGesture.PickUp);
            MuseumSound.Play(Cue.Pickup);
            yield return MomentHold(.7f);
            momentAfter = () =>
            {
                if (story != null && story.Listen(number)) Complete("Not defterine eklendi", StoryScript.Notes[number]);
            };
        }

        /// <summary>A helper of the diorama hall explains the task; the board opens when they finish.</summary>
        private IEnumerator HelperScene(MuseumSite site)
        {
            int task = Mathf.Clamp(site.number, 0, StoryScript.Helpers.Length - 1);
            var voice = StoryScript.Helpers[task];
            yield return MeetScene(site);
            talkGesture = voice.Gesture;
            yield return MomentTalk(voice.Speaker, voice.Lines, "Başla");
            momentAfter = () =>
            {
                helpersMet |= 1 << task;
                OpenSupply(site, task);
            };
        }

        /// <summary>Opens a preparation board; its helper stays turned toward the visitor while it is up.</summary>
        private void OpenSupply(MuseumSite site, int task)
        {
            MuseumSound.Play(Cue.Open);
            engagedGuide = site ? site.guide : null;
            delivery.Clear();
            ShowSupply(task);
        }

        /// <summary>Locks the controls, raises the bars and frames the visitor with whoever stands at the site.</summary>
        private IEnumerator MeetScene(MuseumSite site)
        {
            controlLocked = true;
            ui.Letterbox(true); stageBars = true;
            stagedGuide = site.guide;
            var keeper = site.GetComponent<MuseumKeeper>();
            stagedName = keeper && keeper.keeper >= 0 && keeper.keeper < StoryScript.Keepers.Length ? StoryScript.Keepers[keeper.keeper].Name : null;
            // This scene turns the speaker to the visitor itself; the plain panel engagement must not undo it.
            if (engagedGuide == stagedGuide) engagedGuide = null;
            if (stagedGuide)
            {
                Vector3 speaker = stagedGuide.transform.position;
                // the walking capsules let the visitor stand 0.56 m
                // from a person, the two heads 13 cm apart, and the two-shot then shows the back of one head. Nobody
                // talks like that. A visitor who stands too near is stood back to talking distance behind a short dip
                // to ink, and the two-shot is cut to instead of glided to.
                bool stoodBack = TalkPlace(stagedGuide.transform, out Vector3 place, out float facing);
                if (stoodBack)
                {
                    if (!calm) { ui.Fade(1f, .1f); stageFaded = true; yield return MomentHold(.12f); }
                    TalkStand(place, facing);
                }
                FrameShot(transform.position, speaker, site.transform.position, out var position, out var rotation, out float fieldOfView);
                rig.Cinematic(position, rotation, fieldOfView, calm || stoodBack ? 0f : .7f);
                avatar.LookAt(speaker + Vector3.up * 1.55f);
                stagedGuide.LookAt(transform.position + Vector3.up * 1.55f);
                stagedGuide.Engage(true, transform.position);
                if (stageFaded) { yield return null; ui.Fade(0f, .22f); stageFaded = false; }
            }
            MuseumSound.Play(Cue.Open);
            yield return MomentHold(.55f);
        }

        // ------------------------------------------------------------------ personal space

        private const float PersonalReach = .62f;       // the room a person keeps round them; with the visitor's own capsule, 0.9 m between the two
        private const float PersonalClear = .42f;       // the walking route always stays this far outside that room
        private const string PersonalName = "Personal space";

        /// <summary>
        /// The capsule a person is cast with is 0.24 m wide, so a visitor could walk up until the two
        /// stood 0.56 m apart: through the visitor's eyes the face then fills the screen. Every person of a loaded
        /// hall gets a second, wider capsule that only the visitor's body meets (it lies on the layer no ray, no
        /// camera boom and no floor probe looks at). It is never wider than the walking route beside the person
        /// allows, so nothing the route passes can be closed off; a person the route brushes past gets none.
        /// </summary>
        private void PersonalSpace(int room)
        {
            if (!rooms.TryGetValue(room, out var hall) || !hall.IsValid() || route?.samples == null) return;
            int layer = LayerMask.NameToLayer("Ignore Raycast");
            foreach (var top in hall.GetRootGameObjects())
                foreach (var person in top.GetComponentsInChildren<VisitorWalk>(true))
                {
                    var own = person.GetComponent<CapsuleCollider>();
                    if (!own || person.transform.Find(PersonalName)) continue;
                    Vector3 feet = person.transform.position;
                    float nearest = float.MaxValue;
                    for (int i = 0; i < route.samples.Length; i++)
                    {
                        var sample = route.samples[i];
                        if (sample.room != room || Mathf.Abs(sample.Eye.y - route.eyeHeight - feet.y) > 1.2f) continue;
                        float dx = sample.Eye.x - feet.x, dz = sample.Eye.z - feet.z;
                        nearest = Mathf.Min(nearest, dx * dx + dz * dz);
                    }
                    float reach = Mathf.Min(PersonalReach, Mathf.Sqrt(nearest) - PersonalClear - body.radius);
                    float scale = Mathf.Max(.01f, person.transform.lossyScale.y);
                    if (reach * 1.0f <= own.radius * scale + .08f) continue;
                    var space = new GameObject(PersonalName) { layer = layer >= 0 ? layer : 2 };
                    space.transform.SetParent(person.transform, false);
                    var capsule = space.AddComponent<CapsuleCollider>();
                    capsule.direction = 1;
                    capsule.radius = reach / scale;
                    capsule.height = own.height;
                    capsule.center = own.center;
                }
        }

        // ------------------------------------------------------------------ talking distance

        private const float TalkNear = 1.5f;            // a visitor nearer than this to a speaker is stood back before the two-shot
        private static readonly float[] TalkGaps = { 1.7f, 1.5f };                              // to here, or to here when there is no room
        private static readonly float[] TalkTurns = { 0f, 25f, -25f, 50f, -50f, 80f, -80f };    // round the speaker, from where the visitor came

        /// <summary>
        /// Where the visitor stands to talk with <paramref name="speaker"/> when they have walked up too near: at talking
        /// distance on the line they came along, or a little round the speaker when a wall, a case or a rope is there.
        /// False when the visitor already stands well, or when no free place was found (the scene then plays where they are).
        /// </summary>
        private bool TalkPlace(Transform speaker, out Vector3 place, out float facing)
        {
            place = transform.position; facing = yaw;
            Vector3 away = transform.position - speaker.position;
            float rise = away.y;
            away.y = 0f;
            float gap = away.magnitude;
            // Only on the speaker's own floor, and only a body that walks (not one carried on a tour's dolly).
            if (gap >= TalkNear || Mathf.Abs(rise) > .5f || !body.enabled) return false;
            away = gap > .05f ? away / gap : speaker.forward;
            // The visitor's own capsule is no obstacle to the visitor.
            body.enabled = false;
            bool found = false;
            for (int g = 0; g < TalkGaps.Length && !found; g++)
                for (int t = 0; t < TalkTurns.Length && !found; t++)
                    found = TalkFree(speaker, speaker.position + Quaternion.Euler(0f, TalkTurns[t], 0f) * away * TalkGaps[g], out place);
            // Nothing free on the side the visitor came from (they squeezed in behind the speaker, against a wall):
            // then in front of the speaker, where the cast left room for a visitor.
            Vector3 front = speaker.forward; front.y = 0f;
            if (!found && front.sqrMagnitude > .01f)
            {
                front.Normalize();
                for (int g = 0; g < TalkGaps.Length && !found; g++)
                    for (int t = 0; t < TalkTurns.Length && !found; t++)
                        found = TalkFree(speaker, speaker.position + Quaternion.Euler(0f, TalkTurns[t], 0f) * front * TalkGaps[g], out place);
            }
            body.enabled = true;
            if (!found) { place = transform.position; return false; }
            Vector3 toward = speaker.position - place;
            facing = Mathf.Atan2(toward.x, toward.z) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>
        /// A place the visitor can be stood at: level floor at the height they stand on, room for the body, and an open
        /// way both to the speaker and from where the visitor stands now (so never behind a rope, a rail, a case or a wall).
        /// </summary>
        private bool TalkFree(Transform speaker, Vector3 spot, out Vector3 place)
        {
            place = spot;
            const int solid = Physics.DefaultRaycastLayers;
            Vector3 here = transform.position;
            if (!Physics.Raycast(new Vector3(here.x, here.y + .7f, here.z), Vector3.down, out var under, 1.3f, solid, QueryTriggerInteraction.Ignore)) return false;
            if (!Physics.Raycast(new Vector3(spot.x, here.y + .7f, spot.z), Vector3.down, out var ground, 1.3f, solid, QueryTriggerInteraction.Ignore)) return false;
            // The same floor: not a plinth, a step or a kerb.
            if (Mathf.Abs(ground.point.y - under.point.y) > .06f || ground.transform.IsChildOf(speaker)) return false;
            place = new Vector3(spot.x, here.y + (ground.point.y - under.point.y), spot.z);
            float radius = body.radius + .05f;
            Vector3 low = place + Vector3.up * (radius + .14f), high = place + Vector3.up * (body.height - radius);
            if (Physics.CheckCapsule(low, high, radius, solid, QueryTriggerInteraction.Ignore)) return false;
            // Open at shin, hip and chest height, to the speaker and from where the visitor stands.
            foreach (float height in TalkHeights)
            {
                Vector3 at = place + Vector3.up * height;
                if (Physics.Linecast(here + Vector3.up * height, at, out var way, solid, QueryTriggerInteraction.Ignore)
                    && !way.transform.IsChildOf(speaker)) return false;
                if (Physics.Linecast(at, speaker.position + Vector3.up * height, out var between, solid, QueryTriggerInteraction.Ignore)
                    && !between.transform.IsChildOf(speaker)) return false;
            }
            return true;
        }

        private static readonly float[] TalkHeights = { .3f, .9f, 1.35f };

        /// <summary>Stands the visitor at a talking place, turned to the speaker, at rest; the walking view will look that way too.</summary>
        private void TalkStand(Vector3 place, float facing)
        {
            yaw = facing;
            pitch = 0f;
            motor.Teleport(place, facing);
            speed = Vector3.zero;
            keyTurn = 0; lookIdle = 0;
            ui.ResetTouch();
            avatar.StopImmediately();
            rig.SetGait(0, 0, false);
        }

        /// <summary>
        /// Chooses a camera for two people (or a person and what they look at). It prefers a place
        /// over the visitor's shoulder, on whichever side is clear, then the exhibit's own surveyed
        /// viewpoint, and finally a plain medium shot in front of the subject. The lens narrows
        /// with distance so the subject keeps most of the frame's height.
        /// </summary>
        private void FrameShot(Vector3 visitor, Vector3 subject, Vector3 stand, out Vector3 position, out Quaternion rotation, out float fieldOfView)
        {
            Vector3 away = visitor - subject;
            away.y = 0;
            float gap = away.magnitude;
            away = gap > .2f ? away / gap : -transform.forward;
            Vector3 side = Vector3.Cross(Vector3.up, away);
            Vector3 face = subject + Vector3.up * 1.52f;
            position = subject + away * Mathf.Clamp(gap * .6f, 1.1f, 1.7f) + side * .35f + Vector3.up * 1.55f;
            for (int i = 0; i < 5; i++)
            {
                Vector3 candidate = i switch
                {
                    0 => visitor + away * .95f + side * .58f + Vector3.up * 1.62f,
                    1 => visitor + away * .95f - side * .58f + Vector3.up * 1.62f,
                    2 => visitor + away * .45f + side * .62f + Vector3.up * 1.66f,
                    3 => visitor + away * .45f - side * .62f + Vector3.up * 1.66f,
                    _ => stand + Vector3.up * 1.55f
                };
                if (!ClearShot(candidate, face, visitor) || !SeenFromSubject(candidate, face)) continue;
                position = candidate;
                break;
            }
            Vector3 aim = Vector3.Lerp(face, visitor + Vector3.up * 1.5f, .16f);
            rotation = Quaternion.LookRotation(aim - position, Vector3.up);
            fieldOfView = Mathf.Clamp(2f * Mathf.Atan(1.25f / Mathf.Max(.5f, (face - position).magnitude)) * Mathf.Rad2Deg, 26f, 44f);
        }

        private static bool ClearShot(Vector3 camera, Vector3 face, Vector3 visitor)
        {
            // Not inside the visitor, not inside the scenery, and with an open line to the subject's face.
            Vector3 flat = camera - visitor;
            flat.y = 0;
            if (flat.sqrMagnitude < .5f * .5f) return false;
            if (Physics.CheckSphere(camera, .16f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            Vector3 line = face - camera;
            float reach = line.magnitude - .45f;
            return reach <= 0 || !Physics.Raycast(camera, line.normalized, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        /// <summary>
        /// The same line as <see cref="ClearShot"/>, tested from the subject's end. A ray only meets surfaces that face it, so
        /// from a camera standing inside a column or behind a one-sided wall the way to the face looks open, while from the
        /// face that surface is met (22 Nov 2026: at Zeliha's site the shoulder camera stood 0.24 m inside Atrium_Column_2 and
        /// the two-shot showed only the column). Used for the two-shot only; the finale's framing keeps ClearShot alone.
        /// </summary>
        private static bool SeenFromSubject(Vector3 camera, Vector3 face)
        {
            Vector3 line = camera - face;
            float reach = line.magnitude - .45f;
            if (reach <= 0) return true;
            Vector3 along = line / line.magnitude;
            return !Physics.Raycast(face + along * .45f, along, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        // ------------------------------------------------------------------ ending

        /// <summary>
        /// The farewell: four held looks across the panorama, each with one dated line, then the
        /// diary's last page. The story is marked finished only when the last line has been read,
        /// so an interrupted ending can be opened again from the panorama.
        /// </summary>
        private IEnumerator EndingScene()
        {
            shownChapter = Chapter.Farewell;
            controlLocked = true;
            // The approved story is won in the stone room, and the panorama hall is not loaded there. The
            // chronology is filmed on the ring: cut to it first, behind ink, as the station-to-museum cut does.
            if (questOn && currentRoom != route.samples[PanoramaView].room)
            {
                ui.Fade(1, calm ? .25f : .6f); stageFaded = true;
                yield return MomentHold(calm ? .3f : .7f);
                while (busy) yield return null;
                Jump(PanoramaView);
                yield return null;
                while (busy) yield return null;
                // If the panorama could not be opened nothing is shown over the wrong hall; FinaleTick tries again.
                if (currentRoom != route.samples[PanoramaView].room) { ui.Fade(0, .5f); stageFaded = false; yield break; }
                controlLocked = true;
            }
            ui.Letterbox(true); stageBars = true;
            // Let the last wave's own fanfare finish before the bell.
            yield return MomentHold(1.4f);
            MuseumSound.Play(Cue.Bell);
            var card = StoryScript.Chapters[(int)Chapter.Farewell];
            var closing = StoryScript.Closing;
            // The approved finale has already read the notebook's last line; the chronology then ends on its last date.
            int entries = closing.Length;
            if (questOn) QuestClosing(ref entries);
            for (int i = 0; i < entries; i++)
            {
                yield return ClosingView(ClosingViews[i % ClosingViews.Length]);
                if (i == 0)
                {
                    MuseumSound.Play(Cue.Chapter);
                    ui.Chapter(card.Kicker, card.Title, card.Line, 3.4f);
                    yield return MomentHold(3.6f, true);
                }
                talkSingle[0] = closing[i].line;
                // In the approved story the notebook was closed in the finale; the last date ends on its own button.
                yield return MomentTalk(closing[i].date, talkSingle, i < entries - 1 ? "Devam" : questOn ? StoryScript.ChronologyButton : "Defteri kapat");
            }
            MuseumSound.Play(Cue.Bell, .7f);
            MuseumSound.Haptic(1);
            ui.Fade(1, calm ? .3f : 1.1f); stageFaded = true;
            yield return MomentHold(calm ? .35f : 1.2f);
            momentAfter = FinishStory;
        }

        /// <summary>Dips through ink to one of the ring's stands and lets the view drift slowly across the canvas.</summary>
        private IEnumerator ClosingView(int sample)
        {
            var view = route.samples[sample];
            var facing = Quaternion.LookRotation(view.Look - view.Eye, Vector3.up);
            ui.Fade(1, .3f); stageFaded = true;
            yield return MomentHold(.34f);
            rig.Cinematic(view.Eye, calm ? facing : Quaternion.Euler(0, -5f, 0) * facing, 54f, 0f);
            yield return null;
            if (!calm) rig.Cinematic(view.Eye, Quaternion.Euler(0, 5f, 0) * facing, 54f, 14f);
            ui.Fade(0, .5f); stageFaded = false;
            yield return MomentHold(.3f);
        }

        private void FinishStory()
        {
            if (story != null && story.Finish()) Save();
            shownChapter = Chapter.Complete;
            MuseumSound.Play(Cue.Chapter);
            RefreshObjective();
            ShowCredits();
        }
    }
}
