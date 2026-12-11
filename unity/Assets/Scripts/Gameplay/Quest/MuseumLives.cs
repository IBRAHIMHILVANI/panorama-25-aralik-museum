using System.Text;
using UnityEngine;

namespace AntepMuseum
{
    // Kandil, the collapse, both restarts, stars, level results, the
    // title-screen and credits lines, level select. The arithmetic is in Quest.Lives.cs; this file
    // only shows it and moves the visitor.
    //
    // Three things here are owed to the player and are therefore decided from the Journey on every
    // tick, never from an event that a pause, a jump or a kill could swallow: the collapse panel
    // (LivesTick), the result sheet's way out in unattended playback, and the relight notice.
    public sealed partial class MuseumGame
    {
        private const float LivesResultSeconds = 3f;     // unattended playback closes a level result after this long
        private const float LivesDemoPatience = 12f;     // ... and continues from the last gate when nothing has answered a collapse for this long
        private const int LivesMaxStars = 3;

        private RectTransform livesResult;      // the page of the level result while it is the open panel
        private float livesResultShown;         // seconds that result has been up
        private float livesRelit = -1f;         // when a relight was announced over an exhibit card; said again on the next tick
        private float livesOwed;                // seconds a collapse has been owed (counted in unattended playback only)

        /// <summary>A running story session of the approved story that the quest has adopted.</summary>
        private bool LivesSession => questOn && running && !tour && story != null && story.level >= 1;

        // ------------------------------------------------------------------ kandil

        /// <summary>
        /// Puts one kandil out: rule, save, HUD and the loss notice. Returns true when it was the last:
        /// the collapse panel is then up and the caller must open nothing after it.
        /// The only caller of Quest.Lose in play.
        /// </summary>
        internal bool LoseKandil(Cause cause)
        {
            if (!LivesSession) return false;
            // None is left to put out: the collapse is owed already and nothing new is announced.
            if (story.kandil <= 0) { ShowCollapse(); return true; }
            bool over = Quest.Lose(story, cause);
            Save();
            RefreshObjective();
            // The loss notice is the interface's: it must be seen over a board, a sheet and a two-shot.
            ui.Loss(LivesCause((int)cause));
            if (!over) return false;
            MuseumSound.Play(Cue.Fail);
            MuseumSound.Haptic(2);
            ShowCollapse();
            return true;
        }

        /// <summary>A kandil was relit by the rules (a gate, the third new card): show it.</summary>
        internal void RelightKandil()
        {
            if (!LivesSession) return;
            RefreshObjective();
            ui.Hint(StoryScript.KandilLit, 3.5f);
            // An exhibit card writes its own count into the same line right after this call returns
            // (ShowExhibit). The relight is the news, so LivesTick says it once more.
            if (ui.Modal) livesRelit = Time.unscaledTime;
        }

        private static string LivesCause(int cause) => cause >= 0 && cause < StoryScript.Causes.Length ? StoryScript.Causes[cause] : null;

        // ------------------------------------------------------------------ the collapse

        /// <summary>
        /// The level-lost panel: what cost each kandil, and three ways on. Its close callback is the
        /// primary button, so Escape, the close button and Android's back all continue from the last
        /// gate and none can leave the player in a hall where nothing answers.
        /// </summary>
        internal void ShowCollapse()
        {
            // Only a collapse that has happened: with a kandil still burning, StoryScript.ContinueButton would cap a run that never fell.
            if (!LivesSession || story.kandil > 0) return;
            InterruptStory();
            var text = new StringBuilder(StoryScript.CollapseBody);
            int listed = 0;
            // Oldest first: the first, second and third kandil of this stretch.
            for (int i = 2; i >= 0; i--)
            {
                string cause = LivesCause(Quest.CauseAt(story, i));
                if (cause == null) continue;
                text.Append(listed == 0 ? "\n\n" : "\n").Append(++listed).Append("  \u00b7  ").Append(cause);
            }
            ui.Panel(StoryScript.CollapseTitle, StoryScript.LevelNames[story.level == 2 ? 1 : 0], text.ToString(), null, ContinueFromGate);
            ui.Action(StoryScript.ContinueButton, ContinueFromGate, true);
            ui.Action(StoryScript.RestartButton, RestartLevel);
            ui.Action(StoryScript.MenuButton, LivesToMenu);
        }

        /// <summary>
        /// Leaves for the title screen as the pause panel does. With no kandil the save continues at the last
        /// gate, where the panel comes back. Not while a jump is landing: it would finish under the menu and
        /// save its landing into whichever story the menu has put back.
        /// </summary>
        private void LivesToMenu()
        {
            if (busy) return;
            Save();
            ShowMenu();
        }

        /// <summary>
        /// The one owner of a collapse that is owed. Level triggered: whenever no kandil is left and
        /// the player is free (the panel was dismissed by a jump or a pause, the game was left from
        /// it or killed under it and continued), the collapse panel is shown again.
        /// </summary>
        partial void LivesTick(float seconds, bool modalOpen, bool free)
        {
            if (livesRelit >= 0f)
            {
                if (Time.unscaledTime - livesRelit < 1f) ui.Hint(StoryScript.KandilLit, 3.5f);
                livesRelit = -1f;
            }

            // The level result waits for a tap; unattended playback closes it by itself.
            if (livesResult)
            {
                if (ui.Page != livesResult) livesResult = null;
                else if (demo && (livesResultShown += seconds) >= LivesResultSeconds) { livesResult = null; ui.Close(); }
            }

            bool owed = story.level >= 1 && story.kandil <= 0 && story.chapter != Chapter.Complete;
            if (!owed) { livesOwed = 0f; return; }
            // "free" was measured before the other ticks of this frame ran; one of them may just have opened the panel.
            if (free && !ui.Modal && !momentActive && !busy) ShowCollapse();
            // Unattended playback answers the panel itself (ContinueFromGate, RestartLevel). Should it ever
            // meet a collapse it did not plan, it goes on from the last gate instead of waiting for a tap.
            if (!demo) return;
            livesOwed += seconds;
            if (livesOwed >= LivesDemoPatience && !busy) { livesOwed = 0f; ContinueFromGate(); }
        }

        // ------------------------------------------------------------------ the two restarts

        /// <summary>The primary button of the collapse panel: the last opened gate or the start of the moment, two kandil, one star at most.</summary>
        internal void ContinueFromGate()
        {
            // Only from a collapse: a stray call (a stale callback, a script) must not cap a run that still has light.
            if (!LivesSession || busy || story.kandil > 0) return;
            LivesLeave();
            Jump(Quest.Continue(story));
        }

        /// <summary>The second button, and the pause panel's entry: the fixed start of the level, three kandil, the only way to three stars.</summary>
        internal void RestartLevel()
        {
            // Before the museum door there is no level to restart yet: the ride and the walk up are not a checkpoint.
            if (!LivesSession || busy || story.chapter == Chapter.Arrival) return;
            LivesLeave();
            LivesForgetBoards();
            Jump(Quest.Restart(story));
        }

        /// <summary>
        /// A level starts again on the same Journey object, and that object is what the boards key their
        /// memory to: a route, a code or valves left half done, the hint counters and a reward that was
        /// still waiting all belong to the run that ends here.
        /// </summary>
        private void LivesForgetBoards()
        {
            keptFor = null;         // the next board to open forgets what was kept (Recall)
            boardReward = null;
            path.Clear(); telegram.Clear(); delivery.Clear();
            System.Array.Clear(valves, 0, valves.Length);
            mistakes = 0; result = "";
            // The news of a wave won in the run that ends here would head the first briefing of the new one.
            waveNews = "";
        }

        /// <summary>
        /// What both restarts leave behind before the visitor is placed elsewhere: the panel, a scene in
        /// progress, a wave in progress and its sound. The jump that follows clamps the landing to the
        /// gates, re-applies them behind ink and saves. The 1920 look follows the state (MomentsTick).
        /// </summary>
        private void LivesLeave()
        {
            AbandonStory();
            ui.Dismiss();
            if (wave != null) MuseumSound.Panorama(false, 0f);
            wave = null;
            ui.Wave(false);
            ui.Hint(null);
            livesOwed = 0f;
        }

        // ------------------------------------------------------------------ level result

        /// <summary>
        /// A level has just been won; the rules have already scored it and WonStars holds this run's
        /// stars. After Level 2 nothing is started here: the closing chronology is FinaleTick's, and it
        /// begins as soon as the result has been closed and the player is free.
        /// </summary>
        internal void LevelWon(int level)
        {
            if (!questOn || tour || story == null || level < 1 || level > 2) return;
            // The run that was won. The rules have reset the run after Level 1, so its stars are read from
            // WonStars; only if nothing set that does the best result the rules have just stored stand in.
            int stars = Mathf.Clamp(WonStars, 0, LivesMaxStars);
            if (stars == 0 && story.stars != null && story.stars.Length == 2) stars = Mathf.Clamp(story.stars[level - 1], 0, LivesMaxStars);

            // A level played from level select runs on a scratch story, which is never saved:
            // its result is carried to the real save first. on a device with no save yet
            // (a jury opening "Bölüm seç" first) the result needs a save to live in, as LevelsBody promises: a new
            // story at its start is made for it, and the menu then shows it with its stars.
            if (replaying && suspendedStory == null && !demo)
            {
                suspendedStory = Journey.New();
                Quest.Adopt(suspendedStory);
            }
            if (replaying && suspendedStory != null)
            {
                Quest.LivesCarry(suspendedStory, level, stars);
                if (!demo && !journal.Write(suspendedStory)) Debug.LogWarning("The level result could not be written to the saved story.");
            }
            Save();
            if (!running || tour || level + 1 >= StoryScript.Levels.Length) return;

            var card = StoryScript.Levels[level + 1];
            string note = stars < StoryScript.StarNotes.Length ? StoryScript.StarNotes[stars] : null;
            string body = string.IsNullOrEmpty(note) ? card.Line : string.IsNullOrEmpty(card.Line) ? note : card.Line + "\n\n" + note;
            ui.Panel(card.Kicker, card.Title, body, null, ui.Dismiss);
            StoryViews.Stars(ui.Stage(64f), stars);
            ui.Action(StoryScript.ResultButton, ui.Close, true);
            livesResult = ui.Page;
            livesResultShown = 0f;
        }

        // ------------------------------------------------------------------ hooks

        partial void QuestWaveLost(ref bool over, ref string note)
        {
            over = LoseKandil(Cause.Wave);
            if (!over && LivesSession) note = string.Format(StoryScript.WaveLostNote, story.kandil);
        }

        /// <summary>
        /// integration step (session 3). The pause panel's "Ana menü" while a wave is running: the wave is lost, as if it had
        /// been played out (story.RetryWave, one kandil), before the save is written. Without this a wave about to be lost
        /// could be cancelled for free through "Ana menü" and "Devam et" (the brief: timed risks cannot be dodged).
        /// Unattended playback and the old story are untouched.
        /// </summary>
        internal void LivesLeaveWave()
        {
            if (!LivesSession || demo || wave == null || story.kandil <= 0) return;
            MuseumSound.Panorama(false, 0f);
            wave = null;
            ui.Wave(false);
            story.RetryWave();
            LoseKandil(Cause.Wave);
        }

        /// <summary>
        /// The pause panel offers a level restart only once the film has been watched: before it there
        /// is nothing to restart to. Not with a collapse owed (its panel has the button), and not once the
        /// notebook is found: Level 2 is won, the closing chronology is owed (FinaleTick) or over, and a
        /// restart there would throw the ending away. A won level is played again through level select.
        /// </summary>
        partial void QuestPause()
        {
            if (story.level >= 1 && story.kandil > 0 && Quest.Done(story, StepId.Film) && !Quest.Done(story, StepId.Notebook))
                ui.Action(StoryScript.RestartPause, RestartLevel);
        }

        /// <summary>Title screen (called before its panel exists; there may be no story): the premise, and for a save its level and both best results.</summary>
        partial void QuestMenu(bool saved, ref string text)
        {
            text = StoryScript.MenuPitch;
            string line = saved ? LivesLine(story) : null;
            if (line != null) text += "\n" + line;
        }

        /// <summary>Title screen, after its wide buttons (there may be no story): level select.</summary>
        partial void QuestMenuActions(bool saved) => ui.Action(StoryScript.LevelsButton, ShowChapters);

        partial void QuestCredits(ref string body)
        {
            // integration step (seam requests of text and lives): what was done, the fiction and fact line, the results,
            // and the old credits' project line.
            // the fiction-and-fact line first, so it is read without a scroll on a phone.
            body = StoryScript.CreditsLine + "\n\n" + StoryScript.TextCreditsSummary;
            string line = LivesLine(story);
            if (line != null) body += "\n" + line;
            body += "\n" + StoryScript.CreditsProject;
        }

        /// <summary>
        /// The level a save stands in and the best result of both levels, as digits only
        /// (StoryScript.MenuResults: the name, then "1. Bölüm 2/3", then "2. Bölüm 0/3"): no glyph a font could lack.
        /// Null for a state the quest has not adopted.
        /// </summary>
        private static string LivesLine(Journey j)
        {
            if (j == null || j.level < 1 || j.level > StoryScript.LevelNames.Length) return null;
            int first = 0, second = 0;
            if (j.stars != null && j.stars.Length == 2) { first = j.stars[0]; second = j.stars[1]; }
            return string.Format(StoryScript.MenuResults, StoryScript.LevelNames[j.level - 1], first, second);
        }

        // ------------------------------------------------------------------ level select

        /// <summary>The save that level select reads from and reports to: never the scratch story it plays on.</summary>
        private Journey LivesReal => replaying ? suspendedStory : story;

        /// <summary>The second level is offered in the jury build, or once the first has been won on this device's save.</summary>
        private bool LivesSecondOpen => Quest.LevelsOpen || Quest.Is(LivesReal, Flag.Level1Won);

        /// <summary>
        /// Level select, from the title screen and from the credits: the two fixed starts that do not
        /// ride the tram (Level 1 after the film, Level 2).
        /// </summary>
        partial void QuestLevels()
        {
            ui.Panel(StoryScript.LevelsKicker, StoryScript.LevelsTitle, StoryScript.LevelsBody, null, ShowMenu);
            ui.SetChoices(LivesSecondOpen ? StoryScript.LevelStarts : new[] { StoryScript.LevelStarts[0] }, LivesStartLevel);
        }

        /// <summary>
        /// Starts a level on a scratch story in the pattern of the old chapter replay: the real save is
        /// parked, nothing is written while the scratch story is played (Save does nothing then), and
        /// the menu puts the real save back. A level won there reaches the real save through LevelWon.
        /// </summary>
        private void LivesStartLevel(int choice)
        {
            if (busy || choice < 0 || choice > 1 || choice == 1 && !LivesSecondOpen) return;
            Launch(() =>
            {
                if (!replaying) suspendedStory = story;
                replaying = true;
                story = Quest.LivesScratch(suspendedStory, choice == 1 ? 2 : 1);
                // Nothing of the session before (a half-done board, a waiting reward, the news of a won wave) belongs to this run.
                LivesForgetBoards();
                // A session of the approved story: without these the gates would not hold.
                tour = false; guiding = false; guidePaused = false; wave = null;
                StartCoroutine(StartSession(story.checkpoint));
            });
        }
    }
}
