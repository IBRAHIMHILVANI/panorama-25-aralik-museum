using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Interactive exhibit point placed inside a streamed museum hall scene.
    /// Provides exhibit metadata, display photography, and an interaction anchor point.
    /// </summary>
    public sealed class MuseumSite : MonoBehaviour
    {
        public int room;
        public SiteAction action;
        public int number;
        public string title;
        [TextArea] public string summary;
        public Texture2D image;
        public VisitorWalk guide;
        /// <summary>Nearest route sample index to where the visitor stands at this exhibit (-1 if unassigned).</summary>
        public int sample = -1;
        public int keeper = -1;

        public Vector3 Point => guide
            ? guide.transform.position + Vector3.up * 1.76f
            : transform.position + Vector3.up * 1.25f;
    }
}
