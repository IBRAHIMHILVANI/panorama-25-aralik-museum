using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    internal static partial class TourProbe
    {
        private static Scene OutsideRooms()
        {
            var main=EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity",OpenSceneMode.Single);
            foreach(int room in new[]{0,1})
                EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{room:00}.unity",OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            Physics.SyncTransforms();
            return main;
        }

        public static void Perimeter()
        {
            var main=OutsideRooms();
            var tag=Arg("-tourTag")??"perimeter";
            folder=Path.Combine("Logs","perimeter",tag);
            Directory.CreateDirectory(folder);
            var cc=main.GetRootGameObjects().Single(o=>o.name=="Museum visitor").GetComponent<CharacterController>();
            cc.enabled=false;
            int layers=Physics.DefaultRaycastLayers & ~(1<<cc.gameObject.layer);
            var info=new StringBuilder();
            foreach(var item in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if(!item.enabled || item.isTrigger)continue;
                var b=item.bounds;
                if(b.min.x>65 || b.max.x< -64 || b.min.z>55 || b.max.z< -91 || b.min.y>2 || b.max.y< -2.5)continue;
                info.AppendLine($"{item.gameObject.scene.name}\t{item.name}\t{b.min.x:F3}\t{b.max.x:F3}\t{b.min.y:F3}\t{b.max.y:F3}\t{b.min.z:F3}\t{b.max.z:F3}");
            }
            File.WriteAllText(Path.Combine(folder,"solids.tsv"),info.ToString());
            using(var w=new BinaryWriter(File.Create(Path.Combine(folder,"ground.bin"))))
            {
                for(int j=0;j<570;j++)for(int i=0;i<520;i++)
                {
                    Vector3 q=new(-65+i*.25f,1.3f,-92.5f+j*.25f);
                    float y=Physics.Raycast(q,Vector3.down,out var hit,4.5f,layers,QueryTriggerInteraction.Ignore)?hit.point.y:-9;
                    w.Write(y);
                }
            }
            cc.enabled=true;
            var motor=new VisitorMotor(cc);
            var log=new StringBuilder();
            void Walk(string label,float x,float z,float yaw,int frames,bool run=false,float y=-1.55f)
            {
                var origin=new Vector3(x,y,z);
                motor.Teleport(origin,yaw);
                Physics.SyncTransforms();
                var direction=Quaternion.Euler(0,yaw,0)*Vector3.forward;
                int stale=0;
                float delta=0;
                for(int i=0;i<frames;i++)
                {
                    Vector3 old=cc.transform.position;
                    motor.Tick(Vector2.up,run,yaw,false,1f/60);
                    float d=cc.transform.position.y-old.y;
                    if(i>8)delta=Mathf.Max(delta,Mathf.Abs(d));
                    if(i>15 && motor.PlanarSpeed<.08f)stale++;else stale=0;
                    if(stale>10)break;
                }
                var p=cc.transform.position;
                string hitName="";
                if(stale>10 || p.y< -2)
                    hitName=string.Join(",",Physics.OverlapCapsule(p+Vector3.up*.21f+direction*.28f,p+Vector3.up*1.52f+direction*.28f,.24f,layers,QueryTriggerInteraction.Ignore).Select(c=>c.name).Distinct().Take(6));
                log.AppendLine($"{label}: {origin:F2} => {p:F2}, maxDy={delta:F3} {(stale>10?"STOP":"")} {hitName}");
            }
            foreach(float x in new[]{-14f,-10,-8,-6,-3,-2,-1,0,1,2,3,6,8,10,15}) Walk("approach",x,31,180,550);
            foreach(int s in new[]{-1,1})
            {
                Walk("forecourt",s*16,23.8f,-s*90,510);
                Walk("back",s*24,-83,-s*90,625,true,-1.65f);
            }
            File.WriteAllText(Path.Combine(folder,"walk.txt"),log.ToString());
            cc.enabled=false;
            var cam=Camera(main,0,1280,720);
            void Photo(string id,Vector3 p,Vector3 target,float fov)
            {
                cam.transform.position=p;cam.transform.LookAt(target);cam.fieldOfView=fov;
                Save(cam,id+".jpg",1280,720);
            }
            Photo("plan",new Vector3(0,126,-19),new Vector3(.01f,0,-19.1f),58);
            Photo("front",new Vector3(0,.6f,34),new Vector3(0,.75f,18),47);
            Photo("side",new Vector3(-19,.07f,23.5f),new Vector3(0,0,21),61);
            Photo("round",new Vector3(52,.09f,5),new Vector3(21,.5f,9),59);
            Photo("rear",new Vector3(-15,.09f,-85),new Vector3(6,.52f,-62),57);
            Photo("bank",new Vector3(11,.06f,26),new Vector3(-1,.17f,23),55);
            Photo("arcade",new Vector3(-50,.11f,4),new Vector3(-40,1,-22),59);
            Photo("court_entry_right",new Vector3(0f,1.65f,-10.6f),new Vector3(-12f,1.8f,-10.6f),64);
            Photo("court_corner_right",new Vector3(-1.5f,1.65f,-14.5f),new Vector3(-12.5f,2.0f,-10.0f),64);
            Photo("court_entry_left",new Vector3(0f,1.65f,-10.6f),new Vector3(8f,1.8f,-12.5f),64);
            Object.DestroyImmediate(cam.gameObject);
        }
    }
}
