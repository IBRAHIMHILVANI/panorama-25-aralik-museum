using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The seam between the core loop (MuseumGame.cs: session, rooms, movement) and
    /// story presentation (MuseumStory.cs). The core calls these at fixed moments;
    /// presentation implements whichever it needs. An unimplemented hook costs nothing.
    /// </summary>
    public sealed partial class MuseumGame
    {
        /// <summary>
        /// Set while a scripted moment plays (chapter card, dialogue framing, travel cut).
        /// The motor must ignore stick, look, sprint, camera-toggle and interact input while true.
        /// </summary>
        private bool controlLocked;

        /// <summary>End of Awake, after the interface and save data exist.</summary>
        partial void StoryAwake();

        /// <summary>A story or tour session has just placed the visitor at <paramref name="sample"/>.</summary>
        partial void StorySessionStarted(bool isTour, int sample);

        /// <summary>The visitor crossed into another hall (0 station … 8 cinema).</summary>
        partial void StoryRoomEntered(int room);

        /// <summary>The tram doors opened and the visitor received control on the platform.</summary>
        partial void StoryArrivalFinished();

        /// <summary>Every frame while a session runs, including while a panel is open.</summary>
        partial void StoryTick(float seconds, bool modalOpen);
    }
}
