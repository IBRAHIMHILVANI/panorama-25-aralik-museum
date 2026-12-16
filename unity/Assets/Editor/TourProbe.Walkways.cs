using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace AntepMuseum.Editor
{
    internal static partial class TourProbe
    {
#pragma warning disable CS0649
        [Serializable] private class TransitPlan {public float[] probes,ring;}
#pragma warning restore CS0649

        public static void Walkways()
        {
            var main=OutsideRooms();
            var visitor=main.GetRootGameObjects().Single(o=>o.name=="Museum visitor");
            var cc=visitor.GetComponent<CharacterController>();
            var report=new StringBuilder();
            var plan=JsonUtility.FromJson<TransitPlan>(File.ReadAllText("Assets/Editor/MuseumPerimeter.json"));
            var mask=Physics.DefaultRaycastLayers & ~(1<<visitor.layer);
            cc.enabled=false;
            int voids=0, leaks=0,passes=0,missed=0;
            var gameRoute=JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            gameRoute.Prepare();
            var allowed=typeof(MuseumGame).GetMethod("AccessibleSample",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
            foreach(var a in new[]{plan.probes,plan.ring})
            {
                int walls=0,gaps=0;
                for(int i=0;i<a.Length;i+=2)
                {
                    var p=new Vector3(a[i],-1.2f,a[i+1]);
                    if(!Physics.Raycast(p,Vector3.down,out var hit,.68f,mask,QueryTriggerInteraction.Ignore))
                    {
                        // Beside the stair there may be a planter at the probe.
                        if(!Physics.Raycast(p+Vector3.up*4f,Vector3.down,4.68f,mask,QueryTriggerInteraction.Ignore))
                        { if(voids++<8)report.AppendLine($"void {p:F2}"); }
                    }
                    if(i%10==0)
                    {
                        var eye=p+Vector3.up*1.25f;
                        foreach(var sample in gameRoute.samples.Where(s=>s.room>1 && (s.Eye-eye).sqrMagnitude<36))
                        {
                            if((bool)allowed.Invoke(null,new object[]{0,p,sample.room,Array.IndexOf(gameRoute.samples,sample)}))leaks++;
                            passes++;
                        }
                    }
                    if(a!=plan.probes || (Mathf.Abs(p.x)<4.4f && p.z>17))continue;
                    Vector3 prev=new(a[(i+a.Length-2)%a.Length],p.y,a[(i+a.Length-1)%a.Length]);
                    Vector3 next=new(a[(i+2)%a.Length],p.y,a[(i+3)%a.Length]);
                    Vector3 normal=Vector3.Cross(next-prev,Vector3.up).normalized;
                    bool wall=false;
                    foreach(int side in new[]{1,-1})
                        if(Physics.RaycastAll(p+Vector3.up*.94f,normal*side,1.88f,mask,QueryTriggerInteraction.Ignore)
                            .Any(h=>h.collider.name=="Museum wall" || h.collider.name=="Recessed arcade"))wall=true;
                    if(wall)walls++;else if(gaps++<8)report.AppendLine($"Missing wall at {p:F2}");
                }
                missed+=gaps;
                report.AppendLine($"round {a.Length/2} samples, wall hits {walls} gaps {gaps}");
            }
            report.AppendLine($"voids {voids} through-wall candidates rejected {passes-leaks}/{passes}");
            cc.enabled=true;
            var motor=new VisitorMotor(cc);
            int failures=0;
            void Trip(string id,int hz,bool run,params Vector2[] line)
            {
                Vector3 P(Vector2 v)=>new(v.x,0,v.y);
                float Facing(Vector3 v)=>Quaternion.LookRotation(v).eulerAngles.y;
                var origin=P(line[0]);
                Physics.Raycast(origin+Vector3.up,Vector3.down,out var start,4f,mask,QueryTriggerInteraction.Ignore);
                origin.y=start.point.y+.033f;
                motor.Teleport(origin,Facing(P(line[1])-P(line[0])));
                Physics.SyncTransforms();
                float peak=0,low=0,air=0;
                int stuck=0;
                int j=1;
                for(int f=0;f<hz*150 && j<line.Length;f++)
                {
                    var here=visitor.transform.position;
                    Vector3 delta=P(line[j])-here;delta.y=0;
                    if(delta.magnitude<(j==line.Length-1?.32f:.67f)){j++;stuck=0;continue;}
                    bool sprint=run && delta.magnitude>2.6f;
                    motor.Tick(Vector2.up,sprint,Facing(delta),false,1f/hz);
                    var p=visitor.transform.position;
                    air=Mathf.Max(air,motor.AirTime);
                    if(f>8)peak=Mathf.Max(peak,Mathf.Abs(p.y-here.y));
                    low=Mathf.Min(p.y,low);
                    stuck=(motor.PlanarSpeed<.12f)?stuck+1:0;
                    if(stuck>hz*.7f || p.y< -1.97f)break;
                }
                var end=visitor.transform.position;
                bool ok=j==line.Length && air<.18f;
                if(!ok)failures++;
                string near=ok?"":string.Join(",",Physics.OverlapSphere(end+Vector3.up*.67f,1.05f,mask,QueryTriggerInteraction.Ignore).Select(c=>c.name).Distinct().Take(5));
                report.AppendLine($"{(ok?"PASS":"FAIL")} {id} {hz}Hz {(run?"run":"walk")} next {j}/{line.Length} at {end:F2} minY={low:F3} air={air:F3} maxDelta={peak:F3} {near}");
            }
            foreach(int hz in new[]{30,60,120})
            {
                foreach(bool run in new[]{false,true})
                {
                    Trip("front",hz,run,new(0,31),new(0,22.5f),new(0,12),new(0,-9));
                    Trip("left flight",hz,run,new(-2.6f,26.2f),new(-2.6f,17.32f),new(0,14.7f),new(0,-9));
                    Trip("right flight",hz,run,new(2.6f,26.2f),new(2.6f,17.32f),new(0,17.21f),new(0,-9));
                    Trip("west",hz,run,new(-18,24.2f),new(0,24),new(0,12),new(0,-9));
                    Trip("east",hz,run,new(19,24.3f),new(0,24),new(0,12),new(0,-9));
                    Trip("diagonal",hz,run,new(-22,35),new(-4,24.5f),new(-.1f,22.92f),new(0,12),new(0,-9));
                    Trip("exit",hz,run,new(0,-8),new(0,32));
                }
            }
            Trip("west return",60,true,new(0,-70.6f),new(-17,-68.65f),new(-29,-64.7f),new(-37,-58),new(-43,-51),
                new(-47.4f,-43),new(-51.2f,-27),new(-50.6f,-14),new(-48.85f,-6.5f),new(-46.8f,0),new(-42,6.73f),
                new(-35.8f,12.1f),new(-30.5f,15.45f),new(-15,24.2f),new(0,24),new(0,12),new(0,-9));
            Trip("east return",60,true,new(0,-70.6f),new(10,-71.65f),new(16.2f,-70.2f),new(23.2f,-66.9f),new(32,-60.6f),
                new(39,-52),new(43.15f,-36.2f),new(45.9f,-28.5f),new(47.1f,-19),new(47.55f,-10.5f),new(44,-.9f),
                new(39.1f,6.15f),new(30.9f,11.25f),new(24,16),new(16.1f,23.8f),new(0,24),new(0,12),new(0,-9));
            report.AppendLine($"failed journeys {failures}");
            File.WriteAllText("Logs/walkways-"+Arg("-tourTag")+".txt",report.ToString());
            Debug.Log($"WALKWAYS gaps {voids} leaks {leaks} failed {failures}");
            if(voids+leaks+failures+missed!=0 || passes==0)throw new InvalidDataException("Review walkways-"+Arg("-tourTag")+".txt");
        }
    }
}
