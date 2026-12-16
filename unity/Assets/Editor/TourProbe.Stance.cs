using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AntepMuseum.Editor
{
    internal static partial class TourProbe
    {
        public static void EntryTest()
        {
            ShaderUtil.allowAsyncCompilation=false;
            folder=Path.Combine("Logs","access");
            Directory.CreateDirectory(folder);
            var main=EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity",OpenSceneMode.Single);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum00.unity",OpenSceneMode.Additive);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum01.unity",OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            Camera cam=Camera(main,0,1280,720);
            var route=JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var zones=Object.FindObjectsByType<StationAccess>(FindObjectsSortMode.None);
            if(zones.Length!=2) throw new InvalidDataException("Two entrances required");
            foreach(var g in zones)typeof(StationAccess).GetMethod("Awake",Any).Invoke(g,null);
            Physics.SyncTransforms();
            void View(string name,Vector3 from,Vector3 to,float lens)
            {
                cam.transform.position=from;
                cam.transform.LookAt(to);
                cam.fieldOfView=lens;
                Save(cam,name+".jpg",1280,720);
            }
            foreach(var g in zones)
            {
                var z=g.transform.forward;
                var foot=g.barrier.transform.position-Vector3.up*.53f;
                var wait=foot+z*1.23f;
                var near=(route.samples[710].Eye-g.transform.position).magnitude<4;
                if(near) View("booth",route.samples[646].Eye,route.samples[710].Eye+Vector3.down*.24f,65);
                for(int i=0;i<30;i++)g.Step(wait,.0167f);
                if(!g.barrier.enabled || !g.exitStop.enabled || g.CanTap(foot-z*2) || !g.CanTap(wait))
                    throw new InvalidDataException("Approach side");
                if(near) View("reader",wait+z*.63f+Vector3.up*1.61f,g.reader.position,58);
                if(!g.Tap(wait)||g.Tap(wait))throw new InvalidDataException("Read exactly once");
                for(int i=0;i<28;i++)g.Step(wait,1f/60);
                if(g.barrier.enabled || !g.accepted.gameObject.activeSelf || !g.card.gameObject.activeSelf)
                    throw new InvalidDataException("Read did not unlock");
                if(near)View("accepted",wait+z*.63f+Vector3.up*1.61f,g.reader.position,58);
                for(int i=0;i<240;i++)g.Step(foot,1f/60);
                if(g.barrier.enabled)throw new InvalidDataException("Premature close");
                for(int i=0;i<60;i++)g.Step(foot-z*1.26f,1f/60);
                if(!g.barrier.enabled || g.exitStop.enabled)throw new InvalidDataException("Re-lock or egress failed");
                if(Quaternion.Angle(g.exitArm.localRotation,Quaternion.identity)<80)throw new InvalidDataException("No free exit");
                Debug.Log("Station card passed: no activation from platform, accepted once, gate held until clear, automatic exit.");
            }
        }

        public static void CastBalance()
        {
            var main=EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity",OpenSceneMode.Single);
            var shots=new System.Text.StringBuilder("role,mode,before_lean,after_lean,before_height_difference_mm,after_height_difference_mm\n");
            int count=0;
            foreach(string prefab in Directory.GetFiles("Assets/Art/People","*.prefab",SearchOption.AllDirectories))
            {
                var person=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(prefab));
                var animator=person.GetComponent<Animator>();
                if(!animator || !animator.isHuman){Object.DestroyImmediate(person);continue;}
                var driver=person.AddComponent<VisitorWalk>();
                driver.Configure(true,301,new VisitorGait(),1.56f);
                animator.runtimeAnimatorController=AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Art/People/Motion/Standing.overrideController");
                animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;animator.Rebind();
                var ground=new VisitorGrounding();
                ground.Bind(animator);
                Vector3 Joint(HumanBodyBones b)=>animator.GetBoneTransform(b).position;
                float Tilt()
                {
                    Vector3 v=Joint(HumanBodyBones.Neck)-Joint(HumanBodyBones.Hips);
                    return Mathf.Abs(Mathf.Atan2(Vector3.Dot(v,animator.transform.right),v.y)*Mathf.Rad2Deg);
                }
                float Gap()=>1000*Mathf.Abs(Joint(HumanBodyBones.RightUpperArm).y-Joint(HumanBodyBones.LeftUpperArm).y);
                foreach(string mode in new[]{"Locomotion","Talk"})
                {
                    float a=0,b=0,c=0,d=0;
                    for(int k=0;k<36;k++)
                    {
                        animator.Play(mode,0,k/36f);
                        animator.Update(0);
                        a=Mathf.Max(a,Tilt()); c=Mathf.Max(c,Gap());
                        ground.Apply(animator.transform,0,0,false,Physics.DefaultRaycastLayers,1f/30f);
                        b=Mathf.Max(b,Tilt()); d=Mathf.Max(d,Gap());
                    }
                    shots.AppendLine(System.FormattableString.Invariant($"{Path.GetFileNameWithoutExtension(prefab)},{mode},{a:F2},{b:F2},{c:F2},{d:F2}"));
                    count++;
                }
                Object.DestroyImmediate(person);
            }
            File.WriteAllText("Logs/cast-balance.csv",shots.ToString());
            Debug.Log($"Balance: {count} idle / dialogue checks across {count/2} rigs.");
        }

        public static void Stance()
        {
            ShaderUtil.allowAsyncCompilation=false;
            folder=Path.Combine("Logs","stance",Arg("-tourTag")??"measure");
            Directory.CreateDirectory(folder);
            var main=EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity",OpenSceneMode.Single);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum00.unity",OpenSceneMode.Additive);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum01.unity",OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            Camera cam=Camera(main,0,720,960);
            var owner=main.GetRootGameObjects().Single(o=>o.name=="Museum visitor");
            var fig=owner.GetComponentInChildren<Animator>();
            var route=JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var pos=route.samples[582].Eye-Vector3.up*route.eyeHeight;
            owner.transform.SetPositionAndRotation(pos,Quaternion.LookRotation(route.PlatformForward));
            var aim=pos+Vector3.up*.92f;
            foreach(var r in owner.GetComponentsInChildren<Renderer>())r.forceRenderingOff=false;
            fig.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            fig.Rebind();
            var solver=new VisitorGrounding();
            solver.Bind(fig);
            Vector3 AtBone(HumanBodyBones bone)=>fig.GetBoneTransform(bone).position;
            var lines = new System.Text.StringBuilder("adjusted,frame,trunk_deg,shoulders_mm,hips_mm,head_offset_mm\n");
            foreach(bool correct in new[]{false,true})
            {
                solver.Reset();
                for(int i=0;i<120;i++)
                {
                    fig.Play("Locomotion",0,(float)i/120f);
                    fig.Update(0);
                    if(correct)solver.Apply(fig.transform,0,0,true,Physics.DefaultRaycastLayers,1f/48f);
                    Vector3 spine=AtBone(HumanBodyBones.Neck)-AtBone(HumanBodyBones.Hips);
                    float lean=Mathf.Atan2(Vector3.Dot(spine,owner.transform.right),spine.y)*Mathf.Rad2Deg;
                    float shoulders=1000*(AtBone(HumanBodyBones.RightUpperArm)-AtBone(HumanBodyBones.LeftUpperArm)).y;
                    float hips=1000*(AtBone(HumanBodyBones.RightUpperLeg)-AtBone(HumanBodyBones.LeftUpperLeg)).y;
                    Vector3 head=AtBone(HumanBodyBones.Head)-(AtBone(HumanBodyBones.LeftFoot)+AtBone(HumanBodyBones.RightFoot))*.5f;
                    lines.AppendLine(System.FormattableString.Invariant($"{correct},{i},{lean:F3},{shoulders:F3},{hips:F3},{Vector3.Dot(head,owner.transform.right)*1000:F3}"));
                    if(i!=20)continue;
                    foreach(var skin in fig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        skin.forceMatrixRecalculationPerRender=true;
                        skin.enabled=false;
                        skin.enabled=true;
                    }
                    foreach(int side in new[]{1,-1})
                    {
                        cam.transform.position=aim+owner.transform.forward*side*3.7f;
                        cam.transform.LookAt(aim);
                        cam.fieldOfView=34;
                        Save(cam,(correct?"after":"before")+(side>0?"-front.jpg":"-back.jpg"),720,960);
                    }
                }
            }
            File.WriteAllText(Path.Combine(folder,"stance.csv"),lines.ToString());
            Object.DestroyImmediate(cam.gameObject);
        }
    }
}
