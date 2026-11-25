using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// SEAM FILE, owned by the integrator. Lettering on a brass plate in a hall: a keeper's name
    /// plate, a gate's plaque. The generator builds only the blank plate and hands over its
    /// transform; the words are written here at run time from StoryScript, so no Turkish text is
    /// baked into a scene and a changed name needs no scene generation.
    /// </summary>
    internal static class MuseumPlate
    {
        // INTEGRATOR (session 3): 600, was 200. At 200 a 0.32 x 0.09 m plate was 64 x 18 units, best fit could not go
        // below size 10, and a two-word name ("GÜLSÜM ANA", "SİNEVİZYON · BİLET") wrapped and lost its second line.
        // At 600 the same plate is 192 x 54 units: every name and plaque fits, and the glyphs are three times sharper.
        private const float Density = 600f;     // canvas units per metre
        private const string Host = "Lettering";

        /// <summary>
        /// Writes <paramref name="text"/> on a plate, replacing what was written before. The plate's
        /// forward axis points out of its lettered face, toward the reader; the lettering is centred
        /// on the plate's origin and fills <paramref name="size"/> metres (width, height). Null or
        /// empty text removes the lettering.
        /// </summary>
        public static void Write(Transform plate, string text, Vector2 size)
        {
            if (!plate) return;
            var old = plate.Find(Host);
            if (string.IsNullOrEmpty(text)) { if (old) Object.Destroy(old.gameObject); return; }
            var label = old ? old.GetComponentInChildren<Text>() : null;
            if (!label)
            {
                var host = new GameObject(Host, typeof(RectTransform), typeof(Canvas));
                host.layer = plate.gameObject.layer;
                var rect = (RectTransform)host.transform;
                rect.SetParent(plate, false);
                host.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                rect.sizeDelta = size * Density;
                rect.localScale = Vector3.one / Density;
                // A world canvas is read from its back; turn it so it is read from the plate's forward side, a hair in front of the metal.
                rect.localRotation = Quaternion.Euler(0f, 180f, 0f);
                rect.localPosition = new Vector3(0f, 0f, .004f);
                label = MuseumKit.Label(rect, "", 90, MuseumKit.BrassInk, TextAnchor.MiddleCenter, true);
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 10;
                label.resizeTextMaxSize = 90;
            }
            label.text = MuseumKit.Upper(text);
        }
    }
}
