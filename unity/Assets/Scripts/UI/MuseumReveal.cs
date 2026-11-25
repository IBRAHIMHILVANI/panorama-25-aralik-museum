using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Typewriter reveal for a label: glyphs past <see cref="Visible"/> are transparent and the
    /// leading one fades in. The text itself never changes, so lines do not re-wrap while typing
    /// and no strings are built.
    /// </summary>
    internal sealed class MuseumReveal : BaseMeshEffect
    {
        private float visible = float.MaxValue;
        private int length;

        /// <summary>How many characters are shown; a fraction fades the next one in. Anything at or past <see cref="Length"/> shows the whole text.</summary>
        public float Visible
        {
            get => visible;
            set
            {
                if (Mathf.Approximately(visible, value)) return;
                visible = value;
                if (graphic) graphic.SetVerticesDirty();
            }
        }

        /// <summary>Number of characters in the label's text, set whenever the text changes.</summary>
        public int Length
        {
            get => length;
            set
            {
                if (length == value) return;
                length = value;
                if (graphic) graphic.SetVerticesDirty();
            }
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || visible >= length) return;
            int count = mesh.currentVertCount, glyphs = count / 4;
            if (glyphs == 0) return;
            // One quad per character is the usual case. Where the engine leaves some characters
            // without a quad (spaces, line breaks, text cut short), the count is scaled so the
            // reveal still runs evenly and ends on the last glyph.
            float shown = glyphs >= length ? visible : visible * glyphs / Mathf.Max(1, length);
            int first = Mathf.Clamp((int)shown, 0, glyphs);
            var vertex = new UIVertex();
            for (int i = first * 4; i < count; i++)
            {
                mesh.PopulateUIVertex(ref vertex, i);
                float show = Mathf.Clamp01(shown - i / 4);
                var c = vertex.color; c.a = (byte)(c.a * show); vertex.color = c;
                mesh.SetUIVertex(vertex, i);
            }
        }
    }
}
