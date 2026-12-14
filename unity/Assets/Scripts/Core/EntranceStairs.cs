using UnityEngine;

namespace AntepMuseum
{
    // World-space measurements of the broad entrance flight in Museum01.
    // Its controller surface is a continuous incline. Feet need the actual treads.
    internal static class EntranceStairs
    {
        private const float Bottom=22f,Top=18f,Run=.4f,Rise=.16f;
        public static float Weight(Vector3 p)
        {
            if(p.y< -1.89f || p.y>.35f || Mathf.Abs(p.x)>4.18f)return 0;
            return Mathf.SmoothStep(0,1,Mathf.InverseLerp(Bottom+.95f,Bottom+.39f,p.z))*
                   Mathf.SmoothStep(0,1,Mathf.InverseLerp(Top-.85f,Top-.31f,p.z));
        }

        public static float Tread(int k)=>k<0?-1.576f:k>=10?.024f:(k-9)*Rise+.006f;

        // Alternate support every 40 cm. A shoe stays in world space from
        // heel strike to toe release and clears the riser before advancing.
        public static Vector3 Place(Vector3 root,Vector3 ankle,int side,float facing,float size)
        {
            float t=(Bottom-root.z)/Run-.5f;
            int parity=side<0?0:1;
            int lower=2*Mathf.FloorToInt((t-parity)*.5f)+parity;
            float phase=t-lower;
            float move=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.55f,1.45f,phase));
            float y0=Tread(lower),y1=Tread(lower+2);
            float z=Bottom-(lower+.5f+2*move)*Run-facing*(facing>0?.043f:.079f);
            float lift=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.45f,1.08f,phase));
            float release=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(1.20f,1.55f,phase));
            float surface=Mathf.Lerp(y0,y1,lift)+.087f*(lift-release);
            // Keep toes on the high side clear even during a change of direction.
            float toe=z+Mathf.Min(-.138f,facing*.254f);
            surface=Mathf.Max(surface,Tread(Mathf.FloorToInt((Bottom-toe)/Run)));
            return new Vector3(ankle.x,surface+.151f*size,z);
        }
    }
}
