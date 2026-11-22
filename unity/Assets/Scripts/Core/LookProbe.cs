using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Review only: makes the same two calls <see cref="VisitorWalk"/> makes in its IK pass, so the
    /// editor's capture tools (PeopleCapture) can see the engine's own look-at outside play mode.
    /// Nothing in the game adds it; a capture adds it for one Animator.Update and removes it.
    /// </summary>
    [ExecuteAlways, AddComponentMenu("")]
    public sealed class LookProbe : MonoBehaviour
    {
        public Vector3 target;
        public float weight, body, head = .85f, eyes = .6f, clamp = .55f;
        /// <summary>How many IK passes ran while the probe was on: 0 means the look was not applied.</summary>
        public int calls;

        private void OnAnimatorIK(int layerIndex)
        {
            if (layerIndex != 0) return;
            calls++;
            var animator = GetComponent<Animator>();
            animator.SetLookAtWeight(weight, body, head, eyes, clamp);
            if (weight > .001f) animator.SetLookAtPosition(target);
        }
    }
}
