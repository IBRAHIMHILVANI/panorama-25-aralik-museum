using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
namespace AntepMuseum.Editor
{
    internal static partial class TourProbe
    {
        public static void StreetFilm()
        {
            ShaderUtil.allowAsyncCompilation=false;
            var main=EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity",OpenSceneMode.Single);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum00.unity",OpenSceneMode.Additive);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum01.unity",OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            var train=Object.FindFirstObjectByType<TramArrival>();
            typeof(TramArrival).GetField("ready",Any).SetValue(train,true);
            foreach(string name in new[]{"left","right"})
                typeof(TramArrival).GetField(name+"Closed",Any).SetValue(train,((Transform)typeof(TramArrival).GetField(name+"Door",Any).GetValue(train)).localPosition);
            train.SkipArrival();
            var signals=Object.FindFirstObjectByType<Intersection>();
            typeof(Intersection).GetMethod("Awake",Any).Invoke(signals,null);
            var actors=Object.FindObjectsByType<Animator>(FindObjectsSortMode.None);
            foreach(var a in actors)
            {
                if(!a || !a.isHuman || !a.runtimeAnimatorController)continue;
                a.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                a.Rebind();
                var actor=a.GetComponent<VisitorWalk>();
                bool seat=actor && actor.WaitingOnBench;
                a.SetBool(VisitorMotion.Seated,seat);
                a.Play(seat?VisitorMotion.Sit:VisitorMotion.Locomotion,0,Mathf.Repeat(a.transform.position.x*.193f,1));
                a.Update(.03f);
            }
            Physics.SyncTransforms();
            bool preview=Arg("-tourTag")=="preview";
            int w=preview?960:1920,h=preview?540:1080;
            var cam=Camera(main,0,w,h);
            var target=RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            cam.targetTexture=target;
            var texture=new Texture2D(w,h,TextureFormat.RGB24,false);
            var lights=Object.FindObjectsByType<MuseumLighting>(FindObjectsSortMode.None);
            Vector3 east=new(.642788f,0,-.766044f),north=new(.766044f,0,.642788f);
            Vector3 Eye(float x,float y,float z)=>new Vector3(-137.886f,z-1.73f,172.853f)+x*east+y*north;
            var output="../"+(preview?"contact":"film/broll");
            Directory.CreateDirectory(output);
            int frame=0;
            var dummy=Eye(-7,2,1);
            for(int i=0;i<9*24;i++)signals.Tick(1f/24,dummy);
            void Shot(Vector3 from,Vector3 to,float hdg0,float hdg1,float pitch0,float pitch1,float lens,float seconds)
            {
                int steps=preview?3:(int)(seconds*24);
                for(int f=0;f<steps;f++)
                {
                    float t=f/(float)(steps-1);
                    float s=.56f*t+.44f*Mathf.SmoothStep(0,1,t);
                    float heading=Mathf.Lerp(hdg0,hdg1,s)*Mathf.Deg2Rad;
                    var dir=north*Mathf.Cos(heading)+east*Mathf.Sin(heading);
                    cam.transform.SetPositionAndRotation(Vector3.Lerp(from,to,s),Quaternion.LookRotation(dir)*Quaternion.Euler(Mathf.Lerp(pitch0,pitch1,s),0,0));
                    cam.fieldOfView=lens;
                    foreach(var l in lights)l.Focus(cam.transform.position);
                    signals.Tick(1f/24,dummy);
                    if(!preview)foreach(var a in actors)if(a && a.runtimeAnimatorController && a.isHuman)a.Update(1f/24);
                    if(f==0)cam.Render();
                    cam.Render();
                    RenderTexture.active=target;
                    texture.ReadPixels(new Rect(0,0,w,h),0,0,false);
                    RenderTexture.active=null;
                    File.WriteAllBytes(Path.Combine(output,$"{frame++:0000}.jpg"),texture.EncodeToJPG(94));
                }
                Debug.Log($"FILM shot ends {frame}");
            }
            Shot(Eye(2.2f,.17f,2.07f),Eye(4,-.21f,2.07f),87,94,-2,-.6f,26,4);
            Shot(Eye(37,-12,1.94f),Eye(42,-13.6f,1.88f),104,92,2,1,37,5);
            Shot(Eye(63,-42,38),Eye(78,-42,50),27,3,51,58,55,5);
            Shot(Eye(66.7f,-31.25f,1.83f),Eye(68.35f,-31.3f,1.83f),100,122,2,1,44,5);
            Shot(Eye(141,-6,1.94f),Eye(147,-3.1f,1.87f),68,84,-.5f,-2,38,5);
            Shot(Eye(160,-67,2.15f),Eye(166,-67.7f,2.15f),108,117,-4,-3,37,5);
            Shot(Eye(182,-70,2.02f),Eye(187,-70.5f,2.04f),124,144,-8,-9,43,5);
            Shot(Eye(189,17.6f,1.91f),Eye(193,19.3f,1.91f),153,132,-3,-4,54,5);
            cam.targetTexture=null;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(cam.gameObject);
        }
    }
}
