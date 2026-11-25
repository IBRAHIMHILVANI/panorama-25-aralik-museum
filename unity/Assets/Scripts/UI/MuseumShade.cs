using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>Fades a graphic from full strength at its top edge to nothing at its bottom edge.</summary>
    internal sealed class MuseumShade : BaseMeshEffect
    {
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive()) return;
            var area = graphic.rectTransform.rect;
            if (area.height <= 0f) return;
            var vertex = new UIVertex();
            for (int i = 0; i < mesh.currentVertCount; i++)
            {
                mesh.PopulateUIVertex(ref vertex, i);
                float t = Mathf.Clamp01((vertex.position.y - area.yMin) / area.height);
                var c = vertex.color; c.a = (byte)(c.a * t * t); vertex.color = c;
                mesh.SetUIVertex(vertex, i);
            }
        }
    }
}
