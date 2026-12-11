using UnityEngine;

namespace AntepMuseum
{
    // The notebook of the approved story: one sheet with four pages chosen
    // by a row of tabs: the route page, the keepers' questions with their hints, what was read
    // ("Gördüklerim") and what is carried ("Emanetler"). The pages are drawn by StoryViews.Book;
    // this file opens the sheet and hands it the story.
    // Also here: the three facts about the session that the interface's quest pieces ask the game for.
    public sealed partial class MuseumGame
    {
        /// <summary>
        /// True while a story session of the approved story is running. The kandil, the lock chip, the
        /// clock, the loss notice and the wave label may be on screen only then: never in the old story,
        /// in a tour or on the title screen.
        /// </summary>
        internal bool HudStory => questOn && running && !tour && story != null;

        /// <summary>True while a scripted scene is running: the only time a picture may stay up without a time limit.</summary>
        internal bool HudStaged => momentActive;

        /// <summary>
        /// True while a session start, or a jump that no scripted scene asked for, is placing the visitor: no
        /// picture of an earlier scene may be carried across it. A scene that cuts (moment 4) keeps its picture.
        /// </summary>
        internal bool HudPlacing => busy && !momentActive;

        // The page the visitor turned to last, for the story and level it was chosen in; -1: none yet.
        private int hudNotebookPage = -1, hudNotebookLevel;
        private Journey hudNotebookStory;

        partial void QuestNotebook()
        {
            if (story == null) return;
            MuseumSound.Play(Cue.Page);
            int level = story.level == 2 ? 1 : 0;
            var card = StoryScript.Levels[level];
            // No title and no body text: the kicker names the level, and the whole page belongs to the notebook.
            // The close callback gives the sheet its close button; Escape closes it either way.
            ui.Panel(card.Kicker + "  ·  " + StoryScript.LevelNames[level], null, null, null, ui.Dismiss);
            // As tall as the sheet allows with its one row of controls at full height.
            float room = Mathf.Min(ui.Root.rect.height - 20f, 500f);
            var stage = ui.Stage(Mathf.Clamp(room - 164f, 232f, 336f));
            StoryViews.Book(stage, story, Objective(), Cards.Count, HudNotebookStart(), SeeSource, page => hudNotebookPage = page);
            ui.Control(StoryScript.NotebookBack, ui.Close, 0, true);
        }

        /// <summary>
        /// The page the notebook opens on: the one turned to last in this story and level, or else the
        /// one the moment calls for: the questions while a door is still shut, the route while the map
        /// is the task in hand, otherwise what is carried.
        /// </summary>
        private int HudNotebookStart()
        {
            if (hudNotebookStory != story || hudNotebookLevel != story.level)
            {
                hudNotebookStory = story; hudNotebookLevel = story.level;
                hudNotebookPage = -1;
            }
            if (hudNotebookPage >= 0) return hudNotebookPage;
            var keeper = story.level == 2 ? KeeperId.Meryem : KeeperId.Nuri;
            if (Quest.Done(story, StepId.Film) && !Quest.Passed(story, keeper)) return StoryViews.BookQuestions;
            return Quest.Next(story) == (int)StepId.ZelihaMap ? StoryViews.BookRoute : StoryViews.BookKept;
        }
    }
}
