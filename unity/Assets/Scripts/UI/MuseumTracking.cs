using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>Opens the letter spacing of a single-line label; legacy text has no tracking of its own.</summary>
    internal sealed class MuseumTracking : BaseMeshEffect
    {
        private float spacing;
        private Text label;

        public float Spacing
        {
            set { spacing = value; if (graphic) graphic.SetVerticesDirty(); }
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || spacing == 0f) return;
            int glyphs = mesh.currentVertCount / 4;
            if (glyphs < 2) return;
            if (!label) label = GetComponent<Text>();
            // Keep the widened line anchored the way the label is aligned.
            int column = label ? (int)label.alignment % 3 : 0;
            float shift = -(glyphs - 1) * spacing * (column == 1 ? .5f : column == 2 ? 1f : 0f);
            var vertex = new UIVertex();
            for (int i = 0; i < glyphs * 4; i++)
            {
                mesh.PopulateUIVertex(ref vertex, i);
                vertex.position.x += shift + (i / 4) * spacing;
                mesh.SetUIVertex(vertex, i);
            }
        }
    }
}
