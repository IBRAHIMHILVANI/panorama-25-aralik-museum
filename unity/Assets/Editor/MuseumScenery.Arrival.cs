using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace AntepMuseum.Editor
{
    internal static partial class MuseumScenery
    {
        // Refit only the two exterior scenes. No reimport of the galleries or the story.
        public static void RefitArrival()
        {
            for (int room = 0; room < 2; room++)
            {
                var scene = EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{room:00}.unity", OpenSceneMode.Single);
                var root = scene.GetRootGameObjects().Single(o => o.transform.Find(Container)).transform;
                Arrival(root, room);
                AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Cannot save " + scene.path);
            }
        }

        internal static void Arrival(Transform root, int room)
        {
            var parent = root.Find(Container);
            var previousDistrict=parent.Find("District");
            if(previousDistrict)Object.DestroyImmediate(previousDistrict.gameObject);
            var prev = parent.Find("Arrival");
            if (prev) Object.DestroyImmediate(prev.gameObject);
            var group = new GameObject("Arrival").transform;
            group.SetParent(parent, false);
            var parts = new ArrivalParts(root, group);
            if (room == 0) parts.Station(); else parts.Museum();
            parts.Bake(room);
            if (room==0) District(root);
            Perimeter(root, room);
        }

        // Coordinates are measured from the imported assemblies, so every asset is
        // coincident with its existing collider even when a platform is angled.
        private sealed partial class ArrivalParts
        {
            private readonly Transform host;
            private readonly Renderer[] source;
            private readonly Shape enamel = new(), carGlass = new(), timber = new(), paving = new(), planting = new(), bark = new();
            private readonly Random rng = new(2512);
            private static readonly Vector3 U = Vector3.up;
            private static Color C(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
            private static Color Tint(int rgb) => C(rgb).linear;
            private static float Yaw(Vector3 along) => Mathf.Atan2(-along.z, along.x) * Mathf.Rad2Deg;
            private static readonly Color charcoal = Tint(0x333f46), silver = Tint(0xa3a8a7), white = Tint(0xf6f5ec), ink = Tint(0x172128);
            public ArrivalParts(Transform root, Transform holder)
            {
                host = holder;
                source = root.GetComponentsInChildren<Renderer>(true);
                if (holder.position.sqrMagnitude > .01f || Vector3.Distance(holder.lossyScale, Vector3.one) > .005f)
                    throw new InvalidDataException("Unexpected exterior coordinate frame");
            }

            public void Bake(int room)
            {
                void Mesh(Shape shape, string key, string pack, float size, float relief, float gloss, float metal)
                {
                    if (shape.Triangles == 0) return;
                    string id = $"Arrival {room} {key}";
                    var mat = Finish(id,pack,Color.white,size,.24f,.14f,relief,gloss,.22f,metal);
                    mat.EnableKeyword("_VERTEX_TINT");
                    mat.SetFloat("_VertexTint",1);
                    mat.SetFloat("_Cull",0);
                    Piece(host,id,Store(shape,id),mat,true,true);
                }
                Mesh(enamel,"frames","steel",.78f,.16f,.62f,.28f);
                if (carGlass.Triangles > 0)
                {
                    string gid = $"Arrival {room} car glass";
                    var gmat = Asset<Material>(gid + ".mat", () => new Material(Shader.Find("Universal Render Pipeline/Lit")));
                    gmat.shader = Shader.Find("Universal Render Pipeline/Lit");
                    gmat.SetColor("_BaseColor", C(0x162432));
                    gmat.SetFloat("_Metallic", 0.22f);
                    gmat.SetFloat("_Smoothness", 0.92f);
                    gmat.SetFloat("_Cull", 0f);
                    EditorUtility.SetDirty(gmat);
                    Piece(host, gid, Store(carGlass, gid), gmat, true, true);
                }
                Mesh(timber,"seats","bench-slats-weathered",.65f,.53f,.29f,0);
                Mesh(paving,"stone","paver",1.5f,.5f,.21f,0);
                Mesh(planting,"planting","grass",.35f,.73f,.13f,0);
                Mesh(bark,"bark","bark",.62f,.61f,.18f,0);
                Debug.Log($"Arrival {room}: {enamel.Triangles+carGlass.Triangles+timber.Triangles+paving.Triangles+planting.Triangles+bark.Triangles} triangles");
            }

            private Renderer Part(string id) => source.First(r => r.name == id);
            private static void Slab(Shape mesh, Vector3 p, Vector3 along, float length, float height, float depth, Color color) =>
                mesh.Box(p, new Vector3(length,height,depth)*.5f,Yaw(along),color*.90f,color,true);

            private static void Patch(Shape m, Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color shade) =>
                m.Quad(a,b,c,d,shade,Vector2.zero,Vector2.up,Vector2.one,Vector2.right);

            private static void Rod(Shape mesh, Vector3 a,Vector3 b,float r,float end,Color color, int n=7)
            {
                Vector3 v = (b-a).normalized;
                Vector3 x = Vector3.Cross(v, Mathf.Abs(v.y) > .9f ? Vector3.right : U).normalized;
                Vector3 y = Vector3.Cross(v,x);
                Vector3 P(int j) => x*Mathf.Cos(2*Mathf.PI*j/n)+y*Mathf.Sin(2*Mathf.PI*j/n);
                for (int i=0;i<n;i++)
                {
                    Vector3 u=P(i), w=P(i+1);
                    Patch(mesh,a+r*u,a+r*w,b+end*w,b+end*u,color);
                }
            }
            private void Solid(Vector3 p,Vector3 along,Vector3 size,string name)
            {
                var box = new GameObject(name,typeof(BoxCollider)).GetComponent<BoxCollider>();
                box.transform.SetParent(host,false);
                box.transform.SetPositionAndRotation(p,Quaternion.Euler(0,Yaw(along),0));
                box.size=size;
            }

            private void Seat(Vector3 centre,Vector3 along,Vector3 front,bool onPlatform)
            {
                // IMG_2114: shallow curved five-board seat on tapered cantilever arms.
                float span=onPlatform?1.65f:1.86f;
                for(int j=0;j<5;j++)
                {
                    float depth=(j-2)*.087f;
                    float rise=.013f-.005f*Mathf.Abs(j-2);
                    var at=centre+front*depth+U*(.447f+rise);
                    Slab(timber,at,along,span,.036f,.082f,Tint(j%2==0?0x857a68:0x786f61));
                    foreach(float side in new[]{-1f,1f})
                        enamel.Frustum(at+along*(side*(span*.5f-.055f)),.006f,.018f,.006f,.020f,6,silver,false,true);
                }
                foreach(float side in new[]{-1f,1f})
                {
                    Vector3 end=centre+along*(side*(span*.5f-.019f));
                    Vector3 heel=end-front*.213f;
                    Slab(enamel,end+.422f*U,along,.04f,.045f,.48f,charcoal);
                    Slab(enamel,heel+.288f*U,along,.044f,.257f,.061f,charcoal);
                    Vector3 a=heel+.30f*U,b=end+front*.23f+.395f*U;
                    foreach(float d in new[]{-.019f,.019f})
                    {
                        var e=along*d;
                        Patch(enamel,a+e,b+e,b+e+U*.034f,heel+e+U*.135f,charcoal);
                    }
                    Rod(enamel,b-along*.023f,b+along*.023f,.032f,.032f,charcoal,10);
                    if (!onPlatform) Slab(enamel,heel+U*.1f,along,.065f,.24f,.07f,charcoal);
                }
                Slab(enamel,centre-front*.19f+U*.33f,along,span-.055f,.069f,.072f,charcoal);
                if(onPlatform) foreach(float side in new[]{-1f,1f})
                    Slab(enamel,centre+along*side*.65f-front*.197f+U*.29f,along,.073f,.15f,.069f,charcoal);
                if(!onPlatform) Solid(centre+U*.23f,along,new Vector3(span,.46f,.49f),"Garden bench");
            }

            private void Panel(Vector3 at,Vector3 x,Vector3 front,bool flag,int color)
            {
                Slab(enamel,at,x,.945f,1.94f,.092f,charcoal);
                var p=at+front*.052f;
                Slab(enamel,p,x,.854f,1.856f,.012f,Tint(flag?0xc41225:color));
                p+=front*.009f;
                if (flag)
                {
                    // The vertical banner has its star below the crescent.
                    var o=p+U*.24f;
                    Vector3 Circle(float a,float r) => (x*Mathf.Cos(a)+U*Mathf.Sin(a))*r;
                    for(int i=0;i<40;i++)
                    {
                        float a=i*Mathf.PI/40f,b=(i+1)*Mathf.PI/40f;
                        Patch(enamel,o+Circle(1.48f*a-.755f,.231f),o+Circle(1.48f*b-.755f,.231f),
                            o-U*.073f+Circle(1.16f*b-.251f,.18f),o-U*.073f+Circle(1.16f*a-.251f,.18f),white);
                    }
                    Vector3 star=p-U*.031f;
                    for(int i=0;i<10;i++)
                    {
                        Vector3 Tip(int j) => star+Circle(Mathf.PI*(.5f+j*.2f),j%2==0?.119f:.046f);
                        Patch(enamel,star,Tip(i),Tip(i+1),star,white);
                    }
                }
                else if(color==0x177781)
                {
                    // A printed cultural poster. Face each platform inward and keep the lettering upright.
                    Vector3 across=Vector3.Cross(front,U)*.422f;
                    Patch(posters,p-across-U*.805f,p-across+U*.805f,p+across+U*.805f,p+across-U*.805f,white);
                }
                else
                {
                    // A graphic transit panel without invented timetables or commercial text.
                    var dark = color==0xeec444 ? ink : white;
                    for(int j=0;j<3;j++) Slab(enamel,p+U*(.68f-j*.095f),x,.60f-.10f*j,.038f,.004f,dark);
                    for(int j=0;j<5;j++)
                    {
                        Vector3 a=p+x*(-.30f+.15f*j)-U*(.225f-.085f*j);
                        Slab(enamel,a,x,.075f,.075f,.014f,dark);
                        if(j<4) Rod(enamel,a,a+x*.15f+U*.085f,.012f,.012f,dark,4);
                    }
                    Slab(enamel,p-U*.71f,x,.85f,.24f,.008f,white);
                    Slab(enamel,p-U*.71f+front*.008f,x,.49f,.044f,.005f,ink);
                }
            }

            private void Shelter(int side,int i, Vector3 along)
            {
                string id=side+"_"+i;
                var old=Part("Station_Bench_"+id);
                Vector3 front = Vector3.Cross(along,U)*(side==0?1:-1);
                Vector3 basePt=old.bounds.center;
                basePt.y=old.bounds.min.y;
                old.enabled=false;
                foreach(var item in source.Where(r=>r.name.StartsWith("Station_Bench_"+id+"_",StringComparison.Ordinal)))item.enabled=false;
                Seat(basePt,along,front,true);
                Vector3 back=basePt-front*.565f;
                var panel=Part("Station_Name_Board_"+id);
                var word=Part("Station_Name_"+id);
                panel.enabled=false;
                // Use the existing Turkish lettering, centred on the smaller plaque.
                var sign=back+U*2.23f+front*.044f;
                Slab(enamel,sign,along,1.31f,.364f,.065f,ink);
                word.transform.position += sign+front*.046f-word.bounds.center;
                foreach(float k in new[]{-1f,1f})
                {
                    var foot=back+along*(1.60f*k);
                    Slab(enamel,foot+U*.046f,along,.232f,.11f,.25f,silver);
                    var post=back+along*(.65f*k);
                    Rod(enamel,post,post+U*2.64f,.034f,.034f,charcoal);
                    Slab(enamel,post+U*.035f,along,.136f,.060f,.14f,silver);
                    Slab(enamel,post+front*.18f+U*.314f,along,.05f,.065f,.41f,charcoal);
                    Slab(enamel,post+front*.344f+U*.28f,along,.05f,.22f,.058f,charcoal);
                }
                // Narrow centre light, outer cap rail and side poster cases.
                Slab(enamel,back+front*1.37f+U*2.635f,along,3.16f,.072f,.114f,charcoal);
                Slab(enamel,back+front*1.37f+U*2.592f,along,2.95f,.015f,.062f,white);
                if(i%3!=1) Panel(back+along*1.083f+U*1.315f+front*.05f,along,front,true,0);
                if(i%3!=0 && i!=7) Panel(back-along*1.083f+U*1.315f+front*.05f,along,front,false,i%2==0?0xeec444:0x177781);
                if (i==7)
                {
                    var kiosk=back-along*1.15f+front*.25f;
                    Slab(enamel,kiosk+U*.88f,along,.51f,1.76f,.405f,charcoal);
                    Slab(enamel,kiosk+U*.94f+front*.209f,along,.458f,1.56f,.025f,Tint(0xea8a27));
                    Slab(enamel,kiosk+U*1.39f+front*.235f,along,.375f,.32f,.04f,ink);
                    Slab(enamel,kiosk+U*1.39f+front*.26f,along,.316f,.246f,.025f,Tint(0x95bcc0));
                    Slab(enamel,kiosk+U*.86f+front*.265f,along,.23f,.064f,.086f,ink);
                    Slab(enamel,kiosk+U*1.14f+front*.235f,along,.29f,.071f,.037f,white);
                    Solid(kiosk+U*.88f,along,new Vector3(.51f,1.76f,.42f),"Ticket machine");
                }
                // A few pass readers and the terminal display sit outside the through path.
                if (i==10 || i==2)
                {
                    var box=back+along*1.19f+front*1.18f+U*2.36f;
                    Slab(enamel,box,front,1.50f,.42f,.12f,ink);
                    for(int row=0;row<2;row++)
                    for(int k=0;k<14;k++)
                    {
                        if((k+row)%5==0)continue;
                        Slab(enamel,box-along*.065f+front*(k*.083f-.57f)+U*(.08f-row*.158f),front,.066f,.031f,.012f,Tint(0xe89635));
                    }
                    foreach(float offset in new[]{-.48f,.48f}) Rod(enamel,box+front*offset+U*.2f,box+front*offset+U*.37f,.017f,.017f,charcoal);
                }
                if(i%2==0)
                {
                    var bin=back+along*1.99f+front*.12f;
                    foreach(float k in new[]{-1f,1f}) Rod(enamel,bin+along*(k*.18f),bin+along*(k*.18f)+U*.89f,.018f,.018f,ink);
                    for(int k=0;k<8;k++)
                    {
                        Vector3 Rim(int n)=>bin+U*(.89f+.18f*Mathf.Sin(n*Mathf.PI/8))+along*(.18f*Mathf.Cos(n*Mathf.PI/8));
                        Rod(enamel,Rim(k),Rim(k+1),.017f,.017f,ink);
                    }
                    enamel.Frustum(bin,.126f,.16f,.164f,.77f,12,Tint(0x9eaaa6),true,true);
                    enamel.Frustum(bin,.164f,.72f,.171f,.796f,12,Tint(0x216283),true,false);
                    enamel.Frustum(bin,.151f,.777f,.151f,.783f,12,ink,false,true);
                    Solid(bin+U*.52f,along,new Vector3(.38f,1.04f,.34f),"Platform bin");
                }
            }

            private readonly Shape leaves = new(), posters = new();
            private float R(float a,float b) => Range(rng,a,b);
            private void Cluster(Vector3 p,float size,float height,int planes)
            {
                float seed=R(0,1);
                for(int k=0;k<planes;k++)
                {
                    float angle=k*Mathf.PI/planes+seed*6.28f;
                    var span=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*size*R(.42f,.58f);
                    var up=Quaternion.AngleAxis(R(-35,35),span.normalized)*U*(height*.5f);
                    Patch(leaves,p-span-up,p-span+up,p+span+up,p+span-up,new Color(Mathf.Clamp01(size*.38f),seed,0,1));
                }
            }

            private void Canopy(Vector3 foot,float h, bool trunk=true)
            {
                Color wood=Tint(0x68533f);
                Vector3 axis=foot+U*h*.52f;
                if(trunk)
                {
                    Rod(bark,foot-U*.08f,axis,.025f*h,.013f*h,wood,9);
                    Rod(bark,foot-U*.04f,foot+U*.45f,.036f*h,.023f*h,wood,9);
                    Solid(foot+U*1.18f,Vector3.right,new Vector3(.041f*h,2.42f,.041f*h),"Tree trunk");
                }
                float start=R(0,6);
                for(int j=0;j<9;j++)
                {
                    float a=j*2.4f+start;
                    var side=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*h*R(.145f,.295f);
                    Vector3 tuft=foot+U*h*R(.60f,.85f)+side;
                    if (j==8) tuft=foot+U*h*.88f;
                    Vector3 fork=Vector3.Lerp(axis,tuft,.58f)-U*h*.045f;
                    Rod(bark,axis-U*.24f,fork,.009f*h,.005f*h,wood,5);
                    Rod(bark,fork,tuft,.005f*h,.014f,wood,5);
                    Cluster(tuft,h*R(.31f,.45f),h*R(.32f,.44f),3);
                }
            }

            private void SaveLeaves(int room)
            {
                const string path="Assets/Art/SurfaceLibrary/plane-canopy.png";
                var importer=AssetImporter.GetAtPath(path) as TextureImporter;
                if(importer && (!importer.alphaIsTransparency || importer.maxTextureSize!=512 || !importer.mipMapsPreserveCoverage))
                {
                    importer.alphaIsTransparency=true;
                    importer.maxTextureSize=512;
                    importer.wrapMode=TextureWrapMode.Clamp;
                    importer.mipmapEnabled=true;
                    importer.mipMapsPreserveCoverage=true;
                    importer.alphaTestReferenceValue=.4f;
                    importer.SaveAndReimport();
                }
                var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if(!tex)throw new InvalidDataException(path);
                var shader=Shader.Find("Antep Museum/Courtyard Leaves");
                var mat=Asset<Material>("Arrival foliage.mat",()=>new Material(shader));
                mat.SetTexture("_BaseMap",tex);
                mat.SetColor("_BaseColor",C(0x91a885));
                mat.SetFloat("_Cutoff",.40f);
                mat.SetFloat("_Bend",.075f);
                EditorUtility.SetDirty(mat);
                if(leaves.Triangles>0) Piece(host,"Garden leaves",Store(leaves,$"Arrival {room} leaves"),mat,true,true);
                void Foliage(Shape source,string label,string filename,int tint)
                {
                    if(source.Triangles==0)return;
                    var type=Asset<Material>($"Arrival {label}.mat",()=>new Material(shader));
                    type.CopyPropertiesFromMaterial(mat);
                    type.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Packs+filename+".png"));
                    type.SetColor("_BaseColor",C(tint));
                    EditorUtility.SetDirty(type);
                    Piece(host,label,Store(source,$"Arrival {room} {label}"),type,true,true);
                }
                Foliage(planeSprays,"Planes","alleben-canopy",0x95bd83);
                Foliage(evergreen,"Cypress","plane-canopy",0x567569);
            }

            // Multi-petal low-poly flower tuft nestled inside a dark leafy collar (replaces stark inverted cones).
            private void Bloom(Vector3 basePt, Color petal)
            {
                Color leaf = Tint(0x3a5426);
                float h = R(.07f, .14f);
                float r = R(.045f, .072f);
                Vector3 top = basePt + U * h;
                // Low crossed leaf collar at the base.
                for (int b = 0; b < 2; b++)
                {
                    float ang = R(0, 180) + b * 90f;
                    Vector3 d = Quaternion.Euler(0, ang, 0) * Vector3.right;
                    Vector3 s = Vector3.Cross(U, d);
                    Patch(planting, basePt - d * (r * 1.15f) + U * .018f, basePt + d * (r * 1.15f) + U * .018f,
                        basePt + d * (r * .55f) + s * (r * .55f) + U * (h * .65f),
                        basePt - d * (r * .55f) + s * (r * .55f) + U * (h * .65f), leaf);
                }
                // Three cupped crossed petal florets forming a soft organic blossom head.
                for (int p = 0; p < 3; p++)
                {
                    float ang = p * 60f + R(-15f, 15f);
                    Vector3 d = Quaternion.Euler(0, ang, 0) * Vector3.right;
                    Vector3 s = Vector3.Cross(U, d);
                    Color shade = petal * R(.86f, 1.06f);
                    Patch(planting,
                        top - d * (r * .85f) - U * (r * .35f),
                        top + d * (r * .85f) - U * (r * .35f),
                        top + d * (r * .62f) + s * (r * .25f) + U * (r * .52f),
                        top - d * (r * .62f) + s * (r * .25f) + U * (r * .52f), shade);
                }
            }

            private void Bed(Vector3 foot, Vector3 x, float width,float depth,bool flowers)
            {
                var z=Vector3.Cross(x,U);
                Slab(paving,foot+.10f*U,x,width,.25f,depth,Tint(0xb5a585));
                Slab(paving,foot+.24f*U,x,width+.044f,.07f,depth+.044f,Tint(0xe0cfac));
                Slab(planting,foot+.285f*U,x,width-.14f,.024f,depth-.14f,Tint(0x4b602a));
                Solid(foot+.144f*U,x,new Vector3(width,.30f,depth),"Planting curb");
                int count=Mathf.CeilToInt(width/.36f);
                for(int j=0;j<count;j++)
                {
                    Vector3 q=foot+x*((j+.5f-count*.5f)*(width-.25f)/count)+U*.31f;
                    float h=R(.31f,.51f);
                    Cluster(q+U*h*.38f,.8f,h*1.3f,2);
                    if(!flowers)continue;
                    for(int k=0;k<5;k++)
                    {
                        var point=q+z*(depth*R(.18f,.34f)*(k%2==0?-1:1))+x*R(-.16f,.16f);
                        var petal=Tint(k%3==0?0xa62a3a:k%3==1?0xe09b24:0xefc448);
                        Bloom(point, petal);
                    }
                }
            }

            private void Passenger(Vector3 at,Vector3 front,string look,int seed,int seat=-1)
            {
                // Reuse the same two modern rigs and six outfits as the visitors indoors.
                string type=look.Split('_')[0];
                string path="Assets/Art/People/"+type+"/"+type+".prefab";
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var cloth=AssetDatabase.LoadAssetAtPath<Material>("Assets/CampaignStage/Stroller_"+look+".mat");
                if(!cloth || !prefab)return;
                var passenger=(GameObject)PrefabUtility.InstantiatePrefab(prefab,host);
                passenger.name="Commuter "+seed;
                passenger.transform.SetPositionAndRotation(at,Quaternion.LookRotation(front));
                float scale=(type=="torun"?1.059f:.976f)*R(.963f,1.035f);
                passenger.transform.localScale=Vector3.one*scale;
                var animator=passenger.GetComponent<Animator>();
                animator.runtimeAnimatorController=AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Art/People/Motion/Standing.overrideController");
                animator.cullingMode=AnimatorCullingMode.CullUpdateTransforms;
                foreach(var skin in passenger.GetComponentsInChildren<SkinnedMeshRenderer>())
                    skin.sharedMaterial=cloth;
                var actor=passenger.AddComponent<VisitorWalk>();
                actor.Configure(true,seed,new VisitorGait{walkSpeed=.975f,jogSpeed=5.357f,idleLength=2.5f,walkLength=1.333f,jogLength=.933f,measuredScale=1.026f},1.55f*scale);
                var capsule=passenger.AddComponent<CapsuleCollider>();
                capsule.center=U*.86f; capsule.height=1.72f; capsule.radius=.23f;
                if (seat>=0)
                {
                    // Measure the seated rig against this bench. Use the hip joints
                    // rather than the origin of the retargeted sitting animation.
                    Vector3 target=Part("Station_Bench_1_"+seat).bounds.center;
                    target.y=-1.385f+.475f+.092f*scale;
                    actor.WaitOnBench();
                    animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                    animator.Rebind();
                    animator.SetBool(VisitorMotion.Seated,true);
                    animator.Play(VisitorMotion.Sit,0,.34f);animator.Update(0);
                    Vector3 hip=(animator.GetBoneTransform(HumanBodyBones.RightUpperLeg).position+
                        animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position)*.5f;
                    passenger.transform.position+=target-hip+front*.032f;
                    capsule.center=passenger.transform.InverseTransformPoint(target+U*.147f+front*.095f);
                    capsule.height=1.03f;
                    animator.cullingMode=AnimatorCullingMode.CullUpdateTransforms;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(passenger.transform);
                }
                PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
                foreach(var skin in passenger.GetComponentsInChildren<SkinnedMeshRenderer>())
                    PrefabUtility.RecordPrefabInstancePropertyModifications(skin);
            }

            // Map control points are east and north metres from 37.06608 N, 37.37707 E.
            // Only the centres and axis are tied to satellite imagery. Keep all decorative
            // offsets local. The opposite square is a paved fan, not a second lawn.
            private static readonly Vector3 East = new(.642788f,0,-.766044f), North = new(.766044f,0,.642788f);
            private static Vector3 Geo(float east,float north) => new Vector3(-137.886f,-1.73f,172.853f)+east*East+north*North;
            private void Island(Vector3 c, Vector3 x, Vector3 n, float width, float depth)
            {
                var points = new[]{ c-x*width*.53f-n*depth*.34f, c+x*width*.47f-n*depth*.34f,c+x*width*.06f+n*depth*.68f };
                var edge=Tint(0xd6c7a8);
                for(int j=0;j<3;j++)
                {
                    var a=points[j];var b=points[(j+1)%3];var v=b-a;
                    Patch(paving,c,a,b,c,edge);
                    Patch(planting,c+U*.21f,a+U*.21f,b+U*.21f,c+U*.21f,Tint(0x60883e));
                    Slab(paving,(a+b)*.5f+U*.125f,v,v.magnitude+.09f,.265f,.29f,edge);
                    Solid((a+b)*.5f+U*.14f,v,new Vector3(v.magnitude,.28f,.3f),"Raised island edge");
                    int steps=Mathf.CeilToInt(v.magnitude/.42f);
                    for(int k=0;k<steps;k++)
                    {
                        var q=Vector3.Lerp(Vector3.Lerp(a,b,(k+.5f)/steps),c,.115f)+U*.27f;
                        Cluster(q,.77f,R(.31f,.54f),2);
                        for(int g=-1;g<2;g++)
                            Bloom(q+v.normalized*(g*.103f), Tint(j==0?0xe5a82c:0xb23638));
                    }
                }
                for(int j=-1;j<=1;j++)
                    Canopy(c+x*(j*width*.19f)+n*(j==0?depth*.21f:-depth*.1f),R(4.2f,5.7f));
            }
            private void Park(Vector3 x,Vector3 n)
            {
                var sand=Tint(0xcbbfa8);
                var cream=Tint(0xe1d7c1);
                var dark=Tint(0x776c5e);
                Vector3 axis=(Geo(40,41)-Geo(43,16)).normalized;
                Vector3 cross=Vector3.Cross(U,axis);
                Vector3 start=Geo(43,16);
                Vector3 L(float across,float advance)=>start+axis*advance+cross*across;
                Vector3 west=Geo(5,34),east=Geo(70,48);
                // The forecourt widens on the park side of the curved corner.
                Vector3 Pad(float e,float north)=>Geo(e,north)+U*.027f;
                Patch(paving,Pad(-26,32),Pad(43,14),Pad(76,34),Pad(77,56),sand);
                Patch(paving,Pad(-26,32),Pad(77,56),Pad(-25,57),Pad(-26,32),sand);
                // Pale paving strips set diagonally into the forecourt.
                foreach(var join in new[]{(Pad(-24,33),Pad(40,43)),(Pad(40,43),Pad(72,36)),(Pad(-24,53),Pad(42,17)),(Pad(42,17),Pad(73,51))})
                {
                    var v = join.Item2-join.Item1;
                    Slab(paving,(join.Item1+join.Item2)*.5f+U*.006f,v,v.magnitude,.007f,.39f,cream);
                }
                for (int j=0;j<6;j++)
                {
                    Canopy(Geo(-43+j*6f,49+j*.9f),R(6.1f,8.5f));
                    Canopy(Geo(-42+j*6f,68+j*1.1f),R(6f,9.3f));
                }
                Island(west,x,n,24,15);
                Island(east,East,North,15,13);
                Slab(paving,L(0,47)+U*.011f,axis,94,.068f,12.2f,cream);
                foreach (float side in new[]{-1f,1f})
                {
                    Slab(paving,L(5.4f*side,47)+U*.052f,axis,94,.007f,.30f,dark);
                    Slab(paving,L(4.8f*side,47)+U*.052f,axis,94,.007f,.095f,dark);
                    for(int j=0;j<7;j++)
                    {
                        float along=12+j*9.7f;
                        var lamp=L(5.88f*side,along);
                        enamel.Frustum(lamp,.086f,0,.057f,3.9f,8,charcoal,true,true);
                        Slab(enamel,lamp+U*3.88f-cross*side*.32f,cross,.73f,.095f,.17f,charcoal);
                        Slab(enamel,lamp+U*3.82f-cross*side*.35f,cross,.51f,.028f,.125f,white);
                        if(j>0 && j!=4)
                        {
                            Canopy(L(side*8.5f,along),R(4.6f,7.3f));
                            Seat(L(side*6.55f,along-2f)+U*.018f,axis,-cross*side,false);
                        }
                    }
                    for(int j=0;j<10;j++)
                    {
                        var q=L(side*(16+R(0,12)),R(41,93));
                        Canopy(q,R(5,8.6f));
                    }
                }
                for(int j=0;j<8;j++)
                {
                    Vector3 q=Geo(-52+j*5,32+j*.7f);
                    Canopy(q,R(5f,9f));
                }
                // Cream stone arch and banding, with two potted topiaries. The height
                // and the setback along the mapped axis are photographic estimates.
                for(int j=-1;j<=1;j++)
                {
                    float r=j==0?4.15f:2.45f;
                    float h=j==0?5.15f:3.2f;
                    Vector3 at=L(7.95f*j,50);
                    foreach(int k in new[]{-1,1})
                    {
                        Vector3 foot=at+cross*(k*(r+.57f));
                        Slab(paving,foot+U*h*.5f,cross,1.15f,h,3.6f,cream);
                        Solid(foot+U*h*.5f,cross,new Vector3(1.15f,h,3.6f),"Park portico");
                        for(float top=.34f;top<h;top+=.60f)Slab(paving,foot+U*top,cross,1.174f,.12f,3.64f,dark);
                        if(j!=0)continue;
                        Vector3 pot=foot-axis*2.9f;
                        paving.Frustum(pot,.34f,0,.55f,.94f,14,white,true,true);
                        Rod(bark,pot+U*.9f,pot+U*1.68f,.052f,.032f,dark);
                        Cluster(pot+U*1.88f,1.38f,1.33f,5);
                    }
                    Vector3 crown=at+U*h;
                    for(int i=0;i<28;i++)
                    {
                        Vector3 Arc(int k)=>crown+r*(cross*Mathf.Cos(k*Mathf.PI/28)+U*Mathf.Sin(k*Mathf.PI/28));
                        var a=Arc(i); var b=Arc(i+1);
                        Vector3 high=U*(r+1.03f);
                        var c=crown+high+cross*r*Mathf.Cos(i*Mathf.PI/28);
                        var d=crown+high+cross*r*Mathf.Cos((i+1)*Mathf.PI/28);
                        foreach(float side in new[]{-1f,1f})
                        {
                            var off=axis*side*1.80f;
                            Patch(paving,a+off,b+off,d+off,c+off,cream);
                        }
                        Patch(paving,a-axis*1.8f,b-axis*1.8f,b+axis*1.8f,a+axis*1.8f,i%2==0?Tint(0x33525d):cream);
                    }
                    foreach(float side in new[]{-1f,1f})
                        Slab(paving,crown+U*(r+.52f)+cross*side*(r+.575f),cross,1.15f,r+1.04f,3.6f,cream);
                    Slab(paving,crown+U*(r+1.14f),cross,r*2+2.65f,.29f,4.02f,dark);
                }
                foreach(float side in new[]{-1f,1f})
                {
                    for(int k=0;k<9;k++)
                    {
                        Vector3 anchor=L(side*4.42f,52.3f+1.76f*k);
                        Slab(enamel,anchor+U*.576f,axis,.052f,1.07f,.06f,silver);
                        if(k<8)
                        {
                            Slab(enamel,anchor+axis*.88f+U*1.115f,axis,1.78f,.048f,.076f,charcoal);
                            Slab(enamel,anchor+axis*.88f+U*.19f,axis,1.78f,.036f,.054f,silver);
                        }
                    }
                }
                // Timber shade shelter with seating alongside the promenade.
                var hub=L(-15.5f,32);
                for(int j=-1;j<=1;j+=2)
                {
                    foreach(float side in new[]{-1f,1f})
                    {
                        var post=hub+side*cross*2.36f+axis*(j*1.88f);
                        Slab(timber,post+U*1.21f,cross,.17f,2.42f,.17f,Tint(0x72553a));
                    }
                    var ridge=hub+U*3.24f;
                    var edge=hub+U*2.35f+axis*(j*2.38f);
                    Patch(timber,ridge-cross*2.86f,ridge+cross*2.86f,edge+cross*2.86f,edge-cross*2.86f,Tint(0x825333));
                    Seat(hub+j*axis*1.7f,cross,axis*j,false);
                }
                Slab(enamel,hub+cross*2.95f+U*.46f,cross,.50f,.93f,.5f,charcoal);
            }

            private void Plaza()
            {
                Vector3 centre=Geo(39,-68);
                Color sand=Tint(0xb9b4aa),chalk=Tint(0xe7e1d3);
                Vector3 Ray(int i) => North*Mathf.Cos(Mathf.PI*i/36)+East*Mathf.Sin(Mathf.PI*i/36);
                Vector3 Rim(int i,float r) => centre+Ray(i)*r;
                for(int j=0;j<72;j++)
                {
                    Vector3 Outer(int k) => Rim(k,30f-9.3f*Mathf.Sin(Mathf.PI*k/36));
                    Patch(paving,centre,Rim(j,7.35f),Rim(j+1,7.35f),centre,sand);
                    Patch(paving,Rim(j,7.35f),Rim(j,7.95f),Rim(j+1,7.95f),Rim(j+1,7.35f),chalk);
                    Patch(paving,Rim(j,7.95f),Outer(j),Outer(j+1),Rim(j+1,7.95f),sand);
                    if(j%3==0)
                    {
                        Vector3 tangent=Vector3.Cross(Ray(j),U)*.20f;
                        Patch(paving,Rim(j,7.9f)+U*.009f-tangent,Outer(j)+U*.009f-tangent,Outer(j)+U*.009f+tangent,Rim(j,7.9f)+U*.009f+tangent,chalk);
                    }
                }
                for(int j=-6;j<=6;j++)
                {
                    var q=Geo(2.5f+j*5.7f,-27.5f+j*(-1.3f));
                    if(j is -1 or 0 or 1)continue;
                    if(j!=3 && j!=-4) Plane(q+East*R(-1f,1f),R(8.5f,12.3f),R(2.9f,4.2f));
                    if(j%2==0)Seat(q+North*2,East,North,false);
                }
                foreach(var q in new[]{Geo(58,-48),Geo(64,-52),Geo(79,-78)})
                    Plane(q,R(10f,13.8f),R(3.5f,5.4f));
                // Layered boundary along the paved square. Leave the middle steps open.
                for (int j=-4;j<=5;j++)
                {
                    if(j==0 || j==1) continue;
                    var q=Geo(j*6.65f,-19.6f-1.96f*j);
                    Bed(q,(East-North*.294f).normalized,6.10f,1.34f,j%3==0);
                }
                for(int j=0;j<13;j++)
                {
                    var q=Geo(-17f+7.5f*j,-94f-R(0f,6f));
                    if(j%3!=1)Plane(q,R(8.4f,13.5f),R(3.0f,5f));
                }
            }

            // Preserve the two mapped polygons around the junction. The shared window
            // batches cross several blocks, so modify only triangles on these two shells.
            private void Storefronts()
            {
                var bank=new[]{new Vector3(-16.99f,0,100.19f),new Vector3(-44.77f,0,89.75f),
                    new Vector3(-42.09f,0,80.21f),new Vector3(-11.77f,0,70.29f),new Vector3(-5.60f,0,72.24f)};
                var corner=new[]{new Vector3(-90.23f,0,68.27f),new Vector3(-74.02f,0,59.17f),
                    new Vector3(-78.94f,0,50.31f),new Vector3(-95.16f,0,59.40f)};
                void Lower(string id,float top)
                {
                    var shell=Part("Building_OSM_"+id+"_0");
                    var roof=Part("Building_Roof_"+id+"_0");
                    float baseY=shell.bounds.min.y;
                    float scale=top/Mathf.Max(.1f,shell.bounds.size.y);
                    Vector3 original=shell.transform.localScale;
                    shell.transform.localScale=new Vector3(original.x,original.y*scale,original.z);
                    shell.transform.position+=U*(baseY-shell.bounds.min.y);
                    roof.transform.position+=U*(baseY+top+.025f-roof.bounds.center.y);
                }
                Lower("1005620794",4.65f);
                Lower("609880668",7.35f);
                foreach (var id in new[]{"Neighbor_Windows__Window","Neighbor_Window_Frames__White"})
                {
                    var r=Part(id);
                    var mf=r.GetComponent<MeshFilter>();
                    if(mf.sharedMesh.name.StartsWith("Arrival clipped "))continue;
                    var m=Object.Instantiate(mf.sharedMesh);
                    var vertices=m.vertices;
                    var triangles=m.triangles;
                    var remaining=new System.Collections.Generic.List<int>(triangles.Length);
                    for(int i=0;i<triangles.Length;i+=3)
                    {
                        var q=mf.transform.TransformPoint((vertices[triangles[i]]+vertices[triangles[i+1]]+vertices[triangles[i+2]])/3f);
                        if((q.x> -96 && q.x< -73 && q.z>49 && q.z<69) ||
                           (q.x> -46 && q.x< -5 && q.z>69.5f && q.z<101))continue;
                        remaining.Add(triangles[i]);remaining.Add(triangles[i+1]);remaining.Add(triangles[i+2]);
                    }
                    m.SetTriangles(remaining,0);
                    m.name="Arrival clipped "+id;
                    var saved=Asset<Mesh>(m.name+".asset",()=>m);
                    if(m!=saved){EditorUtility.CopySerialized(m,saved);Object.DestroyImmediate(m);}
                    mf.sharedMesh=saved;
                    EditorUtility.SetDirty(mf);
                }
                Block(bank,2,7.35f);
                Block(corner,1,4.65f);
            }

            private void Block(Vector3[] loop,int levels,float h)
            {
                Vector3 middle=Vector3.zero;
                foreach(Vector3 q in loop)middle+=q/loop.Length;
                bool low=levels==1;
                var roof=low?Tint(0x7e8283):Tint(0x875a42);
                var plaster=Tint(low?0xd6cdb5:0xe1d7be);
                var cap=Tint(low?0x435151:0xaca491);
                for(int k=0;k<loop.Length;k++)
                {
                    var a=loop[k]-U*1.73f;
                    var b=loop[(k+1)%loop.Length]-U*1.73f;
                    float length=(b-a).magnitude;
                    var x=(b-a).normalized;
                    var n=Vector3.Cross(x,U);
                    var centre=(b+a)*.5f;
                    if(Vector3.Dot(n,centre-middle)<0)n=-n;
                    int count=Mathf.Max(1,Mathf.RoundToInt(length/(low?2.6f:2.95f)));
                    float w=length/count;
                    Slab(paving,centre+U*(h*.5f)+n*.061f,x,length+.10f,h,.142f,plaster);
                    Slab(paving,centre+U*.24f+n*.13f,x,length+.26f,.48f,.22f,cap);
                    Slab(enamel,centre+U*(h+.08f),x,length+.33f,.25f,.64f,cap);
                    Slab(enamel,centre+U*(h-.10f),x,length+.56f,.075f,.81f,ink);
                    var crest=middle+U*(h-1.73f+(low?.12f:.73f));
                    Patch(paving,a+U*(h+.12f),b+U*(h+.12f),crest,crest,roof);
                    for(int v=0;v<count;v++)
                    {
                        Vector3 bay=a+x*((v+.5f)*w);
                        var vertical=bay+n*.19f;
                        // Glazing divided into individual shop bays with a stone plinth and a transom.
                        Slab(enamel,vertical+U*1.63f,x,w-.16f,2.48f,.095f,ink);
                        Slab(enamel,vertical+U*1.62f+n*.064f,x,w-.29f,2.29f,.034f,Tint(v%3==0?0x425662:0x566979));
                        Slab(enamel,vertical+n*.09f+U*1.64f,x,.049f,2.36f,.044f,silver);
                        Slab(enamel,vertical+n*.10f+U*2.46f,x,w-.24f,.046f,.04f,silver);
                        Slab(paving,vertical-x*w*.5f+U*1.59f,x,.164f,3.19f,.35f,plaster);
                        Slab(enamel,vertical+n*.13f+U*2.99f,x,w+.03f,.126f,.54f,charcoal);
                        Slab(enamel,vertical+n*.058f+U*(low?3.55f:3.31f),x,w-.02f,low?.93f:.48f,.14f,
                            low ? Tint(0x5d7560) : (v/3%2==0?Tint(0x944236):Tint(0x6b4f40)));
                        if(!low)
                        {
                            // Narrow upper openings, louvred ends and the red fascia of
                            // the block on the north bank. No unverified tenant names.
                            Slab(paving,vertical+U*1.04f+n*.204f,x,w+.018f,2.05f,.15f,creamTrim);
                            Slab(enamel,vertical+U*1.98f+n*.31f,x,w+.03f,.062f,.091f,cap);
                            for(int slot=-1;slot<=1;slot++)
                            {
                                Vector3 z=bay+n*.178f+U*5.38f+x*(slot*w*.28f);
                                Slab(paving,z,x,w*.246f,1.92f,.184f,cap);
                                Slab(enamel,z+n*.108f,x,w*.212f,1.76f,.082f,ink);
                                Slab(enamel,z+n*.153f,x,w*.19f,1.66f,.02f,Tint((v+slot)%3==1?0x384853:0x4b5961));
                                Slab(enamel,z+U*.43f+n*.19f,x,w*.208f,.046f,.045f,creamTrim);
                            }
                            if(v==0 || v==count-1)
                            {
                                for(int bar=0;bar<13;bar++)
                                    Slab(enamel,vertical+U*4.58f+n*.29f+x*w*(bar-6)/13f,x,.066f,4.96f,.144f,Tint(0x727777));
                            }
                            else if(v%4!=0)
                                Slab(enamel,vertical+U*2.78f+n*.208f,x,w-.125f,1.29f,.098f,Tint(0xb12d29));
                        }
                    }
                    if(!low)Slab(paving,centre+n*.142f+U*3.83f,x,length+.2f,.49f,.35f,creamTrim);
                }
            }
            private static readonly Color creamTrim=Tint(0xece1ce);

            // Parked vehicles break up the kerb lines visible in the October and
            // November street photographs. No invented businesses or plate numbers.
            private void Car(Vector3 at,Vector3 forward, int colour,bool van=false,bool parked=true)
            {
                var z=forward.normalized;
                var x=Vector3.Cross(U,z);
                Color paint=Tint(colour),rubber=Tint(0x1c2329), glass=Tint(0x344454);
                Vector3 P(float w,float y,float f)=>at+x*w+U*y+z*f;
                // Contoured body rings with sleeker windscreen rake and tapered cabin shoulders.
                float[] widths={.79f,.89f,.865f,.81f,.665f,.625f};
                float[] heights={.195f,.44f,.72f,.865f,van?1.64f:1.30f,van?1.72f:1.37f};
                float[] rear={-1.94f,-2.12f,-2.10f,-1.96f,van?-1.84f:-1.38f,van?-1.74f:-1.26f};
                float[] nose={1.98f,2.13f,2.05f,1.22f,.42f,.32f};
                Vector3 Corner(int ring,int k)
                {
                    float w=widths[ring],a=rear[ring],b=nose[ring],h=heights[ring];
                    return (k%8) switch {
                        0=>P(-w*.80f,h,a),1=>P(w*.80f,h,a),2=>P(w,h,a+.22f),3=>P(w,h,b-.24f),
                        4=>P(w*.78f,h,b),5=>P(-w*.78f,h,b),6=>P(-w,h,b-.24f),_=>P(-w,h,a+.22f)};
                }
                for(int k=0;k<8;k++)
                {
                    for(int j=0;j<5;j++)
                    {
                        if (j == 3)
                            Patch(carGlass,Corner(j,k),Corner(j+1,k),Corner(j+1,k+1),Corner(j,k+1),Color.white);
                        else
                        {
                            var c=j==0 ? paint*.45f : paint;
                            Patch(enamel,Corner(j,k),Corner(j+1,k),Corner(j+1,k+1),Corner(j,k+1),c);
                        }
                    }
                    Patch(enamel,Corner(5,k),Corner(5,k+1),P(0,heights[5]+.032f,-.4f),P(0,heights[5]+.032f,-.4f),paint);
                }
                foreach(int side in new[]{-1,1})
                {
                    foreach(int axle in new[]{-1,1})
                    {
                        var c=P(0,.305f,axle*1.316f);
                        Vector3 radial(int k,float r)=>c+(z*Mathf.Cos(k*Mathf.PI/7)+U*Mathf.Sin(k*Mathf.PI/7))*r;
                        Vector3 outer=x*(side*.921f);
                        for(int k=0;k<14;k++)
                        {
                            var a=radial(k,.309f); var b=radial(k+1,.309f);
                            Patch(enamel,a+outer,b+outer,b+outer*.78f,a+outer*.78f,rubber);
                            Patch(enamel,a+outer,b+outer,c+outer,c+outer,rubber);
                            Vector3 edge=outer*1.003f;
                            Patch(enamel,radial(k,.189f)+edge,radial(k+1,.189f)+edge,c+edge,c+edge,k%2==0?silver:charcoal);
                        }
                    }
                    float[] zBot = { -1.78f, -.32f, .96f };
                    float[] zTop = { van ? -1.68f : -1.24f, -.32f, .24f };
                    for(int k=0;k<3;k++)
                        Rod(enamel,P(.795f*side,.865f,zBot[k]),P(.655f*side,heights[4],zTop[k]),.030f,.028f,ink);
                    Slab(enamel,P(.939f*side,.938f,.811f),x,.234f,.107f,.167f,paint);
                    Slab(enamel,P(.543f*side,.547f,2.124f),x,.353f,.126f,.061f,white);
                    Slab(enamel,P(.6f*side,.659f,-2.11f),x,.28f,.145f,.063f,Tint(0xab2425));
                }
                Slab(enamel,P(0,.444f,2.134f),x,.83f,.18f,.048f,ink);
                Slab(enamel,P(0,.389f,-2.139f),x,.441f,.126f,.024f,white);
                if(parked)Solid(at+U*.58f,x,new Vector3(1.81f,1.16f,4.16f),"Kerbside vehicle");
            }

            // Mature canal-side trees have raised, uneven crowns and a visible fork;
            // the park saplings and clipped planting are much smaller.
            private readonly Shape planeSprays=new(),evergreen=new();
            private void Spray(Shape foliage,Vector3 start,Vector3 end,float width,float twist,float seed)
            {
                Vector3 stem=end-start;
                Vector3 edge=Vector3.Cross(stem,Vector3.forward).normalized;
                if(edge.sqrMagnitude<.01f)edge=Vector3.Cross(stem,Vector3.right).normalized;
                edge=Quaternion.AngleAxis(twist,stem)*edge*width*.5f;
                int first=foliage.points.Count;
                Patch(foliage,start-edge,end-edge,end+edge,start+edge,new Color(.80f,seed,0,1));
                foliage.colours[first]=foliage.colours[first+3]=new Color(.13f,seed,0,1);
            }

            private void Plane(Vector3 basePoint,float height,float breadth,bool stem=true,bool sparse=false)
            {
                float angle=R(0,360);
                Vector3 bend=Quaternion.Euler(0,angle,0)*East*R(.14f,.77f);
                Vector3 low=basePoint+U*height*R(.19f,.28f)+bend*.45f;
                Vector3 fork=basePoint+U*height*R(.34f,.44f)+bend;
                float radius=height*R(.0185f,.027f);
                Color wood=Tint(rng.Next(2)==0?0x827464:0x625c50);
                if(stem)
                {
                    Rod(bark,basePoint-U*.07f,low,radius*1.22f,radius,wood,11);
                    Rod(bark,low,fork,radius,radius*.77f,wood,10);
                    Solid(basePoint+U*1.4f+bend*.15f,East,new Vector3(radius*2,2.82f,radius*2),"Plane trunk");
                }
                else fork=basePoint+U*height*.36f;
                int count=sparse?6:10;
                for(int j=0;j<count;j++)
                {
                    float a=angle+j*137.5f+R(-12,12);
                    Vector3 dir=Quaternion.Euler(0,a,0)*East;
                    float reach=breadth*R(.53f,1.23f);
                    Vector3 start=stem?Vector3.Lerp(low,fork,R(.14f,1f)):Vector3.Lerp(low,fork,R(.27f,1f));
                    Vector3 elbow=fork+dir*reach*.47f+U*R(-.048f,.23f)*height;
                    Vector3 tip=basePoint+U*height*R(.49f,.96f)+bend+dir*reach;
                    Rod(bark,start,elbow,radius*.48f,radius*.275f,wood,7);
                    Rod(bark,elbow,tip,radius*.275f,.023f,wood,5);
                    for(int v=0;v<(sparse?2:5);v++)
                    {
                        float side=(v%2==0?-1:1);
                        Vector3 outward=Quaternion.Euler(0,side*R(25,76),0)*dir;
                        Vector3 root=Vector3.Lerp(elbow,tip,R(.06f,.89f));
                        Vector3 next=root+outward*reach*R(.21f,.58f)+U*height*R(.06f,.20f);
                        Rod(bark,root,next,.042f,.008f,wood,5);
                        float l=R(.26f,.4f)*height;
                        var up=(next-root).normalized;
                        var end=next+up*l*.45f;
                        var foot=next-up*l*.55f;
                        bool russet=sparse || rng.Next(100)<22;
                        Spray(russet?planeSprays:leaves,foot,end,l*R(.74f,1.17f),R(-82,82),R(0,1));
                        if(!sparse)Spray(russet?planeSprays:leaves,foot,end+outward*.25f,l*1.06f,R(55,154),R(0,1));
                    }
                }
            }

            private void Cypress(Vector3 foot,float h)
            {
                Rod(bark,foot,foot+U*h,.18f,.016f,Tint(0x534438),8);
                Solid(foot+U*1.3f,East,new Vector3(.33f,2.6f,.33f),"Evergreen");
                for(int j=0;j<8;j++)
                {
                    var mid=foot+U*h*(.17f+.10f*j);
                    for(int k=0;k<9;k++)
                    {
                        Vector3 d=Quaternion.Euler(0,k*40+j*22,0)*North;
                        float r=h*R(.17f,.30f)*(1-j*.099f);
                        Vector3 end=mid+d*r+U*R(.13f,.83f);
                        Spray(evergreen,mid-U*.16f,end+U*(h*.135f),r*1.55f,R(-78,69),R(0,1));
                        Spray(evergreen,mid+d*r*.68f-U*.36f,end+U*(h*.104f),h*.227f,R(-85f,85f),R(0,1));
                    }
                }
            }

            private void Promenade()
            {
                var blocks=new Shape();
                var apron=new Shape();
                float centre(float e) => e<142.14f ? -20.92f+(e-116.70f)*.402f :
                    e<169.13f ? -10.69f+(e-142.14f)*.48574f : 2.42f+(e-169.13f)*.4552f;
                Vector3 axis=(East+North*.466f).normalized, side=Vector3.Cross(axis,U);
                Vector3 Street(float e,float offset,float rise=0) => Geo(e,centre(e))+side*offset+U*rise;
                void Band(Shape shape,float from,float to,float left,float right,float rise, float scale,Color tint)
                {
                    Vector3 a=Street(from,left,rise),b=Street(to,left,rise),c=Street(to,right,rise),d=Street(from,right,rise);
                    Vector2 UV(Vector3 p) => new(Vector3.Dot(p,side)/scale,Vector3.Dot(p,axis)/scale);
                    shape.Quad(a,b,c,d,tint,UV(a),UV(b),UV(c),UV(d));
                }
                foreach(var (lo,hi) in new[]{(136f,142.14f),(142.14f,169.13f),(169.13f,206.5f),(206.5f,244f)})
                {
                    Band(blocks,lo,hi,3.32f,.08f,.022f,2.60f,Tint(0xa3a8b2));
                    Band(blocks,lo,hi,-.08f,-3.32f,.022f,2.52f,Tint(0xd4cec7));
                    Band(blocks,lo,hi,.08f,-.08f,.024f,1.68f,Tint(0xe2dbcc));
                    foreach(float k in new[]{-1f,1f})Band(blocks,lo,hi,3.32f*k,3.45f*k,.032f,1.9f,Tint(0x888987));
                    if(lo<169)continue;
                    Band(apron,lo,hi,3.49f,lo<200?7.55f:8.55f,.138f,5.2f,Tint(0xbab7b0));
                    Band(apron,lo,hi,-3.48f,-8.24f,.137f,5.2f,Tint(0xc9c4bc));
                }
                var mat=Asset<Material>("Arrival block paving.mat",()=>new Material(Shader.Find("Universal Render Pipeline/Lit")));
                mat.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Packs+"alleben-paving.png"));
                mat.SetColor("_BaseColor",C(0xb5b9bd));mat.SetFloat("_Smoothness",.27f);
                mat.SetFloat("_Cull",0);EditorUtility.SetDirty(mat);
                Piece(host,"Derekenarı stone road",Store(blocks,"Arrival block road"),mat,false,true);
                var pavingMat=Asset<Material>("Arrival slabs.mat",()=>new Material(Shader.Find("Universal Render Pipeline/Lit")));
                pavingMat.CopyPropertiesFromMaterial(mat);pavingMat.SetColor("_BaseColor",C(0xf1efe7));
                EditorUtility.SetDirty(pavingMat);
                Piece(host,"Stone apron",Store(apron,"Arrival stone apron"),pavingMat,false,true);
                for(int j=0;j<2;j++)
                {
                    Vector3 grate=Street(j==0?173f:210f,0,.035f);
                    Slab(enamel,grate,side,6.6f,.014f,.33f,ink);
                    for(int k=-41;k<=41;k++)
                        Slab(enamel,grate+side*(k*.078f)+U*.012f,side,.023f,.018f,.296f,silver);
                }
                // Bank rises in two runs, set back from the public walking line.
                Vector3 pathDir=(East+North*.568f).normalized;
                Vector3 pathLeft=Vector3.Cross(pathDir,U);
                Vector3 centreWalk=Geo(202,31.15f);
                Slab(paving,centreWalk+U*.235f,pathDir,64f,.49f,2.84f,Tint(0x834e42));
                Slab(paving,centreWalk-pathLeft*1.68f+U*.144f,pathDir,64f,.299f,.53f,Tint(0x797876));
                Slab(paving,centreWalk-pathLeft*1.965f+U*.075f,pathDir,64f,.156f,.124f,Tint(0x87847e));
                Solid(centreWalk+U*.215f,pathDir,new Vector3(64,.53f,2.84f),"Upper promenade");
                Solid(centreWalk-pathLeft*1.68f+U*.126f,pathDir,new Vector3(64,.33f,.53f),"Promenade step");
                float[] stations={175.7f,182.2f,191.5f,197.7f,204f,213.1f,220.4f,227.6f,234.1f};
                for(int j=0;j<stations.Length;j++)
                {
                    float e=stations[j];
                    Vector3 tree=Geo(e,31.15f+(e-202)*.568f)+pathLeft*R(-.67f,.73f);
                    Slab(paving,tree+U*.486f,pathDir,1.76f,.055f,1.58f,Tint(0x96928b));
                    Slab(planting,tree+U*.522f,pathDir,1.48f,.023f,1.39f,Tint(0x57422f));
                    Plane(tree,j==1?8.4f:R(10.8f,14.5f),R(3.32f,4.88f),true,j==1);
                }
                // Passage to the museum and the two side sections of the kerb.
                for(int j=0;j<16;j++)
                {
                    float e=163f+j*2.14f;
                    if(e>186f && e<202f)continue;
                    Vector3 q=Street(e,-3.79f,.106f);
                    enamel.Frustum(q,.113f,-.067f,.063f,.32f,9,ink,true,false);
                    enamel.Frustum(q,.06f,.32f,.085f,.46f,9,ink,true,true);
                    Solid(q+U*.22f,East,new Vector3(.17f,.46f,.17f),"Museum curb post");
                }
                for(int j=0;j<8;j++)
                {
                    var q=Street(172+j*8.2f,4.24f,.121f);
                    if(j==3||j==4)continue;
                    enamel.Frustum(q,.137f,.20f,.164f,.722f,12,ink,true,true);
                    foreach(float sign in new[]{1f,-1f})Rod(enamel,q+sign*axis*.194f,q+sign*axis*.194f+U*.89f,.016f,.016f,ink);
                    Rod(enamel,q-axis*.198f+U*.89f,q+axis*.198f+U*.89f,.015f,.015f,ink);
                    Solid(q+U*.43f,axis,new Vector3(.395f,.922f,.35f),"Canal basket");
                }
            }

            private void Kerbs()
            {
                var across=East+.457f*North;
                Car(Geo(148,-69),North+East*.21f,0xd5ddde);
                Car(Geo(150,-62),North+East*.21f,0x334251,true);
                Car(Geo(152,-55),North+East*.21f,0xc4c5c5);
                Car(Geo(154,-48),North+East*.21f,0x646a6c,true);
                Car(Geo(155,-42),North+East*.21f,0xe7e8e3);
                Car(Geo(157,-35),North+East*.21f,0x525b5f);
                Car(Geo(159,-28),North+East*.21f,0xddddda,true);
                Car(Geo(115,3.94f),East,0xe1e0d8,true);
                Car(Geo(123,4.16f),East,0x596672);
                Car(Geo(143,-12.6f),across,0xe8e6e3);
                Car(Geo(152,-8.2f),across,0xd19927);
                Car(Geo(174,2.15f),across,0xb6b5ae);
                Car(Geo(-18,24.2f),-East+North*.27f,0xe4dfd6,true);
                Car(Geo(2,18.97f),-East+North*.27f,0xb0b6bf);
                Car(Geo(24,13.18f),-East+North*.27f,0xe4dfd6,true);
                Car(Geo(7,-8.25f),East-North*.29f,0x74797a);
                Car(Geo(21,-12.65f),East-North*.29f,0xe1e2e2);
                Promenade();
                for(int k=0;k<14;k++)
                {
                    var q=Geo(173+k*2.42f,7.46f+k*1.185f);
                    if(k>=8 && k<=12)continue;
                    enamel.Frustum(q,.111f,-.04f,.055f,.39f,10,ink,true,false);
                    enamel.Frustum(q,.055f,.39f,.082f,.54f,10,ink,true,true);
                    Solid(q+U*.27f,East,new Vector3(.17f,.54f,.17f),"Quay bollard");
                }
                // Ornamental lamps on the channel-side promenade.
                for(int i=0;i<6;i++)
                {
                    var lamp=Geo(167+9*i,8.97f+4.84f*i);
                    enamel.Frustum(lamp,.19f,0,.119f,.53f,10,ink,true,true);
                    enamel.Frustum(lamp,.076f,.51f,.052f,3.21f,9,charcoal,true,true);
                    enamel.Frustum(lamp,.21f,3.21f,.286f,3.68f,6,Tint(0xebdfc6),false,false);
                    enamel.Frustum(lamp,.33f,3.68f,.033f,3.94f,6,charcoal,false,true);
                    for(int j=0;j<6;j++)
                    {
                        Vector3 offset=Quaternion.Euler(0,j*60,0)*East;
                        Rod(enamel,lamp+U*3.20f+offset*.209f,lamp+U*3.68f+offset*.287f,.016f,.014f,ink,4);
                    }
                    Solid(lamp+U*1.66f,East,new Vector3(.18f,3.32f,.18f),"Canal lantern");
                }
            }

            // At the end of the line of shelters the enclosing glass, a short
            // guard cabin and a separate card lane replace the last repeated bay.
            // Reference: 15 Temmuz photos 2021/22 and IMG_2114, with no surveyed dimensions.
            private void Entrance(int s,Vector3 along)
            {
                foreach(string name in new[]{"Station_Bench","Station_Name","Station_Name_Board","Shelter_Glass","Shelter_Frame","Shelter_Windscreen"})
                {
                    var old=Part($"{name}_{s}_11");
                    old.enabled=false;
                    foreach(var solid in old.GetComponents<Collider>())solid.enabled=false;
                }
                var normal=Vector3.Cross(along,U)*(s==0?1:-1);
                Vector3 origin=s==0?new Vector3(-137.9104f,-1.385f,173.0162f):new Vector3(-128.4092f,-1.385f,177.0112f);
                Vector3 At(float advance,float over,float h)=>origin+along*advance+normal*over+U*h;
                void Box(float a,float o,float h,float length,float width,float tall,Color tint) =>
                    Slab(enamel,At(a,o,h),along,length,tall,width,tint);
                Transform Anchor(Transform root,string label,Vector3 pos,Vector3 look)
                {
                    var pivot=new GameObject(label).transform;
                    pivot.SetParent(root,false);
                    pivot.SetPositionAndRotation(pos,Quaternion.LookRotation(look));
                    return pivot;
                }
                Transform Block(Transform root,string id,Vector3 position,Vector3 size,string material)
                {
                    var box=GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name=id;
                    Object.DestroyImmediate(box.GetComponent<Collider>());
                    box.transform.SetParent(root,false);
                    box.transform.localPosition=position;box.transform.localScale=size;
                    var stock=AssetDatabase.LoadAssetAtPath<Material>("Assets/CampaignStage/Materials/00_"+material+".mat");
                    if(!stock)throw new InvalidDataException(material);
                    var skin=box.GetComponent<MeshRenderer>();skin.sharedMaterial=stock;
                    skin.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    return box.transform;
                }
                float street=s==0?-1.665f:-1.46f, cabinWidth=s==0?1.16f:1.02f;
                float edge=s==0?2.16f:1.885f;
                var neutral=Tint(0xd8deda);var blue=Tint(0x294c60);
                float gate=35.54f;
                var holder=Anchor(host,"15 Temmuz entrance "+s,At(gate,0,0),along);
                var access=holder.gameObject.AddComponent<StationAccess>();

                // Compact booth, metal corners, recessed plinth, counter, windows on four sides.
                const float c=32.24f;
                Box(c,street,.49f,1.69f,cabinWidth,.98f,neutral);
                Box(c,street,.095f,1.72f,cabinWidth+.028f,.19f,charcoal);
                Box(c,street,.995f,1.80f,cabinWidth+.09f,.064f,silver);
                Box(c,street,2.206f,1.72f,cabinWidth,.32f,neutral);
                Box(c,street,2.407f,2.02f,cabinWidth+.29f,.103f,charcoal);
                Box(c,street,2.475f,2.07f,cabinWidth+.33f,.05f,silver);
                Box(c-.87f,street,2.187f,.051f,cabinWidth-.02f,.26f,blue);
                access.boothSign=Anchor(holder,"Booth sign",At(c-.901f,street,2.187f),-along);
                Box(c+.70f,street,1.117f,.175f,.39f,.246f,ink);
                Box(c-.18f,street,1.21f,.12f,.343f,.33f,charcoal);
                Box(c-.03f,street,1.62f,.038f,cabinWidth*.78f,.73f,Tint(0x435457));
                Solid(At(c,street,1.19f),along,new Vector3(1.7f,2.38f,cabinWidth),"Güvenlik");
                var panes=Anchor(holder,"Booth glazing",At(c,street,1.52f),along);
                Block(panes,"Windows",Vector3.zero,new Vector3(cabinWidth-.02f,1.05f,1.645f),"Front_Glass");
                foreach(int k in new[]{-1,1})
                {
                    Box(c,street+k*cabinWidth*.48f,1.57f,.044f,.061f,1.12f,charcoal);
                    Box(c+k*.818f,street,1.59f,.062f,.036f,1.15f,charcoal);
                    foreach(int f in new[]{-1,1})
                        Box(c+k*.82f,street+f*cabinWidth*.474f,1.19f,.069f,.068f,2.35f,charcoal);
                    Box(c,street+k*cabinWidth*.51f,.87f,1.62f,.013f,.075f,blue);
                }
                // The kiosk canopy is deeper than a passenger shelter, with a lipped eave.
                Box(34.23f,0,2.762f,6.01f,edge*2+.18f,.135f,charcoal);
                Box(34.23f,0,2.85f,6.17f,edge*2+.31f,.064f,silver);
                for(int j=0;j<8;j++)
                    Box(31.43f+j*.82f,0,2.666f,.076f,edge*2-.08f,.093f,Tint(0x6e7675));
                foreach(int side in new[]{-1,1})
                {
                    for(int j=0;j<3;j++)
                    {
                        float a=31.54f+j*2.58f;
                        Box(a,side*(edge-.067f),1.34f,.088f,.092f,2.7f,charcoal);
                        Solid(At(a,side*(edge-.067f),1.3f),along,new Vector3(.1f,2.65f,.1f),"Gate post");
                    }
                    Box(34.1f,side*1.05f,2.6f,3.7f,.13f,.051f,white);
                    var edgePoint=At(34.15f,side*(edge-.056f),0);
                    var fence=Tint(0x264c41);
                    for(int i=0;i<51;i++)
                        Box(31.62f+i*.101f,side*(edge-.056f),.615f,.012f,.014f,1.115f,fence);
                    foreach(float level in new[]{.12f,.42f,.72f,1f,1.17f})
                        Box(34.15f,side*(edge-.056f),level,5.16f,.038f,.034f,fence);
                    Solid(edgePoint+U*.59f,along,new Vector3(5.1f,1.17f,.042f),"Platform fence");
                }
                // Free outward lane and a street-facing validator on the inbound lane.
                float exit=-.56f, entry=.638f;
                foreach(float x in new[]{-1.235f,.024f,1.24f})
                {
                    Box(gate,x,.495f,1.034f,.204f,.93f,silver);
                    Box(gate,x,.103f,1.064f,.22f,.185f,charcoal);
                    Box(gate,x,.985f,1.07f,.229f,.109f,Tint(0x485966));
                    Box(gate-.528f,x,.844f,.029f,.173f,.177f,ink);
                    Box(gate-.547f,x,.844f,.014f,.102f,.066f,x<.3f?Tint(0x24c86e):Tint(0xd03933));
                    Solid(At(gate,x,.51f),along,new Vector3(1.06f,1.04f,.22f),"Turnstile housing");
                }
                foreach(float x in new[]{.024f,1.24f})
                {
                    Box(gate+.399f,x,1.092f,.195f,.163f,.18f,charcoal);
                    Box(gate+.436f,x,1.223f,.184f,.208f,.224f,Tint(0xe39625));
                    Box(gate+.534f,x,1.251f,.026f,.164f,.113f,ink);
                    Box(gate+.551f,x,1.258f,.01f,.128f,.067f,Tint(0x64b8cb));
                    Box(gate+.422f,x,1.342f,.11f,.142f,.019f,ink);
                }
                Box(gate,exit,2.321f,.092f,1.079f,.24f,Tint(0x135943));
                Box(gate,entry,2.321f,.092f,1.05f,.24f,blue);
                foreach(float x in new[]{exit,entry}) Box(gate,x,2.527f,.046f,.045f,.178f,charcoal);
                access.entrySign=Anchor(holder,"In",At(gate+.05f,entry,2.321f),along);
                access.exitSign=Anchor(holder,"Out",At(gate-.05f,exit,2.321f),-along);
                access.reader=Anchor(holder,"Gaziantep Kart",At(gate+.56f,.024f,1.19f),along);
                access.accepted=Block(access.reader,"Validation lamp",new Vector3(0,.063f,.017f),new Vector3(.152f,.078f,.019f),"PT8_Button_Green");
                access.card=Block(access.reader,"Travel card",new Vector3(0,0,.28f),new Vector3(.117f,.073f,.006f),"PT8_Off_White");
                access.card.gameObject.SetActive(false);access.accepted.gameObject.SetActive(false);
                var stop=Anchor(holder,"Inbound bar",At(gate,entry,.53f),along);
                access.barrier=stop.gameObject.AddComponent<BoxCollider>();
                access.barrier.size=new Vector3(1.04f,1.065f,.12f);
                access.exitStop=Anchor(holder,"Outbound lane",At(gate,exit,.53f),along).gameObject.AddComponent<BoxCollider>();
                access.exitStop.size=new Vector3(.996f,1.065f,.12f);
                access.exitStop.enabled=false;
                access.entryArm=Anchor(holder,"Entry spindle",At(gate,.137f,.82f),along);
                access.exitArm=Anchor(holder,"Exit spindle",At(gate,-.088f,.82f),along);
                float sign=s==0?-1:1;
                foreach(int side in new[]{1,-1})
                {
                    var arm=side==1?access.entryArm:access.exitArm;
                    Block(arm,"Pivot",Vector3.zero,new Vector3(.123f,.178f,.187f),"Frame_Grey");
                    Block(arm,"Rail",Vector3.right*(.431f*side*sign),new Vector3(.877f,.045f,.049f),"Steel");
                    Block(arm,"End",Vector3.right*(.855f*side*sign),new Vector3(.092f,.053f,.059f),"PT8_Rubber_Grey");
                }
            }

            public void Station()
            {
                Vector3 Axis(int s) => Flat(Part($"Station_Bench_{s}_7").bounds.center-Part($"Station_Bench_{s}_6").bounds.center).normalized;
                for(int side=0;side<2;side++)
                {
                    var along=Axis(side);
                    for(int j=0;j<11;j++) Shelter(side,j,along);
                    Entrance(side,along);
                    var front=Vector3.Cross(along,U)*(side==0?1:-1);
                    var centre=Part($"Station_End_Ramp_{side}_1").bounds.center;
                    foreach(int edge in new[]{-1,1})
                    {
                        Vector3 start=centre+front*(edge*(side==0?2.11f:1.78f))-along*1.06f;
                        start.y=-1.385f;
                        Vector3 end=start+along*2.13f-U*.215f;
                        for(int j=0;j<=3;j++)
                        {
                            Vector3 z=Vector3.Lerp(start,end,j/3f);
                            Rod(enamel,z,z+U*.95f,.025f,.025f,silver);
                            enamel.Frustum(z,.065f,-.018f,.062f,.02f,8,charcoal,true,true);
                        }
                        foreach(float h in new[]{.23f,.64f,.95f})
                            Rod(enamel,start+U*h,end+U*h,.025f,.025f,silver,10);
                        if(edge>0)
                        {
                            for(int k=1;k<30;k++)
                            {
                                Vector3 z=Vector3.Lerp(start,end,k/30f);
                                Rod(enamel,z+U*.23f,z+U*.94f,.006f,.006f,charcoal,4);
                            }
                        }
                        Solid((start+end)*.5f+U*.44f,along,new Vector3(2.1f,.94f,.055f),"Access handrail");
                    }
                }
                Vector3 x=Axis(0),n=Vector3.Cross(x,U);
                Vector3 datum=new(-137.24f,-1.748f,172.78f);
                Vector3 P(float forward,float left) => datum+x*forward+n*left;
                foreach(var (along,side,name,id) in new (float,float,string,int)[]{
                    (2,9.1f,"torun_c",102),(7,9.8f,"nermin_b",103),(12.5f,9.4f,"torun_b",104),
                    (13.7f,9.7f,"nermin_c",105),(18,9.45f,"nermin_a",106),(23,9.3f,"torun_a",107),
                    (25,9.1f,"nermin_b",108),(26.4f,9.6f,"torun_b",109),(31,9.3f,"torun_c",110)})
                {
                    Vector3 q=P(along,side);q.y=-1.38f;
                    float facing=R(-50,50);
                    int bench=id==103?7:id==107?9:-1;
                    if (bench>=0) facing=id==103?-4f:3f;
                    if (id==104) facing=63f;
                    if (id==105) facing=-59f;
                    Passenger(q,Quaternion.Euler(0,facing,0)*-n,name,id,bench);
                }
                Storefronts();
                // Short band of worn pale markings across the south carriageway.
                // Only paint asphalt, never the tactile strip, kerb or rail bed.
                Physics.SyncTransforms();
                for(int i=0;i<17;i++)
                {
                    var stripe=Geo(70.35f+.91f*i,-20.53f+.045f*i);
                    if(!Physics.Raycast(stripe+U*1.35f,Vector3.down,out var hit,1.7f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                        || !Carriageway(hit.collider.name) || Mathf.Abs(hit.point.y-stripe.y)>.041f)continue;
                    Slab(paving,hit.point+.018f*U,North-East*.05f,2.79f,.012f,.415f,Tint(0xd3d2c8));
                }
                Kerbs();
                Park(x,n);
                Plaza();
                // Pavers at the ramp, before the exposed tip of the pedestrian island.
                for(int j=0;j<16;j++)
                {
                    Vector3 p=P(40.05f+j*.205f,-.31f);
                    p.y=-1.594f;
                    Slab(paving,p-U*.083f,x,.204f,.166f,1.62f,Tint(j%3==0?0xa46e53:0xae7c62));
                    Slab(paving,p+n*.63f+U*.006f,x,.196f,.009f,.27f,Tint(0xd9aa39));
                }
                // Keep the edge beds out of the walkable bridge and route.
                for(int j=0;j<3;j++)
                    Bed(Geo(102+2.4f*j,-4.9f+.66f*j),(East+North*.28f).normalized,2.18f,1.36f,true);
                // Replace the spherical canopy clusters on the canal trees with branches
                // rooted at their original surveyed mesh positions, retaining trunk collisions.
                var stems=Part("Street_Tree_Trunks__Tree_Bark").GetComponent<MeshFilter>();
                if (stems && stems.sharedMesh.isReadable)
                {
                    var bases=new System.Collections.Generic.List<Vector3>();
                    foreach(Vector3 v in stems.sharedMesh.vertices)
                    {
                        Vector3 w=stems.transform.TransformPoint(v);
                        if(w.y> -1.56f || bases.Any(b=>(w-b).sqrMagnitude<1))continue;
                        bases.Add(w);
                    }
                    if(bases.Count>0)
                    {
                        foreach(var old in source.Where(r=>r.name.StartsWith("Street_Tree_Foliage")))old.enabled=false;
                        foreach (var pos in bases)
                            Plane(pos,R(8.6f,13.7f),R(2.64f,4.65f),false,rng.Next(5)==0);
                    }
                    Debug.Log("Arrival canal trees "+bases.Count);
                }
                var print=Asset<Material>("Arrival poster.mat",()=>new Material(Shader.Find("Universal Render Pipeline/Lit")));
                var poster=AssetDatabase.LoadAssetAtPath<Texture2D>(Packs+"antep-platform.png");
                if(!poster)throw new InvalidDataException("Missing platform artwork");
                print.SetTexture("_BaseMap",poster);
                print.SetFloat("_Smoothness",.18f);
                EditorUtility.SetDirty(print);
                Piece(host,"Gaziantep posters",Store(posters,"Arrival prints"),print,false,true);
                DistrictPlanting();
                SaveLeaves(0);
            }

            public void Museum()
            {
                // The long limestone wing faces the station. It is separate from
                // the drum behind the entrance and from the small stair plaque.
                // Local control points follow the mapped west footprint, with a
                // return to the existing entrance (photos 12 and 13 in tram-and-materials).
                Vector3[] line = {
                    new(-4.37f,0,18.32f),new(-10.45f,0,18.32f),new(-25.4f,0,10.72f),
                    new(-31.1f,0,12.9f),new(-36.2f,0,9.4f),new(-40.4f,0,5.3f),
                    new(-44,0,-.5f),new(-46.7f,0,-7f),new(-48.4f,0,-14),
                    new(-49.2f,0,-21),new(-48.9f,0,-28),new(-47.7f,0,-35),
                    new(-45.2f,0,-42),new(-41.3f,0,-49),new(-35.1f,0,-56.2f),
                    new(-28.3f,0,-62.5f),new(-17,0,-66.5f),new(-.2f,0,-68.1f)
                };
                for(int j=0;j<line.Length-1;j++)
                {
                    Vector3 a=line[j],b=line[j+1],axis=(a-b).normalized,n=Vector3.Cross(axis,U);
                    Vector3 mid=(a+b)*.5f;
                    float length=(a-b).magnitude;
                    int panels=Mathf.CeilToInt(length/2.4f);
                    float w=length/panels;
                    float recess=j<3?.65f:2.1f;
                    Slab(paving,mid-n*.3f+U*5.92f,axis,length+.05f,6.4f,.52f,Tint(0x827e76));
                    Slab(enamel,mid-n*1.65f+U*2.72f,axis,length+.09f,.24f,3.34f,ink);
                    Slab(paving,mid-n*1.6f+U*9.16f,axis,length+.18f,.12f,3.6f,Tint(0xd4c9b7));
                    if(j!=0)
                    {
                        Slab(enamel,mid-n*recess+U*.59f,axis,length+.13f,4.3f,.22f,Tint(0x34404a));
                        Solid(mid-n*recess+U*.6f,axis,new Vector3(length,4.4f,.24f),"Recessed arcade");
                    }
                    for(int k=0;k<panels;k++)
                    {
                        Vector3 centre=a-axis*((k+.5f)*w);
                        for(int row=0;row<4;row++)
                        {
                            var col=Tint(0xe3d6be)*R(.925f,1.025f);
                            Slab(paving,centre+U*(3.52f+row*1.6f),axis,w+.003f,1.602f,.12f,col);
                        }
                        if(j==0)continue;
                        Slab(enamel,centre-n*(recess-.128f)+U*.72f,axis,w-.08f,3.51f,.035f,Tint(0x526875));
                        Slab(enamel,centre-n*(recess-.17f)+U*1.75f,axis,w,.084f,.06f,ink);
                        if(k%2==0)
                        {
                            var foot=centre+axis*(w*.5f)-n*.30f;
                            paving.Frustum(foot,.213f,-1.75f,.211f,2.7f,12,Tint(0x51525b),true,false);
                            Solid(foot+U*.49f,axis,new Vector3(.43f,4.3f,.43f),"Arcade pier");
                        }
                    }
                }
                foreach (var old in source.Where(r=>r.name.StartsWith("Rotunda_Panorama_Original_Logo_")))old.enabled=false;
                Vector3 towards=(line[1]-line[2]).normalized;
                var rotation=Quaternion.Euler(0,Yaw(towards),0);
                Vector3 signAt=(line[1]+line[2])*.5f+U*5.93f+rotation*Vector3.forward*.125f;
                foreach(var inkName in new[]{"red","white"})
                {
                    var mark=Part("Exterior_Panorama_Original_Artwork_"+inkName);
                    var copy=Object.Instantiate(mark.gameObject,host);
                    copy.name="West sign "+inkName;
                    var model=copy.transform;
                    const float zoom=2.22f;
                    model.SetPositionAndRotation(signAt+rotation*((mark.transform.position-new Vector3(7.5f,3.056f,18.27f))*zoom),rotation*mark.transform.rotation);
                    model.localScale=mark.transform.lossyScale*zoom;
                    copy.GetComponent<Renderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>("Assets/CampaignStage/Materials/01_Identity_Panorama_"+(inkName=="red"?"red":"Dark")+".mat");
                }
                // Planting along the forecourt is kept clear of the step/ramp opening.
                Vector3 street=Vector3.right;
                for(int j=0;j<3;j++)
                {
                    Vector3 centre=new(-10f-j*9,-1.69f,22-j*1.65f);
                    Bed(centre,street,7.5f,2.1f,true);
                    if(j==0) Canopy(centre-U*.02f,5.15f);
                    if(j==2)Canopy(centre-U*.02f,4.6f);
                }
                for(int j=0;j<4;j++)
                {
                    Vector3 centre=new(-32-j*3.3f,-1.72f,22-j*3.15f);
                    Bed(centre,new Vector3(1,0,1).normalized,3.4f,2.2f,j%2==0);
                }
                for(int j=0;j<5;j++)
                {
                    var p=new Vector3(11.9f+j*5f,-1.68f,21.3f-j*1.85f);
                    Bed(p,new Vector3(1,0,-.37f).normalized,4.8f,2.1f,false);
                    if(j==0)Cypress(p,9.15f);
                    if(j==1)Plane(p,4.42f,1.64f,true,true);
                    if(j==3)Cypress(p,7.3f);
                    if(j==4)Plane(p,9.5f,3.4f);
                }
                MuseumDetail(line);
                SaveLeaves(1);
            }
        }
    }
}
