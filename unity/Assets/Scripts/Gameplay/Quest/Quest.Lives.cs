namespace AntepMuseum
{
    // Pure kandil, stars and restart rules; MuseumLives.cs shows them.
    // Nothing here reads the scene or the clock: every rule is a function of the Journey alone,
    // so the same code runs in play, in the editor checks and in an offline proof.
    public static partial class Quest
    {
        /// <summary>
        /// Puts one kandil out and records why. Returns true when none is left: the level collapses.
        /// With none left already nothing changes and the answer is still true (the collapse is owed).
        /// In play this is called by MuseumGame.LoseKandil and by nothing else.
        /// </summary>
        public static bool Lose(Journey j, Cause cause)
        {
            if (j == null) return false;
            if (j.kandil <= 0) return true;
            j.kandil--;
            if (j.lost < 99) j.lost++;
            // Three bits per loss, newest lowest, Cause + 1; a value outside the enum is kept as "unknown" (0).
            int mark = (int)cause < 0 || (int)cause > 6 ? 0 : (int)cause + 1;
            j.causes = (j.causes << 3 | mark) & 511;
            return j.kandil == 0;
        }

        /// <summary>Relights one kandil: never from none (a collapsed level stays collapsed) and never above three. True when one was relit.</summary>
        public static bool Relight(Journey j)
        {
            if (j == null || j.kandil <= 0 || j.kandil >= Kandil) return false;
            j.kandil++;
            return true;
        }

        /// <summary>
        /// Records an exhibit card opened in this run. From the third new card on, a new card relights one
        /// kandil, once per run. The oil is kept while all three burn. True only when a kandil was relit.
        /// </summary>
        public static bool CardOpened(Journey j, int number)
        {
            if (j == null || number < 0 || number >= CardCount || (j.levelCards & 1 << number) != 0) return false;
            j.levelCards |= 1 << number;
            int count = 0;
            for (int bits = j.levelCards; bits != 0; bits &= bits - 1) count++;
            if (j.oil || count < 3 || !Relight(j)) return false;
            j.oil = true;
            return true;
        }

        /// <summary>Stars of the run so far: none lost 3, one or two lost 2, more or a continued run 1.</summary>
        public static int Stars(Journey j) => j == null ? 0 : j.capped || j.lost >= 3 ? 1 : j.lost == 0 ? 3 : 2;

        /// <summary>Stores the run's stars as the level's best if they are better. A best result is never lowered.</summary>
        public static void Score(Journey j)
        {
            if (j == null || j.level < 1 || j.level > 2) return;
            if (j.stars == null || j.stars.Length != 2) j.stars = new[] { 0, 0 };
            int stars = Stars(j);
            if (stars > j.stars[j.level - 1]) j.stars[j.level - 1] = stars;
        }

        /// <summary>
        /// The collapse panel's primary choice (StoryScript.ContinueButton): everything earned is kept, two
        /// kandil burn, the run earns one star at most, a 1920 moment in progress is dropped (LeaveMoment)
        /// and the list of causes starts again, so the next collapse names only what led to it.
        /// Returns the sample to land on: the last gate, clamped to what the open gates allow.
        /// </summary>
        public static int Continue(Journey j)
        {
            if (j == null) return 0;
            j.kandil = Kandil - 1; j.capped = true; j.causes = 0;
            LeaveMoment(j);
            return Allowed(j.gates, j.anchor);
        }

        /// <summary>
        /// The other choice (StoryScript.RestartButton): the fixed start of the current level. Level 1
        /// restarts outside the cinema only when the film has been watched in this run; before that it
        /// restarts as the prologue (on the tram it stays on the tram), so a restart can never hand over
        /// the ticket, the route page and the film unseen. Returns the sample to land on.
        /// </summary>
        public static int Restart(Journey j)
        {
            if (j == null) return 0;
            int level = j.level < 1 ? 1 : j.level > 2 ? 2 : j.level;
            Start(j, level, level != 1 || Done(j, StepId.Film));
            return j.checkpoint;
        }

        /// <summary>The cause of one of the last three losses, newest first (index 0), or -1.</summary>
        public static int CauseAt(Journey j, int index) => j == null || index < 0 || index > 2 ? -1 : (j.causes >> 3 * index & 7) - 1;

        /// <summary>
        /// The scratch story of level select: one of the two fixed starts that do not ride the tram
        /// (Level 1 after the film, Level 2). What belongs to the player and not to a run comes along
        /// from the real save, if there is one: results, lasting flags, what was read, the question draw
        /// and the wave-help setting. The real save itself is not touched.
        /// </summary>
        public static Journey LivesScratch(Journey real, int level)
        {
            var j = Journey.New();
            if (real != null)
            {
                j.flags = real.flags; j.seen = real.seen; j.draw = real.draw; j.help = real.help;
                if (real.stars != null && real.stars.Length == 2) j.stars = (int[])real.stars.Clone();
            }
            Start(j, level == 2 ? 2 : 1, true);
            // A visitor who stands in the museum has come past the station board.
            j.seen |= Bit(SourceId.Station);
            return j;
        }

        /// <summary>
        /// A level was won on the scratch story of level select: its result reaches the real save.
        /// The best result only rises, and the level counts as won from now on.
        /// </summary>
        public static void LivesCarry(Journey real, int level, int stars)
        {
            if (real == null || level < 1 || level > 2) return;
            if (real.stars == null || real.stars.Length != 2) real.stars = new[] { 0, 0 };
            if (stars > 3) stars = 3;
            if (stars > real.stars[level - 1]) real.stars[level - 1] = stars;
            Raise(real, level == 1 ? Flag.Level1Won : Flag.Level2Won);
        }
    }
}
