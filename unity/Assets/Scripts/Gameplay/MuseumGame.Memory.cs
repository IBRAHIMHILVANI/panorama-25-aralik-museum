using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The moments in which a hall slips back to the night of 1920 and returns to today.
    /// The look itself lives in <see cref="MuseumAtmosphere.Remember"/>; this part owns the
    /// timing, so story code only says when and where.
    ///
    /// In a session of the approved story the look is not asked for
    /// by scenes at all: it follows the saved state (Journey.moment) through the one comparison in
    /// MomentsTick (MuseumMoments.cs), and nothing else there may call <see cref="Remember"/>.
    /// The old story, the tour, the showcase and the editor's look capture keep using these
    /// members as before.
    /// </summary>
    public sealed partial class MuseumGame
    {
        private const float MemorySlide = 1.8f;     // seconds from today to 1920, and back
        private float memoryNow, memoryGoal;
        private Vector3 memoryHearth;

        /// <summary>True while the hall stands in 1920, or is on its way there.</summary>
        internal bool Remembering => memoryGoal > 0f;

        /// <summary>Slides the hall into 1920 with a lantern at <paramref name="hearth"/>, or back to today.</summary>
        internal void Remember(bool past, Vector3 hearth = default)
        {
            if (past == Remembering) return;
            if (past) memoryHearth = hearth;
            memoryGoal = past ? 1f : 0f;
            MuseumSound.Play(past ? Cue.Chapter : Cue.Close, .8f);
            MuseumSound.Haptic(past ? 2 : 1);
        }

        /// <summary>
        /// Carries the lantern to another place while the hall stays in 1920: a moment that walks,
        /// changes hall or cuts elsewhere. Does nothing in today's light.
        /// </summary>
        internal void MoveHearth(Vector3 hearth)
        {
            if (!Remembering) return;
            memoryHearth = hearth;
            MuseumAtmosphere.Remember(Mathf.SmoothStep(0f, 1f, memoryNow), memoryHearth);
        }

        /// <summary>Drops any memory at once: a session ending must never leave the title screen in 1920.</summary>
        private void MemoryReset()
        {
            memoryNow = memoryGoal = 0f;
            if (MuseumAtmosphere.Memory > 0f) MuseumAtmosphere.Remember(0f, memoryHearth);
        }

        /// <summary>Every frame of a running session, in every mode, after the story's own tick.</summary>
        private void MemoryUpdate()
        {
            // In a session of the approved story both rules below are applied from the saved state by
            // MomentsTick, which is then the only caller of Remember. Everywhere else they are applied here.
            if (!MomentsOwnLook)
            {
                // Halls stay loaded from one session to the next: a tour or an old-story session that
                // follows a 1920 moment must not find its set still standing in the hall.
                MomentsSets(0);
                // The open air has no lantern night of its own yet.
                if (Remembering && currentRoom <= 1) Remember(false);
            }
            if (Mathf.Approximately(memoryNow, memoryGoal)) return;
            memoryNow = Mathf.MoveTowards(memoryNow, memoryGoal, Time.unscaledDeltaTime / MemorySlide);
            MuseumAtmosphere.Remember(Mathf.SmoothStep(0f, 1f, memoryNow), memoryHearth);
        }

        /// <summary>A lantern's place a few steps ahead of the visitor and a little to the left, never inside a wall or a case.</summary>
        private Vector3 LanternAhead()
        {
            Vector3 eye = eyes.transform.position;
            Vector3 ahead = eyes.transform.forward; ahead.y = 0;
            if (ahead.sqrMagnitude < .01f) ahead = transform.forward;
            ahead.Normalize();
            Vector3 aside = Vector3.Cross(Vector3.up, ahead);
            Vector3 hearth = eye + ahead * 2.1f - aside * 1.05f + Vector3.down * .15f;
            if (Physics.Linecast(eye, hearth, out var solid, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                hearth = Vector3.Lerp(eye, solid.point, .7f);
            return hearth;
        }
    }
}
