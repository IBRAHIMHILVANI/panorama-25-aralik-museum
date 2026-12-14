using UnityEngine;

namespace AntepMuseum
{
    public sealed partial class MuseumGame
    {
        // Street and courtyard coexist at all times during the approach. The
        // gallery route passes under both, sometimes less than three metres away.
        // A nearest-point search alone must never change floors across a ceiling.
        private static bool OnEntrance(Vector3 feet) =>
            Mathf.Abs(feet.x)<4.21f && feet.z<=22.55f && feet.z> -11.2f && feet.y> -1.88f;
        private static bool ThroughEntrance(Vector3 feet) =>
            Mathf.Abs(feet.x)<4.21f && feet.z<17.97f && feet.z> -11.2f && feet.y>-.26f;

        internal static bool AccessibleSample(int current,Vector3 feet,int target,int index)
        {
            if(current==0)
            {
                if(target==0)return !OnEntrance(feet) || feet.z>=22.18f;
                return target==1 && OnEntrance(feet) && (index<MuseumDoor || ThroughEntrance(feet));
            }
            if(current==1)
            {
                if(target==0)return feet.z>=22.5f && feet.y<-.92f;
                if(target==1)return index<MuseumDoor || feet.y>-.30f && feet.z<18.05f;
                // The upper atrium is reached through the west door, not
                // through the retaining wall or a lower-level stair sample.
                return target==2 && index<4027 && feet.z< -7f && feet.x< -20.83f && feet.y>-.44f;
            }
            if(target==0)return false;
            if(target==1)return current==2 && feet.y>-.5f && feet.x> -20.35f && feet.z< -7f;
            return true;
        }

        // Warm up the adjoining atrium during session setup, before control
        // passes to the player. Keep its geometry and underground stair out
        // of street physics, including the shoulder camera's sphere casts.
        private Collider[] parkedAtrium=System.Array.Empty<Collider>();

        private void ShowAtrium()
        {
            foreach(var c in parkedAtrium)if(c)c.enabled=true;
            parkedAtrium=System.Array.Empty<Collider>();
        }

        private void ParkAtrium()
        {
            if(parkedAtrium.Length!=0 || !rooms.TryGetValue(2,out var scene) || !scene.isLoaded)return;
            // Never deactivate and rebuild a whole hierarchy while walking.
            // Only isolate stair contacts near the exterior, leaving gates,
            // actors, the material cache and all upper landing surfaces live.
            var contacts=new System.Collections.Generic.List<Collider>();
            foreach(var g in scene.GetRootGameObjects())
            {
                if(!g.activeSelf || !g.transform.Find("Scenery"))continue;
                foreach(var c in g.GetComponentsInChildren<MeshCollider>())
                {
                    var b=c.bounds;
                    if(c.enabled && !c.isTrigger && b.min.y<-.25f && b.max.y> -2.2f &&
                        !c.GetComponentInParent<MuseumGate>())contacts.Add(c);
                }
            }
            parkedAtrium=contacts.ToArray();
            foreach(var c in parkedAtrium)c.enabled=false;
        }

        private bool StreetDestination(out Vector3 point)
        {
            var p=transform.position;
            point=default;
            if(currentRoom>1 || p.y>1.5f || p.z>56 || p.x< -78 || p.x>72)return false;
            // Off the recorded line, point along the accessible side of the
            // building, then across the forecourt to the centre of the stair.
            if(p.z<18f && !OnEntrance(p))
            {
                if(currentRoom==1)return false;
                bool west=p.x<0;
                if(p.z< -43f && Mathf.Abs(p.x)<35)
                    point=west?new Vector3(-39,-.3f,-55):new Vector3(36,-.3f,-54);
                else if(p.z< -20)
                    point=west?new Vector3(-52,-.3f,-14):new Vector3(47,-.3f,-13);
                else point=west?new Vector3(-41,-.3f,15):new Vector3(27,-.3f,12);
            }
            else if(p.z>22 && Mathf.Abs(p.x)>3.5f)point=new Vector3(0,-.33f,23.9f);
            else point=RoutePoint(MuseumDoor);
            return true;
        }
    }
}
