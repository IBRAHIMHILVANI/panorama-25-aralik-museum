using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AntepMuseum
{
    /// <summary>Reports press and release of a held control, such as the run button.</summary>
    internal sealed class MuseumHold : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public Action<bool> Changed;
        private bool held;

        public void OnPointerDown(PointerEventData e)
        {
            if (held) return;
            held = true;
            Changed?.Invoke(true);
        }

        public void OnPointerUp(PointerEventData e) => Release();
        private void OnDisable() => Release();

        // Leaving the app can swallow the finger's release; the control must not stay held.
        private void OnApplicationFocus(bool focused) { if (!focused) Release(); }
        private void OnApplicationPause(bool paused) { if (paused) Release(); }

        /// <summary>Forgets the current press without reporting it, for an owner that has already reset its own state.</summary>
        public void Cancel() => held = false;

        private void Release()
        {
            if (!held) return;
            held = false;
            Changed?.Invoke(false);
        }
    }
}
