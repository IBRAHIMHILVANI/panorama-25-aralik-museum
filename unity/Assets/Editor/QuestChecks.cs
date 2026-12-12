using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace AntepMuseum.Editor
{
    // The rules of the approved story proved without a scene
    // (story specification, part A). Verify calls CheckQuest right after CheckRules.
    internal static partial class CampaignScenes
    {
        /// <summary>
        /// THE TEXT SWITCH. False until the module part B has landed: a placeholder still
        /// counted by <see cref="StoryScript.Unwritten"/> is then reported as a warning instead of failing
        /// the check. Every other text check fails either way; placeholders (strings that begin with
        /// <see cref="StoryScript.Todo"/>) are left to the count. Set it true in the merge of text part B.
        /// </summary>
        private static readonly bool ProofsTextFinal = true;   // text part B is merged, Unwritten is 0

        /// <summary>Editor entry for the rules alone (no scene, no generation): Unity -batchmode -executeMethod AntepMuseum.Editor.CampaignScenes.ProofsVerifyQuest</summary>
        public static void ProofsVerifyQuest()
        {
            CheckQuest();
            Debug.Log("QUEST VERIFIED: the approved story's rules hold in all ten groups.");
        }

        /// <summary>
        /// Plays the quest rules: (a) a perfect player ends both levels; (b) no gate opens without its needs;
        /// (c) the gate property for every mask and sample; (d) kandil and stars; (e) both restarts from every
        /// state of the perfect run; (f) literal version 1 saves; (g) the state walk ("no dead ends");
        /// (h) every -antep-step start; (i) the two doors; (j) the text. Each failure names the state or step.
        /// </summary>
        private static void CheckQuest()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            ProofsTables();
            ProofsGateProperty();                       // (c)
            ProofsGateNeeds();                          // (b)
            ProofsKandil();                             // (d)
            ProofsQuiz();                               // (i)
            var run = ProofsPerfectPlayer();            // (a)
            ProofsRestarts(run);                        // (e)
            ProofsVersionOne();                         // (f)
            ProofsSkip();                               // (h)
            int states = ProofsStateWalk();             // (g)
            ProofsText();                               // (j)
            Debug.Log($"Quest verification: perfect player ({run.Count} states), gate property (32 masks x {Quest.RouteEnd + 1} samples), " +
                      $"gate needs, kandil and stars, restarts, version 1 saves, 26 step starts, state walk ({states} states), doors, text. {clock.ElapsedMilliseconds} ms.");
        }

        // ------------------------------------------------------------------ the tables themselves

        private static void ProofsTables()
        {
            Need(Enum.GetValues(typeof(StepId)).Length == Quest.StepCount && Quest.Steps.Length == Quest.StepCount, "quest tables: one row of Quest.Steps per StepId");
            Need(Enum.GetValues(typeof(ItemId)).Length == Quest.ItemCount, "quest tables: ItemCount");
            Need(Enum.GetValues(typeof(GateId)).Length == Quest.GateCount && Quest.Gates.Length == Quest.GateCount, "quest tables: one row of Quest.Gates per GateId");
            Need(Enum.GetValues(typeof(KeeperId)).Length == Quest.KeeperCount && Quest.Keepers.Length == Quest.KeeperCount, "quest tables: one row of Quest.Keepers per KeeperId");
            Need(Enum.GetValues(typeof(SpotId)).Length == Quest.SpotCount, "quest tables: SpotCount");
            Need(Enum.GetValues(typeof(SourceId)).Length == Quest.SourceCount && Quest.Sources.Length == Quest.SourceCount, "quest tables: one row of Quest.Sources per SourceId");
            Need(Enum.GetValues(typeof(SubjectId)).Length == Quest.SubjectCount, "quest tables: SubjectCount");
            Need(Enum.GetValues(typeof(Flag)).Length == Quest.FlagCount && Quest.Questions.Length == Quest.QuestionCount, "quest tables: FlagCount and QuestionCount");
            for (int i = 0; i < Quest.Steps.Length; i++)
                Need((int)Quest.Steps[i].Id == i && Quest.Steps[i].Level is 1 or 2 && Quest.Steps[i].Moment is >= 0 and <= 4 &&
                     Quest.Steps[i].Sample >= 0 && Quest.Steps[i].Sample <= Quest.RouteEnd, $"quest tables: row {i} of Quest.Steps ({Quest.Steps[i].Id})");
            for (int i = 0; i < Quest.Keepers.Length; i++) Need((int)Quest.Keepers[i].Id == i, $"quest tables: row {i} of Quest.Keepers");
            for (int i = 0; i < Quest.Sources.Length; i++) Need((int)Quest.Sources[i].Id == i, $"quest tables: row {i} of Quest.Sources");
        }

        // ------------------------------------------------------------------ (c) the gate property

        /// <summary>
        /// For all 32 gate masks and every route sample: Allowed is never Behind, never strictly between the
        /// Stand and the Clear of a closed gate, never moves forward, is the identity exactly outside those
        /// ranges, and is idempotent. FirstClosed is the first closed gate in route order.
        /// </summary>
        private static void ProofsGateProperty()
        {
            for (int g = 0; g < Quest.GateCount; g++)
            {
                var gate = Quest.Gates[g];
                Need((int)gate.Id == g && gate.Stand < gate.First && gate.First <= gate.Last && gate.BehindFrom == gate.First && gate.BehindTo >= gate.Last &&
                     gate.Resume > gate.Last && gate.Clear > gate.BehindTo && gate.Stand >= 0 && gate.Resume <= Quest.RouteEnd && gate.Hall is >= 0 and <= 8,
                    $"(c) the row of gate {gate.Id} is not a gate: stand #{gate.Stand}, opening #{gate.First}-#{gate.Last}, behind #{gate.BehindFrom}-#{gate.BehindTo}, resume #{gate.Resume}, clear #{gate.Clear}");
                Need(gate.NeedItems != 0 || gate.NeedSteps != 0, $"(c) gate {gate.Id} asks for nothing");
                Need(g == 0 || Quest.Gates[g - 1].First < gate.First, $"(c) gate {gate.Id} is out of route order");
            }
            int checkedPairs = 0;
            for (int mask = 0; mask < 1 << Quest.GateCount; mask++)
            {
                int first = -1;
                for (int g = 0; g < Quest.GateCount && first < 0; g++) if ((mask & 1 << g) == 0) first = g;
                if (Quest.FirstClosed(mask) != first) Need(false, $"(c) FirstClosed({ProofsBits<GateId>(mask)} open) is {Quest.FirstClosed(mask)}, not {first}");
                for (int sample = 0; sample <= Quest.RouteEnd; sample++)
                {
                    int placed = Quest.Allowed(mask, sample);
                    bool guarded = false, placedGuarded = false;
                    for (int g = 0; g < Quest.GateCount; g++)
                    {
                        if ((mask & 1 << g) != 0) continue;
                        var gate = Quest.Gates[g];
                        guarded |= sample > gate.Stand && sample < gate.Clear;
                        placedGuarded |= placed > gate.Stand && placed < gate.Clear;
                    }
                    checkedPairs++;
                    if (placed < 0 || placed > sample || Quest.Behind(mask, placed) || placedGuarded || guarded == (placed == sample) || Quest.Allowed(mask, placed) != placed)
                        Need(false, $"(c) Allowed(open {ProofsBits<GateId>(mask)}, #{sample}) = #{placed}: behind {Quest.Behind(mask, placed)}, " +
                                    $"inside a guarded range {placedGuarded}, forward {placed > sample}, sample guarded {guarded}, idempotent {Quest.Allowed(mask, placed) == placed}");
                }
            }
            Debug.Log($"Quest verification (c): {checkedPairs} gate mask and sample pairs, no placement behind or against a closed rope.");
        }

        // ------------------------------------------------------------------ (b) no gate without its needs

        private static void ProofsGateNeeds()
        {
            var fresh = Journey.New();
            Quest.Adopt(fresh);
            for (int g = 0; g < Quest.GateCount; g++)
                Need(!Quest.Unlocks(fresh, (GateId)g) && !Quest.OpenGate(fresh, (GateId)g) && fresh.gates == 0,
                    $"(b) gate {(GateId)g} opens on a new story {ProofsName(fresh)}");
            // The two fixed starts keep the gates of their level closed too.
            var restart = Journey.New(); Quest.Start(restart, 1, true);
            for (int g = 1; g < Quest.GateCount; g++)
                Need(!Quest.OpenGate(restart, (GateId)g), $"(b) gate {(GateId)g} opens at the Level 1 restart {ProofsName(restart)}");
            var second = Journey.New(); Quest.Start(second, 2, true);
            for (int g = (int)GateId.DioramaNeck; g < Quest.GateCount; g++)
                Need(!Quest.OpenGate(second, (GateId)g), $"(b) gate {(GateId)g} opens at the Level 2 start {ProofsName(second)}");

            int allItems = (1 << Quest.ItemCount) - 1, allSteps = (1 << Quest.StepCount) - 1;
            for (int g = 0; g < Quest.GateCount; g++)
            {
                var id = (GateId)g;
                var gate = Quest.Gates[g];
                // Everything in the game except what this gate asks for: it stays shut.
                var without = ProofsCopy(fresh);
                without.items = allItems & ~gate.NeedItems; without.steps = allSteps & ~gate.NeedSteps; without.photos = (1 << Quest.SubjectCount) - 1;
                Need(!Quest.Unlocks(without, id) && !Quest.OpenGate(without, id) && without.gates == 0,
                    $"(b) gate {id} opens without what it asks for, in {ProofsName(without)}");
                // Any part of what it asks for is not enough (the three keys).
                for (int part = (gate.NeedItems - 1) & gate.NeedItems; part != 0; part = (part - 1) & gate.NeedItems)
                {
                    var some = ProofsCopy(fresh); some.items = part; some.steps = gate.NeedSteps;
                    Need(!Quest.OpenGate(some, id), $"(b) gate {id} opens with part of what it asks for: {ProofsBits<ItemId>(part)}");
                }
                // What it asks for and nothing else: it opens, its far side is the anchor, one kandil is relit.
                var only = ProofsCopy(fresh);
                only.items = gate.NeedItems; only.steps = gate.NeedSteps; only.kandil = 2;
                Need(Quest.Unlocks(only, id) && Quest.OpenGate(only, id) && only.gates == Quest.Bit(id) && only.anchor == gate.Resume && only.kandil == 3,
                    $"(b) gate {id} does not open exactly with its needs: {ProofsName(only)}");
                var again = ProofsCopy(only);
                Need(!Quest.OpenGate(again, id) && ProofsKey(again) == ProofsKey(only), $"(b) gate {id} opens twice");
            }
            Debug.Log("Quest verification (b): no gate opens on a new story or a fixed start; each opens exactly with its item or step.");
        }

        // ------------------------------------------------------------------ (d) kandil and stars

        private static void ProofsKandil()
        {
            var j = Journey.New(); Quest.Start(j, 1, true);
            Need(j.kandil == 3 && Quest.Stars(j) == 3, "(d) a level starts with three kandil and three stars " + ProofsName(j));
            Need(!Quest.Relight(j) && j.kandil == 3, "(d) a kandil is relit above three");
            Need(!Quest.Lose(j, Cause.Guess) && j.kandil == 2 && j.lost == 1 && Quest.CauseAt(j, 0) == (int)Cause.Guess && Quest.Stars(j) == 2, "(d) one loss " + ProofsName(j));
            Need(Quest.Relight(j) && j.kandil == 3, "(d) a relight after one loss");
            Need(!Quest.Lose(j, Cause.Clock) && j.kandil == 2 && j.lost == 2 && Quest.Stars(j) == 2, "(d) two losses give two stars " + ProofsName(j));
            Need(!Quest.Lose(j, Cause.Wave) && j.kandil == 1, "(d) a second kandil out");
            Need(Quest.Lose(j, Cause.Box) && j.kandil == 0 && j.lost == 4 && Quest.Stars(j) == 1, "(d) the last kandil out collapses " + ProofsName(j));
            Need(Quest.CauseAt(j, 0) == (int)Cause.Box && Quest.CauseAt(j, 1) == (int)Cause.Wave && Quest.CauseAt(j, 2) == (int)Cause.Clock && Quest.CauseAt(j, 3) == -1,
                "(d) the last three causes, newest first");
            Need(Quest.Lose(j, Cause.Guess) && j.kandil == 0 && j.lost == 4, "(d) a loss with no kandil left changes nothing");
            Need(!Quest.Relight(j) && j.kandil == 0, "(d) a kandil is relit from none (the collapse must be answered)");

            var three = Journey.New(); Quest.Start(three, 1, true);
            for (int i = 0; i < 3; i++) Quest.Lose(three, Cause.Guess);
            Need(three.kandil == 0 && Quest.Stars(three) == 1, "(d) three losses give none left and one star");

            // The card oil: never spent while all three burn, relights once from the third new card on.
            var oil = Journey.New(); Quest.Start(oil, 1, true);
            for (int card = 0; card < 3; card++) Need(!Quest.CardOpened(oil, card) && !oil.oil && oil.kandil == 3, "(d) the card oil is spent while three kandil burn");
            Quest.Lose(oil, Cause.Guess);
            Need(!Quest.CardOpened(oil, 0) && oil.kandil == 2, "(d) a card opened twice relights");
            Need(Quest.CardOpened(oil, 3) && oil.oil && oil.kandil == 3, "(d) the fourth card relights once " + ProofsName(oil));
            Quest.Lose(oil, Cause.Guess);
            Need(!Quest.CardOpened(oil, 4) && oil.kandil == 2, "(d) the card oil relights twice in one run");
            Need(!Quest.CardOpened(oil, Quest.CardCount) && !Quest.CardOpened(oil, -1), "(d) a card number outside the log is recorded");
            var early = Journey.New(); Quest.Start(early, 1, true);
            Quest.Lose(early, Cause.Guess);
            Need(!Quest.CardOpened(early, 0) && !Quest.CardOpened(early, 1) && early.kandil == 2 && Quest.CardOpened(early, 2) && early.kandil == 3,
                "(d) the oil relights before the third card or not at it");

            // Stars 3, 2, 2, 1 and 1 when capped; the best result is kept.
            var stars = Journey.New(); Quest.Start(stars, 2, true);
            int[] expected = { 3, 2, 2, 1 };
            for (int lost = 0; lost <= 3; lost++)
            {
                stars.lost = lost; stars.capped = false;
                Need(Quest.Stars(stars) == expected[lost], $"(d) {lost} kandil lost gives {Quest.Stars(stars)} stars, not {expected[lost]}");
            }
            stars.lost = 0; stars.capped = true;
            Need(Quest.Stars(stars) == 1, "(d) a continued run gives more than one star");
            var capped = Journey.New(); Quest.Start(capped, 1, true);
            Quest.Lose(capped, Cause.Guess); Quest.Lose(capped, Cause.Guess); Quest.Lose(capped, Cause.Guess);
            Quest.Continue(capped);
            Need(capped.kandil == 2 && capped.capped && Quest.Stars(capped) == 1, "(d) \"Son kapıdan sürdür\" " + ProofsName(capped));
            var best = Journey.New(); Quest.Start(best, 1, true);
            Quest.Score(best);
            Quest.Lose(best, Cause.Guess); Quest.Score(best);
            Need(best.stars[0] == 3 && best.stars[1] == 0, "(d) a worse run lowers the best result");
            Debug.Log("Quest verification (d): a loss lowers by one, three leave none, relights stop at three and never start from none, the card oil, stars 3 2 2 1 and 1 capped.");
        }

        // ------------------------------------------------------------------ (a) the perfect player

        private static List<Journey> ProofsPerfectPlayer()
        {
            var j = Journey.New();
            Quest.Adopt(j);
            Need(j.level == 1 && j.chapter == Chapter.Arrival && j.steps == 0 && j.kandil == 3, "(a) a new story is not the Level 1 prologue on the tram: " + ProofsName(j));
            var run = ProofsPerfect(j, "(a) perfect player", true, out int completed, out int waves);
            Need(completed == Quest.StepCount && waves == 3, $"(a) the perfect player completed {completed} steps and played {waves} waves");
            Need(j.chapter == Chapter.Farewell && j.level == 2 && j.steps == (1 << Quest.StepCount) - 1 && j.gates == (1 << Quest.GateCount) - 1 &&
                 j.stars[0] == 3 && j.stars[1] == 3 && Quest.Is(j, Flag.Level1Won) && Quest.Is(j, Flag.Level2Won) && Quest.Has(j, ItemId.Notebook),
                "(a) the perfect player does not end both levels with three stars: " + ProofsName(j));
            Need(j.Finish() && j.chapter == Chapter.Complete, "(a) the credits do not follow the notebook: " + ProofsName(j));
            Debug.Log($"Quest verification (a): a perfect player ends both levels: {completed} steps, 5 gates, 3 waves, stars {j.stars[0]} and {j.stars[1]}, then the credits.");
            return run;
        }

        /// <summary>
        /// The perfect player from any state: open every gate whose needs are held, take the photographs the
        /// step in hand asks for, win the three waves before Waves, and complete Quest.Next. Fails if a rule
        /// refuses, if the step in hand lies behind a closed gate, or if its site would not perform it.
        /// Ends in chapter Farewell with the notebook found.
        /// </summary>
        private static List<Journey> ProofsPerfect(Journey j, string origin, bool record, out int completed, out int waves)
        {
            var states = record ? new List<Journey> { ProofsCopy(j) } : null;
            completed = waves = 0;
            for (int turn = 0; turn < 120; turn++)
            {
                if (j.chapter == Chapter.Farewell && Quest.Done(j, StepId.Notebook)) return states;
                for (int g = 0; g < Quest.GateCount; g++)
                {
                    if (Quest.Open(j, (GateId)g) || !Quest.Unlocks(j, (GateId)g)) continue;
                    if (!Quest.OpenGate(j, (GateId)g)) Need(false, $"{origin}: gate {(GateId)g} refuses with its needs held in {ProofsName(j)}");
                    states?.Add(ProofsCopy(j));
                }
                int next = Quest.Next(j);
                if (next < 0) Need(false, $"{origin}: no step in hand in {ProofsName(j)}");
                var step = Quest.Steps[next];
                if (Quest.Behind(j.gates, step.Sample)) Need(false, $"{origin}: the step in hand {step.Id} at #{step.Sample} lies behind a closed gate in {ProofsName(j)}");
                for (int s = 0; s < Quest.SubjectCount; s++)
                    if ((step.NeedPhotos & 1 << s) != 0) Quest.Photograph(j, (SubjectId)s);
                if (!Quest.Ready(j, step.Id)) Need(false, $"{origin}: the step in hand {step.Id} is not ready in {ProofsName(j)}");
                if (step.Site != SiteAction.Arrive && Quest.At(j, step.Site, step.Number) != next)
                    Need(false, $"{origin}: the site ({step.Site}, {step.Number}) of {step.Id} performs {(StepId)Quest.At(j, step.Site, step.Number)} in {ProofsName(j)}");
                if (step.Id == StepId.Waves)
                    for (int guard = 0; j.chapter == Chapter.Panorama && guard < 3; guard++, waves++)
                        if (!j.EndWave(new[] { 100, 100, 100, 100 }, j.waveReserve)) Need(false, $"{origin}: wave {j.wave} cannot be won in {ProofsName(j)}");
                if (!Quest.Complete(j, step.Id)) Need(false, $"{origin}: Complete({step.Id}) refused in {ProofsName(j)}");
                completed++;
                states?.Add(ProofsCopy(j));
            }
            Need(false, $"{origin}: the perfect player does not reach the end: {ProofsName(j)}");
            return states;
        }

        // ------------------------------------------------------------------ (e) both restarts

        private static void ProofsRestarts(List<Journey> run)
        {
            int lasting = Quest.Bit(Flag.FilmSeenOnce) | Quest.Bit(Flag.Level1Won) | Quest.Bit(Flag.Level2Won);
            int runFlags = Quest.Bit(Flag.RunLate) | Quest.Bit(Flag.StoneHelp) | Quest.Bit(Flag.HanifeChose);
            int levelOne = (1 << (int)StepId.Moment1) - 1;
            int levelTwoItems = Quest.Bit(ItemId.Ticket) | Quest.Bit(ItemId.Camera) | Quest.Keys | Quest.Bit(ItemId.Pouch) | Quest.Bit(ItemId.Register) |
                                Quest.Bit(ItemId.Strip1) | Quest.Bit(ItemId.Strip2) | Quest.Bit(ItemId.Jug) | Quest.Bit(ItemId.RoutePage);
            int levelTwoGates = Quest.Bit(GateId.Cinema) | Quest.Bit(GateId.ArchiveEntry) | Quest.Bit(GateId.ArchiveExit);
            int momentStarts = Quest.Bit(StepId.Moment1) | Quest.Bit(StepId.Moment2) | Quest.Bit(StepId.Moment3);
            int levelTwoSeen = Quest.Bit(SourceId.PouchTag) | Quest.Bit(SourceId.WaterNote) | Quest.Bit(SourceId.Station);
            foreach (var state in run)
            {
                // Some test states raise the run flags so their clearing is seen.
                var before = ProofsCopy(state);
                before.flags |= runFlags;
                string name = ProofsName(state);

                var c = ProofsCopy(before);
                int at = Quest.Continue(c);
                // Everything earned is kept: only the start of a moment cut short is undone (its key starts it again),
                // and a third wave already won keeps its win (Waves done, clue 3 held).
                Need(c.kandil == 2 && c.capped && at == Quest.Allowed(c.gates, c.anchor) && !Quest.Behind(c.gates, at) && c.moment is 0 or 4 &&
                     (before.items & ~c.items) == 0 && (c.items & ~before.items & ~Quest.Bit(ItemId.Clue3)) == 0 && c.gates == before.gates &&
                     (before.steps & ~c.steps & ~momentStarts) == 0 && (c.steps & ~before.steps & ~Quest.Bit(StepId.Waves)) == 0,
                    $"(e) \"Son kapıdan sürdür\" from {name} lands on #{at}: {ProofsName(c)}");

                var r = ProofsCopy(before);
                at = Quest.Restart(r);
                bool common = r.kandil == 3 && r.lost == 0 && r.causes == 0 && !r.capped && !r.oil && r.levelCards == 0 && r.moment == 0 && r.closed == 0 &&
                              r.wave == 1 && r.waveReserve == 0 && r.waveRetries == 0 && (r.flags & runFlags) == 0 && (r.flags & lasting) == (before.flags & lasting) &&
                              (r.seen & before.seen) == before.seen && r.stars[0] == before.stars[0] && r.stars[1] == before.stars[1] && r.version == 2;
                string row;
                bool exact;
                if (before.level == 2)
                {
                    row = "the Level 2 start";
                    exact = r.level == 2 && r.chapter == Quest.Running && r.steps == levelOne && r.items == levelTwoItems && r.gates == levelTwoGates &&
                            r.checkpoint == Quest.LevelTwo && r.anchor == Quest.LevelTwo && at == Quest.LevelTwo &&
                            r.photos == (Quest.Bit(SubjectId.Portrait) | Quest.Bit(SubjectId.Cannon)) && (r.answers & ~127) == 0 && (r.answers & 127) == (before.answers & 127) &&
                            (r.seen & levelTwoSeen) == levelTwoSeen;
                }
                else if (Quest.Done(before, StepId.Film))
                {
                    row = "the Level 1 restart outside the cinema";
                    exact = r.level == 1 && r.chapter == Quest.Running && r.steps == (Quest.Bit(StepId.Arrive) | Quest.Bit(StepId.Ticket) | Quest.Bit(StepId.Film)) &&
                            r.items == (Quest.Bit(ItemId.Ticket) | Quest.Bit(ItemId.RoutePage)) && r.gates == Quest.Bit(GateId.Cinema) &&
                            r.checkpoint == Quest.AfterFilm && r.anchor == Quest.AfterFilm && at == Quest.AfterFilm && r.photos == 0 && r.answers == 0;
                }
                else if (before.chapter == Chapter.Arrival)
                {
                    row = "the Level 1 prologue on the tram";
                    exact = r.level == 1 && r.chapter == Chapter.Arrival && r.steps == 0 && r.items == 0 && r.gates == 0 && r.anchor == Quest.MuseumFoot && at == before.checkpoint;
                }
                else
                {
                    row = "the Level 1 prologue at the museum steps";
                    exact = r.level == 1 && r.chapter == Quest.Running && r.steps == Quest.Bit(StepId.Arrive) && r.items == 0 && r.gates == 0 &&
                            r.checkpoint == Quest.MuseumFoot && r.anchor == Quest.MuseumFoot && at == Quest.MuseumFoot;
                }
                Need(common && exact, $"(e) \"Bölümü baştan oyna\" from {name} is not {row}: {ProofsName(r)}, lands on #{at}");
            }
            Debug.Log($"Quest verification (e): both restarts from all {run.Count} states of the perfect run give the B4 rows and the last gate.");
        }

        // ------------------------------------------------------------------ (f) version 1 saves

        /// <summary>The ten chapters of the old story as a version 1 file holds them: the 13 old fields, nothing else.</summary>
        private static readonly string[] ProofsVersionOneSaves =
        {
            "{\"version\":1,\"chapter\":0,\"checkpoint\":0,\"clues\":0,\"supply\":0,\"supplies\":0,\"wave\":1,\"waveStart\":[100,100,100,100],\"waveReserve\":0,\"aid\":2,\"help\":false,\"completedBefore\":false,\"waveRetries\":0}",
            "{\"version\":1,\"chapter\":1,\"checkpoint\":4184,\"clues\":0,\"supply\":0,\"supplies\":0,\"wave\":1,\"waveStart\":[100,100,100,100],\"waveReserve\":0,\"aid\":2,\"help\":false,\"completedBefore\":false,\"waveRetries\":0}",
            "{\"version\":1,\"chapter\":2,\"checkpoint\":5063,\"clues\":5,\"supply\":0,\"supplies\":0,\"wave\":1,\"waveStart\":[100,100,100,100],\"waveReserve\":0,\"aid\":2,\"help\":false,\"completedBefore\":false,\"waveRetries\":0}",
            "{\"version\":1,\"chapter\":3,\"checkpoint\":4574,\"clues\":7,\"supply\":0,\"supplies\":0,\"wave\":1,\"waveStart\":[100,100,100,100],\"waveReserve\":0,\"aid\":2,\"help\":false,\"completedBefore\":false,\"waveRetries\":0}",
            "{\"version\":1,\"chapter\":4,\"checkpoint\":6175,\"clues\":7,\"supply\":0,\"supplies\":0,\"wave\":1,\"waveStart\":[100,100,100,100],\"waveReserve\":0,\"aid\":2,\"help\":false,\"completedBefore\":false,\"waveRetries\":0}",
            "{\"version\":1,\"chapter\":5,\"checkpoint\":6610,\"clues\":7,\"supply\":0,\"supplies\":0,\"wave\":1,\"waveStart\":[100,100,100,100],\"waveReserve\":0,\"aid\":2,\"help\":false,\"completedBefore\":false,\"waveRetries\":0}",
            "{\"version\":1,\"chapter\":6,\"checkpoint\":7319,\"clues\":7,\"supply\":1,\"supplies\":70,\"wave\":1,\"waveStart\":[100,100,100,100],\"waveReserve\":0,\"aid\":2,\"help\":false,\"completedBefore\":false,\"waveRetries\":0}",
            "{\"version\":1,\"chapter\":7,\"checkpoint\":8134,\"clues\":7,\"supply\":7,\"supplies\":100,\"wave\":2,\"waveStart\":[88,100,73,100],\"waveReserve\":112,\"aid\":1,\"help\":true,\"completedBefore\":false,\"waveRetries\":2}",
            "{\"version\":1,\"chapter\":8,\"checkpoint\":8134,\"clues\":7,\"supply\":7,\"supplies\":100,\"wave\":3,\"waveStart\":[90,81,100,77],\"waveReserve\":64,\"aid\":0,\"help\":false,\"completedBefore\":false,\"waveRetries\":0}",
            "{\"version\":1,\"chapter\":9,\"checkpoint\":8134,\"clues\":7,\"supply\":7,\"supplies\":100,\"wave\":3,\"waveStart\":[90,81,100,77],\"waveReserve\":64,\"aid\":0,\"help\":false,\"completedBefore\":true,\"waveRetries\":0}"
        };

        /// <summary>A version 1 save read as the game reads it: JsonUtility, then Journey.Upgrade. Level 0: the quest has not adopted it yet.</summary>
        private static Journey ProofsReadVersionOne(int chapter)
        {
            var s = JsonUtility.FromJson<Journey>(ProofsVersionOneSaves[chapter]);
            Need(s != null && s.version == 1 && (int)s.chapter == chapter, $"(f) the version 1 save of chapter {(Chapter)chapter} cannot be read");
            Journey.Upgrade(s);
            Need(s.version == 2 && s.level == 0 && s.steps == 0 && s.items == 0 && s.gates == 0 && s.kandil == 3 && s.moment == 0 && s.anchor == 0 &&
                 s.flags == 0 && s.draw == 0 && s.stars != null && s.stars.Length == 2 && s.stars[0] == 0 && s.stars[1] == 0 && (int)s.chapter == chapter,
                $"(f) Journey.Upgrade of chapter {(Chapter)chapter}: {ProofsName(s)}");
            return s;
        }

        private static void ProofsVersionOne()
        {
            Need(ProofsVersionOneSaves.Length == 10, "(f) one version 1 save per chapter");
            int levelOne = (1 << (int)StepId.Moment1) - 1;
            string dir = Path.Combine(Path.GetTempPath(), "antep-proofs-v1-" + Guid.NewGuid().ToString("N"));
            try
            {
                var bank = new JourneyStore(dir);
                for (int chapter = 0; chapter < 10; chapter++)
                {
                    var s = ProofsReadVersionOne(chapter);
                    int oldCheckpoint = s.checkpoint;
                    bool help = s.help;
                    int at = Quest.Adopt(s);
                    string name = $"(f) the version 1 save of chapter {(Chapter)chapter}";
                    switch ((Chapter)chapter)
                    {
                        case Chapter.Arrival:
                            Need(s.level == 1 && s.chapter == Chapter.Arrival && s.steps == 0 && s.items == 0 && s.gates == 0 && at == oldCheckpoint,
                                $"{name} is not the Level 1 prologue on the tram: {ProofsName(s)}, #{at}");
                            break;
                        case Chapter.Complete:
                            Need(s.level == 2 && s.chapter == Chapter.Complete && s.steps == (1 << Quest.StepCount) - 1 && s.gates == (1 << Quest.GateCount) - 1 &&
                                 s.stars[0] == 0 && s.stars[1] == 0 && at == oldCheckpoint,
                                $"{name} does not stay complete: {ProofsName(s)}");
                            break;
                        default:
                            if (chapter <= (int)Chapter.Telegram)
                                Need(s.level == 1 && s.chapter == Quest.Running && s.steps == Quest.Bit(StepId.Arrive) && s.items == 0 && s.gates == 0 &&
                                     s.checkpoint == Quest.MuseumFoot && at == Quest.MuseumFoot,
                                    $"{name} is not the Level 1 prologue at the museum steps: {ProofsName(s)}, #{at}");
                            else
                                Need(s.level == 2 && s.chapter == Quest.Running && s.steps == levelOne && s.gates == 7 && s.checkpoint == Quest.LevelTwo && at == Quest.LevelTwo &&
                                     Quest.Has(s, ItemId.KeyCesme) && Quest.Has(s, ItemId.KeyKopru) && Quest.Has(s, ItemId.KeyEv) && s.wave == 1 && s.waveReserve == 0,
                                    $"{name} is not the Level 2 start: {ProofsName(s)}, #{at}");
                            break;
                    }
                    Need(s.help == help, $"{name} lost the wave-help setting");
                    var twice = ProofsCopy(s);
                    Quest.Adopt(twice);
                    Need(ProofsKey(twice) == ProofsKey(s), $"{name}: a second Adopt changes the state");
                    Need(bank.Write(s), $"{name} fails JourneyStore.Valid after the upgrade: {ProofsName(s)}");
                    if (s.chapter != Chapter.Complete) ProofsPerfect(ProofsCopy(s), name, false, out _, out _);
                }

                // One version 1 file on disk, read the way the game reads it at launch.
                string onDisk = Path.Combine(Path.GetTempPath(), "antep-proofs-v1-file-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(onDisk);
                    const long serial = 1;
                    string state = ProofsVersionOneSaves[(int)Chapter.Map];
                    File.WriteAllText(Path.Combine(onDisk, "memory-1.json"),
                        JsonUtility.ToJson(new ProofsSlot { serial = serial, state = state, checksum = ProofsHash(state, serial) }));
                    var store = new JourneyStore(onDisk);
                    var read = store.Read();
                    Need(read != null && read.version == 2 && read.chapter == Chapter.Map && read.level == 0 && read.checkpoint == 4574,
                        "(f) a version 1 file is not read through JourneyStore: " + ProofsName(read));
                    Quest.Adopt(read);
                    Need(read.level == 1 && read.checkpoint == Quest.MuseumFoot, "(f) the version 1 file is not adopted as the Level 1 prologue: " + ProofsName(read));
                    Need(store.Write(read), "(f) the adopted version 1 file cannot be written back");
                    var back = new JourneyStore(onDisk).Read();
                    Need(back != null && ProofsKey(back) == ProofsKey(read) && back.checkpoint == read.checkpoint && back.version == 2,
                        "(f) the adopted state does not come back from disk: " + ProofsName(back));
                }
                finally { if (Directory.Exists(onDisk)) Directory.Delete(onDisk, true); }
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            Debug.Log("Quest verification (f): ten literal version 1 saves upgrade and adopt as B3 says, pass JourneyStore, and a version 1 file is read from disk.");
        }

        [Serializable] private sealed class ProofsSlot { public long serial; public string state; public uint checksum; }

        /// <summary>The checksum JourneyStore writes beside a state (a copy of its private Hash): a hand-made file must carry it to be read.</summary>
        private static uint ProofsHash(string text, long serial)
        {
            uint hash = 2166136261;
            unchecked
            {
                for (int i = 0; i < 8; i++) { hash ^= (byte)(serial >> (8 * i)); hash *= 16777619; }
                foreach (char c in text) { hash ^= c; hash *= 16777619; }
            }
            return hash;
        }

        // ------------------------------------------------------------------ (h) -antep-step

        private static void ProofsSkip()
        {
            for (int i = 0; i < Quest.StepCount; i++)
            {
                var id = (StepId)i;
                var j = Journey.New();
                Quest.Skip(j, id);
                var step = Quest.Steps[i];
                int lacking = step.NeedPhotos & ~j.photos;
                var photographed = ProofsCopy(j);
                for (int s = 0; s < Quest.SubjectCount; s++) if ((lacking & 1 << s) != 0) Quest.Photograph(photographed, (SubjectId)s);
                bool inHand = Quest.Ready(j, id) || lacking != 0 && Quest.Ready(photographed, id) && Quest.Next(j) == i;
                Need(inHand && j.level == step.Level && j.moment == step.Moment, $"(h) -antep-step {id} does not start with {id} in hand: {ProofsName(j)}");
                Need(j.checkpoint == Quest.Allowed(j.gates, j.checkpoint) && !Quest.Behind(j.gates, j.anchor), $"(h) -antep-step {id} starts against a closed rope: {ProofsName(j)}");
                var end = ProofsCopy(j);
                ProofsPerfect(end, $"(h) from -antep-step {id}", false, out _, out _);
                Need(end.Finish() && end.chapter == Chapter.Complete, $"(h) -antep-step {id} does not reach the credits: {ProofsName(end)}");
            }
            Debug.Log("Quest verification (h): all 26 -antep-step starts hold their step in hand, stand clear of every closed rope and reach the end.");
        }

        // ------------------------------------------------------------------ (g) the state walk

        /// <summary>
        /// The proof of "no dead ends": a breadth-first search over the rules from a new story and from the ten
        /// version 1 states (read and upgraded, not yet adopted). Moves from every state:
        /// 1. every ready step whose sample is not behind a closed gate (Waves only once the third wave is won);
        /// 2. every gate whose needs are held (a walked-up gate only if its Stand is not itself behind a rope);
        /// 3. a photograph of Portrait and of Cannon once the camera is held;
        /// 4. one kandil lost wherever a ready step carries a Risk (guess, clock, wave, box), in the run to
        /// Kâtip Sabri (raises RunLate) and in the stone room (raises StoneHelp);
        /// 5. a wave won (the third leaves chapter Farewell with Waves undone, as EndWave saves it) and a wave
        /// lost (RetryWave and a kandil);
        /// 6. the third wave won and then Quest.Adopt at once (the app killed in that second);
        /// 7. Quest.Continue from every state with no kandil;
        /// 8. Quest.Restart from every state;
        /// 9. Quest.Adopt from every state (quit and continue);
        /// 10. level select from every state: a scratch story that keeps flags, seen, draw, help and stars,
        /// then Quest.Start(1, true) or Start(2, true) (the title screen offers it at any time);
        /// 11. Journey.Finish when the notebook is found (the closing chronology read to its end).
        /// Moves 1 to 6 need a kandil lit; 7 to 11 are menu and panel actions.
        /// A state is keyed by chapter, level, steps, items, gates, photos, kandil, capped, moment, anchor, wave
        /// and the three flags of a run. Asserted for every state: chapter Complete can be reached, and without
        /// moves 8 and 10 (a replayed level reaches the end from anywhere, so a state that needs one is a
        /// soft-lock: the walk counts replays as ways into states, never as the way out of one); the anchor is
        /// not behind a closed gate; the state passes JourneyStore.Valid (it is written through a JourneyStore).
        /// </summary>
        private static int ProofsStateWalk()
        {
            var states = new List<Journey>();
            var parent = new List<int>();
            var via = new List<string>();
            var edges = new List<List<int>>();
            var index = new Dictionary<string, int>();
            int Add(Journey s, int from, string move)
            {
                string key = ProofsKey(s);
                if (index.TryGetValue(key, out int known)) return known;
                index[key] = states.Count;
                states.Add(s); parent.Add(from); via.Add(move); edges.Add(new List<int>());
                return states.Count - 1;
            }
            Add(Journey.New(), -1, "a new story");
            for (int chapter = 0; chapter < 10; chapter++) Add(ProofsReadVersionOne(chapter), -1, $"a version 1 save in chapter {(Chapter)chapter}");

            var moves = new List<(string move, Journey next)>();
            int edgeCount = 0;
            for (int at = 0; at < states.Count; at++)
            {
                moves.Clear();
                ProofsMoves(states[at], moves);
                foreach (var (move, next) in moves)
                {
                    int to = Add(next, at, move);
                    // A level restart or a level select reaches the end from anywhere by playing the level again; it
                    // must never be the only way on. The proof of the end therefore walks the other moves only.
                    if (!move.StartsWith(ProofsReplay, StringComparison.Ordinal)) edges[at].Add(to);
                    edgeCount++;
                }
                if (states.Count > 200000) Need(false, "(g) the state walk does not close: more than 200000 states");
            }

            // Every state can reach the credits without replaying a level: walk those moves backwards from every completed state.
            var back = new List<int>[states.Count];
            for (int i = 0; i < states.Count; i++) back[i] = new List<int>();
            for (int i = 0; i < states.Count; i++) foreach (int to in edges[i]) back[to].Add(i);
            var ends = new bool[states.Count];
            var queue = new Queue<int>();
            for (int i = 0; i < states.Count; i++) if (states[i].chapter == Chapter.Complete) { ends[i] = true; queue.Enqueue(i); }
            while (queue.Count > 0) foreach (int from in back[queue.Dequeue()]) if (!ends[from]) { ends[from] = true; queue.Enqueue(from); }

            string dir = Path.Combine(Path.GetTempPath(), "antep-proofs-walk-" + Guid.NewGuid().ToString("N"));
            try
            {
                var bank = new JourneyStore(dir);
                for (int i = 0; i < states.Count; i++)
                {
                    var s = states[i];
                    if (!ends[i]) Need(false, $"(g) DEAD END: no way to the credits but replaying the level, from {ProofsName(s)}, reached by {ProofsPath(i, parent, via)}");
                    if (Quest.Behind(s.gates, s.anchor)) Need(false, $"(g) the anchor #{s.anchor} lies behind a closed gate in {ProofsName(s)}, reached by {ProofsPath(i, parent, via)}");
                    if (!bank.Write(s)) Need(false, $"(g) JourneyStore.Valid refuses {ProofsName(s)}, reached by {ProofsPath(i, parent, via)}");
                }
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            Debug.Log($"Quest verification (g): the state walk visited {states.Count} states over {edgeCount} moves; every one reaches the credits without replaying a level, " +
                      "keeps its anchor clear of every closed rope and passes JourneyStore.Valid.");
            return states.Count;
        }

        private static void ProofsMoves(Journey s, List<(string move, Journey next)> moves)
        {
            Journey Copy() => ProofsCopy(s);
            bool lit = s.level >= 1 && s.kandil > 0 && s.chapter != Chapter.Complete;
            if (s.level == 0) { var a = Copy(); Quest.Adopt(a); moves.Add(("adopt", a)); return; }
            if (lit)
            {
                // 1. every ready step not behind a closed gate
                for (int i = 0; i < Quest.StepCount; i++)
                {
                    var step = Quest.Steps[i];
                    if (!Quest.Ready(s, step.Id) || Quest.Behind(s.gates, step.Sample)) continue;
                    if (step.Id == StepId.Waves && s.chapter != Chapter.Farewell) continue;
                    var n = Copy();
                    if (step.Id == StepId.Film) Quest.Raise(n, Flag.FilmSeenOnce);
                    Quest.Complete(n, step.Id);
                    moves.Add(("step " + step.Id, n));
                    // 4. a kandil lost where the step carries a risk
                    if (step.Risk >= 0) { var l = Copy(); Quest.Lose(l, (Cause)step.Risk); moves.Add(("lose " + (Cause)step.Risk + " at " + step.Id, l)); }
                }
                // 2. every gate whose needs are held
                for (int g = 0; g < Quest.GateCount; g++)
                {
                    var gate = Quest.Gates[g];
                    if (Quest.Open(s, gate.Id) || !Quest.Unlocks(s, gate.Id) || !gate.AtOnce && Quest.Behind(s.gates, gate.Stand)) continue;
                    var n = Copy(); Quest.OpenGate(n, gate.Id); moves.Add(("gate " + gate.Id, n));
                }
                // 3. photographs once the camera is held
                if (Quest.Has(s, ItemId.Camera))
                    foreach (var subject in new[] { SubjectId.Portrait, SubjectId.Cannon })
                        if ((s.photos & Quest.Bit(subject)) == 0) { var n = Copy(); Quest.Photograph(n, subject); moves.Add(("photograph " + subject, n)); }
                // 4. the two clocks
                if (s.level == 1 && Quest.Done(s, StepId.ZelihaMap) && !Quest.Done(s, StepId.SabriGive) && !Quest.Is(s, Flag.RunLate))
                { var n = Copy(); Quest.Raise(n, Flag.RunLate); Quest.Lose(n, Cause.Clock); moves.Add(("the run's clock runs out", n)); }
                if (s.moment == 1 && !Quest.Done(s, StepId.WaterLock))
                { var n = Copy(); Quest.Raise(n, Flag.StoneHelp); Quest.Lose(n, Cause.Clock); moves.Add(("the stone room's clock runs out", n)); }
                // 5. and 6. the waves
                if (s.chapter == Chapter.Panorama && s.moment == 3)
                {
                    var won = Copy();
                    if (won.EndWave(new[] { 100, 100, 100, 100 }, won.waveReserve))
                    {
                        moves.Add(("wave won", won));
                        if (won.chapter == Chapter.Farewell) { var killed = ProofsCopy(won); Quest.Adopt(killed); moves.Add(("third wave won, killed at once", killed)); }
                    }
                    var lost = Copy(); lost.RetryWave(); Quest.Lose(lost, Cause.Wave); moves.Add(("wave lost", lost));
                }
            }
            // 7. to 11. the menu and the panels
            if (s.kandil <= 0 && s.level >= 1) { var n = Copy(); Quest.Continue(n); moves.Add(("continue from the last gate", n)); }
            if (s.chapter != Chapter.Complete) { var n = Copy(); Quest.Restart(n); moves.Add((ProofsReplay + " the level from its start", n)); }
            { var n = Copy(); Quest.Adopt(n); moves.Add(("quit and continue", n)); }
            for (int level = 1; level <= 2; level++)
            {
                var scratch = Journey.New();
                scratch.flags = s.flags; scratch.seen = s.seen; scratch.draw = s.draw; scratch.help = s.help; scratch.stars = (int[])s.stars.Clone();
                Quest.Start(scratch, level, true);
                moves.Add((ProofsReplay + " level " + level + " from level select", scratch));
            }
            if (s.chapter == Chapter.Farewell && Quest.Done(s, StepId.Notebook)) { var n = Copy(); n.Finish(); moves.Add(("the chronology read to its end", n)); }
        }

        /// <summary>The name of the two moves that play a level again (8 and 10).</summary>
        private const string ProofsReplay = "replay";

        private static string ProofsPath(int state, List<int> parent, List<string> via)
        {
            var path = new List<string>();
            for (int i = state; i >= 0 && path.Count < 40; i = parent[i]) path.Add(via[i]);
            path.Reverse();
            return string.Join(" > ", path);
        }

        // ------------------------------------------------------------------ (i) the two doors

        private static void ProofsQuiz()
        {
            Need(!Quest.Readable(6), "(i) question 6 has a site it can be read at; the check of an unreadable question needs another");
            for (int q = 0; q < Quest.QuestionCount; q++)
            {
                var question = Quest.Questions[q];
                var j = Journey.New(); Quest.Start(j, question.Keeper == KeeperId.Nuri ? 1 : 2, true);
                Need(Quest.CanAsk(j, q) && !Quest.Answered(j, q), $"(i) question {q} is shut or answered at the level start");
                Quest.Answer(j, q, false);
                Need(!Quest.Answered(j, q), $"(i) a wrong answer answers question {q}");
                if (!Quest.Readable(q)) { Need(Quest.CanAsk(j, q), $"(i) question {q} has no site to look at but a wrong guess shuts it"); continue; }
                Need(!Quest.CanAsk(j, q), $"(i) a wrong guess does not shut question {q}");
                var other = ProofsCopy(j);
                Quest.See(j, question.Source);
                Need(Quest.CanAsk(j, q), $"(i) seeing {question.Source} does not open question {q} again");
                if (question.Other >= 0) { Quest.See(other, (SourceId)question.Other); Need(Quest.CanAsk(other, q), $"(i) seeing {(SourceId)question.Other} does not open question {q} again"); }
                Quest.Answer(j, q, true);
                Need(Quest.Answered(j, q) && Quest.CanAsk(j, q), $"(i) a right answer to question {q} is not kept");
            }
            foreach (var keeper in new[] { KeeperId.Nuri, KeeperId.Meryem })
            {
                int first = keeper == KeeperId.Nuri ? 0 : 7;
                for (int seed = 0; seed < 64; seed++)
                {
                    var j = Journey.New();
                    j.flags = Quest.Bit(Flag.Level1Won) | Quest.Bit(Flag.Level2Won);
                    j.seen = seed * 37 & (1 << Quest.SourceCount) - 1;
                    j.stars = new[] { seed & 3, seed >> 2 & 3 };
                    Quest.Start(j, keeper == KeeperId.Nuri ? 1 : 2, true);
                    Quest.Draw(j, seed * 7919);
                    var asked = Quest.Asked(j, keeper);
                    Need(asked.Length == 3, $"(i) {keeper} asks {asked.Length} questions");
                    if (!Quest.Pool)
                    {
                        Need(asked[0] == first && asked[1] == first + 1 && asked[2] == first + 2 && (j.draw >> first & 127) == 0,
                            $"(i) the pool is off but {keeper} asks {string.Join(",", asked)} (seed {seed})");
                        continue;
                    }
                    // The pool switched on: three questions of this keeper, distinct, each readable, a card question only once its source is seen.
                    var set = new HashSet<int>(asked);
                    Need(set.Count == 3 && (keeper != KeeperId.Nuri || set.Contains(0)), $"(i) {keeper} draws {string.Join(",", asked)} (seed {seed})");
                    foreach (int q in asked)
                        Need(q >= first && q < first + 7 && Quest.Questions[q].Keeper == keeper && Quest.Readable(q) &&
                             (!Quest.Questions[q].NeedsCard || (j.seen & Quest.Bit(Quest.Questions[q].Source)) != 0),
                            $"(i) {keeper} draws question {q}, which could lock the door (seed {seed})");
                }
                var door = Journey.New(); Quest.Start(door, keeper == KeeperId.Nuri ? 1 : 2, true);
                Need(!Quest.Passed(door, keeper), $"(i) {keeper}'s door is passed with nothing answered");
                foreach (int q in Quest.Asked(door, keeper)) Quest.Answer(door, q, true);
                Need(Quest.Passed(door, keeper), $"(i) {keeper}'s door is not passed with every question answered");
            }
            Debug.Log($"Quest verification (i): a wrong answer shuts a readable question until its source is seen; question 6 is never shut; the doors ask {(Quest.Pool ? "a safe draw" : "the base set")}.");
        }

        // ------------------------------------------------------------------ (j) the text

        /// <summary>Members of StoryScript.cs that belong to the old story and the closing chronology; every other string of StoryScript is the approved story's.</summary>
        private static readonly HashSet<string> ProofsOldText = new()
        {
            "Chapters", "ChapterNames", "Museum", "DiaryVoice", "DiaryPage", "Diary", "Witnesses", "Notes", "Helpers", "Closing", "CoachTouch", "CoachKeys",
            "CoachDone", "TourHint", "GoalPlatform", "GoalMuseum", "GoalDiary", "GoalWitness", "GoalMap", "GoalWater", "GoalTelegram", "GoalPanorama", "GoalSupply", "TourStops",
            // A property over Closing's last line: the grandfather's words, checked below.
            "NotebookLastLine"
        };

        private static void ProofsText()
        {
            int unwritten = StoryScript.Unwritten();
            if (unwritten == 0) Debug.Log("Quest verification (j): no placeholder text is left.");
            else if (ProofsTextFinal) Need(false, $"(j) StoryScript.Unwritten() is {unwritten}: placeholder text is still shown");
            else Debug.LogWarning($"Quest verification (j): StoryScript.Unwritten() is {unwritten} (allowed until the text part B lands; see ProofsTextFinal).");

            // One entry per id.
            void Count(string table, int length, int wanted) => Need(length == wanted, $"(j) StoryScript.{table} has {length} entries, not {wanted}");
            Count("Steps", StoryScript.Steps.Length, Quest.StepCount);
            Count("Questions", StoryScript.Questions.Length, Quest.QuestionCount);
            for (int q = 0; q < StoryScript.Questions.Length; q++) Count($"Questions[{q}].Answers", StoryScript.Questions[q].Answers?.Length ?? 0, 4);
            Count("Items", StoryScript.Items.Length, Quest.ItemCount);
            Count("Gates", StoryScript.Gates.Length, Quest.GateCount);
            Count("Keepers", StoryScript.Keepers.Length, Quest.KeeperCount);
            Count("Spots", StoryScript.Spots.Length, Quest.SpotCount);
            Count("Moments", StoryScript.Moments.Length, 5);
            Count("Boards", StoryScript.Boards.Length, Enum.GetValues(typeof(StoryBoard)).Length);
            Count("Sources", StoryScript.Sources.Length, Quest.SourceCount);
            Count("Subjects", StoryScript.Subjects.Length, Quest.SubjectCount);
            Count("Causes", StoryScript.Causes.Length, Enum.GetValues(typeof(Cause)).Length);
            Count("Levels", StoryScript.Levels.Length, 4);
            Count("LevelNames", StoryScript.LevelNames.Length, 2);
            Count("LevelStarts", StoryScript.LevelStarts.Length, 2);
            Count("NotebookHeads", StoryScript.NotebookHeads.Length, 4);
            Count("RouteNotes", StoryScript.RouteNotes.Length, 3);
            Count("HanifeReplies", StoryScript.HanifeReplies.Length, 3);
            Count("HanifeAnswers", StoryScript.HanifeAnswers.Length, 3);
            Count("WrongPhoto", StoryScript.WrongPhoto.Length, 2);
            Count("StarNotes", StoryScript.StarNotes.Length, 4);
            Count("BoxWrong", StoryScript.BoxWrong.Length, 3);
            Need(StoryScript.WrongAnswer.Length >= 1 && StoryScript.Film.Length >= 1, "(j) StoryScript.WrongAnswer and Film are empty");
            Need(StoryScript.FilmSealLine >= 0 && StoryScript.FilmSealLine < Math.Max(1, StoryScript.Film.Length) || StoryScript.Film.Length == 1 && StoryScript.Film[0].StartsWith(StoryScript.Todo, StringComparison.Ordinal),
                $"(j) StoryScript.FilmSealLine {StoryScript.FilmSealLine} is not a line of the film");
            for (int i = 0; i < StoryScript.Cards.Length; i++)
                Need(StoryScript.Cards[i].number >= 0 && StoryScript.Cards[i].number < Quest.CardCount, $"(j) StoryScript.Cards[{i}] names card {StoryScript.Cards[i].number}");

            // The grandfather's last line is the old closing's, the same string.
            var closing = StoryScript.Closing;
            Need(closing.Length > 0 && ReferenceEquals(StoryScript.NotebookLastLine, closing[closing.Length - 1].line) &&
                 closing[closing.Length - 1].line.Contains("Yolu sen tamamladın. Gördüklerini anlat ki unutulmasın."),
                "(j) StoryScript.NotebookLastLine is not the last line of StoryScript.Closing");

            // The three clues, verbatim (story script, Level 2), as the moments show them.
            string[] clues = { "Emanet suyun yanında.", "Taş kemerin altında.", "Beş basamak aşağıda." };
            for (int m = 1; m <= 3; m++)
            {
                string clue = StoryScript.Moments[m].Clue;
                if (clue != null && clue.StartsWith(StoryScript.Todo, StringComparison.Ordinal)) continue;
                Need(clue == clues[m - 1], $"(j) StoryScript.Moments[{m}].Clue is \"{clue}\", not the clue \"{clues[m - 1]}\"");
            }

            // No string of the approved story speaks of a missing last page, a torn one, a blank one or an answer compass.
            var strings = new List<(string where, string text)>();
            foreach (var field in typeof(StoryScript).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                if (!ProofsOldText.Contains(field.Name)) ProofsStrings(field.GetValue(null), "StoryScript." + field.Name, strings, 0);
            foreach (var property in typeof(StoryScript).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                if (!ProofsOldText.Contains(property.Name) && property.GetIndexParameters().Length == 0) ProofsStrings(property.GetValue(null), "StoryScript." + property.Name, strings, 0);
            var turkish = new CultureInfo("tr-TR");
            string[] forbidden = { "son sayfa", "yırt", "yirt", "boş sayfa", "pusula" };
            foreach (var (where, text) in strings)
            {
                if (text.StartsWith(StoryScript.Todo, StringComparison.Ordinal)) continue;
                string lower = text.ToLower(turkish), plain = text.ToLowerInvariant();
                foreach (string word in forbidden)
                    if (lower.Contains(word) || plain.Contains(word)) Need(false, $"(j) {where} speaks of \"{word}\": \"{text}\"");
            }

            // The attribution rule: a keeper's line with a number or a date says whose words it repeats.
            string[] prefixes = { "Panoya göre", "Müze etiketine göre", "Duvar yazısına göre" };
            char[] openers = { ' ', '\t', '“', '"', '‘', '\'', '«', '—', '-' };
            int attributed = 0;
            for (int i = 0; i < Quest.StepCount; i++)
            {
                if (Quest.Steps[i].Keeper < 0 || StoryScript.Steps[i].Lines == null) continue;
                foreach (string line in StoryScript.Steps[i].Lines)
                {
                    if (line == null || line.StartsWith(StoryScript.Todo, StringComparison.Ordinal)) continue;
                    bool number = false;
                    foreach (char c in line) number |= char.IsDigit(c);
                    if (!number) continue;
                    string opening = line.TrimStart(openers);
                    bool said = false;
                    foreach (string prefix in prefixes) said |= opening.StartsWith(prefix, StringComparison.Ordinal);
                    Need(said, $"(j) {(KeeperId)Quest.Steps[i].Keeper}'s line in step {(StepId)i} gives a number without saying whose it is: \"{line}\"");
                    attributed++;
                }
            }
            Debug.Log($"Quest verification (j): every table has one entry per id, the last line is the grandfather's, {strings.Count} strings of the approved story read, " +
                      $"{attributed} keeper lines with a number all attributed.");
        }

        /// <summary>Collects every string inside a value of StoryScript: strings, arrays, structs and tuples.</summary>
        private static void ProofsStrings(object value, string where, List<(string where, string text)> into, int depth)
        {
            if (value == null || depth > 6) return;
            if (value is string text) { into.Add((where, text)); return; }
            if (value is Array array) { for (int i = 0; i < array.Length; i++) ProofsStrings(array.GetValue(i), $"{where}[{i}]", into, depth + 1); return; }
            var type = value.GetType();
            if (!type.IsValueType || type.IsPrimitive || type.IsEnum) return;
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance)) ProofsStrings(field.GetValue(value), $"{where}.{field.Name}", into, depth + 1);
        }

        // ------------------------------------------------------------------ helpers

        private static readonly FieldInfo[] ProofsFields = typeof(Journey).GetFields(BindingFlags.Public | BindingFlags.Instance);

        /// <summary>A deep copy of a Journey (its two arrays included), so a proof never shares state between branches.</summary>
        private static Journey ProofsCopy(Journey j)
        {
            var copy = new Journey();
            foreach (var field in ProofsFields)
            {
                object value = field.GetValue(j);
                if (value is int[] array) value = array.Clone();
                field.SetValue(copy, value);
            }
            return copy;
        }

        /// <summary>
        /// What tells two states of the walk apart: story specification L.proofs (g), plus the three flags of a run, which
        /// decide whether a clock can still run out. The lasting flags change no rule while Quest.Pool is off.
        /// </summary>
        private static string ProofsKey(Journey j) =>
            $"{(int)j.chapter}|{j.level}|{j.steps}|{j.items}|{j.gates}|{j.photos}|{j.kandil}|{(j.capped ? 1 : 0)}|{j.moment}|{j.anchor}|{j.wave}|" +
            $"{j.flags & (Quest.Bit(Flag.RunLate) | Quest.Bit(Flag.StoneHelp) | Quest.Bit(Flag.HanifeChose))}";

        /// <summary>A state in words, for a failure message.</summary>
        private static string ProofsName(Journey j)
        {
            if (j == null) return "(no state)";
            var text = new StringBuilder();
            text.Append($"[chapter {j.chapter}, level {j.level}, kandil {j.kandil}{(j.capped ? " capped" : "")}, moment {j.moment}, anchor #{j.anchor}, checkpoint #{j.checkpoint}, wave {j.wave}");
            text.Append("; steps ").Append(j.steps == (1 << Quest.StepCount) - 1 ? "all" : ProofsBits<StepId>(j.steps));
            text.Append("; items ").Append(ProofsBits<ItemId>(j.items));
            text.Append("; gates ").Append(ProofsBits<GateId>(j.gates));
            if (j.photos != 0) text.Append("; photos ").Append(ProofsBits<SubjectId>(j.photos));
            if (j.flags != 0) text.Append("; flags ").Append(ProofsBits<Flag>(j.flags));
            return text.Append(']').ToString();
        }

        private static string ProofsBits<T>(int bits) where T : Enum
        {
            var names = new List<string>();
            foreach (T value in Enum.GetValues(typeof(T))) if ((bits & 1 << Convert.ToInt32(value)) != 0) names.Add(value.ToString());
            return names.Count == 0 ? "none" : string.Join("+", names);
        }
    }
}
