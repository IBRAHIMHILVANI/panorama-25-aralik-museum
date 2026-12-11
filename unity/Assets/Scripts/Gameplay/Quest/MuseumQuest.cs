using System;
using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    // The game side of the rules in Quest.Rules.cs: every hook of
    // MuseumGame.Quest.cs marked QUEST, and the services StepDone, FinishStep, WonStars and SeeSource.
    //
    // This file is the dispatcher. A story site is opened by nobody but QuestOpenSite, which hands the
    // visitor to the module that owns the step (OpenKeeper, OpenMomentStep, OpenAlcove, OpenBox,
    // OpenFilm). It is also the only caller of Quest.Complete outside the rules file.
    //
    // It starts nothing that is owed: a collapse is LivesTick's, the closing chronology FinaleTick's,
    // moment 4 MomentsTick's. What it keeps true by itself, every frame of a story session, is small:
    // the HUD follows the Journey (QuestTick), and a board's reward that a pause stranded is paid as
    // soon as the player is free again.
    //
    // No player text lives here: every word comes from StoryScript.
    public sealed partial class MuseumGame
    {
        private StepId questPending = (StepId)(-1);     // a board step whose reward banner is still to come
        private Journey questPendingFor;                // the story that step was done in
        private int questSkipTo = -1;                   // "-antep-step": the sample the next session starts at, used once

        // Per session; reset by QuestSessionStarted.
        private int questShownLevel;                    // the level whose card has been shown
        private float questCardDue;                     // when the card of a level just entered is shown
        private bool questFictionShown;                 // the notice of fiction at the museum door
        private ulong questWhispered;                   // one bit per row of StoryScript.Whispers already said
        private int questWhisperRow = -1;               // the row whose line may still be on the hint line
        private float questQuietUntil;                  // no grandfather's line before this time
        private int questHudStamp;                      // what the HUD last showed, as QuestStamp

        private string[][] questGlyphs;                 // lock chip pictograms per gate; the last row is the three clues
        private readonly List<MuseumSubject> questSubjects = new();
        private int questSubjectHalls = -1;             // the loaded halls the list above was read from, one bit each

        private const float QuestCardBeat = .7f;        // a level card follows whatever caused it by this much
        private const float QuestWhisperGap = 20f;      // shortest time between two of the grandfather's lines

        // the red room and the way into it and out again (route samples; the stand is
        // #5895-#5970, the portraits passage's line ends at #5822). story script: nothing fictional in the red room,
        // so while the visitor stands here the HUD names no task and no keeper, no pin is shown, and the notice of a
        // relit kandil waits until the visitor is out again.
        private const int QuestSilentFrom = 5826, QuestSilentTo = 6038;
        private bool questSilentShown;                  // the HUD last drawn for the silent stretch
        private bool questRelightOwed;                  // a kandil relit inside the silent stretch, told outside it

        /// <summary>True while the visitor stands in the red room's stretch of the route.</summary>
        private bool QuestSilent => stable >= QuestSilentFrom && stable <= QuestSilentTo;
        private const float QuestReach = 2.4f;          // at arm's length the site's own marker takes over from the pin
        private const float QuestGateReach = 1f;        // a rope's pin stays longer: the rope opens within three metres of its opening

        /// <summary>A story session of the approved story: the only state in which this file changes anything.</summary>
        private bool QuestLive => questOn && !tour && story != null;

        /// <summary>
        /// Stars of the level that was won last, read before the rules reset the run for the next level.
        /// LevelWon shows these; Quest.Stars(story) is already the new run's by then.
        /// </summary>
        internal int WonStars { get; private set; }

        // ------------------------------------------------------------------ sessions

        // Awake, before any session: a save that exists is made playable by the quest (version 1, a moment cut short).
        partial void QuestLoaded() { if (questOn && !tour && story != null) Quest.Adopt(story); }

        partial void QuestBegan()
        {
            questSkipTo = -1;
            if (!QuestLive) return;
            Quest.Adopt(story);
            // Developer aid, editor and development builds only: "-antep-step WaterLock" starts a new story
            // with every earlier step done, standing where that step is played, inside its moment if it has one.
            if (!Application.isEditor && !Debug.isDebugBuild) return;
            var arguments = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(arguments, "-antep-step");
            if (flag < 0 || flag + 1 >= arguments.Length) return;
            if (!Enum.TryParse(arguments[flag + 1], true, out StepId until) || !Enum.IsDefined(typeof(StepId), until))
            {
                Debug.LogWarning("Antep quest: -antep-step does not name a step: " + arguments[flag + 1]);
                return;
            }
            Quest.Skip(story, until);
            // Begin saves next, and Save writes the checkpoint from "stable": keep the place Skip chose.
            questSkipTo = stable = story.checkpoint;
            Debug.Log($"Antep quest: -antep-step {until}: a new story at sample {story.checkpoint}, level {story.level}, moment {story.moment}.");
        }

        partial void QuestResume(ref int sample)
        {
            if (!QuestLive) return;
            // A story just skipped to a step is not repaired by Adopt: that would drop the moment it starts in.
            if (questSkipTo >= 0) { sample = questSkipTo; questSkipTo = -1; return; }
            // On the tram and on the walk to the museum door the old opening owns the place.
            if (story.chapter != Chapter.Arrival) sample = Quest.Adopt(story);
        }

        partial void QuestSessionStarted(int sample)
        {
            if (!QuestLive) return;
            // A level started from level select announces itself; a resumed save does not repeat its card,
            // and a new story on the tram gets its card from the old opening. a save resumed
            // in Level 2 whose reply was never read in this process (a kill after the correspondence board) gets
            // the reply again (KeepersTick) and then the Level 2 card, as the board's own session did.
            questShownLevel = replaying || KeepersReplyPending ? 0 : story.level;
            questSilentShown = false;
            questRelightOwed = false;
            questCardDue = 0f;
            questFictionShown = false;
            questWhispered = 0;
            questWhisperRow = -1;
            // The banner of the session start has the screen first.
            questQuietUntil = Time.unscaledTime + 4f;
            // A board's reward that another story, or a run since restarted, left unclaimed belongs to nobody now.
            if ((int)questPending >= 0 && !QuestPendingStands) QuestDropReward();
            // Nothing that is owed is started here: LivesTick, FinaleTick and MomentsTick read the state themselves.
            RefreshObjective();
        }

        partial void QuestArrived()
        {
            if (!QuestLive) return;
            Quest.Complete(story, StepId.Arrive);
            // The old chapter card did this; nothing else tells the HUD and the pin that the museum door is behind.
            RefreshObjective();
            guidanceDue = 0;
        }

        // ------------------------------------------------------------------ services

        /// <summary>True when the step is done in the story being played.</summary>
        internal bool StepDone(StepId id) => story != null && Quest.Done(story, id);

        /// <summary>
        /// Completes a ready step: the rules, the save, the reward banner from StoryScript.Steps, the
        /// HUD, the gates and, at the end of a level, the result. Returns false, changing nothing, when
        /// the step was not ready. Safe inside a running scripted moment ("finish first, then stage")
        /// for every step but Notebook, whose result sheet is a panel: call that one from momentAfter.
        /// </summary>
        internal bool FinishStep(StepId id)
        {
            if (!QuestLive || (int)id < 0 || (int)id >= Quest.StepCount) return false;
            // The clue of the wave game is owed only once the third wave is won (Journey.EndWave has set
            // Farewell); the rule itself looks at the moment alone, so the game side holds this line.
            if (id == StepId.Waves && story.chapter != Chapter.Farewell) return false;
            int level = story.level, gates = story.gates, kandil = story.kandil, stars = Quest.Stars(story);
            if (!Quest.Complete(story, id)) return false;
            bool levelWon = story.level != level;
            if (levelWon || id == StepId.Notebook) WonStars = stars;
            var text = StoryScript.Steps[(int)id];
            Complete(text.Title, text.Detail);
            if (story.gates != gates) ApplyGates();
            // A rope the step itself opened (the archive door after the third answer) relights a kandil like any other.
            if (!levelWon && story.kandil > kandil) RelightKandil();
            if (levelWon) LevelWon(level);
            else if (id == StepId.Notebook) LevelWon(2);
            return true;
        }

        /// <summary>A source of answers was read: remembered, and the questions it answers open again.</summary>
        internal void SeeSource(SourceId source)
        {
            if (!QuestLive) return;
            int seen = story.seen, closed = story.closed;
            Quest.See(story, source);
            // The notebook reports the pouch tag and the water note every time it opens: only news is written.
            if (story.seen != seen || story.closed != closed) Save();
        }

        // ------------------------------------------------------------------ sites

        partial void QuestAvailable(MuseumSite site, ref bool available) => available = QuestOffers(site);

        /// <summary>
        /// Whether the story offers a site now. The same test guards QuestOpenSite, so a site that is
        /// reached by any other path than the action button (playback, a selection a frame old) opens nothing.
        /// </summary>
        private bool QuestOffers(MuseumSite site)
        {
            if (!QuestLive || !site || story.level < 1 || story.kandil <= 0 || story.chapter == Chapter.Arrival) return false;
            if (Quest.At(story, site.action, site.number) >= 0) return true;
            if (site.action == SiteAction.Spot)
            {
                switch ((SpotId)site.number)
                {
                    // The dry alcoves of the stone room exist only for the search of moment 1.
                    case SpotId.AlcoveThird:
                    case SpotId.AlcoveFourth:
                        return story.moment == 1 && !Quest.Done(story, StepId.WaterLock);
                    // The two other boxes are choices only while the choice is open.
                    case SpotId.BoxLeft:
                    case SpotId.BoxRight:
                        return Quest.Ready(story, StepId.Box);
                    case SpotId.Schools:
                    case SpotId.Quote:
                        return Quest.Done(story, StepId.Film);
                    // The stone plaque and the seal box are offered for their ready step alone; the first
                    // alcove (a photograph with real names) takes nothing of the story.
                    default:
                        return false;
                }
            }
            // A keeper who is in the hall always has a line, even with nothing to hand over yet.
            return site.guide && Quest.Done(story, StepId.Film) && (story.moment == 0 || story.moment == 2) &&
                   Quest.Waiting(story, site.action, site.number) >= 0;
        }

        partial void QuestSiteLabel(MuseumSite site, ref string label)
        {
            if (!site) return;
            // Reached in a tour and before a story exists: an exhibit keeps its card title, everything else its generated one.
            if (site.action == SiteAction.Exhibit)
            {
                var cards = StoryScript.Cards;
                for (int i = 0; i < cards.Length; i++)
                    if (cards[i].number == site.number) { if (!string.IsNullOrEmpty(cards[i].title)) label = cards[i].title; return; }
                return;
            }
            if (!QuestLive || story.level < 1) return;
            int step = Quest.At(story, site.action, site.number);
            if (step < 0) step = Quest.Waiting(story, site.action, site.number);
            var spots = StoryScript.Spots;
            bool spot = site.action == SiteAction.Spot && site.number >= 0 && site.number < spots.Length;
            bool alcove = spot && (SpotId)site.number is SpotId.AlcoveFirst or SpotId.AlcoveThird or SpotId.AlcoveFourth;
            string text = null;
            // The two searches must not be given away by the button. Every alcove of moment 1 carries one
            // label, the right one (the Water site) included; and every box reads like a box, by its own
            // row of Spots, until the right one is known.
            if (step == (int)StepId.WaterLock || alcove) text = spots[(int)SpotId.AlcoveThird].Label;
            else if (spot && (step < 0 || step == (int)StepId.Box)) text = spots[site.number].Label;
            else if (step >= 0) text = StoryScript.Steps[step].Label;
            if (!string.IsNullOrEmpty(text)) label = text;
        }

        partial void QuestOpenSite(MuseumSite site)
        {
            // The core's own test: the gate rule, then QuestOffers. Nothing is opened through a rope or out of turn.
            if (!QuestLive || !site || !Available(site))
            {
                if (site && (Application.isEditor || Debug.isDebugBuild)) Debug.LogWarning($"Antep quest: {site.action} {site.number} is not offered now and was not opened.");
                return;
            }
            int ready = Quest.At(story, site.action, site.number);
            if (ready < 0)
            {
                if (site.action == SiteAction.Spot)
                {
                    switch ((SpotId)site.number)
                    {
                        case SpotId.BoxLeft: case SpotId.BoxSeal: case SpotId.BoxRight: OpenBox(site); break;
                        case SpotId.Schools: case SpotId.Quote: OpenSource(site); break;
                        case SpotId.AlcoveThird: case SpotId.AlcoveFourth: OpenAlcove(site); break;
                    }
                    return;
                }
                // A keeper with a step that cannot be done yet says what is missing.
                OpenKeeper(site, Quest.Waiting(story, site.action, site.number), false);
                return;
            }
            var id = (StepId)ready;
            switch (id)
            {
                case StepId.Film: OpenFilm(site); break;
                case StepId.Moment1: case StepId.Moment2: case StepId.Moment3: case StepId.WaterLock: case StepId.Waves: OpenMomentStep(site, id); break;
                case StepId.Box: case StepId.Locks: case StepId.Notebook: OpenBox(site); break;
                default: OpenKeeper(site, ready, true); break;
            }
        }

        /// <summary>A panel read in place (the yellow figures, the wall quotation): its lettering as a card, and the source is seen.</summary>
        private void OpenSource(MuseumSite site)
        {
            if (site.number < 0 || site.number >= StoryScript.Spots.Length) return;
            var source = site.number == (int)SpotId.Schools ? SourceId.Schools : SourceId.Quote;
            var text = StoryScript.Spots[site.number];
            int hall = Mathf.Clamp(site.room, 0, RoomTitles.Length - 1);
            MuseumSound.Play(Cue.Open);
            ui.Card(MuseumKit.Upper(RoomTitles[hall]), text.Title, text.Body, site.image ? site.image : ImageFor(site.room), ui.Dismiss);
            SeeSource(source);
        }

        partial void QuestCard(MuseumSite site, ref string title, ref string body)
        {
            // Also in a tour and with no story: only text is read here.
            if (!site) return;
            var cards = StoryScript.Cards;
            for (int i = 0; i < cards.Length; i++)
            {
                if (cards[i].number != site.number) continue;
                if (!string.IsNullOrEmpty(cards[i].title)) title = cards[i].title;
                if (!string.IsNullOrEmpty(cards[i].body)) body = cards[i].body;
                return;
            }
        }

        partial void QuestCardOpened(MuseumSite site, bool first)
        {
            if (!QuestLive || !site || story.level < 1) return;
            for (int i = 0; i < Quest.Sources.Length; i++)
                if (Quest.Sources[i].Site == SiteAction.Exhibit && Quest.Sources[i].Number == site.number) Quest.See(story, (SourceId)i);
            // no notice of the game over the red room's memorial card; it is told on the way out.
            if (Quest.CardOpened(story, site.number)) { if (QuestSilent) questRelightOwed = true; else RelightKandil(); }
            Save();
        }

        // ------------------------------------------------------------------ objective, HUD, cards

        partial void QuestObjective(ref string text)
        {
            if (!QuestLive || story.level < 1) return;
            // the red room names no task and no keeper.
            if (QuestSilent) { text = ""; return; }
            int next = Quest.Next(story);
            if (next >= 0) text = StoryScript.Steps[next].Objective;
            // while a place on the panorama is asked for, the line names that place.
            if (next == (int)StepId.Waves) GazeObjective(ref text);
            // Both levels are won and the closing chronology is owed (it starts by itself: FinaleTick).
            else if (story.chapter == Chapter.Farewell) text = StoryScript.EndingObjective;
        }

        partial void QuestRefresh(ref int done, ref int total)
        {
            if (!QuestLive) return;
            questHudStamp = QuestStamp();
            if (story.level < 1)
            {
                ui.Kandil(0, Quest.Kandil, false);
                ui.Lock(null, null, 0);
                return;
            }
            // Pips: the keys of Level 1 once the archive is open, the clues of Level 2.
            bool second = story.level == 2;
            int held = story.items & (second ? Quest.Clues : Quest.Keys);
            for (; held != 0; held &= held - 1) done++;
            total = second || Quest.Open(story, GateId.ArchiveEntry) ? 3 : 0;
            // The tram ride and the walk to the museum door show neither kandil nor lock; the kandil appear with the film.
            bool arrived = story.chapter != Chapter.Arrival && story.chapter != Chapter.Complete;
            ui.Kandil(story.kandil, Quest.Kandil, arrived && Quest.Done(story, StepId.Film));
            QuestLockChip(arrived);
        }

        /// <summary>
        /// The lock chip: the first closed rope and what it takes, as sockets that fill. With every rope
        /// open it shows the three clues until the box is chosen; after that it is hidden.
        /// </summary>
        private void QuestLockChip(bool shown)
        {
            if (!shown) { ui.Lock(null, null, 0); return; }
            if (questGlyphs == null)
            {
                var items = StoryScript.Items;
                string Icon(ItemId id) => items[(int)id].Icon;
                var keys = new string[Quest.LockOrder.Length];
                for (int i = 0; i < keys.Length; i++) keys[i] = Icon(Quest.LockOrder[i]);
                questGlyphs = new[]
                {
                    new[] { Icon(ItemId.Ticket) },
                    new[] { "check", "check", "check" },
                    keys,
                    new[] { Icon(ItemId.Clue1) },
                    new[] { Icon(ItemId.Clue2) },
                    new[] { Icon(ItemId.Clue1), Icon(ItemId.Clue2), Icon(ItemId.Clue3) }
                };
            }
            int gate = Quest.FirstClosed(story.gates), filled = 0;
            // A rope that holds back nothing of the level in play is not this level's lock: in Level 1, once
            // the archive exit is open, the first closed rope is Level 2's (it asks for a clue Level 1 never
            // gives), and the chip stays hidden until the level that needs it.
            if (gate >= 0 && !QuestGuardsLevel(gate)) { ui.Lock(null, null, 0); return; }
            switch (gate)
            {
                case (int)GateId.Cinema:
                    if (Quest.Has(story, ItemId.Ticket)) filled = 1;
                    break;
                case (int)GateId.ArchiveEntry:
                    // One socket per question Nuri Hoca asks in this run, filled as each is answered.
                    var asked = Quest.Asked(story, KeeperId.Nuri);
                    for (int i = 0; i < asked.Length && i < 3; i++) if (Quest.Answered(story, asked[i])) filled |= 1 << i;
                    break;
                case (int)GateId.ArchiveExit:
                    for (int i = 0; i < Quest.LockOrder.Length; i++) if (Quest.Has(story, Quest.LockOrder[i])) filled |= 1 << i;
                    break;
                case (int)GateId.DioramaNeck:
                    if (Quest.Has(story, ItemId.Clue1)) filled = 1;
                    break;
                case (int)GateId.Tunnel:
                    if (Quest.Has(story, ItemId.Clue2)) filled = 1;
                    break;
                default:
                    if (gate >= 0 || Quest.Done(story, StepId.Box)) { ui.Lock(null, null, 0); return; }
                    if (Quest.Has(story, ItemId.Clue1)) filled |= 1;
                    if (Quest.Has(story, ItemId.Clue2)) filled |= 2;
                    if (Quest.Has(story, ItemId.Clue3)) filled |= 4;
                    ui.Lock(StoryScript.Steps[(int)StepId.Box].Goal, questGlyphs[Quest.GateCount], filled);
                    return;
            }
            ui.Lock(StoryScript.Gates[gate].Needs, questGlyphs[gate], filled);
        }

        /// <summary>True when a step of the level in play that is not done yet is played beyond this gate.</summary>
        private bool QuestGuardsLevel(int gate)
        {
            var rope = Quest.Gates[gate];
            for (int i = 0; i < Quest.Steps.Length; i++)
            {
                var step = Quest.Steps[i];
                if (step.Level == story.level && !Quest.Done(story, (StepId)i) && step.Sample >= rope.BehindFrom && step.Sample <= rope.BehindTo) return true;
            }
            return false;
        }

        /// <summary>Everything of the Journey that the objective line, the pips, the kandil and the lock chip show, folded into one number.</summary>
        private int QuestStamp()
        {
            unchecked
            {
                int stamp = story.steps;
                stamp = stamp * 31 + story.items;
                stamp = stamp * 31 + story.gates;
                stamp = stamp * 31 + story.answers;
                stamp = stamp * 31 + story.photos;
                stamp = stamp * 31 + story.draw;
                stamp = stamp * 31 + story.flags;
                stamp = stamp * 31 + (story.level << 12 | story.moment << 8 | story.kandil << 4 | (int)story.chapter);
                return stamp;
            }
        }

        /// <summary>
        /// Called instead of the old chapter cards while the player is free. Once per session, the notice
        /// of fiction when the visitor first stands free inside the museum door with the ticket still to
        /// fetch; and the card of a level, a beat after the level in play is not the one shown.
        /// </summary>
        partial void QuestCards(float now)
        {
            if (!QuestLive || story.level < 1 || story.level > 2 || story.kandil <= 0 || story.chapter == Chapter.Arrival) return;
            if (!questFictionShown && story.level == 1 && Quest.Done(story, StepId.Arrive) && !Quest.Done(story, StepId.Ticket))
            {
                questFictionShown = true;
                var notice = StoryScript.Fiction;
                MuseumSound.Play(Cue.Confirm);
                ui.Chapter(notice.Kicker, notice.Title, notice.Line, 5f);
                questQuietUntil = Mathf.Max(questQuietUntil, now + 7f);
                return;
            }
            // a level started from level select skips Nermin Hanım and the film, the two places
            // that frame the story as fiction. The film's own card ("CANLANDIRMA BAŞLIYOR": the keepers, the box and the
            // notebook are invented; the museum, the panels and the dates are real) opens such a run, before its level card.
            if (!questFictionShown && replaying)
            {
                questFictionShown = true;
                MuseumSound.Play(Cue.Confirm);
                ui.Chapter(StoryScript.Fiction.Kicker, StoryScript.ReenactmentTitle, StoryScript.ReenactmentBody, 6f);
                questCardDue = now + 6.6f;
                questQuietUntil = Mathf.Max(questQuietUntil, now + 13f);
                return;
            }
            if (story.level == questShownLevel) { questCardDue = 0f; return; }
            // the Level 2 card follows the reply when the reply is owed again (KeepersTick).
            if (KeepersReplyPending) return;
            if (questCardDue <= 0f) questCardDue = now + QuestCardBeat;
            if (now < questCardDue) return;
            questCardDue = 0f;
            questShownLevel = story.level;
            guidanceDue = 0;
            RefreshObjective();
            var card = StoryScript.Levels[story.level - 1];
            MuseumSound.Play(Cue.Chapter);
            ui.Chapter(card.Kicker, card.Title, card.Line, 3.8f);
            questQuietUntil = Mathf.Max(questQuietUntil, now + 6f);
        }

        partial void QuestTick(float seconds, bool modalOpen, bool free)
        {
            if (!QuestLive || story.level < 1) return;
            // The HUD follows the Journey whoever changed it: an answer given, a picture taken, a kandil lost.
            // and the visitor's stepping into or out of the red room's stretch.
            bool silent = QuestSilent;
            if (QuestStamp() != questHudStamp || silent != questSilentShown)
            {
                questSilentShown = silent;
                RefreshObjective();
                guidanceDue = 0;
            }
            if (questRelightOwed && !silent && !modalOpen) { questRelightOwed = false; RelightKandil(); }
            QuestWhisperLeft();
            if (!free) return;
            // A solved board celebrates for a beat before its reward is claimed. A pause in that beat
            // replaces the panel and leaves the reward unclaimed: the rule has run, but the banner, the
            // save and what the step owes next (QuestRewarded) would wait for the next board to open.
            // With the player free no board is up, so a reward still waiting is paid now.
            if (boardReward != null)
            {
                if ((int)questPending >= 0 && !QuestPendingStands) QuestDropReward();
                else ClaimReward();
                return;
            }
            QuestWhisper(Time.unscaledTime);
        }

        /// <summary>
        /// The grandfather's hall lines: each once per session, the first time the visitor stands free
        /// inside its stretch of the route in today's light with the step it follows done; never two
        /// within twenty seconds.
        /// </summary>
        private void QuestWhisper(float now)
        {
            var lines = StoryScript.Whispers;
            if (lines.Length == 0 || now < questQuietUntil || story.moment != 0 || story.kandil <= 0 || coach != 0) return;
            for (int i = 0; i < lines.Length && i < 64; i++)
            {
                if ((questWhispered & 1UL << i) != 0) continue;
                var line = lines[i];
                if (stable < line.from || stable > line.to || line.after >= Quest.StepCount) continue;
                if (!Quest.Done(story, line.after < 0 ? StepId.Film : (StepId)line.after)) continue;
                questWhispered |= 1UL << i;
                if (string.IsNullOrEmpty(line.line)) continue;
                questQuietUntil = now + QuestWhisperGap;
                questWhisperRow = i;
                ui.Hint(line.line, 6f);
                ui.VoiceHint(StoryScript.Keepers[(int)KeeperId.Halil].Name, line.line, 6f);
                return;
            }
        }

        /// <summary>
        /// A grandfather's line belongs to its stretch of the route: once the visitor stands outside it, the line
        /// is taken back (only if it is still the one on the hint line). The portraits passage ends 3.6 m before the
        /// red room, and nothing fictional may be on screen there (story script, the frame of fiction).
        /// </summary>
        private void QuestWhisperLeft()
        {
            var lines = StoryScript.Whispers;
            if (questWhisperRow < 0) return;
            if (questWhisperRow >= lines.Length) { questWhisperRow = -1; return; }
            var line = lines[questWhisperRow];
            if (!ui.HintShows(line.line)) { questWhisperRow = -1; return; }
            if (stable >= line.from && stable <= line.to) return;
            ui.Hint(null, 0f);
            questWhisperRow = -1;
        }

        // ------------------------------------------------------------------ waypoint

        partial void QuestWaypoint()
        {
            if (!QuestLive || story.level < 1 || story.kandil <= 0) return;
            // no pin in the red room (it would carry a keeper's name over the memorial).
            if (QuestSilent) return;
            // the pin is on the place of the canvas that is asked for.
            if (GazeWaypoint()) return;
            int next = Quest.Next(story);
            if (next < 0) return;
            var step = Quest.Steps[next];
            // A step with no site is scripted and begins by itself (the seal of moment 4).
            if (step.Site == SiteAction.Arrive) return;
            // The two searches are not pinned: the right alcove only after the stone-room clock has run out
            // once (Flag.StoneHelp), and the right box never. The box step aims at the foot of the stone room.
            if (next == (int)StepId.WaterLock && !Quest.Is(story, Flag.StoneHelp)) return;
            bool search = next == (int)StepId.Box;
            int sample = step.Sample;
            string label = StoryScript.Steps[next].Goal;
            // A closed gate on the way is the goal until it opens.
            int gate = -1;
            for (int g = 0; g < Quest.Gates.Length; g++)
            {
                if (Quest.Open(story, (GateId)g) || sample < Quest.Gates[g].BehindFrom || sample > Quest.Gates[g].BehindTo) continue;
                gate = g;
                sample = Quest.Gates[g].Stand;
                label = StoryScript.Gates[g].Plaque;
                break;
            }
            // In another hall the pin sits in the doorway that leads toward the goal and carries that hall's name.
            int hall = route.samples[sample].room;
            if (currentRoom != hall && currentRoom >= 0 && currentRoom < Halls && hall >= 0 && hall < Halls)
            {
                int hop = hallHops[currentRoom * Halls + hall];
                if (hop >= 0)
                {
                    int door = currentRoom * Halls + hop;
                    SetWaypoint(OnMyFloor(doorPoints[door], doorSamples[door], RoomTitles[hop], out string doorName), doorName);
                    return;
                }
            }
            Vector3 point = RoutePoint(sample);
            float reach = gate >= 0 ? QuestGateReach : QuestReach;
            if (gate < 0 && !search)
            {
                // A task that lacks only its photograph leads to the thing to photograph; with the picture held, to the keeper.
                int missing = step.NeedPhotos & ~story.photos, subject = 0;
                while (missing != 0 && (missing & 1 << subject) == 0) subject++;
                var thing = missing != 0 ? QuestSubject(subject) : null;
                if (thing)
                {
                    point = thing.transform.position;
                    if (subject < StoryScript.Subjects.Length && !string.IsNullOrEmpty(StoryScript.Subjects[subject])) label = StoryScript.Subjects[subject];
                }
                else
                    for (int i = 0; i < sites.Count; i++)
                        if (sites[i] && sites[i].action == step.Site && sites[i].number == step.Number) { point = sites[i].Point; break; }
            }
            Vector3 gap = point - transform.position;
            gap.y = 0;
            if (gap.sqrMagnitude < reach * reach) return;
            SetWaypoint(OnMyFloor(point, sample, label, out string goalName), goalName);
        }

        /// <summary>The photograph subject with this id in the loaded halls, or null. The list is read again only when the loaded halls change.</summary>
        private MuseumSubject QuestSubject(int subject)
        {
            int halls = 0;
            foreach (int room in rooms.Keys) halls |= 1 << room;
            bool stale = halls != questSubjectHalls;
            for (int i = 0; i < questSubjects.Count && !stale; i++) stale = !questSubjects[i];
            if (stale)
            {
                questSubjectHalls = halls;
                questSubjects.Clear();
                questSubjects.AddRange(FindObjectsByType<MuseumSubject>(FindObjectsSortMode.None));
            }
            for (int i = 0; i < questSubjects.Count; i++)
                if (questSubjects[i].subject == subject) return questSubjects[i];
            return null;
        }

        // ------------------------------------------------------------------ boards

        partial void QuestBoardText(StoryBoard board, int task, ref string kicker, ref string title, ref string brief)
        {
            if ((int)board < 0 || (int)board >= StoryScript.Boards.Length) return;
            var text = StoryScript.Boards[(int)board];
            if (!string.IsNullOrEmpty(text.Kicker)) kicker = text.Kicker;
            if (!string.IsNullOrEmpty(text.Title)) title = text.Title;
            // A board with no instruction of its own keeps the old one (the wave briefing counts its waves there).
            if (!string.IsNullOrEmpty(text.Brief)) brief = text.Brief;
            // The first wave's briefing says once what the reserve is: the loads that were carried up.
            if (board == StoryBoard.Waves && task == 0 && !string.IsNullOrEmpty(StoryScript.ReserveLine)) brief += "\n" + StoryScript.ReserveLine;
        }

        partial void QuestMapNotes(string[] notes)
        {
            if (notes == null) return;
            bool held = QuestLive && Quest.Has(story, ItemId.RoutePage);
            var written = StoryScript.RouteNotes;
            for (int i = 0; i < notes.Length; i++) notes[i] = held && i < written.Length ? written[i] : null;
        }

        partial void QuestReward(StoryBoard board, int task, ref string said, ref string title, ref string detail)
        {
            if ((int)board < 0 || (int)board >= StoryScript.Boards.Length) return;
            var text = StoryScript.Boards[(int)board];
            if (!string.IsNullOrEmpty(text.Said)) said = text.Said;
            if (!string.IsNullOrEmpty(text.Won)) title = text.Won;
            // The old detail counts aid that the approved story does not hand out: it never stays.
            detail = text.Gain;
        }

        partial void QuestBoardSolved(StoryBoard board, int task, ref bool taken)
        {
            if (!QuestLive) return;
            StepId id;
            switch (board)
            {
                case StoryBoard.Map: id = StepId.ZelihaMap; break;
                case StoryBoard.Water: id = StepId.WaterLock; break;
                case StoryBoard.Telegram: id = StepId.Telegram; break;
                case StoryBoard.Supply: if (task != 1) return; id = StepId.HasanCart; break;
                case StoryBoard.Locks: id = StepId.Locks; break;
                // The wave game pays out through QuestWavesWon; a board the quest does not own is not taken.
                default: return;
            }
            int level = story.level, stars = Quest.Stars(story);
            taken = Quest.Complete(story, id);
            if (!taken) return;
            if (story.level != level) WonStars = stars;
            questPending = id;
            questPendingFor = story;
            // The board still celebrates for a beat before its banner; what was earned is written now.
            Save();
        }

        partial void QuestRewarded()
        {
            var id = questPending;
            bool stands = QuestPendingStands;
            questPending = (StepId)(-1);
            questPendingFor = null;
            if (!stands) return;
            ApplyGates();
            switch (id)
            {
                case StepId.WaterLock: EndMoment(1); break;
                case StepId.Locks: LocksOpened(); break;
                default: KeeperAfter(id); break;
            }
        }

        /// <summary>
        /// True while the board step that waits for its banner is still what the story holds: the same
        /// story, and the step still done. A level restart or another story in between makes it void.
        /// </summary>
        private bool QuestPendingStands =>
            (int)questPending >= 0 && QuestLive && ReferenceEquals(questPendingFor, story) && Quest.Done(story, questPending);

        /// <summary>Forgets a reward nobody is owed any more, without its banner.</summary>
        private void QuestDropReward()
        {
            questPending = (StepId)(-1);
            questPendingFor = null;
            boardReward = null;
        }
    }
}
