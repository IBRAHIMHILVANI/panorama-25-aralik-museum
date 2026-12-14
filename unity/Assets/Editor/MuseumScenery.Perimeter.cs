using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

namespace AntepMuseum.Editor
{
    internal static partial class MuseumScenery
    {
        [MenuItem("Antep Museum/Exterior/Rebuild pedestrian surfaces")]
        public static void RefitPerimeter()
        {
            for(int room=0;room<=1;room++)
            {
                var scene=EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{room:00}.unity",OpenSceneMode.Single);
                var root=scene.GetRootGameObjects().Single(g=>g.transform.Find(Container)).transform;
                Perimeter(root,room);
                AssetDatabase.SaveAssets();
                if(!EditorSceneManager.SaveScene(scene))throw new IOException(scene.path);
            }
        }

        public static void PerimeterTest()
        {
            RefitPerimeter();
            TourProbe.Perimeter();
            RouteProbe.Run();
        }

        private static void Perimeter(Transform root,int room)
        {
            var parent=root.Find(Container);
            var old=parent.Find("Pedestrian surfaces");
            if(old)Object.DestroyImmediate(old.gameObject);
            // Old scene files contain detached, invisible spans at the scene root.
            // Remove only those generated spans. The imported reference meshes stay disabled.
            foreach(var g in root.gameObject.scene.GetRootGameObjects())
            {
                if(g.name.StartsWith("NAV_Boundary_Site_") && g.name.Contains(" span ") && g.GetComponent<BoxCollider>())
                {
                    Object.DestroyImmediate(g);
                    continue;
                }
                foreach(var col in g.GetComponentsInChildren<Collider>(true))
                {
                    if(col.name.StartsWith("NAV_Boundary_Site_"))col.enabled=false;
                    // A legacy bounding box for the display at the top
                    // extended 90 cm into the flight itself.
                    if(col.name.StartsWith("NAV_Entrance_") && col is MeshCollider)
                        col.enabled=false;
                }
            }
            var group=new GameObject("Pedestrian surfaces").transform;
            group.SetParent(parent,false);
            var parts=new ArrivalParts(root,group);
            if(room==0)parts.ContactSurfaces();
            else parts.Shell();
        }

        private sealed partial class ArrivalParts
        {
#pragma warning disable CS0649
            [Serializable] private sealed class Outline
            {
                public float[] west,rear,drum,link,pavement,kerbs,foundation;
            }
#pragma warning restore CS0649
            private static Vector3 Plan(float[] xy,int i,float h=0)=>new(xy[i],h,xy[i+1]);
            private static Outline SiteOutline()=>JsonUtility.FromJson<Outline>(File.ReadAllText("Assets/Editor/MuseumPerimeter.json"));

            public void ContactSurfaces()
            {
                // Continue the dry hardscape in any small gaps between the
                // road, kerb returns and the plaza. Keep mapped grass beds.
                var baseStone=Finish("Perimeter hardscape","granite-light-photo",C(0x9f9e9b),1.25f,.27f,.14f,.15f,.19f,.10f,0);
                baseStone.SetFloat("_Cull",0);EditorUtility.SetDirty(baseStone);
                foreach(var r in source.Where(r=>r.name.StartsWith("Outdoor_Ground_")))r.sharedMaterial=baseStone;
                // These two large stone surfaces were drawn above the contact surface.
                // Their normals vary with the bend in the road, so cook an upward-only copy.
                foreach(var name in new[]{"Stone apron","Derekenarı stone road"})
                {
                    var r=Part(name);
                    var mf=r.GetComponent<MeshFilter>();
                    var v=mf.sharedMesh.vertices;
                    var src=mf.sharedMesh.triangles;
                    var walk=new Shape();
                    for(int i=0;i<src.Length;i+=3)
                    {
                        var a=mf.transform.TransformPoint(v[src[i]]);
                        var b=mf.transform.TransformPoint(v[src[i+1]]);
                        var c=mf.transform.TransformPoint(v[src[i+2]]);
                        GroundTriangle(walk,a,b,c,Color.white);
                    }
                    var col=new GameObject(name+" contact",typeof(MeshCollider)).GetComponent<MeshCollider>();
                    col.transform.SetParent(host,false);
                    col.sharedMesh=Store(walk,"Perimeter "+name);
                }
            }

            private static void GroundTriangle(Shape mesh,Vector3 a,Vector3 b,Vector3 c,Color colour)
            {
                var normal=Vector3.Cross(b-a,c-a);
                if(normal.sqrMagnitude<1e-10f)return;
                if(normal.y<0)(b,c)=(c,b);
                int first=mesh.points.Count;
                mesh.points.Add(a);mesh.points.Add(b);mesh.points.Add(c);
                for(int k=0;k<3;k++)
                {
                    mesh.triangles.Add(first+k);
                    mesh.normals.Add(U);
                    mesh.colours.Add(colour);
                    var pos=mesh.points[first+k];
                    mesh.uv.Add(new Vector2(pos.x,pos.z)/1.20f);
                }
            }

            public void Shell()
            {
                var map=SiteOutline();
                // Make the landing clear right across the width of the stairs.
                // Place the exhibit beside the passage and fit the collision
                // shape to its rendered extent, including on a second bake.
                var display=source.Where(r=>r.name.StartsWith("Exterior_Entrance_")).ToArray();
                if(display.Length>0)
                {
                    var bounds=display[0].bounds;
                    foreach(var part in display)bounds.Encapsulate(part.bounds);
                    var shift=new Vector3(3.92f-bounds.max.x,0,16.34f-bounds.max.z);
                    foreach(var part in display)part.transform.position+=shift;
                    Solid(bounds.center+shift,Vector3.right,bounds.size,"Landing display");
                }
                var baseMesh=new Shape();
                var apron=new Shape();
                const float surface=-1.587f;
                void Lay(float[] list,float height,Shape dest,Color tint)
                {
                    for(int i=0;i<list.Length;i+=6)
                        GroundTriangle(dest,Plan(list,i,height),Plan(list,i+2,height),Plan(list,i+4,height),tint);
                }
                Lay(map.foundation,-1.755f,baseMesh,Tint(0xaaa59e));
                Lay(map.pavement,surface,apron,Tint(0xe0ded8));
                for(int i=0;i<map.kerbs.Length;i+=4)
                {
                    var a=Plan(map.kerbs,i,surface);
                    var b=Plan(map.kerbs,i+2,surface);
                    if((a-b).sqrMagnitude<.0001f)continue;
                    var n=Vector3.Cross(U,(b-a).normalized);
                    var foot=.175f*n-.171f*U;
                    GroundTriangle(apron,a,b,b+foot,silver);
                    GroundTriangle(apron,a,b+foot,a+foot,silver);
                }
                void Surface(Shape mesh,string label)
                {
                    Textured(mesh,label,"granite-light-photo-albedo",.85f,false);
                    var piece=host.Find("Architecture "+label);
                    var mat=piece.GetComponent<MeshRenderer>().sharedMaterial;
                    mat.SetFloat("_Paving",1);
                    EditorUtility.SetDirty(mat);
                    piece.gameObject.AddComponent<MeshCollider>().sharedMesh=piece.GetComponent<MeshFilter>().sharedMesh;
                }
                Surface(baseMesh,"perimeter bedding");
                Surface(apron,"perimeter paving");
                // The passage remains open across the FULL stair. The front wall
                // follows the sawtooth of the glazing behind the columns.
                var infill=new Shape();
                var mullions=new Shape();
                void Segment(Vector3 a,Vector3 b,bool face)
                {
                    Vector3 delta=b-a;
                    float len=delta.magnitude;
                    if(len<.005f)return;
                    var x=delta/len;
                    var n=Vector3.Cross(x,U);
                    Vector3 centre=(a+b)*.5f;
                    Solid(centre+U*1.42f-n*.099f,x,new Vector3(len+.085f,6.68f,.205f),"Museum wall");
                    if(!face)return;
                    Slab(mullions,centre+U*.27f-n*.09f,x,len+.075f,4.23f,.18f,Tint(0x4c5054));
                    Slab(mullions,centre+U*2.34f,x,len+.19f,.24f,.46f,charcoal);
                    const float height=6.73f;
                    Slab(mullions,centre+U*(2.4f+height*.5f)-n*.17f,x,len+.21f,height,.31f,Tint(0x9f9786));
                    int bays=Mathf.Max(1,Mathf.RoundToInt(len/2.09f));
                    for(int j=0;j<bays;j++)
                    {
                        var l=Vector3.Lerp(a,b,j/(float)bays);
                        var r=Vector3.Lerp(a,b,(j+1)/(float)bays);
                        for(int k=0;k<4;k++)
                        {
                            float y=2.42f+k*height*.25f;
                            float u=(j%4)*.25f,v=k*.25f;
                            PanelUV(infill,l+U*y+n*.012f,r+U*y+n*.012f,height*.25f-.015f,
                                Tint(0xece4da)*R(.91f,1.03f),u,v,u+.25f,v+.25f);
                        }
                        Slab(mullions,l+U*.35f+n*.015f,x,.081f,3.77f,.065f,charcoal);
                        Slab(mullions,(l+r)*.5f-U*1.325f,x,(l-r).magnitude,.5f,.17f,Tint(0x747372));
                    }
                    Slab(mullions,centre+U*(2.45f+height),x,len+.13f,.121f,.68f,charcoal);
                }
                void Chain(float[] points,bool face,bool seams=false)
                {
                    for(int i=0;i+3<points.Length;i+=2)
                    {
                        var a=Plan(points,i);
                        var b=Plan(points,i+2);
                        Segment(a,b,face || (seams && i%4==2 && i>=6));
                    }
                }
                Chain(map.west,false,true);
                Chain(map.rear,true);
                Chain(map.drum,false);
                Chain(map.link,true);
                Segment(new Vector3(10.75f,0,18.12f),new Vector3(4.21f,0,18.12f),false);
                // Close the underside of the two beds against the stair cheeks.
                foreach(int side in new[]{-1,1})
                {
                    Slab(mullions,new Vector3(side*5.22f,-1.18f,19.37f),Vector3.right,1.63f,.854f,2.20f,Tint(0x575653));
                    Solid(new Vector3(side*5.22f,-1.18f,19.37f),Vector3.right,new Vector3(1.63f,.86f,2.2f),"Plinth");
                }
                Textured(infill,"perimeter sandstone","cladding-sand-albedo");
                Textured(mullions,"perimeter base");
                Debug.Log($"PERIMETER: {apron.Triangles} paving triangles, {host.GetComponentsInChildren<BoxCollider>().Length} wall pieces");
            }
        }
    }
}
