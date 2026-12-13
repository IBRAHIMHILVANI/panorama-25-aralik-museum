using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    internal static partial class MuseumScenery
    {
        // See scripts/arrival_district.py. The source mesh remains available for
        // collision and reference. A second bake replaces only its own objects.
        [MenuItem("Antep Museum/Exterior/Rebuild district")]
        public static void RefitDistrict()
        {
            var scene=EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum00.unity",OpenSceneMode.Single);
            District(scene.GetRootGameObjects().Single(o=>o.transform.Find(Container)).transform);
            AssetDatabase.SaveAssets();
            if(!EditorSceneManager.SaveScene(scene)) throw new IOException(scene.path);
        }

        public static void ExteriorTest()
        {
            RefitArrival();
            TourProbe.Approach();
            RouteProbe.Run();
        }

        public static void DistrictTest()
        {
            RefitDistrict();
            TourProbe.Approach();
            RouteProbe.Run();
        }

        private static void District(Transform root)
        {
            var parent=root.Find(Container);
            var prev=parent.Find("District");
            if(prev)Object.DestroyImmediate(prev.gameObject);
            var host=new GameObject("District").transform;
            host.SetParent(parent,false);
            new ArrivalParts(root,host).BuildDistrict();
        }

        private sealed partial class ArrivalParts
        {
#pragma warning disable CS0649
            [Serializable] private class Parcel
            {
                public int id, levels;
                public string kind;
                public float x,y,dist;
                public float[] edge,roof;
            }
            [Serializable] private class Road { public int id; public float width; }
            [Serializable] private class Survey
            {
                public Parcel[] blocks;
                public Road[] roads;
                public float[] hill,fort,walk,curbs,paint,asphalt,railsCross;
            }
#pragma warning restore CS0649
            private readonly Shape homes=new(), shops=new(), relief=new(), roofs=new(), castle=new();
            private readonly Shape hardware=new(), paint=new();
            private static Vector3 At(float[] xy,int i) => Geo(xy[i],xy[i+1]);

            private void Textured(Shape data,string label,string filename=null,float haze=.9f,bool casts=true)
            {
                if(data.Triangles==0)return;
                string key="Architecture "+label;
                var shader=Shader.Find("Antep Museum/Scenery/District");
                if(!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Check District shader");
                var mat=Asset<Material>(key+".mat",()=>new Material(shader));
                mat.shader=shader;
                if(filename!=null)
                {
                    var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(Packs+filename+".png");
                    if(!tex) throw new FileNotFoundException(filename);
                    mat.SetTexture("_BaseMap",tex);
                }
                mat.SetFloat("_Haze",haze);
                EditorUtility.SetDirty(mat);
                Piece(host,key,Store(data,key),mat,casts,true);
            }

            private void Paved(Shape data,string label,string pack,float scale, bool solid)
            {
                string key="Architecture "+label;
                var mat=Finish(key,pack,Color.white,scale,.27f,.18f,.27f,.21f,.14f,.02f);
                mat.EnableKeyword("_VERTEX_TINT");mat.SetFloat("_VertexTint",1);mat.SetFloat("_Cull",0);
                var mesh=Store(data,key);
                Piece(host,key,mesh,mat,false,true);
                if(solid)host.Find(key).gameObject.AddComponent<MeshCollider>().sharedMesh=mesh;
            }

            private static void Floor(Shape part,float[] verts,float level,Color tint)
            {
                for(int i=0;i<verts.Length;i+=6)
                {
                    var a=At(verts,i)+U*level;
                    var b=At(verts,i+2)+U*level;
                    var c=At(verts,i+4)+U*level;
                    if(Vector3.Cross(b-a,c-a).y<0)(c,b)=(b,c);
                    if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-9f)continue;
                    int t=part.points.Count;
                    part.points.Add(a);part.points.Add(b);part.points.Add(c);
                    for(int j=0;j<3;j++)
                    {
                        part.normals.Add(U);part.uv.Add(Vector2.zero);part.colours.Add(tint);part.triangles.Add(t+j);
                    }
                }
            }

            public void BuildDistrict()
            {
                var survey=JsonUtility.FromJson<Survey>(File.ReadAllText("Assets/Editor/ArrivalDistrict.json"));
                if(survey.blocks.Length<200 || survey.fort.Length<50)throw new InvalidDataException("District map incomplete");
                var roads=survey.roads.Select(r=>"Street_"+r.id+"_").ToArray();
                int replaced=0;
                foreach(var r in source)
                {
                    string id=r.name;
                    if(id=="Skyline" || id.StartsWith("Neighbor_Window") || id.StartsWith("Road_Lane_Dashes"))r.enabled=false;
                    if((id.StartsWith("Building_OSM_") || id.StartsWith("Building_Roof_")) &&
                        !id.Contains("_609880668_") && !id.Contains("_1005620794_"))
                    {
                        r.enabled=false;
                        if(id.StartsWith("Building_OSM_"))replaced++;
                    }
                    if(id.StartsWith("Sidewalk_Floor_") || id.StartsWith("Curb_Bevels") || roads.Any(p=>id.StartsWith(p)))
                    {
                        r.enabled=false;
                        foreach(var col in r.GetComponents<Collider>())col.enabled=false;
                    }
                }
                if(replaced<200)throw new InvalidDataException("Expected the original neighbourhood meshes");
                foreach(var block in survey.blocks) Building(block);
                Fort(survey);
                Streets(survey);
                Traffic();
                StreetEdges();
                Textured(homes,"upper storeys","gaziantep-windows");
                Textured(shops,"street fronts","gaziantep-street");
                Textured(relief,"balconies");
                Textured(roofs,"roofscape");
                Textured(castle,"Kale Surlari","havara-rock-albedo",.56f,false);
                Textured(hardware,"street furniture");
                Textured(paint,"lane paint",null,1,false);
                Debug.Log($"DISTRICT {replaced} replaced. {survey.blocks.Length} parcels, {survey.roads.Length} street sections. Facades incl roofs {homes.Triangles+shops.Triangles+relief.Triangles+roofs.Triangles} triangles");
            }

            // A patch is exactly one storey. Never stretch a texture containing a
            // complete building over an arbitrary number of floors.
            private static void PanelUV(Shape shape,Vector3 a,Vector3 b,float h,Color color,float x0,float y0,float x1,float y1)
            {
                shape.Quad(a,a+U*h,b+U*h,b,color,new Vector2(x0,y0),new Vector2(x0,y1),new Vector2(x1,y1),new Vector2(x1,y0));
            }

            private void Building(Parcel p)
            {
                bool office=p.kind is "civic" or "school" or "office" or "bank";
                bool depo=p.kind=="depo", near=p.dist<112f, terrace=depo || p.kind=="ochre";
                bool house=p.kind is "house" or "stone" or "peach";
                int floors=p.levels;
                float ground=office?4.05f:house?3.06f:3.56f;
                float step=office?3.34f:3.06f;
                float top=ground+step*(floors-1);
                float baseLine=-.32f;
                int pattern=p.kind switch
                {
                    "navy"=>3,"depo"=>0,"ochre"=>1,"peach"=>0,"stone"=>2,
                    _=>p.id%7==0 && !house ?3:p.id%3
                };
                var shade=Tint(p.kind switch {
                    "peach"=>0xffc6a1,"ochre"=>0xe9cba8,"navy"=>0x494a52,"depo"=>0xc3cdd2,
                    "school"=>0xe8e5d8,"civic"=>0xe4cfaa,"bank"=>0xbababc,
                    _=>house?0xc9b99f:0xe5dece });
                Color tint=p.kind=="peach"?Tint(0xffd4b6):Color.white*R(.78f,1.01f);
                var roof=Tint(office?0x696965:p.id%4==1?0xb27151:0x978f83);
                Floor(roofs,p.roof,top,roof);
                var centre=Geo(p.x,p.y)+U*top;
                float longest=0;
                var axis=East;
                for(int i=0;i<p.edge.Length;i+=2)
                {
                    Vector3 a=At(p.edge,i), b=At(p.edge,(i+2)%p.edge.Length);
                    var x=(b-a).normalized;
                    var n=Vector3.Cross(U,x);
                    float length=(a-b).magnitude;
                    if(length<.08f)continue;
                    if(length>longest){longest=length;axis=x;}
                    if(length<2.78f || p.kind=="mosque")
                    {
                        Patch(relief,a+U*baseLine,a+U*top,b+U*top,b+U*baseLine,shade);
                        continue;
                    }
                    int modules=Mathf.Max(1,Mathf.RoundToInt(length/(office?12:10.25f)));
                    float span=length/modules;
                    int business=office || p.kind=="navy" ?3:house || depo?1:p.id%2==1?0:2;
                    for(int j=0;j<modules;j++)
                    {
                        var left=a+x*(span*j);
                        var right=left+x*span;
                        var mid=(left+right)*.5f;
                        int strip=business;
                        if(!office && !house && !depo && j%3==1)strip=3;
                        float v=(3-strip)*.25f;
                        PanelUV(shops,left+U*baseLine,right+U*baseLine,ground-baseLine,tint,.007f,v+.006f,
                            span<5?.327f:span<8?.663f:.993f,v+.244f);
                        if(office)
                        {
                            Civic(left,right,x,n,ground,top,floors,shade,near,p.kind);
                            continue;
                        }
                        int pat=pattern;
                        if(modules>2 && j%2==1 && !depo)pat=pattern==2?0:2;
                        bool flip=(p.id+j)%2==1;
                        for(int k=0;k<floors-1;k++)
                        {
                            float y=ground+k*step;
                            bool crown=terrace && k==floors-2;
                            if(crown)
                            {
                                PanelUV(shops,left+U*y,right+U*y,step,Tint(0xc4c9cd),.01f,.037f,.99f,.208f);
                                int panes=Mathf.Max(2,Mathf.RoundToInt(span/1.28f));
                                for(int r=0;r<panes;r++)
                                    Slab(relief,left+x*(span*r/panes)+U*(y+step*.5f)+n*.078f,x,.073f,step,.12f,creamTrim);
                                Slab(relief,mid+U*(y+.37f)+n*.19f,x,span,.7f,.39f,shade);
                                Slab(relief,mid+U*(y+1.01f)+n*.3f,x,span,.055f,.085f,silver);
                                continue;
                            }
                            float u0=pat%2*.5f+.008f, u1=u0+(span<4.9f?.15f:span<7.65f?.315f:.481f);
                            float y0=(pat<2?.5f:0)+.005f+(k%3)/6f;
                            PanelUV(homes,left+U*y,right+U*y,step,tint,flip?u1:u0,y0,flip?u0:u1,y0+.156f);
                            if(!near || span<5.1f)continue;
                            if(pat==2 || pat==3 || pat==1 && span>7.7f)
                            {
                                float w=span*(span<7.65f?.45f:.324f);
                                Vector3 balcony=mid+U*y+n*.213f;
                                if(pat==1)balcony+=x*span*(flip?-.326f:.326f);
                                Slab(relief,balcony,x,w,.17f,.52f,shade);
                                if(pat==1)
                                {
                                    PanelUV(homes,balcony-x*(w*.48f)+n*.22f,balcony+x*(w*.48f)+n*.22f,step,tint,.821f,y0,.988f,y0+.157f);
                                    foreach(float s in new[]{-1f,1f}) Slab(relief,balcony+x*(s*w*.486f)+U*(step*.5f),x,.086f,step,.46f,shade);
                                }
                                else
                                {
                                    Slab(relief,balcony+U*.96f+n*.221f,x,w,.053f,.065f,charcoal);
                                    for(int r=0;r<=6;r++)Slab(relief,balcony+x*(r/6f-.5f)*w+U*.52f+n*.221f,x,.031f,.91f,.04f,charcoal);
                                }
                            }
                            if((p.id+j+k)%5==0)
                            {
                                Vector3 ac=mid+x*(span*.215f)+n*.19f+U*(y+.54f);
                                Slab(relief,ac,x,.83f,.54f,.37f,creamTrim);
                                Slab(relief,ac+n*.195f,x,.68f,.4f,.03f,Tint(0x777972));
                                for(int r=-2;r<=2;r++)Slab(relief,ac+n*.215f+U*(r*.073f),x,.69f,.022f,.015f,silver);
                            }
                        }
                        if(near && span>6 && strip==2)
                        {
                            Slab(relief,mid+n*.52f+U*(ground-.77f),x,span*.91f,.18f,1.1f,Tint(0x7c2e28));
                            Slab(relief,mid+n*.99f+U*(ground-.93f),x,span*.91f,.24f,.12f,Tint(0x963e35));
                        }
                    }
                    if(near || length>8)
                    {
                        var middle=(a+b)*.5f;
                        Slab(relief,middle+U*ground,x,length+.03f,.21f,office?.58f:.36f,shade);
                        Slab(roofs,middle+U*(top+.08f),x,length+.21f,.23f,terrace?1.3f:.44f,shade);
                        if(near)
                        {
                            Slab(relief,a+n*.06f+U*(top*.5f),x,.12f,top,.151f,silver);
                            Slab(roofs,middle+U*(top+.23f),x,length+.26f,.083f,terrace?1.42f:.48f,roof);
                        }
                    }
                }
                if(p.kind=="mosque")
                {
                    roofs.Frustum(centre,7,0,5,3,18,roof,true,false);
                    roofs.Frustum(centre,5,3,.2f,5,18,roof,true,true);
                    Vector3 tower=centre+6*axis;
                    roofs.Frustum(tower,1,-top, .71f,14,12,shade,true,true);
                    roofs.Frustum(tower,.94f,14,.02f,20,12,charcoal,true,true);
                    roofs.Frustum(tower,.76f,9,1.56f,10,12,shade,true,true);
                }
                else if(longest>6 && (near || p.id%3==0))
                {
                    float w=Mathf.Min(4.35f,longest*.31f);
                    Slab(roofs,centre+U*.88f,axis,w,1.76f,2.82f,shade);
                    Slab(roofs,centre+U*1.81f,axis,w+.23f,.12f,3.08f,roof);
                    if(!near)return;
                    for(int t=0;t<(depo?4:p.id%3);t++)
                    {
                        Vector3 mast=centre+axis*(t*1.38f-1.74f)+Vector3.Cross(axis,U)*2.05f;
                        Rod(roofs,mast,mast+U*1.46f,.055f,.043f,silver,5);
                        Vector3 v=(U*.53f-North+East*(t-.5f)*.18f).normalized;
                        Rod(roofs,mast+U*1.4f,mast+U*1.4f+v*.165f,.028f,.48f,creamTrim,12);
                        Rod(roofs,mast+U*1.4f+v*.165f,mast+U*1.4f+v*.11f,.48f,.008f,silver,12);
                    }
                    if(p.kind=="ochre" || p.id%6==1)
                    {
                        var n=Vector3.Cross(axis,U);
                        foreach(int i in new[]{-1,1})foreach(int j in new[]{-1,1})
                            Slab(roofs,centre+axis*i*2.65f+n*j*1.88f+U*1.4f,axis,.13f,2.8f,.13f,charcoal);
                        Slab(roofs,centre+U*2.8f,axis,5.93f,.16f,4.3f,charcoal);
                    }
                }
            }

            private void Civic(Vector3 a,Vector3 b,Vector3 x,Vector3 n,float ground,float top,int floors,Color tint,bool near,string kind)
            {
                float span=(b-a).magnitude;
                int bays=Mathf.Max(1,Mathf.RoundToInt(span/(kind=="civic"?2.67f:3.25f)));
                float w=span/bays;
                Patch(relief,a+U*ground,a+U*top,b+U*top,b+U*ground,tint);
                for(int k=0;k<floors-1;k++)
                {
                    float h=(top-ground)/(floors-1);
                    var left=a+U*(ground+k*h+.82f)+n*.025f;
                    var right=left+x*span;
                    PanelUV(shops,left,right,h-.97f,near?Color.white:Tint(0xb6c4cb),.02f,.05f,.98f,.213f);
                    if(near)Slab(relief,(left+right)*.5f+U*.02f+n*.07f,x,span,.15f,.24f,silver);
                }
                for(int j=0;j<bays;j++)
                {
                    var foot=a+x*w*(j+.5f);
                    if(kind=="school" && near)
                    {
                        // Narrow springing, stepped voussoirs above the dark glazing.
                        Slab(relief,foot-x*w*.49f+U*1.46f+n*.22f,x,.39f,2.96f,.53f,creamTrim);
                        for(int k=-7;k<7;k++)
                        {
                            Vector3 Arch(float i)=>foot+x*(w*i/14)+U*(3.82f-1.23f*Mathf.Pow(Mathf.Abs(i)/7,1.55f))+n*.46f;
                            Vector3 l=Arch(k),r=Arch(k+1);
                            Patch(relief,l,l+U*.27f,r+U*.27f,r,k%2==0?creamTrim:charcoal);
                        }
                    }
                    Vector3 c=foot-x*(w*.5f)+U*(top*.5f);
                    Slab(relief,c+n*.17f,x,kind=="civic"?.55f:.27f,top,kind=="civic"?.88f:.399f,tint);
                    if(near)Slab(relief,c+x*(w*.5f)+U*(ground*.5f)+n*.09f,x,.071f,top-ground,.15f,charcoal);
                }
            }

            private void Fort(Survey map)
            {
                var centre=Geo(555,32);
                // The western gate is open in the mapped wall. The earth below it
                // joins the two ends of the rampart without a fabricated circular ring.
                void Stone(Vector3 p,Vector3 q,Vector3 r,Vector3 s,Color c)
                {
                    float w=(s-p).magnitude/7.4f;
                    castle.Quad(p,q,r,s,c,Vector2.zero,new Vector2(0,1.46f),new Vector2(w,1.46f),new Vector2(w,0));
                }
                var wall=map.fort;
                float crest=38.4f;
                for(int i=0;i<map.hill.Length;i+=2)
                {
                    var a=At(map.hill,i);
                    var b=At(map.hill,(i+2)%map.hill.Length);
                    Vector3 Slope(Vector3 v)=>Vector3.Lerp(centre,v,.62f)+U*29f;
                    Stone(a-U,b-U,Slope(b),Slope(a),Tint(0xc2a576));
                    Stone(Slope(a),Slope(b),centre+U*29,centre+U*29,Tint(0xb79662));
                }
                for(int i=0;i<wall.Length;i+=2)
                {
                    var a=At(wall,i);
                    var b=At(wall,(i+2)%wall.Length);
                    var x=(b-a).normalized;
                    var side=Vector3.Cross(x,U);
                    if(Vector3.Dot(side,a-centre)<0)side=-side;
                    float len=(a-b).magnitude;
                    float h=crest+(len<9?1.32f:0)+.32f*Mathf.Sin(i);
                    Stone(a+U*17,a+U*h,b+U*h,b+U*17,Tint(0xe9dabd)*(.91f+.09f*Mathf.Cos(i)));
                    Slab(roofs,(a+b)*.5f+U*h,x,len+.18f,.31f,.55f,Tint(0xd3be99));
                    for(float u=1.8f;u<len-1;u+=3.4f)
                        Slab(roofs,a+u*x+side*.14f+U*(h-3.44f),x,.29f,.98f,.25f,Tint(0x46372c));
                }
                // Stone face on the west side facing the tram.
                var start=Geo(502,0);
                var end=Geo(504,49);
                Stone(start+U*14,start+U*crest,end+U*crest,end+U*14,Tint(0xc7b79e));
                foreach(var p in new[]{Geo(501,-1),Geo(499,29),Geo(501,46)})
                {
                    Slab(roofs,p+U*33.6f,North,8.8f,15,8.4f,Tint(0xcbbc9f));
                    Slab(roofs,p+U*41.13f,North,9.15f,.4f,8.78f,Tint(0xbaa783));
                    for(int k=-1;k<2;k++)Slab(roofs,p-East*4.25f+U*38.5f+North*k*2.14f,North,.42f,1.09f,.15f,ink);
                }
                var flag=Geo(511,1)+U*40;
                Rod(roofs,flag,flag+U*10,.116f,.091f,silver,6);
                Patch(roofs,flag+U*9.9f,flag+U*6.5f,flag+U*6.1f+North*5,flag+U*9.52f+North*5,Tint(0xc5202b));
            }

            private readonly Shape bulbs=new();
            private void Lens(Vector3 pos,Vector3 x,Vector3 n, float radius, Color c,Vector2 interval)
            {
                Vector3 Edge(int k)=>pos+(x*Mathf.Cos(k*Mathf.PI/8)+U*Mathf.Sin(k*Mathf.PI/8))*radius;
                for(int i=0;i<16;i+=2)
                    bulbs.Quad(Edge(i),Edge(i+1),Edge(i+2),pos,c,interval,interval,interval,interval);
                for(int i=0;i<8;i++)
                    Patch(hardware,Edge(i),Edge(i)+n*.127f,Edge(i+1)+n*.127f,Edge(i+1),ink);
            }

            private void Signal(float e,float n,Vector3 facing,int phase,bool arm=false,bool pedestrian=false)
            {
                var p=Geo(e,n);
                var z=facing.normalized;
                var x=Vector3.Cross(z,U);
                float h=arm?6.32f:pedestrian?2.88f:3.89f;
                hardware.Frustum(p,.18f,-.035f,.135f,.46f,10,charcoal,true,true);
                hardware.Frustum(p,arm?.114f:.084f,.39f,.068f,h,10,Tint(0x717a7a),true,true);
                Solid(p+U*1.57f,x,new Vector3(.19f,3.22f,.19f),"Signal pole");
                void Head(Vector3 a,bool walk)
                {
                    float w=walk?.31f:.388f;
                    Slab(hardware,a,x,w+.07f,walk?.64f:1.12f,.195f,ink);
                    Slab(hardware,a+z*.107f,x,w+.026f,walk?.595f:1.072f,.025f,silver);
                    Slab(hardware,a+z*.138f,x,w,walk?.56f:1.024f,.056f,Tint(0x191c1e));
                    float start=phase==0?0:21;
                    Color red=Tint(0xff1a0d);red.a=0;
                    var glass=a+z*.171f;
                    if(walk)
                    {
                        // Orthogonal standing and walking figures on the two lenses.
                        for(int i=0;i<2;i++)
                        {
                            var at=glass+U*(i==0?.142f:-.142f);
                            var light=i==0?red:Tint(0x23ee7e);
                            var timing=new Vector2(42,53);
                            void Stroke(float l,float d,float r,float t,float w0)
                            {
                                Vector3 b=at+x*l+U*d,c=at+x*r+U*t;
                                var u=Vector3.Cross(z,(c-b).normalized)*w0;
                                bulbs.Quad(b-u,b+u,c+u,c-u,light,timing,timing,timing,timing);
                            }
                            Stroke(0,.068f,0,.10f,.019f);
                            Stroke(0,.055f,0,-.023f,.022f);
                            foreach(int k in new[]{-1,1})
                            {
                                Stroke(0,-.014f,k*(i==0?.021f:.059f),-.095f,.011f);
                                Stroke(0,.041f,k*.046f,i==0?-.018f:k*.026f,.009f);
                            }
                        }
                        return;
                    }
                    Lens(glass+U*.332f,x,z,.136f,red,new Vector2(start,start+19));
                    Lens(glass,x,z,.136f,Tint(0xffa400),new Vector2(start+16,start+19));
                    Lens(glass-U*.332f,x,z,.136f,Tint(0x0ae97b),new Vector2(start,start+16));
                }
                Head(p+U*(pedestrian?2.50f:3.26f)+z*.192f,pedestrian);
                if(arm)
                {
                    var a=p+U*(h-.59f);
                    Vector3 bend=a+x*.68f+U*.58f,tip=bend+x*3.62f;
                    Rod(hardware,a,bend,.087f,.076f,silver,9);
                    Rod(hardware,bend,tip,.079f,.061f,silver,9);
                    Rod(hardware,p+U*(h-1.65f),bend+x*1.66f,.046f,.044f,silver,7);
                    Head(tip-U*.47f+z*.18f,false);
                }
            }

            private void Sign(Vector3 foot,Vector3 normal,bool parking,bool chevron=false)
            {
                Vector3 z=normal.normalized,x=Vector3.Cross(z,U),p=foot+U*2.29f;
                Rod(hardware,foot,p,.048f,.036f,silver,8);
                if(chevron)
                {
                    Slab(hardware,p-U*.895f,x,.54f,1.27f,.083f,ink);
                    for(int k=0;k<3;k++)
                    {
                        var a=p-U*(.45f+k*.38f)+z*.05f;
                        foreach(int i in new[]{-1,1})Patch(hardware,a,a+x*i*.265f-U*.16f,a+x*i*.265f-U*.34f,a-U*.18f,Tint(0xf7bb14));
                    }
                }
                void Disk(float radius,float d,Color shade)
                {
                    Vector3 c=p+z*d;
                    Vector3 V(int k)=>c+(x*Mathf.Cos(k*Mathf.PI/12)+U*Mathf.Sin(k*Mathf.PI/12))*radius;
                    for(int k=0;k<24;k+=2)Patch(hardware,c,V(k),V(k+1),V(k+2),shade);
                }
                Disk(.384f,0,silver);
                Disk(.367f,.013f,parking?Tint(0xd91e27):white);
                Disk(parking?.294f:.344f,.021f,Tint(0x164b97));
                if(parking)
                {
                    var c=p+z*.037f;
                    Vector3 t=(U+x)*.209f,b=(U-x)*.035f;
                    Patch(hardware,c-t-b,c-t+b,c+t+b,c+t-b,Tint(0xd91e27));
                }
                else
                {
                    Vector3 dir=(-U+x).normalized, cross=(U+x).normalized;
                    Vector3 tip=p+z*.034f+dir*.244f;
                    Patch(hardware,tip-dir*.44f-cross*.048f,tip-dir*.44f+cross*.048f,tip+cross*.048f,tip-cross*.048f,white);
                    foreach(int k in new[]{-1,1})
                    {
                        Vector3 a=tip+cross*(k*.19f);
                        Patch(hardware,tip,a,a-dir*.081f,tip-dir*.081f,white);
                        Patch(hardware,tip,tip-dir*.197f,tip-dir*.197f+cross*(k*.08f),tip+cross*(k*.08f),white);
                    }
                }
            }

            private void Streets(Survey map)
            {
                var tarmac=new Shape();
                var walk=new Shape();
                Floor(tarmac,map.asphalt,.001f,Tint(0x57595b));
                Floor(walk,map.walk,.13f,Tint(0x9b9b97));
                Floor(paint,map.paint,.014f,Tint(0xc4c3b8));
                Floor(paint,map.railsCross,.018f,Tint(0xd9d2bf));
                for(int i=0;i<map.curbs.Length;i+=4)
                {
                    var a=At(map.curbs,i);
                    var b=At(map.curbs,i+2);
                    var n=Vector3.Cross(U,(b-a).normalized);
                    Patch(walk,a+U*.13f,b+U*.13f,b+n*.15f-U*.006f,a+n*.15f-U*.006f,Tint(0xada99e));
                    Patch(walk,a+U*.134f,a-n*.18f+U*.134f,b-n*.18f+U*.134f,b+U*.134f,Tint(0xabaaa6));
                }
                Paved(walk,"sidewalks","granite-light-photo",2.45f,true);
                Paved(tarmac,"roads","asphalt-photo",2.32f,true);
                // Oriented to the individual carriageways. Site images confirm
                // the junction type, not the exact post survey or signal timing.
                Signal(59.5f,-14.88f,-East+North*.149f,0);
                Signal(55.9f,-25.58f,-East+North*.145f,0,true);
                Signal(68,-29.27f,North,1);
                Signal(94.91f,-33.51f,-North,1,true);
                Signal(82.43f,-34.65f,-North,1);
                Signal(68.91f,-7.26f,North+East*.21f,1);
                Signal(96.6f,-16.12f,East+North*.16f,0);
                Signal(59.52f,-26.75f,North,0,false,true);
                Signal(55.4f,-14.11f,-North,0,false,true);
                Signal(80.28f,-32.62f,-East,0,false,true);
                Signal(95.11f,-32.53f,-East,0,false,true);
                Signal(-39,8.8f,-East+North*.28f,0);
                Signal(-34,-.7f,-East+North*.28f,0);
                Signal(-43,24.1f,East-North*.28f,0);
                Sign(Geo(80.68f,-28.28f),-North,false,true);
                Sign(Geo(100.42f,-17.67f),East+North*.15f,false,true);
                Sign(Geo(70.76f,-8.05f),-East,false);
                Sign(Geo(195.15f,8.86f),-East-North*.46f,true);
                Sign(Geo(174.5f,-72.85f),-East,true);
                Sign(Geo(202.85f,-74.64f),-East,true);
                // Protective flexible posts along Depo and parallel parking bays.
                for(int j=0;j<15;j++)
                {
                    Vector3 q=Geo(153+3.38f*j,-64.97f-j*.339f);
                    hardware.Frustum(q,.168f,0,.114f,.072f,8,Tint(0x9b361e),false,true);
                    hardware.Frustum(q,.066f,.071f,.045f,.738f,9,Tint(0xea461d),true,true);
                    foreach(float y in new[]{.42f,.56f,.66f})hardware.Frustum(q,.064f,y,.063f,y+.058f,8,white,true,true);
                }
                var mat=Asset<Material>("Architecture lamps.mat",()=>new Material(Shader.Find("Antep Museum/Scenery/Signal")));
                Piece(host,"Signals",Store(bulbs,"Architecture lenses"),mat,false,false);
            }
        }
    }
}
