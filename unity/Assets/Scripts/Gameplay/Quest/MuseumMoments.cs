using System.Collections;
using UnityEngine;

namespace AntepMuseum
{
    // <moments-clocks> (this block is pure: it reads a Journey and nothing of Unity, so it can be run offline)
    /// <summary>
    /// The two clocks of the approved story: the 50-second run to Kâtip Sabri and the 45 seconds of
    /// the stone room.     ///
    /// Neither is a timer that somebody starts and must remember to stop. A clock EXISTS only while
    /// the saved story says its step is the one in hand, and that is asked again at every step:
    /// "Bölümü baştan oyna", "Son kapıdan sürdür", a collapse, a level change or a finished step end
    /// it because the state says so. It loses time only while the player is free, and it is never
    /// saved: another session starts with no clock (see MuseumGame.MomentsSession).
    /// </summary>
    internal struct MomentsClocks
    {
        /// <summary>What a step reports: the run just ran out, the stone room just ran out.</summary>
        public const int RunOut = 1, StoneOut = 2;

        /// <summary>Seconds left on each clock. Below zero: not running.</summary>
        public float Run, Stone;
        /// <summary>What the stone-room clock is measured against: 45 at first, 15 after each time it ran out.</summary>
        public float StoneTotal;

        public static MomentsClocks Idle => new MomentsClocks { Run = -1f, Stone = -1f, StoneTotal = Quest.StoneSeconds };

        /// <summary>The run can be on the clock: the map is solved, the register not yet handed over, the clock has not run out before, a kandil burns.</summary>
        public static bool RunExists(Journey j) =>
            j != null && j.level == 1 && j.kandil > 0 && Quest.Done(j, StepId.ZelihaMap) && !Quest.Done(j, StepId.SabriGive) && !Quest.Is(j, Flag.RunLate);

        /// <summary>The stone room can be on the clock: inside moment 1 with the water lock still shut, a kandil burns.</summary>
        public static bool StoneExists(Journey j) =>
            j != null && j.level == 2 && j.kandil > 0 && j.moment == 1 && !Quest.Done(j, StepId.WaterLock);

        /// <summary>Puts the run on the clock. False when the state does not allow one or it is already running: a second call never adds time.</summary>
        public bool StartRun(Journey j)
        {
            if (!RunExists(j) || Run >= 0f) return false;
            Run = Quest.RunSeconds;
            return true;
        }

        /// <summary>
        /// One step of both clocks. <paramref name="free"/>: the player walks freely (no panel, scripted
        /// scene, jump or wave); without it no time passes. <paramref name="onStoneFloor"/>: the feet are on
        /// the Kastel floor, which is what starts the stone-room clock. Returns RunOut and StoneOut bits for
        /// what ran out in this step; the caller takes the kandil. The run ends when it runs out. The stone
        /// room goes on with Quest.StoneRetry more seconds each time, until the state ends it.
        /// </summary>
        public int Step(Journey j, float seconds, bool free, bool onStoneFloor)
        {
            int rang = 0;
            if (!RunExists(j)) Run = -1f;
            else if (Run >= 0f && free && (Run -= seconds) <= 0f) { Run = -1f; rang |= RunOut; }

            if (!StoneExists(j)) { Stone = -1f; StoneTotal = Quest.StoneSeconds; }
            else if (Stone < 0f) { if (free && onStoneFloor) Stone = StoneTotal = Quest.StoneSeconds; }
            else if (free && (Stone -= seconds) <= 0f) { Stone = StoneTotal = Quest.StoneRetry; rang |= StoneOut; }
            return rang;
        }
    }
    // </moments-clocks>

    // The four returns to 1920 and the two clocks.
    //
    // A moment is SAVED STATE (Journey.moment, 0 or 1 to 4), not a scene: it lasts through a board,
    // the pause panel and "Güvenli noktaya dön". Everything here follows that state:
    // the look one comparison in MomentsTick; nothing else calls Remember in a quest session
    // the sets MuseumPast.Set, from PastLoaded and from MomentsTick
    // moment 4 starts by itself whenever the state owes it and the player is free
    // both clocks exist only while the state says so (MomentsClocks above)
    // The scripted scenes only stage what the rules have already decided ("finish first, then stage").
    public sealed partial class MuseumGame
    {
        private const float MomentsStoneFloor = -4.5f;      // feet below this stand on the Kastel floor (it lies at -4.95)
        private const float MomentsSealSeconds = 2.5f;      // how long the seal fills the screen
        private const float MomentsSealLens = 36f;          // field of view of the close shot on the hands and the lid
        private const float MomentsCardSeconds = 4f;        // how long a clue stays on its card
        // How far from #6185 the seal scene still counts the visitor as standing there (no jump). The nearest box
        // bench is 5.58 m from #6185 and a site comes within reach at 4 m: 1 m keeps every box out of reach.
        private const float MomentsFootReach = 1f;

        private MomentsClocks momentsClocks = MomentsClocks.Idle;
        private Journey momentsStory;                       // the story the clocks belong to
        private int momentsFrame = -2;                      // frame of the last tick: a gap means the menu was in between
        private bool momentsRunHold, momentsRunTold;        // the run button is still to be held on; the run hint has been shown
        private bool momentsRunDecided;                     // this session's first free frame has asked whether the run is owed
        private bool momentsPauseOwed;                      // the app went to the background during a jump while a clock ran
        private MuseumPast[] momentsPasts;                  // every MuseumPast of the loaded halls, as of the last hall load
        private MuseumPast momentsHearth;                   // whose hearth the lantern stands at; none: a place chosen by LanternAhead
        private float momentsCardUntil;                     // a clue card is on screen until then (unscaled time)

        /// <summary>
        /// True in a session of the approved story: MomentsTick runs every frame and owns the 1920 look
        /// and the sets. False in a tour, in the old story and with no story (MemoryUpdate looks after both there).
        /// </summary>
        private bool MomentsOwnLook => questOn && !tour && story != null;

        // ------------------------------------------------------------------ entering

        /// <summary>A site that starts a moment (Moment1, Moment2, Moment3) or is played inside one (WaterLock, Waves).</summary>
        internal void OpenMomentStep(MuseumSite site, StepId id)
        {
            if (story == null || momentActive) return;
            switch (id)
            {
                case StepId.WaterLock:
                    // The right alcove of moment 1: the valve board, exactly as the old Kastel site opened it.
                    // The stone-room clock does not tick while it is open (MomentsTick: free is false under a panel).
                    MuseumSound.Play(Cue.Open);
                    System.Array.Clear(valves, 0, valves.Length);
                    ShowWater();
                    break;
                case StepId.Waves:
                    // The panorama site again, inside moment 3: after a pause, "Ana menü" and "Devam et", or a kill.
                    // the three looks, not the wave briefing (MuseumGaze).
                    MuseumSound.Play(Cue.Open);
                    GazeBegin();
                    break;
                case StepId.Moment1:
                case StepId.Moment2:
                case StepId.Moment3:
                    if (Quest.Ready(story, id)) StartMoment(MomentsEnterScene(site, id));
                    break;
            }
        }

        /// <summary>
        /// The key is used: at the stone plaque (ÇEŞME), with Meryem Abla (KÖPRÜ), at the panorama rail (EV).
        /// Finish first, then stage: the rule call that starts the moment is the first statement of the
        /// closing part. Cut short before it, nothing has happened and the site offers the key again; cut
        /// short after it, the moment is running and nothing is lost.
        /// </summary>
        private IEnumerator MomentsEnterScene(MuseumSite site, StepId id)
        {
            var text = StoryScript.Steps[(int)id];
            int moment = Quest.Steps[(int)id].Starts;
            bool person = site && site.guide;
            if (person)
            {
                yield return MeetScene(site);
                talkGesture = VisitorGesture.Show;
            }
            else
            {
                controlLocked = true;
                ui.Letterbox(true); stageBars = true;
                // The visitor turns to the plaque or the rail; the end of the scene gives the gaze back.
                if (site) avatar.LookAt(site.Point);
                MuseumSound.Play(Cue.Open);
                yield return MomentHold(.4f);
            }
            if (!string.IsNullOrEmpty(text.Speaker) && text.Lines != null && text.Lines.Length > 0)
                yield return MomentTalk(text.Speaker, text.Lines, text.Button);
            // The key is handed to a person, or turned by the visitor's own hand.
            avatar.Play(person ? VisitorGesture.Give : VisitorGesture.Interact);
            MuseumSound.Play(Cue.Pickup);
            yield return MomentHold(calm ? .35f : .7f);

            // Closing part. From this line on the moment is saved state; for Moment3 the rule has opened the waves too.
            if (!FinishStep(id)) yield break;
            if (moment >= 1 && moment < StoryScript.Moments.Length)
            {
                var card = StoryScript.Moments[moment].Enter;
                ui.Chapter(card.Kicker, card.Title, card.Line, 3.6f);
            }
            // The hall slips to 1920 by itself: MomentsTick reads the new state on the next frame.
            yield return MomentHold(calm ? 1.2f : MemorySlide + .8f, true);
            // A panel cannot open inside a scene. If this is cut short, the rail offers the briefing itself (Waves).
            if (id == StepId.Moment3) momentAfter = MomentsBriefWaves;
        }

        private void MomentsBriefWaves()
        {
            if (story == null || !Quest.Ready(story, StepId.Waves)) return;
            // the three looks, not the wave briefing (MuseumGaze).
            GazeBegin();
        }

        /// <summary>
        /// Starts the 50-second run from Zeliha Hanım to Kâtip Sabri (Quest.RunSeconds). The clock is soft:
        /// when it runs out one kandil goes out, Flag.RunLate is set and the delivery goes on untimed.
        /// The run button is held on for the player, so the right thumb is free to turn. Both the hold and
        /// the hint wait for the first frame in which the player is free, so a send-off scene that follows
        /// this call neither loses them nor costs time.
        /// </summary>
        internal void StartRun()
        {
            if (!MomentsOwnLook) return;
            MomentsSession();
            if (!momentsClocks.StartRun(story)) return;
            momentsRunHold = true; momentsRunTold = false;
        }

        /// <summary>One of the dry alcoves of the stone room was tried during moment 1: one line, and the time it took.</summary>
        internal void OpenAlcove(MuseumSite site)
        {
            if (!site || site.number < 0 || site.number >= StoryScript.Spots.Length) return;
            var text = StoryScript.Spots[site.number];
            MuseumSound.Play(Cue.Tap);
            ui.Hint(string.IsNullOrEmpty(text.Body) ? text.Title : text.Body, 3.5f);
        }

        // ------------------------------------------------------------------ leaving

        /// <summary>
        /// The step that closes a moment is done. The state is already what it should be (0, or 4 after the
        /// waves), so the look follows by itself at the next tick; this only shows what the moment revealed.
        /// The clue of moments 1 to 3 is a card of its own, never a second banner in the frame of the step's
        /// reward banner; moment 4 leaves a hint.
        /// </summary>
        internal void EndMoment(int moment)
        {
            // The set of a finished moment goes at once, not a frame later.
            MomentsSets(MomentsRunning);
            if (moment < 1 || moment >= StoryScript.Moments.Length) return;
            var text = StoryScript.Moments[moment];
            if (moment <= 3)
            {
                ui.Chapter(string.Format(StoryScript.ClueKicker, moment), text.Clue, text.Back, MomentsCardSeconds);
                momentsCardUntil = Time.unscaledTime + MomentsCardSeconds + .4f;
            }
            else ui.Hint(text.Back, 4f);
        }

        // ------------------------------------------------------------------ the third wave

        partial void QuestWavesWon()
        {
            // FIRST, before any yield and before anything is shown: clue 3 is held, moment 4 is owed and the
            // anchor is the stone room. The old wave code has already saved chapter Farewell; a pause, a quit
            // or a kill after this line can neither lose the win nor reach the closing early. Called again by
            // ShowWaveReady if the won state is ever met with the step undone; Quest.LeaveMoment repairs a kill
            // in that second. Do not weaken this order.
            if (!FinishStep(StepId.Waves) && !StepDone(StepId.Waves)) return;
            // The clue as a card (the step's reward banner is already up). Moment 4 then starts by itself:
            // MomentsTick finds it owed in this same frame, and its scene waits for the card before it cuts.
            EndMoment(3);
        }

        // ------------------------------------------------------------------ moment 4, "Mühür"

        /// <summary>
        /// Moment 4, no risk: a travel cut to the stone room in 1920, young Halil's hands, the tin box, the
        /// seal filling the screen, and back to today with the visitor at #6185. Started only by MomentsTick,
        /// whenever the state owes it and the player is free: directly after the waves, again after Escape
        /// or a pause in the middle, again after a quit and "Devam et". Nothing is gained before the last
        /// statement, so a scene cut short has simply not happened.
        /// </summary>
        private IEnumerator MomentsSealScene()
        {
            var text = StoryScript.Steps[(int)StepId.Seal];
            controlLocked = true;
            ui.Letterbox(true); stageBars = true;
            // Directly after the third wave clue 3 has only just been put on screen: the cut waits for it.
            // The last taps of the wave must not sweep the clue away, so it stays for a beat; then a tap moves on.
            float card = momentsCardUntil - Time.unscaledTime;
            if (card > 0f) yield return MomentHold(Mathf.Min(card, 1.6f));
            card = momentsCardUntil - Time.unscaledTime;
            if (card > 0f) yield return MomentHold(Mathf.Min(card, MomentsCardSeconds + 1f), true);
            ui.Hint(null, 0);
            ui.Fade(1, calm ? .25f : .6f); stageFaded = true;
            yield return MomentHold(calm ? .3f : .7f);
            while (busy) yield return null;
            // After a pause in the middle, or "Devam et", the visitor already stands there.
            if (!MomentsAtStoneFoot())
            {
                Jump(Quest.StoneFoot);
                yield return null;
                while (busy) yield return null;
                controlLocked = true;
            }

            // The stone room in 1920. A jump starts lifting the ink as it lands, so everything up to the
            // camera cut happens here without a yield: the first frame that shows anything shows the shot.
            // If the hall could not be opened the visitor is still on the ring: the scene then plays where
            // they stand, with the lines and the seal, so the story can go on.
            var past = MomentsAtStoneFoot() ? MomentsPast(4) : null;
            VisitorWalk halil = null;
            if (past)
            {
                past.Set(true);
                // A set built without a hearth still needs the lantern here, not on the ring where moment 3 left it.
                if (past.hearth) { MoveHearth(past.hearth.position); momentsHearth = past; }
                else { MoveHearth(LanternAhead()); momentsHearth = null; }
                if (past.set) halil = past.set.GetComponentInChildren<VisitorWalk>(true);
                // Close on the hands, the tin box and the lid. The generator aims the shot so that no alcove
                // is in the frame: the one decision of the finale must not be given away here.
                if (past.shot) rig.Cinematic(past.shot.position, past.shot.rotation, MomentsSealLens, 0f);
            }
            else
            {
                // The set has not been built yet (or the hall is missing): the empty floor, by lantern light.
                MoveHearth(LanternAhead());
                momentsHearth = null;
            }
            ui.Fade(0, calm ? .3f : .9f); stageFaded = false;
            // moment 4, the one 1920 scene that shows Halil himself, carries its reenactment card
            // ("CANLANDIRMA · 1920 · Mühür") like moments 1 to 3 (the frame of fiction). Clue 3's card is gone by now.
            if (StoryScript.Moments.Length > 4)
            {
                var enter = StoryScript.Moments[4].Enter;
                ui.Chapter(enter.Kicker, enter.Title, enter.Line, 3.6f);
            }
            yield return null;
            // A slow push toward the lid while the grandfather speaks.
            if (past && past.shot && !calm)
                rig.Cinematic(past.shot.position + past.shot.forward * .2f, past.shot.rotation, MomentsSealLens - 3f, 9f);
            if (halil) halil.Play(VisitorGesture.Interact);
            MuseumSound.Play(Cue.Open);
            yield return MomentHold(calm ? .5f : 1.1f);
            // the card is read before the first line covers the lower screen; a tap moves on.
            yield return MomentHold(1.2f, true);

            // The grandfather's voice over what is seen; subtitles only.
            if (text.Lines != null && text.Lines.Length > 0) yield return MomentTalk(text.Speaker, text.Lines, text.Button);
            if (halil) halil.Play(VisitorGesture.Give);
            yield return MomentHold(.6f);

            // The seal fills the screen.
            MuseumSound.Play(Cue.Bell, .7f);
            MuseumSound.Haptic(2);
            ShowSeal(MomentsSealSeconds);
            yield return MomentHold(MomentsSealSeconds);
            // Behind ink the set goes and the hall returns to today.
            ui.Fade(1, calm ? .25f : .5f); stageFaded = true;
            yield return MomentHold(calm ? .4f : .7f);
            momentAfter = MomentsSealSeen;
        }

        /// <summary>Outcome of moment 4: the seal has been seen (item Seal), the moment is over, the anchor stays at #6185.</summary>
        private void MomentsSealSeen()
        {
            if (FinishStep(StepId.Seal)) EndMoment(4);
        }

        /// <summary>
        /// True when the visitor stands in the stone room's hall on #6185 (Quest.StoneFoot), within
        /// MomentsFootReach. Every way into the scene that does not jump ("Devam et", a pause after the cut,
        /// "Güvenli noktaya dön") leaves the visitor on that sample; anyone further off is cut there behind ink,
        /// so the scene always ends at #6185 with no box within reach.
        /// </summary>
        private bool MomentsAtStoneFoot()
        {
            var foot = route.samples[Quest.StoneFoot];
            Vector3 floor = foot.Eye - Vector3.up * route.eyeHeight;
            return currentRoom == foot.room && (transform.position - floor).sqrMagnitude < MomentsFootReach * MomentsFootReach;
        }

        // ------------------------------------------------------------------ what exists only in 1920

        /// <summary>The moment whose look and set are on now: the saved one in a story session with a kandil left, else 0.</summary>
        private int MomentsRunning => MomentsOwnLook && story.kandil > 0 ? story.moment : 0;

        /// <summary>The MuseumPast of a moment in a loaded hall, or null (its hall is not loaded, or the props are not built yet).</summary>
        private MuseumPast MomentsPast(int moment)
        {
            if (moment <= 0 || momentsPasts == null) return null;
            // A hall that was unloaded leaves destroyed entries behind until the next hall loads.
            foreach (var past in momentsPasts)
                if (past && past.moment == moment) return past;
            return null;
        }

        /// <summary>Shows the set of the running moment and hides every other. Level triggered: called on every hall load and every frame.</summary>
        private void MomentsSets(int moment)
        {
            if (momentsPasts == null) return;
            foreach (var past in momentsPasts)
                if (past) past.Set(moment != 0 && past.moment == moment);
        }

        /// <summary>
        /// A hall finished loading (called in both stories and in a tour, and before any story exists): its
        /// sets are as generated. Hide every set unless its moment is running in a story session.
        /// </summary>
        partial void PastLoaded(int room)
        {
            momentsPasts = FindObjectsByType<MuseumPast>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            MomentsSets(MomentsRunning);
        }

        /// <summary>
        /// THE LOOK. The hall stands in 1920 exactly while the saved story is inside a moment and a kandil
        /// still burns (and not in the open air, which has no lantern night). This is the only place in a
        /// session of the approved story that calls Remember: it is what brings the hall back to today after
        /// a collapse, a restart, "Son kapıdan sürdür", a quit or a jump, whatever scene was cut short.
        /// </summary>
        private void MomentsLook()
        {
            int moment = story.kandil > 0 ? story.moment : 0;
            bool past = moment != 0 && currentRoom > 1;
            // The lantern stands at the hearth the generator placed for this moment, once the visitor is in its hall.
            var set = MomentsPast(moment);
            bool here = set && set.hearth && rooms.TryGetValue(currentRoom, out var hall) && set.gameObject.scene == hall;
            if (past != Remembering)
            {
                // Slipping into 1920 waits for a jump or a session start to land: the lantern's place is
                // measured from where the visitor stands. Returning to today never waits.
                if (!past || !busy)
                {
                    Remember(past, !past ? default : here ? set.hearth.position : LanternAhead());
                    momentsHearth = past && here ? set : null;
                }
            }
            else if (past && here && momentsHearth != set)
            {
                // The hall stayed in 1920 while the visitor was carried to another hall (the cut of moment 4).
                MoveHearth(set.hearth.position);
                momentsHearth = set;
            }
            MomentsSets(moment);
        }

        // ------------------------------------------------------------------ the tick

        /// <summary>
        /// Clocks and holds belong to one session of one story. MomentsTick runs on every frame of a story
        /// session and on no other, so a frame without it means the menu (or a tour) was in between; a story
        /// object that changed means level select or a new story. Either way nothing is carried over: after
        /// a quit the delivery is untimed and the stone room starts full again (story specification H9).
        /// </summary>
        private void MomentsSession()
        {
            int frame = Time.frameCount;
            if (!ReferenceEquals(momentsStory, story) || frame - momentsFrame > 1)
            {
                momentsClocks = MomentsClocks.Idle;
                momentsRunHold = momentsRunTold = momentsPauseOwed = false;
                momentsRunDecided = false;
                momentsCardUntil = 0f;
            }
            momentsStory = story; momentsFrame = frame;
        }

        partial void MomentsTick(float seconds, bool modalOpen, bool free)
        {
            MomentsSession();
            // "free" was worked out before the ticks that ran earlier in this frame; one of them may have
            // opened a panel, started a scene or begun a jump.
            free = free && !momentActive && !busy && !ui.Modal;

            // The look and the sets follow the saved state, whatever interrupted a scene.
            MomentsLook();

            // The app went to the background while a jump was landing and a clock existed: the pause panel could
            // not open then (ShowPause refuses while busy). It is owed, and opens on the first frame that allows it,
            // before any time passes. A clock that ended, a panel that is up or a scene that holds the player
            // in the meantime settle it: no time is passing there.
            if (momentsPauseOwed)
            {
                if (momentsClocks.Run < 0f && momentsClocks.Stone < 0f || ui.Modal || momentActive) momentsPauseOwed = false;
                else if (!busy)
                {
                    momentsPauseOwed = false;
                    ShowPause();
                    free = false;
                }
            }

            // Moment 4 is owed whenever the state says so (Seal is ready only in moment 4 with a kandil left).
            if (free && Quest.Ready(story, StepId.Seal))
            {
                StartMoment(MomentsSealScene());
                free = false;
            }

            // integration step (session 3), rule K7: the run is decided from the Journey. A session that finds the run owed and
            // not on the clock (the keepers' in-memory start was lost to "Ana menü" and "Devam et", or to a kill) puts it
            // on the clock again, in full, on its first free frame: quitting no longer makes the delivery untimed. Only that
            // first frame asks, so "Son kapıdan sürdür" and a restart inside a session still never start a clock (story specification D).
            if (free && !momentsRunDecided)
            {
                momentsRunDecided = true;
                if (momentsClocks.Run < 0f && MomentsClocks.RunExists(story)) StartRun();
            }

            // The two clocks, derived from the Journey in this very step.
            int rang = momentsClocks.Step(story, seconds, free, transform.position.y < MomentsStoneFloor);
            if ((rang & MomentsClocks.RunOut) != 0)
            {
                // Late: one kandil, once. The delivery goes on untimed and the walk is never repeated.
                Quest.Raise(story, Flag.RunLate);
                LoseKandil(Cause.Clock);
            }
            if ((rang & MomentsClocks.StoneOut) != 0)
            {
                // Out of time: from now on the right alcove is pinned, one kandil goes out and the clock goes on with less.
                Quest.Raise(story, Flag.StoneHelp);
                LoseKandil(Cause.Clock);
            }
            // A kandil that went out may have ended a clock (the last one ends both): ask the state again, with no time passing.
            if (rang != 0) momentsClocks.Step(story, 0f, false, false);

            // The run button is held on for the player at the start of the run, and again whenever a panel
            // or a scene (which let it go) gives the controls back while the clock still runs.
            if (momentsClocks.Run < 0f) momentsRunHold = false;
            else if (!free) momentsRunHold = true;
            else if (momentsRunHold)
            {
                momentsRunHold = false;
                ui.LockRun(true);
                if (!momentsRunTold) { momentsRunTold = true; ui.Hint(StoryScript.RunHint, 4.5f); }
            }

            // Shown every tick while a clock exists, also frozen under a board or the pause panel. The captions are
            // the goals of the two steps, as the seam's stand-in and the module have them: the run carries
            // where it leads, the stone room what is sought (it names no alcove: every alcove has the same button).
            // The interface hides a clock whose caption is empty, so a running clock always gets words.
            if (momentsClocks.Run >= 0f)
                ui.Clock(MomentsCaption(StoryScript.Steps[(int)StepId.SabriGive].Goal, StoryScript.Steps[(int)StepId.SabriGive].Label),
                    momentsClocks.Run, Quest.RunSeconds);
            else if (momentsClocks.Stone >= 0f)
                ui.Clock(MomentsCaption(StoryScript.Steps[(int)StepId.WaterLock].Goal, StoryScript.Moments[1].Enter.Title),
                    momentsClocks.Stone, momentsClocks.StoneTotal);
            else ui.Clock(null, 0f, 0f);
        }

        /// <summary>The first caption that has words, else the second; never empty while either has some.</summary>
        private static string MomentsCaption(string first, string second) => !string.IsNullOrEmpty(first) ? first : second ?? "";

        /// <summary>
        /// The app went to the background. Called whenever the approved story is switched on, so also in a
        /// tour and with no story: there it does nothing. In a story session a clock that was running stops
        /// behind the pause panel, so nobody comes back to seconds already gone. (With a panel already open
        /// no time passes anyway. Unattended playback has nobody to come back.)
        /// </summary>
        partial void QuestBackground()
        {
            if (!MomentsOwnLook || demo || ui.Modal) return;
            // a scripted scene (Sabri's talk at the end of the run) holds the clocks by itself and
            // goes on after the background; a pause here would cut the talk before its outcome and cost the kandil it saved.
            if (momentActive) return;
            // Clocks of another session are no clocks: MomentsTick has not run for this story since the menu.
            if (!ReferenceEquals(momentsStory, story) || Time.frameCount - momentsFrame > 1) return;
            if (momentsClocks.Run < 0f && momentsClocks.Stone < 0f) return;
            // A jump is landing ("Güvenli noktaya dön" while a clock runs): ShowPause refuses while busy, so the
            // pause is owed and MomentsTick opens it as soon as the jump has landed, before the clock moves again.
            if (busy) { momentsPauseOwed = true; return; }
            ShowPause();
        }
    }
}
