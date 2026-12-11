using UnityEngine;

namespace AntepMuseum
{
    public sealed class MuseumSite : MonoBehaviour
    {
        public int room;
        public SiteAction action;
        public int number;
        public string title;
        [TextArea] public string summary;
        public Texture2D image;
        public VisitorWalk guide;
        /// <summary>Nearest route sample to where the visitor stands at this site; -1 in scenes generated before the approved story.</summary>
        public int sample = -1;
        /// <summary>Who stands here, as a <see cref="KeeperId"/> number; -1 nobody.</summary>
        public int keeper = -1;
        public Vector3 Point => guide ? guide.transform.position + Vector3.up * 1.76f : transform.position + Vector3.up * 1.25f;
    }
}
