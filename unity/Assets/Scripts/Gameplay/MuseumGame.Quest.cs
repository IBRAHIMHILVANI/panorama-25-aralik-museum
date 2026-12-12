using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The approved story ("Posta Halil'in Defteri") hangs
    /// off the old game through the hooks declared here. Each hook is called from exactly one
    /// place in the existing files and is implemented by exactly the module, named in its
    /// comment, in the module own file. A hook nobody has implemented yet costs nothing,
    /// and none is called unless <see cref="questOn"/> is set, so the old story plays unchanged
    /// until the build pipeline turns <see cref="Quest.Default"/> on. Two are called in both stories
    /// (GatesApply, HallLoaded), and five are reached in a tour or before any story exists and
    /// must cope with tour == true and story == null: QuestFrame, QuestBackground, QuestSiteLabel,
    /// QuestCard and QuestMenu (with QuestMenuActions).
    /// md, section F.
    /// </summary>
    public sealed partial class MuseumGame
    {
        // Pictures of the approved story, serialized into Memory.unity by the generator
        // (CampaignProps.ConfigureStoryArt): one file per still under Assets/Art/Story/Film.
        [SerializeField] private Texture2D[] filmStills;
        [SerializeField] private Texture2D sealArt;
        [SerializeField] private Texture2D[] boxMarks;

        /// <summary>Editor only: hands the film stills, the seal and the three box marks to the game.</summary>
        public void ConfigureStory(Texture2D[] film, Texture2D seal, Texture2D[] marks) { filmStills = film; sealArt = seal; boxMarks = marks; }

        /// <summary>
        /// The approved story is being played instead of the old one. Set once in Awake, before the
        /// interface is built: Quest.Default, or the launch flag -antep-quest, or ANTEP_QUEST=1, or the
        /// device setting "antep-quest" (a tile in Ayarlar on development builds, for phones).
        /// </summary>
        private bool questOn;
        internal bool QuestOn => questOn;
        private const string QuestSetting = "antep-quest";

        private static bool QuestChosen() =>
            Array.IndexOf(Environment.GetCommandLineArgs(), "-antep-quest") >= 0 || Environment.GetEnvironmentVariable("ANTEP_QUEST") == "1" ||
            PlayerPrefs.GetInt(QuestSetting, Quest.Default ? 1 : 0) != 0;

        /// <summary>True in a story session of the approved story: the five gates are in force.</summary>
        private bool GatesHold => questOn && !tour && story != null && story.level > 0;

        /// <summary>
        /// A route sample the visitor may be placed on: the sample itself, or the stand in front of
        /// the first closed gate it lies in or beyond. Used by StartSession and JumpRoutine, so
        /// "Devam et", "Güvenli noktaya dön", every scripted cut, every restart and every replay
        /// pass through it.
        /// </summary>
        private int GateClamp(int sample) => GatesHold ? Quest.Allowed(story.gates, sample) : sample;

        // GatesApply and HallLoaded run inside a hall load, a session start and a jump. An exception
        // thrown there the module code would leave "busy" or the loading set stuck for good (no
        // Escape, no hall change), so the core calls them through these two.
        private void ApplyGates() { try { GatesApply(); } catch (Exception e) { Debug.LogException(e); } }
        private void AnnounceHall(int room)
        {
            try { HallLoaded(room); } catch (Exception e) { Debug.LogException(e); }
            try { PastLoaded(room); } catch (Exception e) { Debug.LogException(e); }
            try { BoxesLoaded(room); } catch (Exception e) { Debug.LogException(e); }
            // every person of the hall keeps a little room round them (MuseumStory.cs).
            try { PersonalSpace(room); } catch (Exception e) { Debug.LogException(e); }
        }

        /// <summary>
        /// Fills the screen with Halil's seal for a moment: the film's glimpse, moment 4, the finale.
        /// A complete service of the seam; the picture layer itself (ui.Picture) is the hud's.
        /// </summary>
        internal void ShowSeal(float seconds) => ui.Picture(sealArt, seconds);

        // ------------------------------------------------------------------ core loop (MuseumGame.cs)

        /// <summary>QUEST. Awake: the save has been read. Adopt it (Quest.Adopt) if there is one.</summary>
        partial void QuestLoaded();
        /// <summary>QUEST. Begin: a new story object was created just now and is about to be saved.</summary>
        partial void QuestBegan();
        /// <summary>QUEST. Begin, new story or "Devam et": choose the sample the session starts at (0 rides the tram). The gate clamp follows.</summary>
        partial void QuestResume(ref int sample);
        /// <summary>GATES. Set every loaded gate to what the story says: after a hall loads, and before the visitor is placed by a session start or a jump. Open in tour and in the old story.</summary>
        partial void GatesApply();
        /// <summary>KEEPERS. A hall scene finished loading: its people and their kandil are as generated and must be set for the story (MuseumKeeper.Set). Called in both stories and in a tour.</summary>
        partial void HallLoaded(int room);
        /// <summary>MOMENTS. The same event: the hall's MuseumPast sets are as generated (hidden) and must be shown if their moment is running. Called in both stories and in a tour.</summary>
        partial void PastLoaded(int room);
        /// <summary>FINALE. The same event: the hall's boxes are as generated (closed) and the one already opened must be opened again. Called in both stories and in a tour.</summary>
        partial void BoxesLoaded(int room);
        /// <summary>QUEST. Whether a story site (never an exhibit) is offered now. The gate rule has already passed.</summary>
        partial void QuestAvailable(MuseumSite site, ref bool available);
        /// <summary>QUEST. The text on the action button for the chosen site; starts as the site's generated title.</summary>
        partial void QuestSiteLabel(MuseumSite site, ref string label);
        /// <summary>PHOTO. A mode that takes the frame instead of walking. Set taken to skip the walk this frame.</summary>
        partial void QuestFrame(bool free, ref bool taken);
        /// <summary>MOMENTS. The app went to the background: stop every clock; open the pause panel if one was running.</summary>
        partial void QuestBackground();

        // ------------------------------------------------------------------ story presentation (MuseumStory.cs)

        /// <summary>QUEST. A story session has placed the visitor (not a tour): refresh the HUD and the objective. A collapse or an ending that is owed is not started here: LivesTick and FinaleTick own those.</summary>
        partial void QuestSessionStarted(int sample);
        /// <summary>QUEST. The visitor reached the museum door: Journey.Arrive has just succeeded.</summary>
        partial void QuestArrived();
        /// <summary>QUEST. Replaces TickChapter while the player is free: level cards and cards owed after a step.</summary>
        partial void QuestCards(float now);
        /// <summary>QUEST. Replaces the chapter switch of ResolveWaypoint after the arrival. Call SetWaypoint or leave it unset.</summary>
        partial void QuestWaypoint();
        /// <summary>FINALE. How many entries of StoryScript.Closing the chronology shows.</summary>
        partial void QuestClosing(ref int entries);

        // Every frame of a story session of the approved story, in this order. seconds is capped at 0.1.
        // free: no scripted moment, panel, jump, wave, tram ride or opening is in the way.
        /// <summary>GATES. Opens a gate the visitor walks up to with what it needs.</summary>
        partial void GatesTick(float seconds, bool modalOpen, bool free);
        /// <summary>QUEST. Grandfather's lines by route range, sources read by walking up, steps owed.</summary>
        partial void QuestTick(float seconds, bool modalOpen, bool free);
        /// <summary>KEEPERS. Who is present and whose lamp is lit.</summary>
        partial void KeepersTick(float seconds, bool modalOpen, bool free);
        /// <summary>MOMENTS. The 1920 state machine, the memory look, the two clocks.</summary>
        partial void MomentsTick(float seconds, bool modalOpen, bool free);
        /// <summary>FINALE. The one owner of the closing chronology: starts it (ShowFarewell) whenever chapter is Farewell, Notebook is done and the player is free.</summary>
        partial void FinaleTick(float seconds, bool modalOpen, bool free);
        /// <summary>LIVES. The one owner of a collapse that is owed: shows the panel whenever no kandil is left and the player is free.</summary>
        partial void LivesTick(float seconds, bool modalOpen, bool free);

        // ------------------------------------------------------------------ panels (Notebook.cs)

        /// <summary>LIVES. Title screen: the premise sentence and the save line (level, stars). Called before the panel exists; story may be null.</summary>
        partial void QuestMenu(bool saved, ref string text);
        /// <summary>LIVES. Title screen, after its wide buttons: add "Bölüm seç" with ui.Action. story may be null.</summary>
        partial void QuestMenuActions(bool saved);
        /// <summary>LIVES. Pause panel: add "Bölümü yeniden başlat" with ui.Action, only once the film has been watched.</summary>
        partial void QuestPause();
        /// <summary>HUD. Replaces the notebook panel: the found pages, the questions, "Emanetler".</summary>
        partial void QuestNotebook();
        /// <summary>QUEST. The objective line after the arrival; leave null to keep the old one.</summary>
        partial void QuestObjective(ref string text);
        /// <summary>QUEST. Objective pips, and the moment to refresh kandil, lock chip and clock on the HUD.</summary>
        partial void QuestRefresh(ref int done, ref int total);
        /// <summary>QUEST. A story site was chosen. Nothing else opens it.</summary>
        partial void QuestOpenSite(MuseumSite site);
        /// <summary>QUEST. Title and body of an exhibit card (StoryScript.Cards overrides the generated text).</summary>
        partial void QuestCard(MuseumSite site, ref string title, ref string body);
        /// <summary>QUEST. An exhibit card was opened: answer sources, the three-card relight.</summary>
        partial void QuestCardOpened(MuseumSite site, bool first);
        /// <summary>LIVES. Credits text (stars, the fiction and fact line).</summary>
        partial void QuestCredits(ref string body);
        /// <summary>LIVES. Replaces the chapter replay list with level select.</summary>
        partial void QuestLevels();

        // ------------------------------------------------------------------ boards and waves (MuseumPuzzles.cs)

        /// <summary>QUEST. Kicker, title and instruction of a board as the approved story names it (StoryScript.Boards).</summary>
        partial void QuestBoardText(StoryBoard board, int task, ref string kicker, ref string title, ref string brief);
        /// <summary>QUEST. The three note cards of the map board (Halil's route from the film).</summary>
        partial void QuestMapNotes(string[] notes);
        /// <summary>QUEST. A board holds its solution. Set taken when a step accepted it; the board then celebrates.</summary>
        partial void QuestBoardSolved(StoryBoard board, int task, ref bool taken);
        /// <summary>QUEST. What a solved board says on itself, and the banner that follows it.</summary>
        partial void QuestReward(StoryBoard board, int task, ref string said, ref string title, ref string detail);
        /// <summary>QUEST. The reward banner of a board has just been shown: run what the step owes next.</summary>
        partial void QuestRewarded();
        /// <summary>LIVES. A wave was lost: one kandil. Set over when it was the last and the collapse panel is up; otherwise set note to the line the retry sheet adds ("Bir kandil söndü · 2 kandil kaldı").</summary>
        partial void QuestWaveLost(ref bool over, ref string note);
        /// <summary>
        /// MOMENTS. The third wave is won (Journey.chapter is Farewell): call FinishStep(StepId.Waves) at
        /// once, before any yield, then stage clue 3 and moment 4. Called again by ShowWaveReady if the
        /// state is ever met with the step undone.
        /// </summary>
        partial void QuestWavesWon();

        private bool QuestSolved(StoryBoard board, int task)
        {
            bool taken = false;
            QuestBoardSolved(board, task, ref taken);
            return taken;
        }
    }
}
