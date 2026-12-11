using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// One rope gate in a hall scene. the fields are frozen
    /// by the seam because the generator fills them. The blocker is serialized DISABLED, so the
    /// editor's passage check never meets it; at run time the gate shuts itself when its hall
    /// loads and MuseumGame.GatesApply opens it in the same step if the story says so.
    /// The plaque is a blank brass plate in the scene; its words are written when the hall loads
    /// (StoryScript.Gates[gate].Plaque through MuseumPlate), never baked by the generator.
    ///
    /// Whether a gate is open is decided by the Journey alone (MuseumGame.GatesApply); this object
    /// only shows it and is rebuilt from nothing every time its hall loads. Every field may be
    /// empty: a gate with nothing but a blocker works.
    ///
    /// The collider follows <see cref="Set"/> at once, always. What can take a moment is only the
    /// look: when a gate opens in front of the visitor its lamp turns from red to brass and the
    /// rope sinks out of sight before it is hidden. That is shown only for an opening that happens
    /// while the hall has been standing for a while; a hall that loads with its gate already open
    /// shows it open from its first frame.
    ///
    /// It runs after the hall's lighting rig (execution order 0), which rewrites the property blocks
    /// of glowing surfaces during a 1920 moment and clears them when it ends: the lamp's colours are
    /// written last in a frame.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public sealed class MuseumGate : MonoBehaviour
    {
        /// <summary>GateId as a number.</summary>
        public int gate = -1;
        /// <summary>The one collider that closes the opening, jamb to jamb. Posts, rope and plaque have none.</summary>
        public Collider blocker;
        /// <summary>Shown while shut, hidden when open.</summary>
        public GameObject rope;
        /// <summary>The plaque's lamp: red while shut, brass when open.</summary>
        public Renderer lamp;
        /// <summary>The blank brass plate: forward points at the reader. Its size in metres is the lettered area.</summary>
        public Transform plaque;
        public Vector2 plaqueSize = new Vector2(.42f, .14f);
        public bool IsOpen { get; private set; }

        /// <summary>
        /// True when the blocker really stops a body now: there is one, it is switched on, it is solid
        /// and its object is live. A shut gate for which this is false closes nothing.
        /// </summary>
        public bool Holds => blocker && blocker.enabled && !blocker.isTrigger && blocker.gameObject.activeInHierarchy;

        /// <summary>The hall has been standing for a while: an opening now happens in play, not as part of the load.</summary>
        private bool Settled => woke && Time.unscaledTime > born + Settling && Time.frameCount >= bornFrame + SettlingFrames;

        /// <summary>MuseumGame.GatesApply has already reported what is wrong with this gate; it says so once per hall load.</summary>
        internal bool Reported;

        private const float Settling = .5f;         // an opening this soon after the hall loaded is the hall coming back open: nothing is shown
        private const int SettlingFrames = 3;       // nor in the frames right after it, however long the load made them
        private const float DropSeconds = .7f;      // the rope's way down
        private const float RopeHeight = 1.1f;      // how far it sinks when its own height cannot be measured
        private const float LampGlow = 2.2f;        // emission against the base colour, as the generator's lamp glass
        private const float NightGlow = .35f;       // what a glowing surface keeps in a 1920 moment (MuseumLighting.PastGlow,)
        private const string CalmSetting = "antep-reduce-motion";

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColor = Shader.PropertyToID("_Color");
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static MaterialPropertyBlock paint;

        private bool woke;              // Awake has run: the object is live and may show an opening
        private float born;             // when it did, in unscaled time
        private int bornFrame;          // and in frames: the frame that brings a hall in can last longer than half a second
        private float staged = -1f;     // seconds an opening has been on show; negative: nothing is being shown
        private float lead;             // seconds the rope stays up first, when an opening is shown again
        private float shown;            // the look: 0 shut, 1 open, in between the rope is on its way down
        private bool stale;             // the object was switched off in the middle of a show: the look is put right when it is back
        private Vector3 ropeRest;       // the rope's own place, taken before it is ever moved
        private bool ropeKnown;
        private float ropeDepth = RopeHeight;
        private float paintedNight = -1f;

        private void Awake()
        {
            woke = true;
            born = Time.unscaledTime;
            bornFrame = Time.frameCount;
            // A trigger stops nobody, and a rope may fail closed but never open.
            if (blocker && blocker.isTrigger)
            {
                Debug.LogError("MuseumGate: the blocker of " + name + " was a trigger and has been made solid.", this);
                blocker.isTrigger = false;
            }
            Set(false);
            MeasureRope();
            if (plaque && gate >= 0 && gate < StoryScript.Gates.Length) MuseumPlate.Write(plaque, StoryScript.Gates[gate].Plaque, plaqueSize);
        }

        /// <summary>
        /// Opens or shuts the gate. The blocker changes at once, whatever else is going on. The rope and
        /// the lamp follow at once too, except when a shut gate opens more than half a second after its
        /// hall loaded: then the opening is shown (lamp to brass, the rope sinks and is hidden).
        /// </summary>
        public void Set(bool open)
        {
            bool opening = open && !IsOpen;
            IsOpen = open;
            // The collider comes first: nothing below may delay it or undo it.
            if (blocker) blocker.enabled = !open;
            if (!open)
            {
                staged = -1f;
                Pose(0f);
                return;
            }
            // Told again that it is open while its opening is on show: let the rope finish.
            if (!opening && staged >= 0f) return;
            if (opening && Settled && isActiveAndEnabled && (rope || lamp) && PlayerPrefs.GetInt(CalmSetting, 0) == 0)
            {
                lead = 0f;
                staged = 0f;
                Pose(0f);
                return;
            }
            staged = -1f;
            Pose(1f);
        }

        /// <summary>
        /// Shows an open gate opening once more: the rope stands for <paramref name="wait"/> seconds with
        /// the lamp red, then falls as it did. For a camera that arrives after the fact
        /// (MuseumGame.GateGlance). Only the look: the blocker is not touched and the gate stays open
        /// throughout. Does nothing on a shut gate.
        /// </summary>
        internal void ShowOpening(float wait)
        {
            if (!IsOpen || !woke || !isActiveAndEnabled) return;
            lead = Mathf.Max(0f, wait);
            staged = 0f;
            Pose(0f);
        }

        /// <summary>Ends an opening that is on show: the gate looks the way it is, now.</summary>
        internal void Settle()
        {
            if (staged < 0f) return;
            staged = -1f;
            Pose(IsOpen ? 1f : 0f);
        }

        private void LateUpdate()
        {
            if (stale)
            {
                stale = false;
                Pose(IsOpen ? 1f : 0f);
            }
            if (staged >= 0f)
            {
                staged += Time.unscaledDeltaTime;
                float fall = Mathf.Clamp01((staged - lead) / DropSeconds);
                if (fall >= 1f) staged = -1f;
                Pose(fall);
                return;
            }
            // A 1920 moment darkens every glowing surface, and the hall's rig clears the property blocks
            // of those it knows when the moment ends: the lamp is painted again whenever either happens.
            if (lamp && (!Mathf.Approximately(paintedNight, MuseumLighting.Memory) || !lamp.HasPropertyBlock())) Paint();
        }

        private void OnDisable()
        {
            // No child may be switched from inside this callback; the look is put right by the next LateUpdate.
            if (staged < 0f) return;
            staged = -1f;
            stale = true;
        }

        /// <summary>The look at one point of an opening: 0 shut, 1 open, in between the rope is on its way down.</summary>
        private void Pose(float fall)
        {
            shown = fall;
            if (rope)
            {
                var line = rope.transform;
                if (!ropeKnown) { ropeRest = line.localPosition; ropeKnown = true; }
                bool up = fall < 1f;
                if (rope.activeSelf != up) rope.SetActive(up);
                // It leaves slowly and is fastest when it is out of sight. Hidden or standing, it is back in its own place.
                if (fall > 0f && up)
                    line.position = (line.parent ? line.parent.TransformPoint(ropeRest) : ropeRest) + Vector3.down * (ropeDepth * fall * fall);
                else
                    line.localPosition = ropeRest;
            }
            Paint();
        }

        /// <summary>Red while shut, brass when open (by the time the rope is half way down), dark in a 1920 moment.</summary>
        private void Paint()
        {
            if (!lamp) return;
            paintedNight = MuseumLighting.Memory;
            paint ??= new MaterialPropertyBlock();
            Color colour = Color.Lerp(MuseumKit.Danger, MuseumKit.Brass, Mathf.Clamp01(shown * 2f));
            paint.Clear();
            paint.SetColor(BaseColor, colour);
            paint.SetColor(LegacyColor, colour);
            paint.SetColor(EmissionColor, colour * (LampGlow * Mathf.Lerp(1f, NightGlow, Mathf.Clamp01(paintedNight))));
            lamp.SetPropertyBlock(paint);
        }

        /// <summary>How far the rope has to sink to be out of sight: the height of everything it holds.</summary>
        private void MeasureRope()
        {
            if (!rope) return;
            bool any = false;
            Bounds box = default;
            foreach (var part in rope.GetComponentsInChildren<Renderer>(true))
            {
                if (!part) continue;
                if (any) box.Encapsulate(part.bounds); else { box = part.bounds; any = true; }
            }
            if (any && box.size.y > .05f) ropeDepth = Mathf.Min(box.size.y + .05f, 3f);
        }
    }
}
