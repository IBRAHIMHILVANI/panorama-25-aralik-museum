using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    internal static partial class TourProbe
    {
        public static void IntersectionTest()
        {
            var main=EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity",OpenSceneMode.Single);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum00.unity",OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            var crossing=Object.FindFirstObjectByType<Intersection>();
            if(!crossing || !crossing.lamps || crossing.flows.Length!=3)
                throw new InvalidDataException("Missing traffic rig");
            var route=JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var scenario=typeof(Intersection).GetMethod("Awake",Any);
            var start=route.samples[322].Eye;
            foreach(int hz in new[]{30,60,120})
            {
                typeof(Intersection).GetField("clock",Any).SetValue(crossing,0f);
                scenario.Invoke(crossing,null);
                int greens=0;
                float clearance=float.PositiveInfinity;
                for(int tick=0;tick<110*hz;tick++)
                {
                    float secs=tick/(float)hz;
                    int i=Mathf.Clamp(322+(int)(secs*24f),322,1850);
                    var p=route.samples[i].Eye-Vector3.up*route.eyeHeight;
                    crossing.Tick(1f/hz,p);
                    if(i>998 && i<1475)
                    {
                        if(crossing.Phase<42 || crossing.Phase>=53)
                            throw new InvalidDataException("WALK is off on the guided crossing at "+i);
                        foreach(var lane in crossing.flows)
                            clearance=Mathf.Min(clearance,Vector3.Distance(lane.vehicle.position,p));
                    }
                    if(crossing.Phase>=21 && crossing.Phase<37)greens++;
                }
                if(clearance<3.7f || greens==0)throw new InvalidDataException("Traffic clearance or phase error");
                Debug.Log($"CROSSING {hz} Hz: pedestrian phase held, nearest vehicle centre {clearance:F2} m, traffic resumed.");
            }
            EntryTest();
        }

        // Repeatable cameras, always with BOTH outdoor scenes loaded. No changes saved.
        public static void Approach()
        {
            ShaderUtil.allowAsyncCompilation = false;
            folder = Path.Combine("Logs", "approach", Arg("-tourTag") ?? "latest");
            Directory.CreateDirectory(folder);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum00.unity", OpenSceneMode.Additive);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum01.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            var coach = Object.FindFirstObjectByType<TramArrival>();
            typeof(TramArrival).GetField("ready", Any).SetValue(coach,true);
            foreach (var side in new[] { "left", "right" })
                typeof(TramArrival).GetField(side + "Closed", Any).SetValue(coach, ((Transform)typeof(TramArrival).GetField(side + "Door", Any).GetValue(coach)).localPosition);
            coach.SkipArrival();
            Physics.SyncTransforms();
            var camera = Camera(main, 0, 1280, 720);
            camera.farClipPlane=735f;
            void At(string id, int i, float turn, float tilt, float fov)
            {
                Vector3 look = Vector3.ProjectOnPlane(route.samples[i].Look - route.samples[i].Eye, Vector3.up);
                camera.transform.SetPositionAndRotation(route.samples[i].Eye, Quaternion.LookRotation(look) * Quaternion.Euler(tilt, turn, 0));
                camera.fieldOfView = fov;
                Save(camera, id + ".jpg", 1280, 720);
            }
            foreach (var a in Object.FindObjectsByType<Animator>(FindObjectsSortMode.None))
            {
                if (!a || !a.runtimeAnimatorController || !a.isHuman) continue;
                a.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                a.Rebind();
                var actor=a.GetComponent<VisitorWalk>();
                bool onSeat=actor && actor.WaitingOnBench;
                a.SetBool(VisitorMotion.Seated,onSeat);
                a.Play(onSeat?VisitorMotion.Sit:VisitorMotion.Locomotion,0,Mathf.Repeat(a.transform.position.x*.193f,1));
                a.Update(.03f);
                if(actor && !onSeat)
                {
                    var solver=new VisitorGrounding();solver.Bind(a);
                    solver.Apply(a.transform,0,0,false,Physics.DefaultRaycastLayers,.03f);
                }
            }
            foreach (int i in new[] { 322, 405, 600, 790, 878, 1140, 1650, 2120, 2490, 2550, 2786, 2900 })
                At($"view-{i}", i, 0, 3, 66);
            At("west",2512,178,4,47);
            At("east",2370,-1,6,46);
            At("bench-approach",510,-76,6,32);
            At("kiosk",640,0,3,62);
            At("validators",782,181,5,62);
            At("opposite", 510, -85, 3, 48);
            At("seat", 526, 55, 13, 60);
            At("garden", 640, -70, 0, 36);
            At("facade", 790, -22, -2, 22);
            camera.transform.position=new Vector3(-152f,52f,135f);
            camera.transform.LookAt(new Vector3(-115f,-1.4f,174f));
            camera.fieldOfView=68;
            Save(camera,"aerial.jpg",1280,720);
            At("junction", 1500, -5, -1, 33);
            At("reference", 490, -15, 0, 42);
            // Anchor comparison photos to a metre position and a true bearing.
            void GeoShot(string label,float e,float n,float bearing,float tilt,float lens,float h=1.7f)
            {
                Vector3 east=new(.642788f,0,-.766044f), north=new(.766044f,0,.642788f);
                var look=north*Mathf.Cos(bearing*Mathf.Deg2Rad)+east*Mathf.Sin(bearing*Mathf.Deg2Rad);
                camera.transform.SetPositionAndRotation(new Vector3(-137.886f,h-1.73f,172.853f)+e*east+n*north,
                    Quaternion.LookRotation(look)*Quaternion.Euler(tilt,0,0));
                camera.fieldOfView=lens;
                Save(camera,label+".jpg",1280,720);
            }
            GeoShot("depo",167,-68,114,-4,45);
            GeoShot("depo-corner",189,-69,129,-7,49);
            GeoShot("square",26,-16,261,-2,45);
            GeoShot("bank",187,14,17,-3,44);
            GeoShot("crossing",67,-20,143,4,53);
            GeoShot("bridge",139,-6,64,0,43);
            GeoShot("junction-plan",78,-16,0,89,59,72);
            GeoShot("citadel",6,-1,91,-2,21,2);
            // Hold straight ahead continuously, without WalkTestSteer's automatic yaw.
            var visitor = main.GetRootGameObjects().Single(o => o.name == "Museum visitor");
            var body = visitor.GetComponent<CharacterController>();
            body.enabled = true;
            var motor = new VisitorMotor(body);
            var yaw = Quaternion.LookRotation(route.PlatformForward).eulerAngles.y;
            var start = route.samples[MuseumRoute.Platform].Eye - Vector3.up * (route.eyeHeight - .045f);
            foreach (int hz in new[] { 30, 60, 120 })
            {
                motor.Teleport(start, yaw);
                Physics.SyncTransforms();
                for (int j = 0; j < hz * 37; j++) motor.Tick(Vector2.up, false, yaw, false, 1f/hz);
                Vector3 v = visitor.transform.position - start;
                float advance = Vector3.Dot(v, route.PlatformForward);
                Debug.Log($"STRAIGHT {hz} Hz: {advance:F2} m, grounded={motor.Grounded}, position {visitor.transform.position}");
                if (advance < 50 || !motor.Grounded) throw new InvalidDataException($"Platform walk at {hz} Hz stopped after {advance:F2} m.");
            }
            Object.DestroyImmediate(camera.gameObject);
        }
    }
}
