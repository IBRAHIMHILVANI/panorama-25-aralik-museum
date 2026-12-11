using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Marks a photographable exhibit subject at its center transform; serialized fields are
    /// populated by the scene generator.
    /// The class also holds the test of the photograph verb (<see cref="Framed"/>), so the
    /// viewfinder, a proof and an editor check all ask the same question the same way.
    /// </summary>
    public sealed class MuseumSubject : MonoBehaviour
    {
        /// <summary>SubjectId as a number.</summary>
        public int subject = -1;
        /// <summary>How far from the centre a line of sight may end and still count (glass in front of it, a deep frame).</summary>
        public float radius = .6f;

        /// <summary>A subject further from the eye than this is not in frame, metres.</summary>
        public const float Range = 9f;
        /// <summary>The centre of a subject must lie closer than this to the view axis, degrees.</summary>
        public const float Cone = 10f;

        // Subjects of the halls that are loaded now. A hall that unloads takes its own away (OnDisable).
        private static readonly List<MuseumSubject> loaded = new(12);

        /// <summary>Every enabled subject in a loaded hall, in no particular order.</summary>
        public static IReadOnlyList<MuseumSubject> Loaded => loaded;

        /// <summary>Where the line of sight is aimed: the middle of the thing.</summary>
        public Vector3 Centre => transform.position;

        /// <summary>False for a number no picture can be held for: the save keeps one bit per SubjectId and refuses any other.</summary>
        public bool Known => subject >= 0 && subject < Quest.SubjectCount;

        private void OnEnable() { if (!loaded.Contains(this)) loaded.Add(this); }
        private void OnDisable() => loaded.Remove(this);

        // The list is static: it must not outlive a play session in an editor that keeps its domain.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget() => loaded.Clear();

        /// <summary>The first loaded subject with this id, or null: for a pin on the thing to photograph.</summary>
        public static MuseumSubject Find(SubjectId id)
        {
            for (int i = 0; i < loaded.Count; i++)
                if (loaded[i] && loaded[i].subject == (int)id) return loaded[i];
            return null;
        }

        /// <summary>
        /// The subject in frame for a lens at <paramref name="eye"/> looking along <paramref name="gaze"/>,
        /// or null. Of several that pass, the one nearest the view axis wins.
        /// </summary>
        public static MuseumSubject Framed(Vector3 eye, Vector3 gaze)
        {
            MuseumSubject best = null;
            float nearest = Cone;
            for (int i = loaded.Count - 1; i >= 0; i--)
            {
                var candidate = loaded[i];
                if (!candidate) { loaded.RemoveAt(i); continue; }
                if (!candidate.Known) continue;
                Vector3 centre = candidate.Centre;
                // The cheap half first; the ray is cast only for a subject that would take the frame.
                if (!Aligned(eye, gaze, centre, out float angle) || angle >= nearest) continue;
                if (!Sighted(eye, centre, candidate.radius)) continue;
                best = candidate;
                nearest = angle;
            }
            return best;
        }

        /// <summary>
        /// Distance and direction: the centre is within <see cref="Range"/> of the eye and under
        /// <see cref="Cone"/> degrees off the view axis. <paramref name="angle"/> is that offset.
        /// </summary>
        public static bool Aligned(Vector3 eye, Vector3 gaze, Vector3 centre, out float angle)
        {
            angle = 180f;
            Vector3 to = centre - eye;
            float distance = to.magnitude;
            if (distance > Range || distance < .05f || gaze.sqrMagnitude < 1e-8f) return false;
            angle = Vector3.Angle(gaze, to);
            return angle < Cone;
        }

        /// <summary>
        /// Line of sight from the eye to the centre, triggers ignored: nothing in the way, or the first
        /// thing in the way is met within <paramref name="radius"/> of the centre. The second case is the
        /// glass rule: a subject inside a case carries a radius that reaches the pane in front of it.
        /// A wall between the eye and the subject is met further away than that and hides it.
        /// </summary>
        public static bool Sighted(Vector3 eye, Vector3 centre, float radius)
        {
            Vector3 to = centre - eye;
            float distance = to.magnitude;
            if (distance < .05f) return true;
            if (!Physics.Raycast(eye, to / distance, out RaycastHit hit, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return true;
            float reach = Mathf.Max(0f, radius);
            return (hit.point - centre).sqrMagnitude <= reach * reach;
        }

#if UNITY_EDITOR
        // For whoever places subjects: the sphere a line of sight may end in.
        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Known ? new Color(.85f, .7f, .43f, .9f) : new Color(.86f, .36f, .24f, .9f);
            Gizmos.DrawWireSphere(transform.position, Mathf.Max(0f, radius));
        }
#endif
    }
}
