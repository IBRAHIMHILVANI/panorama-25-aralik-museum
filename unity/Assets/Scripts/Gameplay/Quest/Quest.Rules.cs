namespace AntepMuseum
{
    // Default rule implementations ensure each     // modules can run against real rules; keeping public hook signatures stable.
    public static partial class Quest
    {
        public static bool Done(Journey j, StepId id) => (j.steps & Bit(id)) != 0;
        public static bool Has(Journey j, ItemId id) => (j.items & Bit(id)) != 0;
        public static bool Open(Journey j, GateId id) => (j.gates & Bit(id)) != 0;
        public static bool Is(Journey j, Flag flag) => j != null && (j.flags & Bit(flag)) != 0;
        /// <summary>Sets a flag. FilmSeenOnce, Level1Won and Level2Won survive restarts; the three facts of a run are cleared by Start.</summary>
        public static void Raise(Journey j, Flag flag) { if (j != null) j.flags |= Bit(flag); }

        /// <summary>Flags that describe one run and are cleared whenever a level starts.</summary>
        private static readonly int RunFlags = Bit(Flag.RunLate) | Bit(Flag.StoneHelp) | Bit(Flag.HanifeChose);

        /// <summary>
        /// A photograph of a subject is held from now on. The only way a photo bit is set in play
        /// (MuseumGame.TakePhoto) and in a proof. Nothing is ever taken away again in the same run.
        /// </summary>
        public static void Photograph(Journey j, SubjectId subject) { if (j != null) j.photos |= Bit(subject); }

        /// <summary>True when the step can be performed now: its level, its moment and everything it needs.</summary>
        public static bool Ready(Journey j, StepId id)
        {
            var step = Steps[(int)id];
            return j != null && j.level == step.Level && !Done(j, id) && j.kandil > 0 &&
                   step.Moment == j.moment &&
                   (j.steps & step.NeedSteps) == step.NeedSteps && (j.items & step.NeedItems) == step.NeedItems &&
                   (j.gates & step.NeedGates) == step.NeedGates && (j.photos & step.NeedPhotos) == step.NeedPhotos;
        }

        /// <summary>The ready step a site performs, or -1. A site that serves two steps (ask, then give) offers the earlier one.</summary>
        public static int At(Journey j, SiteAction site, int number)
        {
            if (j == null) return -1;
            for (int i = 0; i < Steps.Length; i++)
                if (Steps[i].Site == site && Steps[i].Number == number && site != SiteAction.Arrive && Ready(j, (StepId)i)) return i;
            return -1;
        }

        /// <summary>
        /// The step a site is waiting on although it cannot be done yet (the keeper has an "önce şunu getir" line), or -1.
        /// It is the first step of that site, in table order, that is not done and belongs to the current level.
        /// </summary>
        public static int Waiting(Journey j, SiteAction site, int number)
        {
            if (j == null) return -1;
            for (int i = 0; i < Steps.Length; i++)
                if (Steps[i].Site == site && Steps[i].Number == number && site != SiteAction.Arrive && Steps[i].Level == j.level && !Done(j, (StepId)i)) return i;
            return -1;
        }

        /// <summary>
        /// The step the objective line and the waypoint point at, or -1. In this order:
        /// 1. the latest ready step that continues a task already begun (it needs an earlier step), so that
        /// after Kâtip Sabri's request it is Zeliha Hanım, and during the run it is Kâtip Sabri again;
        /// 2. the latest step of a task already begun that lacks nothing but its photograph;
        /// 3. the first ready step in table order (the hub's first keeper);
        /// 4. the first undone step of the level (it waits behind a gate).
        /// </summary>
        public static int Next(Journey j)
        {
            if (j == null || j.level < 1) return -1;
            for (int i = Steps.Length - 1; i >= 0; i--) if (Steps[i].NeedSteps != 0 && Ready(j, (StepId)i)) return i;
            for (int i = Steps.Length - 1; i >= 0; i--)
            {
                var step = Steps[i];
                if (step.NeedPhotos == 0 || step.NeedSteps == 0 || step.Level != j.level || Done(j, (StepId)i) || j.kandil <= 0 || step.Moment != j.moment) continue;
                if ((j.steps & step.NeedSteps) == step.NeedSteps && (j.items & step.NeedItems) == step.NeedItems && (j.gates & step.NeedGates) == step.NeedGates) return i;
            }
            for (int i = 0; i < Steps.Length; i++) if (Ready(j, (StepId)i)) return i;
            for (int i = 0; i < Steps.Length; i++) if (Steps[i].Level == j.level && !Done(j, (StepId)i)) return i;
            return -1;
        }

        /// <summary>
        /// Marks a ready step done and applies its row: items, the gate it opens at once, the moment it
        /// starts or ends, the anchor. Telegram ends Level 1 and Notebook ends Level 2. Returns false,
        /// changing nothing, when the step was not ready.
        /// </summary>
        public static bool Complete(Journey j, StepId id)
        {
            if (!Ready(j, id)) return false;
            var step = Steps[(int)id];
            j.steps |= Bit(id);
            j.items |= step.Gives;
            if (step.Opens >= 0) OpenGate(j, (GateId)step.Opens);
            if (step.Starts > 0) j.moment = step.Starts;
            else if (step.Starts < 0) j.moment = 0;
            if (step.Anchor >= 0) j.anchor = step.Anchor;
            // The visitor is off the tram: the quest owns the story from here, and the station board has been seen.
            if (id == StepId.Arrive) { if (j.chapter == Chapter.Arrival) j.chapter = Running; j.seen |= Bit(SourceId.Station); }
            if (id == StepId.Moment3) OpenWaves(j);
            if (id == StepId.Waves) j.chapter = Running;
            if (id == StepId.Telegram) { Score(j); j.flags |= Bit(Flag.Level1Won); Start(j, 2, true); }
            if (id == StepId.Notebook) { Score(j); j.flags |= Bit(Flag.Level2Won); j.chapter = Chapter.Farewell; }
            return true;
        }

        /// <summary>
        /// Puts the wave game at its first wave with the balanced reserve; PanoramaGame and Journey.EndWave
        /// then run untouched. A wave game already begun in this run (reserve above zero) keeps its progress.
        /// </summary>
        public static void OpenWaves(Journey j)
        {
            j.chapter = Chapter.Panorama;
            if (j.waveReserve > 0) return;
            j.wave = 1; j.waveRetries = 0; j.aid = 2;
            j.waveStart = new[] { 100, 100, 100, 100 };
            j.waveReserve = WaveReserve;
            j.supplies = WaveReserve;
        }

        /// <summary>
        /// Drops a 1920 moment that was cut short (quit, collapse). Moments 1 to 3 can be started again
        /// with their key: the start step is undone, everything earned inside stays, and the wave game
        /// keeps its waves. Moment 4 has no risk and no key: it stays owed and plays again by itself.
        /// </summary>
        public static void LeaveMoment(Journey j)
        {
            if (j == null || j.moment == 0 || j.moment == 4) return;
            // The third wave was won (Journey.EndWave has set Farewell) but its clue was not handed over yet:
            // the app was closed in that second. The win is kept: clue 3 is held and moment 4 is owed.
            if (j.moment == 3 && j.chapter == Chapter.Farewell && Done(j, StepId.Moment3) && !Done(j, StepId.Waves))
            {
                var waves = Steps[(int)StepId.Waves];
                j.steps |= Bit(StepId.Waves); j.items |= waves.Gives; j.moment = waves.Starts; j.anchor = waves.Anchor; j.chapter = Running;
                return;
            }
            j.steps &= ~Bit(j.moment == 1 ? StepId.Moment1 : j.moment == 2 ? StepId.Moment2 : StepId.Moment3);
            // A wave game cut short, or a third wave won but not yet turned into its clue, goes back to the quest.
            if (j.chapter == Chapter.Panorama || j.chapter == Chapter.Farewell && !Done(j, StepId.Notebook)) j.chapter = Running;
            j.moment = 0;
        }

        /// <summary>
        /// The fixed start state of a level. Level 1 has two: the prologue from the museum steps
        /// (<paramref name="afterFilm"/> false, used for a new story) and the restart point outside
        /// the cinema with the film already seen. Stars, flags, seen sources and opened cards of the
        /// device are kept; everything a run earns is reset.
        /// </summary>
        public static void Start(Journey j, int level, bool afterFilm)
        {
            bool riding = level == 1 && !afterFilm && j.chapter == Chapter.Arrival;
            if (j.stars == null || j.stars.Length != 2) j.stars = new[] { 0, 0 };
            // What the next draw of questions is mixed from: taken before the run is reset, so two replays differ.
            int seed = (j.draw * 7 + j.seen * 3 + j.lost + j.levelCards + j.stars[0] + j.stars[1] * 5) & 0x7fff;
            j.version = 2; j.level = level;
            j.flags &= ~RunFlags;
            j.kandil = Kandil; j.lost = 0; j.causes = 0; j.capped = false; j.oil = false; j.levelCards = 0; j.moment = 0;
            j.closed = 0; j.photos = 0;
            j.wave = 1; j.waveRetries = 0; j.aid = 2; j.waveReserve = 0; j.supplies = 0; j.clues = 0; j.supply = 0;
            j.waveStart = new[] { 100, 100, 100, 100 };
            if (level == 1)
            {
                j.answers = 0;
                Draw(j, seed);
                if (afterFilm)
                {
                    j.steps = S(StepId.Arrive, StepId.Ticket, StepId.Film);
                    j.items = I(ItemId.Ticket, ItemId.RoutePage);
                    j.gates = G(GateId.Cinema);
                    j.checkpoint = j.anchor = AfterFilm;
                    j.chapter = Running;
                }
                else
                {
                    j.steps = riding ? 0 : S(StepId.Arrive);
                    j.items = 0; j.gates = 0;
                    j.anchor = MuseumFoot;
                    if (!riding) { j.checkpoint = MuseumFoot; j.chapter = Running; j.seen |= Bit(SourceId.Station); }
                }
                return;
            }
            j.steps = (1 << (int)StepId.Moment1) - 1;       // every step of Level 1
            j.items = I(ItemId.Ticket, ItemId.Camera, ItemId.KeyCesme, ItemId.KeyKopru, ItemId.KeyEv, ItemId.Pouch, ItemId.Register,
                ItemId.Strip1, ItemId.Strip2, ItemId.Jug, ItemId.RoutePage);
            j.gates = G(GateId.Cinema) | G(GateId.ArchiveEntry) | G(GateId.ArchiveExit);
            j.answers &= (1 << 7) - 1;                       // Nuri Hoca's answers stay; Meryem's are asked again
            j.seen |= Bit(SourceId.PouchTag) | Bit(SourceId.WaterNote) | Bit(SourceId.Station);
            j.photos = P(SubjectId.Portrait) | P(SubjectId.Cannon);
            j.checkpoint = j.anchor = LevelTwo;
            j.chapter = Running;
            Draw(j, seed);
        }

        /// <summary>
        /// Developer aid and proof helper: the state of a player who has done every step before
        /// <paramref name="until"/> without losing a kandil, standing where that step is played
        /// (Journey.checkpoint), with every gate open that such a player has walked through.
        /// </summary>
        public static void Skip(Journey j, StepId until)
        {
            var target = Steps[(int)until];
            if (until == StepId.Arrive) { j.chapter = Chapter.Arrival; j.level = 0; Adopt(j); return; }
            j.chapter = Running;
            Start(j, target.Level, false);
            for (int i = 0; i <= (int)until; i++)
            {
                var step = Steps[i];
                if (step.Level != target.Level) continue;
                // A gate the step needs has been walked through; its far side was the anchor at that time.
                for (int g = 0; g < Gates.Length; g++)
                    if ((step.NeedGates & 1 << g) != 0 && (j.gates & 1 << g) == 0) { j.gates |= 1 << g; j.anchor = Gates[g].Resume; }
                if (i == (int)until) break;
                j.steps |= 1 << i;
                j.items |= step.Gives;
                j.photos |= step.NeedPhotos;
                if (step.Opens >= 0 && (j.gates & 1 << step.Opens) == 0) { j.gates |= 1 << step.Opens; j.anchor = Gates[step.Opens].Resume; }
                if (step.Starts > 0) j.moment = step.Starts; else if (step.Starts < 0) j.moment = 0;
                if (step.Anchor >= 0) j.anchor = step.Anchor;
                if (step.Id == StepId.Arrive) j.seen |= Bit(SourceId.Station);
                if (step.Id == StepId.Quiz1 || step.Id == StepId.Quiz2)
                    foreach (int q in Asked(j, (KeeperId)step.Keeper)) j.answers |= 1 << q;
            }
            // A gate the step itself stands beyond is open too (a step with no need of its own, played past a rope).
            for (int g = 0; g < Gates.Length; g++)
                if ((j.gates & 1 << g) == 0 && target.Sample >= Gates[g].BehindFrom && target.Sample <= Gates[g].BehindTo) { j.gates |= 1 << g; j.anchor = Gates[g].Resume; }
            if (until == StepId.Waves) OpenWaves(j);
            j.checkpoint = Allowed(j.gates, target.Sample);
        }

        /// <summary>
        /// Makes any state playable by the quest. A state with level 0 is new or came from a version 1
        /// file: Arrival stays on the tram as a new Level 1; Diary to Telegram start Level 1 at the museum
        /// steps; Supply to Farewell start Level 2; Complete stays complete. A state the quest already owns
        /// is only repaired: a moment in progress is dropped and its start becomes the place to continue.
        /// Returns the route sample a session should start at.
        /// </summary>
        public static int Adopt(Journey j)
        {
            if (j == null) return 0;
            if (j.level == 0)
            {
                if (j.chapter == Chapter.Complete) { j.level = 2; j.steps = (1 << StepCount) - 1; j.gates = (1 << GateCount) - 1; return j.checkpoint; }
                if (j.chapter == Chapter.Arrival) Start(j, 1, false);
                else if ((int)j.chapter <= (int)Chapter.Telegram) Start(j, 1, false);
                else Start(j, 2, true);
                return j.checkpoint;
            }
            if (j.moment != 0)
            {
                LeaveMoment(j);
                j.checkpoint = j.anchor;
            }
            return Allowed(j.gates, j.kandil > 0 ? j.checkpoint : j.anchor);
        }
    }
}
