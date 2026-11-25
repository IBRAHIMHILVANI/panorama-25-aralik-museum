using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Serialized interaction category on generated scene sites.
    /// Integer values match the baked hall scenes; Exhibit (8) marks museum exhibit cards.
    /// </summary>
    public enum SiteAction
    {
        Arrive = 0,
        Exhibit = 8
    }

    /// <summary>
    /// Sampled camera and walk path recorded across all nine museum halls (9,415 samples),
    /// converted from right-handed Blender coordinates into Unity world space.
    /// </summary>
    [Serializable]
    public sealed class MuseumRoute
    {
        public float eyeHeight;
        public Sample[] samples;

        [Serializable]
        public sealed class Sample
        {
            public int room;
            public float[] position, look;
            public float t;
            public Vector3 Eye;
            public Vector3 Look;
        }

        public void Prepare()
        {
            foreach (var sample in samples)
            {
                sample.Eye = Convert(sample.position);
                sample.Look = Convert(sample.look);
            }
        }

        public static Vector3 Convert(float[] p) => new(-p[0], p[2], -p[1]);
    }
}
