using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Marks which historical character stands at a museum site (or in a 1920 scene); serialized
    /// fields are populated by the scene generator.
    /// A keeper is hidden by switching the figure off, never the site: the game's site list is
    /// rebuilt only when a hall loads.
    /// The component holds no story state of its own. A hall comes back as generated every time it
    /// loads, so MuseumGame sets every loaded keeper from the Journey (MuseumKeepers.cs: HallLoaded,
    /// KeepersTick and the watch that also covers a tour).
    /// </summary>
    public sealed class MuseumKeeper : MonoBehaviour
    {
        /// <summary>KeeperId as a number.</summary>
        public int keeper = -1;
        /// <summary>The animated figure; the same object as MuseumSite.guide when there is a site.</summary>
        public GameObject figure;
        /// <summary>
        /// The brass kandil at their feet: lit while they still hold something for the visitor.
        /// The flame is an emissive renderer. The lamp is normally left empty: a Light under a site
        /// object is outside the hall's lighting rig and its phone lamp budget.
        /// </summary>
        public Light lamp;
        public Renderer flame;
        /// <summary>
        /// The name plate: a blank brass plate whose forward axis points at the reader. Its words are
        /// written when the hall loads (StoryScript.Keepers[keeper].Plate), never baked by the generator.
        /// </summary>
        public GameObject plate;
        public Vector2 plateSize = new Vector2(.32f, .09f);

        /// <summary>What Set was last told: the figure and its plate are shown.</summary>
        public bool Present { get; private set; } = true;
        /// <summary>What Set was last told: the flame burns (only ever while present).</summary>
        public bool Lit { get; private set; }

        private void Awake()
        {
            if (plate && keeper >= 0 && keeper < StoryScript.Keepers.Length) MuseumPlate.Write(plate.transform, StoryScript.Keepers[keeper].Plate, plateSize);
        }

        /// <summary>
        /// Shows or hides the figure and its name plate, and lights or puts out the kandil. Every field
        /// may be empty. The object this component sits on (the site) is never switched off, whatever
        /// the generator put in <see cref="figure"/> or <see cref="plate"/>.
        /// </summary>
        public void Set(bool present, bool lit)
        {
            lit &= present;
            Present = present; Lit = lit;
            Show(figure, present);
            Show(plate, present);
            if (lamp && lamp.enabled != lit) lamp.enabled = lit;
            if (flame && flame.enabled != lit) flame.enabled = lit;
        }

        private void Show(GameObject part, bool on)
        {
            // Never the site itself, and nothing the site stands inside: a hidden site would drop out of the game's list.
            if (!part || part == gameObject || transform.IsChildOf(part.transform)) return;
            if (part.activeSelf != on) part.SetActive(on);
        }
    }
}
