namespace AntepMuseum
{
    // Pure rules of the two three-question doors, and of who stands
    // in a hall with a lit kandil. Nothing here knows Unity; MuseumKeepers.cs stages what these decide.
    public static partial class Quest
    {
        /// <summary>
        /// The three questions a keeper asks in this run. Journey.draw holds them as one bit per question;
        /// 0, or anything that is not exactly three bits for this keeper, means the base set. The set is
        /// fixed when the level starts (Draw) and never changes while the run lasts.
        /// Nuri Hoca asks from 0-6; every other keeper id gives Meryem Abla's set, 7-13.
        /// </summary>
        public static int[] Asked(Journey j, KeeperId keeper)
        {
            int first = keeper == KeeperId.Nuri ? 0 : 7;
            var set = new[] { first, first + 1, first + 2 };
            if (j == null || !Pool) return set;
            int mask = j.draw >> first & 127, count = 0;
            for (int bits = mask; bits != 0; bits &= bits - 1) count++;
            if (count != 3) return set;
            for (int q = 0, slot = 0; q < 7; q++) if ((mask & 1 << q) != 0) set[slot++] = first + q;
            return set;
        }

        /// <summary>
        /// Chooses the questions of the level that is starting; called by Quest.Start and by nothing else.
        /// A first play of the level (its won flag is not set), or the pool switched off, asks the base
        /// set. A replay keeps question 0 at the first door and draws the others from the keeper's seven,
        /// taking a pool question only if a wrong guess at it could be repaired by looking (Readable) and,
        /// where the table says so, only if its source has been seen. A draw that cannot find three such
        /// questions leaves the base set.
        /// </summary>
        public static void Draw(Journey j, int seed)
        {
            if (j == null || j.level < 1) return;
            int first = j.level == 2 ? 7 : 0;
            j.draw &= ~(127 << first);
            if (!Pool || !Is(j, j.level == 1 ? Flag.Level1Won : Flag.Level2Won)) return;
            int mask = j.level == 1 ? 1 : 0, count = mask;
            if (seed < 0) seed = -(seed + 1);
            // 5 and 7 share no divisor: seven picks visit all seven questions once.
            for (int pick = 0; pick < 7 && count < 3; pick++)
            {
                int q = (seed + pick * 5) % 7;
                var question = Questions[first + q];
                if ((mask & 1 << q) != 0 || !Readable(first + q)) continue;
                if (question.NeedsCard && (j.seen & Bit(question.Source)) == 0) continue;
                mask |= 1 << q; count++;
            }
            if (count == 3) j.draw |= mask << first;
        }

        private static bool KeepersAsks(int question) => question >= 0 && question < Questions.Length;

        /// <summary>True when at least one source of the question has a site, so the visitor can go and look after a wrong guess.</summary>
        public static bool Readable(int question)
        {
            if (!KeepersAsks(question)) return false;
            var q = Questions[question];
            return Sources[(int)q.Source].Site != SiteAction.Arrive || q.Other >= 0 && Sources[q.Other].Site != SiteAction.Arrive;
        }

        public static bool Answered(Journey j, int question) => j != null && KeepersAsks(question) && (j.answers & 1 << question) != 0;

        /// <summary>False while a wrong guess keeps the question shut: its source must be seen first.</summary>
        public static bool CanAsk(Journey j, int question) => j != null && KeepersAsks(question) && (j.closed & 1 << question) == 0;

        /// <summary>
        /// Records an answer. Right: the question stays answered for the rest of the run. Wrong: it closes
        /// until one of its sources is seen again (Quest.See); a question whose sources have no site is
        /// never closed, because nothing in the hall could open it again, and neither is one that is
        /// already answered. The kandil a guess costs is taken by the caller through MuseumGame.LoseKandil,
        /// the one place that puts a kandil out in play.
        /// </summary>
        public static void Answer(Journey j, int question, bool right)
        {
            if (j == null || !KeepersAsks(question)) return;
            if (right) { j.answers |= 1 << question; j.closed &= ~(1 << question); }
            else if (!Answered(j, question) && Readable(question)) j.closed |= 1 << question;
        }

        /// <summary>A source was reached or opened: it is remembered and every question it answers opens again.</summary>
        public static void See(Journey j, SourceId source)
        {
            if (j == null) return;
            j.seen |= Bit(source);
            for (int q = 0; q < Questions.Length; q++)
                if (Questions[q].Source == source || Questions[q].Other == (int)source) j.closed &= ~(1 << q);
        }

        /// <summary>True when every question the keeper asks in this run has been answered.</summary>
        public static bool Passed(Journey j, KeeperId keeper)
        {
            if (j == null) return false;
            foreach (int q in Asked(j, keeper)) if (!Answered(j, q)) return false;
            return true;
        }

        /// <summary>
        /// The question a door asks next: the first of the keeper's three that is neither answered nor
        /// shut by a wrong guess, or -1 when nothing can be asked now (all answered, or the rest wait
        /// for their sources to be seen).
        /// </summary>
        public static int KeepersQuestion(Journey j, KeeperId keeper)
        {
            if (j == null) return -1;
            foreach (int q in Asked(j, keeper)) if (!Answered(j, q) && CanAsk(j, q)) return q;
            return -1;
        }

        /// <summary>True when the door has been begun in this run: one of its questions is answered or shut.</summary>
        public static bool KeepersBegun(Journey j, KeeperId keeper)
        {
            if (j == null) return false;
            foreach (int q in Asked(j, keeper)) if (Answered(j, q) || !CanAsk(j, q)) return true;
            return false;
        }

        /// <summary>
        /// Who stands in the halls, one bit per <see cref="KeeperId"/>. The people of the canlandırma
        /// (Keeper.AfterFilm) appear only once the film has been watched; the attendant is always there.
        /// With no story everybody is present: that is what a tour and the old story show.
        /// </summary>
        public static int KeepersPresent(Journey j)
        {
            int all = (1 << Keepers.Length) - 1;
            if (j == null || j.level < 1 || Done(j, StepId.Film)) return all;
            int mask = 0;
            for (int k = 0; k < Keepers.Length; k++) if (!Keepers[k].AfterFilm) mask |= 1 << k;
            return mask;
        }

        /// <summary>
        /// Whose kandil burns, one bit per <see cref="KeeperId"/>: a person who is present and still has
        /// an undone step in the level being played. With no story no flame is lit.
        /// </summary>
        public static int KeepersLit(Journey j)
        {
            // with no kandil left the keepers' lamps are out too (the collapse story specification describes);
            // level triggered, so they burn again after "Son kapıdan sürdür" or a restart.
            if (j == null || j.level < 1 || j.kandil <= 0) return 0;
            int mask = 0;
            for (int i = 0; i < Steps.Length; i++)
            {
                var step = Steps[i];
                if (step.Keeper >= 0 && step.Level == j.level && !Done(j, step.Id)) mask |= 1 << step.Keeper;
            }
            return mask & KeepersPresent(j);
        }

        /// <summary>
        /// True while the person still holds something for the visitor in this story: a row of the step
        /// table with this keeper that is not done, in either level. A person who owes nothing more can
        /// close a talk with their StoryScript.Keepers[k].Nothing line.
        /// </summary>
        public static bool KeepersOwes(Journey j, KeeperId keeper)
        {
            if (j == null) return false;
            for (int i = 0; i < Steps.Length; i++)
                if (Steps[i].Keeper == (int)keeper && !Done(j, (StepId)i)) return true;
            return false;
        }
    }
}
