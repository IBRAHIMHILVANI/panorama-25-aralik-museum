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
        public static void Footing()
        {
            var main=OutsideRooms();
            folder=Path.Combine("Logs","feet",Arg("-tourTag")??"latest");
            Directory.CreateDirectory(folder);
            var cc=main.GetRootGameObjects().Single(o=>o.name=="Museum visitor").GetComponent<CharacterController>();
            var actor=cc.GetComponentInChildren<Animator>();
            var walk=actor.GetComponent<VisitorWalk>();
            var cam=Camera(main,0,1024,640);
            var skins=cc.GetComponentsInChildren<SkinnedMeshRenderer>();
            foreach(var r in cc.GetComponentsInChildren<Renderer>())r.forceRenderingOff=false;
            actor.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            actor.Rebind();
            typeof(VisitorWalk).GetMethod("Awake",Any).Invoke(walk,null);
            typeof(VisitorWalk).GetMethod("Settle",Any).Invoke(walk,null);
            var ankleL=actor.GetBoneTransform(HumanBodyBones.LeftFoot);
            var ankleR=actor.GetBoneTransform(HumanBodyBones.RightFoot);
            var motion=new VisitorGrounding();
            motion.Bind(actor);
            cc.enabled=true;
            var motor=new VisitorMotor(cc);
            var baked=new Mesh();
            var vertices=new System.Collections.Generic.List<Vector3>();
            var log=new StringBuilder("time,x,y,z,ankleL,ankleR,soleL,soleR,contactL,contactR,minTread\n");
            void Sample(int tick)
            {
                var left=ankleL.position;var right=ankleR.position;
                var a=left;var b=right;float bottom=99f;
                foreach(var skin in skins)
                {
                    if(!skin.enabled || !skin.sharedMesh || skin.bounds.min.y>cc.transform.position.y+.48f)continue;
                    skin.BakeMesh(baked);
                    baked.GetVertices(vertices);
                    var world=skin.transform.localToWorldMatrix;
                    foreach(var v in vertices)
                    {
                        var p=world.MultiplyPoint3x4(v);
                        if(tick>=1000 && p.y<cc.transform.position.y+.5f)
                        {
                            float tread=p.z>=22?-1.576f:p.z<18?.024f:-.16f*Mathf.Floor((p.z-18)/.4f)+.004f;
                            bottom=Mathf.Min(bottom,p.y-tread);
                        }
                        if(p.y>=a.y && p.y>=b.y)continue;
                        if((p-left).sqrMagnitude<(p-right).sqrMagnitude)
                        { if(p.y<a.y)a=p; }
                        else if(p.y<b.y)b=p;
                    }
                }
                float Gap(Vector3 q)
                {
                    if(!Physics.Raycast(q+Vector3.up*.45f,Vector3.down,out var hit,1f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))return float.NaN;
                    return q.y-VisitorGrounding.ContactHeight(hit.point);
                }
                var root=cc.transform.position;
                log.AppendLine($"{tick},{root.x:F4},{root.y:F4},{root.z:F4},{Gap(left):F4},{Gap(right):F4},{a.y:F4},{b.y:F4},{Gap(a):F4},{Gap(b):F4},{bottom:F4}");
            }
            void Shot(string name,Vector3 offset,float aim,float angle)
            {
                cam.transform.position=cc.transform.position+offset;
                cam.transform.LookAt(cc.transform.position+Vector3.up*aim);
                cam.fieldOfView=angle;
                Save(cam,name+".jpg",1024,640);
            }
            void Track(int scene,Vector3 origin,float yaw,int frames)
            {
                const float dt=1f/60;
                motor.Teleport(origin,yaw);
                motion.Reset();
                Physics.SyncTransforms();
                for(int f=0;f<frames;f++)
                {
                    motor.Tick(Vector2.up,false,yaw,false,dt);
                    walk.FollowMovement(motor.Velocity,dt);
                    actor.Update(dt);
                    motion.Apply(actor.transform,0,0,true,Physics.DefaultRaycastLayers,dt);
                    if(f%2==0)Sample(f+1000*scene);
                    if(scene==0 && f is 14 or 36 or 64 or 135 or 162 or 260)
                        Shot("kerb"+f,new Vector3(2.25f,.52f,.14f),.52f,34);
                    if(scene==1 && f is 62 or 95 or 130 or 157 or 204 or 256 or 282)
                        Shot("stairs"+f,new Vector3(1.28f,.56f,.73f),.36f,33);
                }
            }
            Track(0,new Vector3(-10,-1.67f,34.7f),180,360);
            Track(1,new Vector3(0,-1.55f,23.6f),180,340);
            Track(2,new Vector3(0,.037f,16.7f),0,340);
            File.WriteAllText(Path.Combine(folder,"feet.csv"),log.ToString());
            Object.DestroyImmediate(baked);Object.DestroyImmediate(cam.gameObject);
        }
    }
}
