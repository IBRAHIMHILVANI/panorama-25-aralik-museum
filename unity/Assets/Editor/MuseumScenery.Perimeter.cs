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

        [MenuItem("Antep Museum/Exterior/Polish exterior and courtyard")]
        public static void PolishExterior()
        {
            ApplyGaziantepSky();
            for (int room = 0; room <= 1; room++)
            {
                var scene = EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{room:00}.unity", OpenSceneMode.Single);
                var root = scene.GetRootGameObjects().Single(g => g.transform.Find(Container)).transform;
                if (room == 1) Dress(root, room);
                Arrival(root, room);
                AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException(scene.path);
            }
            TourProbe.Perimeter();
            RouteProbe.Run();
        }

        private static void ApplyGaziantepSky()
        {
            var shader = Shader.Find("Antep Museum/Exterior/Gaziantep Sky");
            if (!shader || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("Check GaziantepSky shader");
            const string skyPath = "Assets/CampaignStage/GaziantepSky.mat";
            var sky = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
            if (!sky)
            {
                sky = new Material(shader);
                AssetDatabase.CreateAsset(sky, skyPath);
            }
            else
            {
                sky.shader = shader;
            }
            sky.SetColor("_ZenithColor", new Color(0.24f, 0.46f, 0.78f, 1f));
            sky.SetColor("_HorizonColor", new Color(0.76f, 0.85f, 0.94f, 1f));
            sky.SetColor("_GroundColor", new Color(0.48f, 0.45f, 0.40f, 1f));
            sky.SetColor("_SunTint", new Color(1.0f, 0.94f, 0.80f, 1f));
            sky.SetFloat("_SunSize", 0.038f);
            sky.SetFloat("_Exposure", 1.12f);
            sky.SetFloat("_CloudCoverage", 0.50f);
            sky.SetFloat("_CloudSoftness", 0.28f);
            sky.SetFloat("_CloudSpeed", 0.0045f);
            EditorUtility.SetDirty(sky);
            AssetDatabase.SaveAssets();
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
                Lay(map.pavement,surface,apron,Tint(0xf0ede6));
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
                CloseCourtyardRight(infill, mullions);
                SmoothRotunda();
                Textured(infill,"perimeter sandstone","cladding-sand-albedo");
                Textured(mullions,"perimeter base");
                Debug.Log($"PERIMETER: {apron.Triangles} paving triangles, {host.GetComponentsInChildren<BoxCollider>().Length} wall pieces");
            }

            // Encloses the open southern courtyard gap immediately to the right of the flag portal
            // (between Portal_Jamb at x=-4.25 and the curved Court_Right wing at x=-19.61)
            // using matching Gaziantep limestone panels, ribbon clerestory windows, charcoal fascia,
            // recessed storefront glazing, and basalt floor infill up to the wall base.
            private void CloseCourtyardRight(Shape infill, Shape mullions)
            {
                Vector3 a = new(-4.18f, 0f, -10.95f);
                Vector3 b = new(-19.72f, 0f, -9.84f);
                Vector3 delta = b - a;
                float len = delta.magnitude;
                Vector3 x = delta / len;                  // runs westward (-X)
                Vector3 n = Vector3.Cross(x, U);          // faces north (-Z), into the courtyard
                Vector3 mid = (a + b) * .5f;

                // Continuous solid collider sealing the courtyard perimeter without touching the main door at z=-12.17.
                Solid(mid + U * 4.15f - n * .16f, x, new Vector3(len + .20f, 8.30f, .34f), "Courtyard south enclosure");

                // Dark recessed storefront backing, smoked glazing, base plinth, and bronze/charcoal mullions (0..2.65m).
                Slab(mullions, mid + U * 1.33f - n * .36f, x, len + .24f, 2.66f, .16f, Tint(0x14171a));
                Slab(mullions, mid + U * .07f - n * .08f, x, len + .20f, .14f, .28f, Tint(0x5a5c5e));
                // Charcoal architectural fascia aligning with Court_Right_Low_Fascia (2.65..3.38m).
                Slab(mullions, mid + U * 3.015f - n * .05f, x, len + .24f, .74f, .38f, charcoal);
                // Structural backing behind the upper limestone facade (3.38..8.25m) + top coping parapet.
                Slab(mullions, mid + U * 5.82f - n * .22f, x, len + .24f, 4.88f, .30f, Tint(0x6c6962));
                Slab(mullions, mid + U * 8.31f - n * .06f, x, len + .26f, .14f, .48f, charcoal);

                // Recessed dark ribbon glazing + storefront glass mesh with realistic glossy tint.
                var glass = new Shape();
                int bays = 10;
                for (int j = 0; j < bays; j++)
                {
                    Vector3 l = Vector3.Lerp(a, b, j / (float)bays);
                    Vector3 r = Vector3.Lerp(a, b, (j + 1) / (float)bays);
                    Vector3 bayMid = (l + r) * .5f;
                    float bayW = (r - l).magnitude;

                    // Ground-level shopfront pane + bronze/charcoal vertical mullion.
                    PanelUV(glass, l + U * .14f - n * .06f, r + U * .14f - n * .06f, 2.51f, Color.white, 0, 0, 1, 1);
                    Slab(mullions, l + U * 1.38f + n * .01f, x, .065f, 2.54f, .08f, Tint(0x3a362e));

                    // Upper ribbon window band (bays 2..7, y=4.56..6.04m matching Court_Right_Window).
                    bool hasWindow = j >= 2 && j <= 7;
                    if (hasWindow)
                    {
                        PanelUV(glass, l + U * 4.56f - n * .08f, r + U * 4.56f - n * .08f, 1.48f, Color.white, 0, 0, 1, 1);
                        Slab(mullions, l + U * 5.30f - n * .02f, x, .055f, 1.50f, .07f, charcoal);
                        Slab(mullions, bayMid + U * 4.54f - n * .02f, x, bayW, .06f, .14f, charcoal);
                        Slab(mullions, bayMid + U * 6.06f - n * .02f, x, bayW, .06f, .14f, charcoal);
                    }

                    // Limestone cladding panels matching Court_Right_Stone (3.38..4.55m and 6.05..8.25m, or full height).
                    (float y0, float y1)[] spans = hasWindow
                        ? new[] { (3.38f, 4.54f), (6.06f, 7.15f), (7.16f, 8.24f) }
                        : new[] { (3.38f, 4.54f), (4.56f, 6.04f), (6.06f, 7.15f), (7.16f, 8.24f) };
                    for (int k = 0; k < spans.Length; k++)
                    {
                        float u0 = (j % 4) * .25f, v0 = (k % 4) * .25f;
                        PanelUV(infill,
                            l + U * spans[k].y0 + n * .02f,
                            r + U * spans[k].y0 + n * .02f,
                            spans[k].y1 - spans[k].y0 - .015f,
                            Tint(0xe8dfd3) * R(.93f, 1.03f), u0, v0, u0 + .25f, v0 + .25f);
                    }
                }
                Slab(mullions, b + U * 1.38f + n * .01f, x, .08f, 2.54f, .09f, Tint(0x3a362e));

                if (glass.Triangles > 0)
                {
                    var gmat = Asset<Material>("Courtyard enclosure glass.mat", () => new Material(Shader.Find("Universal Render Pipeline/Lit")));
                    gmat.shader = Shader.Find("Universal Render Pipeline/Lit");
                    gmat.SetColor("_BaseColor", C(0x162228));
                    gmat.SetFloat("_Metallic", 0.25f);
                    gmat.SetFloat("_Smoothness", 0.88f);
                    gmat.SetFloat("_Cull", 0f);
                    EditorUtility.SetDirty(gmat);
                    Piece(host, "Courtyard enclosure glass", Store(glass, "Perimeter courtyard glass"), gmat, false, true);
                }

                // Dark basalt courtyard floor wedge closing the strip between Court_Slab (z=-11.0) and the new wall (z=-9.84).
                var floorWedge = new Shape();
                Vector3 c0 = new(-4.18f, .024f, -11.45f);
                Vector3 c1 = new(-19.72f, .024f, -11.45f);
                Vector3 c2 = new(-19.72f, .024f, -9.84f);
                Vector3 c3 = new(-4.18f, .024f, -10.95f);
                GroundTriangle(floorWedge, c0, c1, c2, Tint(0x3a3c3b));
                GroundTriangle(floorWedge, c0, c2, c3, Tint(0x3a3c3b));
                var floorMat = Finish("Perimeter courtyard floor", "basalt-court-photo", C(0x464847), 1.4f, .35f, .18f, .28f, .16f, .10f, 0f);
                floorMat.SetFloat("_Cull", 0f);
                EditorUtility.SetDirty(floorMat);
                var floorMesh = Store(floorWedge, "Perimeter courtyard floor");
                Piece(host, "Courtyard floor infill", floorMesh, floorMat, false, true);
                host.Find("Courtyard floor infill").gameObject.AddComponent<MeshCollider>().sharedMesh = floorMesh;
            }

            // Replaces the flat-shaded imported rotunda lower cylinder with a 120-segment smooth-normal
            // architectural cylinder skin matching build_part01.py ((-26,13) Blender -> (+26,-13) Unity),
            // eliminating vertical facet stripes on the curved dark drum.
            private void SmoothRotunda()
            {
                var orig = source.FirstOrDefault(r => r.name == "Context_Rotunda_Base");
                if (!orig) return;
                orig.enabled = false;

                var mesh = new Mesh { name = "Rotunda smooth base" };
                const int segs = 120;
                const float rOut = 20.22f, rIn = 19.60f, y0 = -1.62f, y1 = 4.22f;
                const float aStart = -Mathf.PI, aEnd = 0.90f;
                var verts = new System.Collections.Generic.List<Vector3>();
                var norms = new System.Collections.Generic.List<Vector3>();
                var uvs = new System.Collections.Generic.List<Vector2>();
                var tris = new System.Collections.Generic.List<int>();

                void AddCyl(float radius, bool outward)
                {
                    int baseIdx = verts.Count;
                    for (int i = 0; i <= segs; i++)
                    {
                        float t = i / (float)segs;
                        float a = Mathf.Lerp(aStart, aEnd, t);
                        float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                        // Blender (-26 + r*cos(a), 13 + r*sin(a), z) -> Unity (+26 - r*cos(a), z, -13 - r*sin(a))
                        float ux = 26f - radius * ca;
                        float uz = -13f - radius * sa;
                        Vector3 n = outward ? new Vector3(-ca, 0f, -sa) : new Vector3(ca, 0f, sa);
                        verts.Add(new Vector3(ux, y0, uz));
                        verts.Add(new Vector3(ux, y1, uz));
                        norms.Add(n);
                        norms.Add(n);
                        uvs.Add(new Vector2(t * 24f, 0f));
                        uvs.Add(new Vector2(t * 24f, 3f));
                    }
                    for (int i = 0; i < segs; i++)
                    {
                        int v0 = baseIdx + i * 2;
                        if (outward)
                        {
                            tris.Add(v0); tris.Add(v0 + 2); tris.Add(v0 + 3);
                            tris.Add(v0); tris.Add(v0 + 3); tris.Add(v0 + 1);
                        }
                        else
                        {
                            tris.Add(v0); tris.Add(v0 + 3); tris.Add(v0 + 2);
                            tris.Add(v0); tris.Add(v0 + 1); tris.Add(v0 + 3);
                        }
                    }
                }
                AddCyl(rOut, true);
                AddCyl(rIn, false);
                mesh.SetVertices(verts);
                mesh.SetNormals(norms);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();

                string assetPath = $"{Folder}/Rotunda smooth base.asset";
                var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
                if (existing) AssetDatabase.DeleteAsset(assetPath);
                AssetDatabase.CreateAsset(mesh, assetPath);

                var mat = orig.sharedMaterial;
                if (!mat) mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/CampaignStage/Materials/01_Stone_Grey.mat");
                Piece(host, "Rotunda smooth base", AssetDatabase.LoadAssetAtPath<Mesh>(assetPath), mat, true, true);
            }
        }
    }
}
