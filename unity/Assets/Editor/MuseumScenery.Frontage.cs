using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AntepMuseum.Editor
{
    internal static partial class MuseumScenery
    {
        private sealed partial class ArrivalParts
        {
#pragma warning disable CS0649
            [Serializable] private sealed class TextShapes { public float[] city,station,castle,place,park; }
#pragma warning restore CS0649
            private static TextShapes ReadType()=>JsonUtility.FromJson<TextShapes>(File.ReadAllText("Assets/Editor/ArrivalLetters.json"));

            private static void Type(Shape mesh,Vector3 origin,Vector3 right,float[] letters,float height,Color tint)
            {
                Vector3 V(int k)=>origin+height*(right*letters[k]+U*letters[k+1]);
                for(int i=0;i<letters.Length;i+=6)
                    Patch(mesh,V(i),V(i+2),V(i+4),V(i+4),tint);
            }

            private void Signboards()
            {
                var text=ReadType();
                void Board(Vector3 p,Vector3 front,float[] top,float[] bottom)
                {
                    var n=front.normalized;
                    var x=Vector3.Cross(n,U);
                    for(int i=-1;i<=1;i+=2)
                    {
                        var q=p+x*i*1.23f;
                        Rod(hardware,q,q+U*3.42f,.057f,.05f,silver);
                        Solid(q+U*1.51f,x,new Vector3(.119f,3.04f,.119f),"Wayfinding");
                    }
                    for(int j=0;j<2;j++)
                    {
                        var c=p+U*(3.15f-j*.719f);
                        Slab(hardware,c,x,3.24f,.665f,.125f,silver);
                        Slab(hardware,c+n*.073f,x,3.21f,.642f,.033f,white);
                        Slab(hardware,c+n*.102f,x,3.136f,.585f,.042f,Tint(0x104895));
                        var r=c+n*.138f-x*1.242f;
                        Vector3 f=j==0?U:x;
                        Vector3 v=j==0?x:U;
                        Vector3 tip=r+f*.20f;
                        Patch(hardware,r-f*.2f-v*.034f,r-f*.2f+v*.034f,tip+v*.034f,tip-v*.034f,white);
                        foreach(int k in new[]{-1,1})
                        {
                            var a=tip+v*.163f*k-f*.166f;
                            Patch(hardware,tip,tip-f*.1f,a-f*.10f,a,white);
                        }
                        Type(hardware,c+n*.138f-U*.143f+x*.19f,x,j==0?top:bottom,.30f,white);
                    }
                }
                Board(Geo(102.8f,-14.36f),East+North*.16f,text.place,text.station);
                Board(Geo(64.1f,-30.27f),-East+North*.16f,text.castle,text.station);
            }

            private void Lamp(Vector3 q,Vector3 inward,float h)
            {
                var x=inward.normalized;
                hardware.Frustum(q,.156f,-.02f,.12f,.69f,10,charcoal,true,true);
                hardware.Frustum(q,.094f,.69f,.059f,h-1.64f,10,silver,true,false);
                Vector3 Arc(int k)=>q+U*(h-1.64f+Mathf.Sin(k*Mathf.PI/16)*1.64f)+x*(1-Mathf.Cos(k*Mathf.PI/16))*2.05f;
                for(int k=0;k<8;k++)Rod(hardware,Arc(k),Arc(k+1),.055f,.055f,silver,6);
                Slab(hardware,Arc(8)+x*.35f,x,.92f,.135f,.29f,charcoal);
                Slab(hardware,Arc(8)+x*.4f-U*.08f,x,.74f,.037f,.245f,white);
                Solid(q+U*1.64f,x,new Vector3(.215f,3.28f,.215f),"Mast");
            }

            private void Traffic()
            {
                var crossing=host.gameObject.AddComponent<Intersection>();
                crossing.lamps=host.Find("Signals").GetComponent<Renderer>();
                crossing.centre=Geo(81,-24);
                crossing.east=East;
                Intersection.Approach Lane(string id,int colour,bool van,float velocity,int stop,params Vector3[] points)
                {
                    var body=new ArrivalParts(host,host);
                    body.Car(Vector3.zero,Vector3.forward,colour,van,false);
                    var name="Architecture "+id;
                    var mat=Finish(name,"steel",Color.white,.94f,.12f,.05f,.08f,.78f,.22f,.28f);
                    mat.EnableKeyword("_VERTEX_TINT");
                    mat.SetFloat("_VertexTint",1);
                    mat.SetFloat("_Cull",0);
                    Piece(host,name,Store(body.enamel,name),mat,true,true);
                    var t=host.Find(name);
                    if (body.carGlass.Triangles > 0)
                    {
                        var gmat=Asset<Material>("Architecture vehicle glass.mat",()=>new Material(Shader.Find("Universal Render Pipeline/Lit")));
                        gmat.shader=Shader.Find("Universal Render Pipeline/Lit");
                        gmat.SetColor("_BaseColor",C(0x162432));
                        gmat.SetFloat("_Metallic",.22f);
                        gmat.SetFloat("_Smoothness",.92f);
                        gmat.SetFloat("_Cull",0f);
                        EditorUtility.SetDirty(gmat);
                        Piece(t,"Windows",Store(body.carGlass,name+" glass"),gmat,true,true);
                    }
                    t.position=points[stop];
                    t.forward=points[stop+1]-points[stop];
                    return new Intersection.Approach {vehicle=t,points=points,cruise=velocity,stop=stop};
                }
                crossing.flows=new[]{
                    Lane("Istasyon sedan",0xdcdcd7,false,8.4f,3,
                        Geo(124,-156),Geo(101,-103),Geo(90.4f,-58),Geo(89.8f,-36.7f),
                        Geo(89.65f,-24),Geo(94,-8),Geo(102,17),Geo(133,117),Geo(158,202)),
                    Lane("Istasyon taxi",0xe7a923,false,7.65f,3,
                        Geo(108,-129),Geo(96.9f,-101),Geo(86.5f,-59),Geo(86.1f,-36.75f),
                        Geo(85.93f,-23),Geo(91.4f,-6),Geo(98.8f,17),Geo(126.3f,105),Geo(155,201)),
                    Lane("Istasyon van",0xb6c2c8,true,7.96f,3,
                        Geo(136,192),Geo(94.9f,63),Geo(79.85f,16),Geo(75,-2),
                        Geo(72.1f,-14),Geo(71.94f,-55),Geo(77,-78),Geo(94,-130))
                };
            }

            private void StreetEdges()
            {
                Signboards();
                foreach(int e in new[]{-56,-24,8,38})
                {
                    Lamp(Geo(e,24.12f-e*.269f),-North,10.84f);
                    Lamp(Geo(e,-11.9f-e*.294f),North,10.62f);
                }
                for(int i=0;i<3;i++)Lamp(Geo(81,-43-21*i),East,11.84f);
                foreach(var q in new[]{Geo(72,8),Geo(97,27),Geo(105,-31),Geo(135,-19.85f)}) Lamp(q,North,10.85f);
                // Drain grilles, edge stones and utility covers on the asphalt.
                for(int i=0;i<9;i++)
                {
                    float e=-39+i*11;
                    var x=(East-.3f*North).normalized;
                    var n=Vector3.Cross(x,U);
                    var drain=Geo(e,-10.25f-e*.302f);
                    Slab(hardware,drain+U*.017f,x,.79f,.018f,.383f,ink);
                    for(int k=-6;k<=6;k++)Slab(hardware,drain+x*k*.059f+U*.033f,x,.026f,.016f,.37f,Tint(0x838282));
                }
                foreach(var q in new[]{Geo(27,-16),Geo(50,-20),Geo(84,-18),Geo(118,-22),Geo(153,-7),Geo(187,10)})
                {
                    hardware.Frustum(q,.37f,.008f,.35f,.032f,18,charcoal,true,true);
                    hardware.Frustum(q,.319f,.032f,.318f,.036f,18,Tint(0x777672),true,true);
                    for(int j=-3;j<=3;j++)Slab(hardware,q+East*.067f*j+U*.041f,North,.41f,.009f,.016f,charcoal);
                }
            }

            private void DistrictPlanting()
            {
                // Bank-side verge and low masonry enclosure beneath the trees.
                var along=(East+North*.605f).normalized;
                var behind=Vector3.Cross(along,U);
                Vector3 basePt=Geo(166,33.8f);
                Slab(paving,basePt+along*53+U*.64f,along,106,1.31f,.45f,Tint(0xc7bda9));
                Slab(paving,basePt+along*53+U*1.32f,along,106,.112f,.52f,Tint(0xa69784));
                Slab(planting,basePt+along*52+behind*5.09f+U*.067f,along,104,.12f,10,Tint(0x677243));
                for(int i=0;i<18;i++)
                {
                    var q=basePt+along*(i*6.2f)+behind*R(1.56f,4.14f);
                    if(i%3==0)Plane(q,R(10,15),R(3.2f,5.3f));else Canopy(q,R(7,11));
                    if(i%4!=1)Car(basePt+along*(i*6.2f)-behind*5.04f,-along,i%3==1?0x4c5f66:0xe4e4de,i%5==2);
                }
                for(int i=0;i<10;i++)
                {
                    var pillar=basePt+along*(i*11.63f);
                    Slab(paving,pillar+U*.9f,along,.63f,1.86f,.63f,creamTrim);
                    Slab(enamel,pillar+U*1.86f,along,.7f,.076f,.7f,charcoal);
                }
                for(int i=0;i<11;i++)Canopy(Geo(116+R(-4,7),36+i*7.21f),R(8.3f,13.8f));
                // Planted traffic islands separate the turn pockets from the
                // two main carriageways. The crossing and rail bed stay clear.
                Bed(Geo(80.79f,-45.26f),North,16.7f,2.08f,false);
                Bed(Geo(104.75f,-9.67f),North,7.12f,2.47f,true);
                Bed(Geo(68.52f,8.42f),North,5.82f,2.98f,false);
                Bed(Geo(131.38f,-6.32f),along,10.63f,1.73f,true);
                for(int i=0;i<6;i++)
                {
                    var a=Geo(122.45f+i*4,-9.1f+i*1.88f);
                    Cluster(a+U*.52f,1.95f,1.4f,5);
                }
                for(int i=0;i<9;i++)
                {
                    float e=179+i*2.59f;
                    var q=Geo(e,-74.89f-(e-179)*.10f)+U*.14f;
                    if(i==6 || i==7)continue;
                    Car(q,North+East*.15f,i%3==0?0x657180:0xe3e6e6,i==1);
                }
                // The Depo verge rises to a pull-in between the two streets.
                var a0=Geo(153,-74.1f);var a1=Geo(187,-77.52f);
                var b0=Geo(152,-79.5f)+U*.58f;var b1=Geo(187,-83.02f)+U*.58f;
                Patch(planting,a0,b0,b1,a1,Tint(0x90845c));
                Patch(planting,b0,b0-North*25,b1-North*25,b1,Tint(0x918560));
                for(int i=0;i<6;i++)
                {
                    var q=Geo(156+i*5.45f,-87-i*.66f)+U*.58f;
                    if(i%2==0)Car(q,-North+East*.3f,i==0?0x39464a:0xd6d7d0);
                    else Plane(q,R(8,11),R(2.5f,3.6f));
                }
                for(int i=0;i<9;i++)Canopy(Geo(166+i*4.25f,-121+R(-3,2)),R(7.2f,11.5f));
                // Quay continuation behind the entrance.
                for(int i=0;i<8;i++)
                {
                    float e=228+i*6.2f;
                    var q=Geo(e,19.42f+(e-206.5f)*.684f-2.7f);
                    if(i==1||i==5)Car(q,along,i==1?0xe2e3dc:0x5c6c74,true);
                    else Canopy(q-North*4.84f,R(6.66f,9.9f));
                }
            }

            private void MuseumDetail(Vector3[] line)
            {
                Vector3 x=(line[1]-line[2]).normalized,n=Vector3.Cross(x,U);
                Vector3 o=(line[1]+line[2])*.5f;
                Type(enamel,o+n*.159f+U*8.38f,-x,ReadType().city,.534f,Tint(0x483c37));
                // Reflective glazing tucked into the opening below the lettering.
                var glass=new Shape();
                var stone=new Shape();
                for(int j=1;j<line.Length-1;j++)
                {
                    var a=line[j];var b=line[j+1];
                    var axis=(a-b).normalized;
                    var normal=Vector3.Cross(axis,U);
                    float length=(a-b).magnitude;
                    float recess=j<3?.65f:2.10f;
                    int bays=Mathf.Max(1,Mathf.RoundToInt(length/9));
                    for(int k=0;k<bays;k++)
                    {
                        var l=Vector3.Lerp(a,b,k/(float)bays)-normal*(recess-.234f)-U*1.53f;
                        var r=Vector3.Lerp(a,b,(k+1)/(float)bays)-normal*(recess-.234f)-U*1.53f;
                        PanelUV(glass,l,r,4.02f,Tint(0xaabac4),.02f,.035f,.98f,.216f);
                    }
                    int sections=Mathf.CeilToInt(length/2.4f);
                    for(int k=0;k<sections;k++)
                    {
                        var l=Vector3.Lerp(a,b,k/(float)sections)+normal*.078f;
                        var r=Vector3.Lerp(a,b,(k+1)/(float)sections)+normal*.078f;
                        for(int h=0;h<4;h++)
                        {
                            float y=2.717f+h*1.6f;
                            float u0=k%4*.25f, v0=h*.25f;
                            PanelUV(stone,l-axis*.007f+U*y,r+axis*.007f+U*y,1.587f,Tint(0xede6de)*R(.93f,1.02f),u0,v0,u0+.25f,v0+.25f);
                        }
                    }
                }
                Textured(glass,"museum glass","gaziantep-street",1,false);
                Textured(stone,"museum panels","cladding-sand-albedo",1,false);
            }
        }
    }
}
