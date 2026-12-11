using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// One of the closed boxes in the stone room. fields
    /// frozen by the seam because the generator fills them. The object also carries a MuseumSite
    /// of kind Spot with the same number.
    ///
    /// A box knows nothing of the story. The game tells it what is true (<see cref="Set"/>) when a
    /// hall loads and while a story session runs, and lifts the lid in view once (<see cref="Open"/>).
    /// Every field may be empty: a box without a lid has nothing to move.
    /// </summary>
    public sealed class MuseumBox : MonoBehaviour
    {
        /// <summary>SpotId as a number: BoxLeft, BoxSeal or BoxRight.</summary>
        public int spot = -1;
        public Transform lid;
        /// <summary>The mark on the lid.</summary>
        public Renderer mark;

        private const float Swing = 70f;        // degrees the lid turns back on its hinge, about its own x axis
        private const float Seconds = .6f;

        private Quaternion shut = Quaternion.identity;
        private bool learnt, open;
        private float lifted;                   // 0 shut … 1 open

        /// <summary>True once the lid is up or on its way up.</summary>
        public bool IsOpen => open;

        private Light glow;

        /// <summary>
        /// A faint warm light over the lid, so the box the visitor has come to know can be told from the others
        /// across the room. One small light without shadows, made the first time it is asked for; does nothing
        /// when it already is as asked.
        /// </summary>
        public void Glow(bool on)
        {
            if (!glow)
            {
                if (!on) return;
                var lamp = new GameObject("Glow");
                lamp.transform.SetParent(transform, false);
                Vector3 over = lid ? lid.position : transform.position;
                lamp.transform.position = over + Vector3.up * .35f;
                glow = lamp.AddComponent<Light>();
                glow.type = LightType.Point;
                glow.color = new Color(1f, .78f, .46f);
                glow.intensity = 1.4f;
                glow.range = 1.5f;
                glow.shadows = LightShadows.None;
            }
            if (glow.enabled != on) glow.enabled = on;
        }

        // The component only needs its frame clock while the lid moves.
        private void Awake()
        {
            Learn();
            enabled = false;
        }

        /// <summary>The pose the generator saved is the shut one.</summary>
        private void Learn()
        {
            if (learnt) return;
            learnt = true;
            if (lid) shut = lid.localRotation;
        }

        /// <summary>Lifts the lid in view. With reduced motion, or on an object that is switched off, it is simply open.</summary>
        public void Open()
        {
            Learn();
            open = true;
            bool still = !lid || !gameObject.activeInHierarchy || PlayerPrefs.GetInt("antep-reduce-motion", 0) != 0;
            if (still) lifted = 1f;
            Pose();
            enabled = lifted < 1f;
        }

        /// <summary>Puts the box at once in the state the story says: open, or shut as generated. Does nothing when it already is.</summary>
        public void Set(bool opened)
        {
            Learn();
            if (opened == open) return;
            open = opened;
            lifted = opened ? 1f : 0f;
            Pose();
            enabled = false;
        }

        private void Update()
        {
            float goal = open ? 1f : 0f;
            lifted = Mathf.MoveTowards(lifted, goal, Mathf.Min(Time.unscaledDeltaTime, .1f) / Seconds);
            Pose();
            if (Mathf.Approximately(lifted, goal)) enabled = false;
        }

        private void Pose()
        {
            if (!lid) return;
            float eased = lifted * lifted * (3f - 2f * lifted);
            lid.localRotation = shut * Quaternion.Euler(-Swing * eased, 0f, 0f);
        }
    }
}
