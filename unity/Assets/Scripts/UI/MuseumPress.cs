using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>Press feedback for any button: it dips under the finger and springs back on release.</summary>
    internal sealed class MuseumPress : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        private Selectable control;
        private bool down;

        private void Awake() => control = GetComponent<Selectable>();

        public void OnPointerDown(PointerEventData e)
        {
            if (control && !control.IsInteractable()) return;
            down = true;
            MuseumMotion.Scale((RectTransform)transform, transform.localScale.x, .94f, .07f);
        }

        public void OnPointerUp(PointerEventData e) => Release();
        public void OnPointerExit(PointerEventData e) => Release();

        private void Release()
        {
            if (!down) return;
            down = false;
            MuseumMotion.Scale((RectTransform)transform, transform.localScale.x, 1f, .16f, true);
        }

        private void OnDisable()
        {
            down = false;
            MuseumMotion.Settle((RectTransform)transform);
            transform.localScale = Vector3.one;
        }
    }
}
