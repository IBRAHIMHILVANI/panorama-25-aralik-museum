using UnityEngine;

namespace AntepMuseum
{
    /// <summary>Local pedestrian-priority simulation. The periods are for gameplay.</summary>
    public sealed class Intersection : MonoBehaviour
    {
        [System.Serializable] public class Approach
        {
            public Transform vehicle;
            public Vector3[] points;
            public int stop;
            public float cruise;
            [System.NonSerialized] public float distance,speed;
            private float[] length;

            public void Init()
            {
                length=new float[points.Length];
                for(int i=1;i<points.Length;i++)
                    length[i]=length[i-1]+Vector3.Distance(points[i-1],points[i]);
                distance=0;
                speed=cruise;
                SetPosition();
            }

            private Vector3 Position(float d)
            {
                int k=1;
                while(k+1<points.Length && length[k]<d)k++;
                return Vector3.Lerp(points[k-1],points[k],Mathf.InverseLerp(length[k-1],length[k],d));
            }

            private void SetPosition()
            {
                vehicle.position=Position(distance);
                vehicle.forward=Position(distance+1.48f)-Position(distance-1.48f);
            }

            public void Tick(float dt,Vector3 player,bool go)
            {
                float mark=length[stop]-distance;
                float available=mark>=0 && !go?mark:float.PositiveInfinity;
                // A free visitor can step off the guided path anywhere.
                Vector3 delta=player-vehicle.position;
                float ahead=Vector3.Dot(delta,vehicle.forward);
                if(ahead>0 && ahead<23 && Mathf.Abs(Vector3.Dot(delta,vehicle.right))<1.98f)
                    available=Mathf.Min(available,Mathf.Max(0,ahead-3.68f));
                float target=Mathf.Min(cruise,Mathf.Sqrt(6.6f*available));
                speed=Mathf.MoveTowards(speed,target,(target>speed?2.3f:3.7f)*dt);
                distance+=Mathf.Min(speed*dt,available);
                // Endpoints are outside the playable approaches. Avoid a visible
                // wrap if a visitor explores the far end of the street.
                if(distance>=length[^1]-.01f)
                {
                    if((player-points[^1]).sqrMagnitude<3600 || (player-points[0]).sqrMagnitude<3600)return;
                    distance=0;
                    speed=cruise;
                }
                SetPosition();
            }
        }

        public Renderer lamps;
        public Approach[] flows;
        public Vector3 centre,east;
        private Transform visitor;
        private MaterialPropertyBlock properties;
        private static readonly int Cycle=Shader.PropertyToID("_Cycle");
        private float clock;
        private bool request;
        public float Phase=>clock;

        private void Awake()
        {
            var game=FindFirstObjectByType<MuseumGame>();
            if(game)visitor=game.transform;
            properties=new MaterialPropertyBlock();
            foreach(var lane in flows)lane.Init();
        }
        private void Update()
        {
            if(visitor)Tick(Time.deltaTime,visitor.position);
        }

        public void Tick(float dt,Vector3 player)
        {
            var gap=player-centre;
            bool crossing=Mathf.Abs(Vector3.Dot(gap,east))<38f &&
                          Mathf.Abs(Vector3.Dot(gap,Vector3.Cross(east,Vector3.up)))<17.5f;
            if(crossing && clock<42)request=true;
            // End a green with amber and an all-red interval. Hold WALK all
            // the way across both carriageways even if the visitor pauses.
            if(request && clock<16)clock=16;
            if(request && clock>=21 && clock<37)clock=37;
            clock+=dt;
            if(request && clock>=21 && clock<22)clock=42;
            if(clock>=42)
            {
                request=false;
                if(crossing)clock=44;
            }
            if(clock>=54)clock=0;
            properties.SetFloat(Cycle,clock);
            lamps.SetPropertyBlock(properties);
            foreach(var lane in flows)lane.Tick(dt,player,clock>=21 && clock<37);
        }
    }
}
