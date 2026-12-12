namespace AntepMuseum
{
    /// <summary>
    /// Interface hooks of the approved story: each is called
    /// from one place in MuseumUI.cs or MuseumUI.Story.cs and implemented by the module in
    /// its own partial file. An unimplemented hook compiles to nothing.
    /// Layers, back to front, after the seam: scrims, touch, world pins, letterbox, safe-area HUD
    /// (with the quest HUD inside it), notices, viewfinder, picture, dialogue (with the answers
    /// inside it), panels, quest top (the clock and the loss notice), fade, flash.
    /// EVERY hook here runs in every mode: in the old story, in a tour and on the title screen.
    /// Build each piece hidden. Show it only on its own service call (Kandil, Lock, Clock, Loss,
    /// Viewfinder, Picture, DialogueChoices), which only the approved story makes; game.QuestOn is
    /// set before the interface is constructed and may be read in a Build hook.
    /// </summary>
    internal sealed partial class MuseumUI
    {
        /// <summary>HUD. Build the kandil and the lock chip inside the play HUD ("hud"). They hide with it.</summary>
        partial void BuildQuestHud();
        /// <summary>HUD. Build the clock and the loss notice above the panels: both must be seen over a board, a sheet, a card and a two-shot, where the play HUD is hidden.</summary>
        partial void BuildQuestTop();
        /// <summary>HUD. Called at the end of RefreshHud: show or hide the quest pieces.</summary>
        partial void RefreshQuestHud(bool live, bool walking);
        /// <summary>HUD. Every frame, also while the play HUD is hidden.</summary>
        partial void TickQuestHud(float now, float dt);
        /// <summary>HUD. The screen or its safe area changed.</summary>
        partial void LayoutQuestHud();

        /// <summary>PHOTO. Build the viewfinder above the HUD notices.</summary>
        partial void BuildPhoto();
        /// <summary>PHOTO. Build the white flash above the fade.</summary>
        partial void BuildFlash();
        /// <summary>PHOTO. Called at the end of RefreshHud: the viewfinder hides status, action, run and notebook and keeps the look pad.</summary>
        partial void RefreshPhoto(bool live, bool walking);
        partial void TickPhoto(float now, float dt);
        partial void LayoutPhoto();

        /// <summary>HUD. Build the full-screen picture layer under the dialogue (film stills, the seal, the corner label).</summary>
        partial void BuildPicture();
        partial void TickPicture(float now, float dt);
        partial void LayoutPicture();

        /// <summary>KEEPERS. Build the answer area as the last child of dialogueHost.</summary>
        partial void BuildChoices();
        /// <summary>KEEPERS. Remove any answers: a new line, or the dialogue closing.</summary>
        partial void ClearChoices();
        /// <summary>KEEPERS. Set hold while answers are on screen: a tap elsewhere must not advance the line.</summary>
        partial void ChoicesHold(ref bool hold);
    }
}
