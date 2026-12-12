using System;
using UnityEngine;

namespace AntepMuseum
{
    // The interface's side of the voice. The hook is
    // four statements in MuseumUI.Story.cs (VoiceLine, VoicePace, MuseumVoice.Stop, VoiceHintChanged) and one in
    // MuseumQuest.cs (ui.VoiceHint); nothing else here is called from outside. A line without a voice changes
    // nothing: the box, the typewriter at TypingSpeed, the hint line and the taps behave exactly as before.
    //
    // Speech box, with a voice: the text is revealed at the pace of the voice (a little ahead of it, and waiting
    // through its pauses); the first tap shows the whole line and lets the voice finish; the next tap moves on
    // and cuts the voice with a short fade. Closing the box, a pause, a jump, the menu or a scene ending cuts it too.
    // VoicePace also keeps keepersTypedAt (MuseumUI.Choices.cs) true: with a voice, a question finishes typing when
    // the voice has said it, not when TypingSpeed would have finished it, and the answers' tap guard follows that.
    //
    // Hint line (the grandfather's lines through the halls): the line is said while its words are shown; the
    // hint stays up until he has said it, and the voice stops as soon as its words are taken back or replaced.
    internal sealed partial class MuseumUI
    {
        private int voiceTicket, voiceHintTicket;

        /// <summary>
        /// Set by the film while one of its clips says the line in the speech box: the line is then
        /// neither spoken from the recorded voices nor given a portrait (the speaker is on the screen, moving).
        /// </summary>
        public bool FilmSpeaks { get; set; }
        private string voiceHintLine;
        private Func<bool> voicePanels;

        /// <summary>HOOK in Dialogue: a line has just been put in the box. It is spoken if it has a voice; any other voice stops.</summary>
        private void VoiceLine(string speaker, string line)
        {
            // the grandfather says this line himself in the film's clip.
            if (FilmSpeaks) { MuseumVoice.Stop(); voiceTicket = 0; return; }
            // The voice ducks the music through the same switch as the panels; it must know when a panel holds it.
            MuseumVoice.PanelDucks = voicePanels ??= () => menuOn;
            voiceTicket = MuseumVoice.Say(speaker, line, game);
        }

        /// <summary>HOOK in TickDialogue, right after the typewriter's own step: while the voice says this line, the text keeps its pace instead.</summary>
        private void VoicePace(float dt)
        {
            if (voiceTicket == 0) return;
            float share = MuseumVoice.Reveal(voiceTicket);
            if (share < 0f)
            {
                voiceTicket = 0;
                // The typewriter types the rest alone from here. The keepers' answers ignore a tap just after the
                // question has finished typing by itself (MuseumUI.Choices.cs, KeepersTap): tell them when that is now.
                keepersTypedAt = Time.unscaledTime + Mathf.Max(0f, lineLength - typed) / TypingSpeed;
                return;
            }
            // Never backwards: a line already shown further (a late clip) stays as it is.
            typed = Mathf.Max(typed - dt * TypingSpeed, share * lineLength);
            // The voice, not TypingSpeed, decides when the line finishes typing by itself: this frame, for the keepers' guard.
            if (typed >= lineLength) keepersTypedAt = Time.unscaledTime;
        }

        /// <summary>
        /// HOOK in MuseumQuest.QuestWhisper, right after its ui.Hint: <paramref name="speaker"/> says the line the
        /// hint line shows. With a voice the hint stays up for the voice's length and a half second more, if that is
        /// longer than <paramref name="seconds"/>; without one nothing changes.
        /// </summary>
        public void VoiceHint(string speaker, string line, float seconds)
        {
            MuseumVoice.PanelDucks = voicePanels ??= () => menuOn;
            voiceHintTicket = MuseumVoice.Say(speaker, line, game);
            voiceHintLine = voiceHintTicket != 0 ? line : null;
            if (voiceHintTicket != 0) Hint(line, Mathf.Max(seconds, MuseumVoice.Length + .5f));
            FaceHintBegin(speaker); // the speaker's face beside the line (MuseumUI.Face.cs)
        }

        /// <summary>
        /// HOOK, first statement of Hint: the hint line is about to show <paramref name="text"/> (null takes it away).
        /// A voice that says the words now on the hint line stops with them; any other voice is let be.
        /// </summary>
        private void VoiceHintChanged(string text)
        {
            if (voiceHintTicket == 0 || string.Equals(text, voiceHintLine, StringComparison.Ordinal)) return;
            MuseumVoice.Stop(voiceHintTicket);
            voiceHintTicket = 0;
            voiceHintLine = null;
        }
    }
}
