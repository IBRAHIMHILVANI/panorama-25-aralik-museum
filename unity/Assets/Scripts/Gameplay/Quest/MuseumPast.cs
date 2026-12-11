using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Root of the things that exist only inside one 1920 moment (young Halil, the tin box, the
    /// hand lantern), and the place of that moment's lantern.     /// (behaviour); fields frozen by the seam because the generator fills them. Serialized inactive
    /// children: nothing of 1920 may show in today's hall or in its reflection capture.
    ///
    /// The object keeps no state of its own. A hall that loads comes back as generated, so the
    /// set hides itself in Awake (it may fail hidden, never shown) and the game then shows it if
    /// the saved story says its moment is running (MuseumGame.PastLoaded, MomentsTick).
    /// </summary>
    public sealed class MuseumPast : MonoBehaviour
    {
        /// <summary>The moment, 1 to 4.</summary>
        public int moment;
        /// <summary>Where the memory lantern stands in this moment.</summary>
        public Transform hearth;
        /// <summary>Everything to show while the moment runs. Empty for moments 1 to 3, which need only the lantern.</summary>
        public GameObject set;
        /// <summary>
        /// Where the camera stands for the moment's scripted shot, looking along its forward axis (moment 4:
        /// close on the hands, the tin box and the seal, with no alcove in the frame). Empty: no shot.
        /// </summary>
        public Transform shot;

        /// <summary>True while the set is shown.</summary>
        public bool Shown => set && set.activeSelf;

        // A set that is its own root cannot hide itself here: Awake would then undo the call that woke it.
        private void Awake() { if (set != gameObject) Set(false); }

        /// <summary>Shows or hides the set. Every field may be empty; calling it every frame costs nothing.</summary>
        public void Set(bool on)
        {
            if (set && set.activeSelf != on) set.SetActive(on);
        }
    }
}
