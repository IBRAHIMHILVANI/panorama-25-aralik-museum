#!/usr/bin/env python3
"""Export the dressed Antep visitor, a skinned mesh and two looping motions.

Uses the CC0 MakeHuman hm08 base geometry, joint layout and skin weights
from the pinned commit recorded in Assets/Art/Visitor/ATTRIBUTION.md.
"""

from argparse import ArgumentParser
from collections import defaultdict
import hashlib
import json
import math
from pathlib import Path
import struct

import numpy as np
from scipy.spatial.transform import Rotation, Slerp


FILES = Path(__file__).resolve().parents[1] / "Assets" / "Art" / "Visitor"
SHA = "8e761e6624b8f54536409135d1636da63b32486a90d4897f84e121d144f6fb4c"
SCALE = 1.77 / (8.492 + 8.23)
Y0 = -8.23
SKIN = (.59, .365, .261)
DESIGNS = {
    "Skin": (SKIN, .67, 0),
    "Eye white": ((.84,.81,.72),.44,0),
    "Iris": ((.23,.137,.090),.32,0),
    "Dark hair": ((.115,.083,.064),.74,0),
    "Sage field jacket": ((.31,.354,.264),.89,0),
    "Jacket trim": ((.225,.269,.188),.83,0),
    "Warm cotton": ((.77,.696,.554),.93,0),
    "Dark denim": ((.178,.229,.256),.9,0),
    "Leather trainers": ((.230,.166,.119),.65,0),
    "Trainer sole": ((.132,.12,.105),.92,0),
    "Cognac canvas": ((.43,.286,.179),.87,0),
    "Straps": ((.167,.146,.112),.86,0),
    "Hardware": ((.62,.49,.31),.43,.34),
}


class GLB:
    def __init__(self):
        self.content = bytearray()
        self.doc = {"asset":{"version":"2.0","generator":"Antep Museum – Visitor"},"scene":0,
                    "scenes":[{"name":"Antep Visitor","nodes":[0,1]}],"nodes":[],
                    "meshes":[],"skins":[],"materials":[],"animations":[],
                    "accessors":[],"bufferViews":[],"buffers":[]}

    def accessor(self,data,dtype,component,typ,target=None,bounds=False):
        a=np.asarray(data,dtype=dtype)
        self.content += b"\0" * (-len(self.content)%4)
        offset=len(self.content)
        b=a.tobytes(order="C")
        self.content+=b
        view={"buffer":0,"byteOffset":offset,"byteLength":len(b)}
        if target: view["target"]=target
        idx=len(self.doc["bufferViews"])
        self.doc["bufferViews"].append(view)
        row={"bufferView":idx,"componentType":component,"count":len(a),"type":typ}
        if bounds:
            row["min"]=np.atleast_1d(a.min(axis=0)).tolist()
            row["max"]=np.atleast_1d(a.max(axis=0)).tolist()
        final=len(self.doc["accessors"]); self.doc["accessors"].append(row)
        return final

    def save(self,destination):
        self.content += b"\0" * (-len(self.content)%4)
        self.doc["buffers"]=[{"byteLength":len(self.content)}]
        desc=json.dumps(self.doc,ensure_ascii=False,separators=(",",":")).encode()
        desc+=b" "*(-len(desc)%4)
        result=(struct.pack("<4sII",b"glTF",2,28+len(desc)+len(self.content))+
                struct.pack("<I4s",len(desc),b"JSON")+desc+struct.pack("<I4s",len(self.content),b"BIN\x00")+self.content)
        temp=destination.with_suffix(".tmp")
        temp.write_bytes(result);temp.replace(destination)


def parse_mesh(path):
    raw=path.read_bytes()
    if hashlib.sha256(raw).hexdigest()!=SHA:
        raise ValueError("The MakeHuman mesh did not match the pinned revision.")
    vertices, groups=[],defaultdict(list)
    name=""
    for line in raw.decode().splitlines():
        items=line.split()
        if not items: continue
        if items[0]=="v": vertices.append(tuple(map(float,items[1:4])))
        elif items[0]=="g": name=items[1]
        elif items[0]=="f": groups[name].append(tuple(int(v.split("/")[0])-1 for v in items[1:]))
    return np.asarray(vertices),groups


def make_rig(v, definition, source_weights):
    skeleton=definition["bones"]
    spec=[
        ("Pelvis",None,"spine05"),("Waist","Pelvis","spine03"),
        ("Chest","Waist","spine01"),("Neck","Chest","neck01"),("Head","Neck","head")
    ]
    for side in ("L","R"):
        spec.extend([
            ("UpperArm"+side,"Chest","upperarm01."+side),("Forearm"+side,"UpperArm"+side,"lowerarm01."+side),
            ("Hand"+side,"Forearm"+side,"wrist."+side),("Thigh"+side,"Pelvis","upperleg01."+side),
            ("Shin"+side,"Thigh"+side,"lowerleg01."+side),("Foot"+side,"Shin"+side,"foot."+side),
            ("Ball"+side,"Foot"+side,"toe1-1."+side)
        ])
    ids={r[0]:i for i,r in enumerate(spec)}
    original=np.array([v[definition["joints"][skeleton[s]["head"]]].mean(axis=0) for _,_,s in spec])
    parents=[-1 if p is None else ids[p] for _,p,_ in spec]
    direct={s:ids[k] for k,_,s in spec}

    def collapse(name):
        stem,_,side=name.partition(".")
        if name in direct:return direct[name]
        if stem.startswith("finger"): return ids["Hand"+side]
        if stem.startswith("toe"): return ids["Ball"+side]
        if stem.startswith("upperarm"):return ids["UpperArm"+side]
        if stem.startswith("lowerarm"):return ids["Forearm"+side]
        if stem.startswith("upperleg"):return ids["Thigh"+side]
        if stem.startswith("lowerleg"):return ids["Shin"+side]
        if stem.startswith("neck"):return ids["Neck"]
        if stem.startswith(("eye","jaw","head","tongue","brow","lid","cheek","lip","nose","ear")):return ids["Head"]
        p=name
        while p in skeleton and skeleton[p].get("parent"):
            p=skeleton[p]["parent"]
            if p in direct:return direct[p]
        return ids["Chest"] if stem.startswith(("clavicle","shoulder","breast","levator")) else ids["Pelvis"]

    weights=np.zeros((len(v),len(spec)),dtype=np.float64)
    for name,rows in source_weights.items():
        j=collapse(name)
        for i,w in rows:
            if i<len(v): weights[i,j]+=w
    # Rest shoulders relaxed, palms at the sides, with feet brought in slightly.
    rest=np.zeros((len(spec),3))
    for side,s in (("L",1),("R",-1)):
        rest[ids["UpperArm"+side],2]=-22*s
        rest[ids["Forearm"+side],0]=5
        rest[ids["Hand"+side],0]=-7
        rest[ids["Thigh"+side],2]=-5*s
    return ids,[r[0] for r in spec],parents,original,weights,rest


def rest_shape(vertices, joints, parents, base, weights):
    rotations=Rotation.from_euler("xyz",base,degrees=True).as_matrix()
    world=np.empty_like(rotations)
    p=np.empty_like(joints)
    for i,ancestor in enumerate(parents):
        if ancestor<0:
            world[i]=rotations[i];p[i]=joints[i]
        else:
            world[i]=world[ancestor]@rotations[i]
            p[i]=p[ancestor]+world[ancestor]@(joints[i]-joints[ancestor])
    x=np.zeros_like(vertices)
    w=weights.copy()
    orphan=w.sum(axis=1)<1e-6
    if np.any(orphan):
        distance=((vertices[orphan,None,:]-joints[None,:,:])**2).sum(axis=2)
        w[orphan,distance.argmin(axis=1)]=1
    w/=w.sum(axis=1,keepdims=True)
    for i in range(len(p)):
        rotated=np.einsum("ij,kj->ik", vertices-joints[i], world[i], optimize=False)
        x+=w[:,i,None]*(rotated+p[i])
    if not np.isfinite(x).all():
        raise ValueError("Non-finite coordinates in the bind pose.")
    return x,p,w


def color(c):
    a=np.asarray(c)
    return np.where(a<=.04045,a/12.92,((a+.055)/1.055)**2.4)


class VisitorGeometry:
    def __init__(self,count):
        self.groups=defaultdict(lambda:[[],[],[]])
        self.count=count

    def put(self,tag,p,faces,weights,gamma=None):
        coords, colors, joints=self.groups[tag]
        start=len(coords)
        coords.extend(np.asarray(p).tolist())
        joints.extend(weights)
        if gamma is None:
            arr=np.ones((len(p),3))
        else:
            arr=np.asarray(gamma)
        colors.extend(arr)
        return [[start+i for i in f] for f in faces]

    def add(self,tag,p,faces,weights,gamma=None):
        if not hasattr(self,"triangles"):self.triangles=defaultdict(list)
        for f in self.put(tag,p,faces,weights,gamma):
            self.triangles[tag].extend((f[0],f[k],f[k+1]) for k in range(1,len(f)-1))

    def rigid(self,count,bone):
        a=np.zeros((count,self.count));a[:,bone]=1
        return a

    def oval(self,tag,center,extent,bone,rings=14,around=22,power=1.0,angle=0):
        p=[]
        for r in range(rings+1):
            a=math.pi*r/rings
            for j in range(around):
                phi=j*2*math.pi/around
                def rise(n):return math.copysign(abs(n)**power,n)
                x,y,z=np.array((rise(math.sin(a)*math.cos(phi)),rise(math.cos(a)),rise(math.sin(a)*math.sin(phi))))*extent
                c,s=math.cos(angle),math.sin(angle)
                p.append(np.array((c*x+s*z,y,-s*x+c*z))+center)
        faces=[]
        for r in range(rings):
            for j in range(around):
                a=r*around+j;b=r*around+(j+1)%around
                faces.append((a,b,b+around,a+around))
        self.add(tag,p,faces,self.rigid(len(p),bone))

    def rod(self,tag,a,b,rad,bone,rings=9):
        asv,bsv=np.array(a),np.array(b)
        axis=(bsv-asv)/np.linalg.norm(bsv-asv)
        u=np.cross(axis,[0,1,0])
        if np.linalg.norm(u)<.01:u=np.cross(axis,[1,0,0])
        u=u/np.linalg.norm(u);o=np.cross(axis,u)
        loop=[asv+rad*(math.cos(t)*u+math.sin(t)*o) for t in np.arange(rings)*2*math.pi/rings]
        verts=loop+[v+(bsv-asv) for v in loop]
        fs=[(i,(i+1)%rings,(i+1)%rings+rings,i+rings) for i in range(rings)]
        fs.extend([tuple(reversed(range(rings))),tuple(range(rings,2*rings))])
        self.add(tag,verts,fs,self.rigid(len(verts),bone))


def build_figure(v, rp, weights, groups, ids, actual):
    form=VisitorGeometry(len(ids))
    partitions=defaultdict(list)
    for face in groups["body"]:
        q=v[list(face)].mean(axis=0); x,y,z=q
        if y< -7.53 or (y< -7.0 and z>.64):
            continue # Shoes have their own continuous silhouette and soles.
        if y>5.86 or (abs(x)>4.14 and 1.1<y<2.65):
            name="Skin"
        elif y>1.06 or (y>.65 and abs(x)>2.29):
            name="Warm cotton" if abs(x)<.19 and z>.64 and y>2.44 else ("Jacket trim" if y<1.29 and abs(x)<1.8 else "Sage field jacket")
        else:
            name="Dark denim"
        partitions[name].append(face)

    for name,faces in partitions.items():
        use=np.array(sorted({i for f in faces for i in f}))
        vertices=rp[use].copy(); source=v[use]
        if name!="Skin":
            # Loft the clothing slightly off the skin while retaining its weights.
            if name=="Dark denim":
                center=np.stack((np.sign(source[:,0])*(1.18+np.maximum(0,-source[:,1])*.104),source[:,1],np.full(len(source),.16)),axis=1)
                vertices[:,[0,2]]+=(rp[use]-center)[:,[0,2]]*.055
            else:
                fade=np.minimum(1,np.maximum(0,(4.14-np.abs(source[:,0]))/.44))
                fade*=np.clip((5.90-source[:,1])/.28,0,1)
                fade*=np.where(np.abs(source[:,0])<1.9,np.clip((source[:,1]-1.02)/.26,0,1),1)
                vertices[:,0]*=1+.051*fade
                vertices[:,2]=.15+(vertices[:,2]-.15)*(1+.080*fade)
        shading=np.ones((len(use),3))
        if name=="Skin":
            cheek=np.exp(-((abs(source[:,0])-.45)/.26)**2-((source[:,1]-6.92)/.25)**2-((source[:,2]-1.20)/.5)**2)
            lip=np.exp(-(source[:,0]/.29)**4-((source[:,1]-6.64)/.125)**2-((source[:,2]-1.42)/.29)**2)
            beard=np.exp(-((source[:,1]-6.44)/.23)**2)*np.clip((source[:,2]-.44)*1.25,0,1)
            shading[:,0]=1+.05*cheek-.10*beard-.045*lip
            shading[:,1]=1-.065*cheek-.17*beard-.28*lip
            shading[:,2]=1-.11*cheek-.13*beard-.13*lip
        elif name=="Sage field jacket":
            weave=.985+.021*np.sin(source[:,0]*12.7+source[:,1]*4.2)
            grad=.91+.085*np.clip(source[:,1]/5.0,.1,1)
            shading[:]=np.expand_dims(grad*weave,1)
        elif name=="Dark denim":
            crease=.92+.057*np.sin(source[:,1]*2.1+source[:,0]*2.4)**2
            shading[:]=np.expand_dims(crease,1)
        lut={key:i for i,key in enumerate(use)}
        form.add(name,vertices,[[lut[k] for k in f] for f in faces],weights[use],shading)

    head=ids["Head"]; chest=ids["Chest"]; waist=ids["Waist"]
    # Fitted short hair: estimate each radial profile from the actual scalp.
    hp=[]; hf=[]; rings=15; sides=42
    hc=np.array((0,7.34,.440))
    head_points=v[:13380]
    head_points=head_points[(head_points[:,1]>6.88)&(np.abs(head_points[:,0])<.86)]
    vector=head_points-hc
    length=np.linalg.norm(vector,axis=1)
    cone=vector/length[:,None]
    for i in range(rings+1):
        for j in range(sides):
            a=2*math.pi*j/sides
            front=max(0,math.sin(a));back=max(0,-math.sin(a))
            edge=1.59-.64*front+.46*back
            az=edge*i/rings
            direction=np.array((math.sin(az)*math.cos(a),math.cos(az),math.sin(az)*math.sin(a)))
            matches=np.sum(cone*direction,axis=1)
            idx=np.argpartition(-matches,7)[:8]
            r=np.quantile(np.sum(vector[idx]*direction,axis=1),.81)+.085+.024*math.sin(8*a+az*3)
            hp.append(hc+direction*r+np.array([-.025*math.cos(az),0,0]))
    for i in range(rings):
        for j in range(sides):
            a=i*sides+j;b=i*sides+(j+1)%sides
            hf.append((a,b,b+sides,a+sides))
    hp=np.asarray(hp); strips=.85+.145*np.sin(hp[:,0]*28+hp[:,2]*7)**2
    form.add("Dark hair",hp,hf,form.rigid(len(hp),head),np.repeat(strips[:,None],3,1))
    for side in ("l","r"):
        key=f"helper-{side}-eye"
        uv=sorted({k for f in groups[key] for k in f})
        remap={u:i for i,u in enumerate(uv)}
        form.add("Eye white",rp[uv],[[remap[j] for j in f] for f in groups[key]],form.rigid(len(uv),head))
        x=+.304 if side=="l" else -.304
        form.oval("Iris",(x,7.287,1.391),(.071,.078,.025),head,rings=8,around=14)
        for m in range(5):
            a=x+(.055*m-.112)
            form.rod("Dark hair",(a,7.47+.02*math.sin(m*.9),1.322),
                     (a+.06,7.475+.02*math.sin((m+1)*.9),1.323),.024,head,7)
    # A narrow wool collar, zipper, pockets, stitched bands, and a visitor pin.
    for s in (-1,1):
        form.rod("Jacket trim",(s*.33,5.81,.74),(s*.49,5.36,1.00),.11,chest)
        form.rod("Jacket trim",(s*.73,4.10,1.075),(s*1.24,3.91,.98),.07,chest)
        form.rod("Jacket trim",(s*.63,2.16,1.0),(s*1.31,2.41,.84),.072,waist)
        form.rod("Straps",(s*.78,5.49,.96),(s*.95,3.08,.98),.102,chest)
        form.rod("Straps",(s*.78,5.49,.96),(s*.79,5.48,-.68),.10,chest)
        form.rod("Straps",(s*.78,3.12,.96),(s*.65,2.35,-.99),.104,chest)
        form.rod("Hardware",(s*.86,4.24,1.11),(s*.92,4.08,1.11),.105,chest)
    form.rod("Jacket trim",(0,2.30,1.11),(0,4.83,1.33),.039,chest,8)
    form.rod("Hardware",(0,4.30,1.34),(0,4.61,1.375),.034,chest,8)
    form.oval("Hardware",(.72,4.64,1.11),(.092,.108,.038),chest,rings=8,around=14,power=.65)
    form.oval("Cognac canvas",(0,3.67,-1.23),(1.11,1.52,.56),chest,power=.44,rings=17,around=28)
    form.oval("Straps",(0,3.89,-1.69),(.99,1.19,.122),chest,power=.48,rings=13,around=20)
    form.oval("Cognac canvas",(0,3.17,-1.76),(.79,.65,.29),chest,power=.45,rings=12,around=20)
    form.rod("Hardware",(-.65,3.59,-1.96),(.65,3.59,-1.96),.045,chest,7)
    form.rod("Straps",(-.37,5.16,-1.10),(-.30,5.37,-1.12),.087,chest)
    form.rod("Straps",(-.30,5.37,-1.12),(.30,5.37,-1.12),.087,chest)
    form.rod("Straps",(.30,5.37,-1.12),(.37,5.16,-1.10),.087,chest)
    for side,s in (("L",1),("R",-1)):
        leg,foot=ids["Shin"+side],ids["Foot"+side]
        ankle=actual[foot]
        x=ankle[0];z=ankle[2]
        form.oval("Leather trainers",(x,-7.75,z+.56),(.614,.452,1.34),foot,17,26,.56,-.10*s)
        form.oval("Trainer sole",(x,-8.053,z+.57),(.642,.141,1.38),foot,14,24,.48,-.10*s)
        form.oval("Trainer sole",(x,-7.69,z-.235),(.488,.37,.42),foot,11,20,.54,-.10*s)
        form.oval("Dark denim",(x,-7.28,z),(.564,.26,.561),leg,10,20,.75)
        for i in range(4):
            along=z+.12+.22*i
            form.rod("Warm cotton",(x-.30,-7.39-.045*i,along),
                     (x+.30,-7.40-.045*i,along+.16),.031,foot,7)
    return form


def geometry_to_document(glb, body):
    primitives=[]
    for tag,(coords,tones,weights) in body.groups.items():
        xyz=np.asarray(coords,dtype=np.float64)
        xyz[:,1]-=Y0; xyz*=SCALE
        tri=np.asarray(body.triangles[tag],dtype=np.int32)
        vertices=np.cross(xyz[tri[:,1]]-xyz[tri[:,0]],xyz[tri[:,2]]-xyz[tri[:,0]])
        use=np.linalg.norm(vertices,axis=1)>1e-10
        tri,vertices=tri[use],vertices[use]
        norms=np.zeros_like(xyz)
        np.add.at(norms,tri.flatten(),np.repeat(vertices,3,axis=0))
        norms/=np.maximum(1e-8,np.linalg.norm(norms,axis=1,keepdims=True))
        W=np.asarray(weights)
        ordering=np.argsort(-W,axis=1)[:,:4]
        influence=np.take_along_axis(W,ordering,axis=1)
        influence/=np.maximum(1e-9,influence.sum(axis=1,keepdims=True))
        ordering=np.where(influence>0,ordering,0)
        c,r,m=DESIGNS[tag]
        mi=len(glb.doc["materials"])
        glb.doc["materials"].append({"name":tag,"doubleSided":True,"pbrMetallicRoughness":{
            "baseColorFactor":[*color(c).tolist(),1],"metallicFactor":m,"roughnessFactor":r}})
        tones=np.clip(np.asarray(tones),0,1)
        attributes={
            "POSITION":glb.accessor(xyz,"<f4",5126,"VEC3",34962,True),
            "NORMAL":glb.accessor(norms,"<f4",5126,"VEC3",34962),
            "JOINTS_0":glb.accessor(ordering,"<u2",5123,"VEC4",34962),
            "WEIGHTS_0":glb.accessor(influence,"<f4",5126,"VEC4",34962)
        }
        if np.min(tones)<.999:
            attributes["COLOR_0"]=glb.accessor(tones,"<f4",5126,"VEC3",34962)
        primitives.append({"attributes":attributes,"indices":glb.accessor(tri.flatten(),"<u2",5123,"SCALAR",34963),"material":mi})
    glb.doc["meshes"].append({"name":"Visitor clothes and character","primitives":primitives})


def add_skeleton(glb, global_positions, parents, names):
    nodes=glb.doc["nodes"]
    nodes.extend([{"name":"AntepVisitor","children":[2]},{"name":"VisitorAppearance","mesh":0,"skin":0}])
    positions=(global_positions-np.array([0,Y0,0]))*SCALE
    for i in range(len(names)):
        offset=positions[i]-positions[parents[i]] if parents[i]>=0 else positions[i]
        node={"name":names[i],"translation":offset.tolist()}
        children=[j+2 for j,owner in enumerate(parents) if owner==i]
        if children: node["children"]=children
        nodes.append(node)
    binds=np.repeat(np.eye(4)[None,:,:],len(positions),axis=0)
    binds[:,3,:3]=-positions
    glb.doc["skins"].append({"name":"Visitor rig","skeleton":2,"joints":list(range(2,len(nodes))),
                            "inverseBindMatrices":glb.accessor(binds.reshape(-1,16),"<f4",5126,"MAT4")})
    return positions


def create_motion(glb,ids,positions,walk=False):
    name="Visitor_Walk" if walk else "Visitor_Idle"
    length=1.10 if walk else 3.4
    time=np.linspace(0,length,57 if walk else 49)
    t=time/length*2*np.pi
    inp=glb.accessor(time,"<f4",5126,"SCALAR",bounds=True)
    tracks={"name":name,"samplers":[],"channels":[]}

    def append(bone,path,data,typ):
        sampler=len(tracks["samplers"])
        tracks["samplers"].append({"input":inp,"output":glb.accessor(data,"<f4",5126,typ),"interpolation":"LINEAR"})
        tracks["channels"].append({"sampler":sampler,"target":{"node":ids[bone]+2,"path":path}})

    def angle(bone,x=0,y=0,z=0):
        a=np.broadcast_arrays(x,y,z,time)[0:3]
        q=Rotation.from_euler("xyz",np.stack(a,axis=1),degrees=True).as_quat()
        append(bone,"rotation",q,"VEC4")

    sway=np.sin(t)
    hip=np.repeat(positions[0][None,:],len(t),axis=0)
    hip[:,1]+=(.010+.011*(-np.cos(2*t))) if walk else .004*np.sin(t)
    hip[:,0]+=(.018 if walk else .006)*sway
    append("Pelvis","translation",hip,"VEC3")
    angle("Pelvis",2.4 if walk else 0,4.4*sway if walk else 1.1*sway,2*sway if walk else .65*sway)
    angle("Waist",.9*np.sin(2*t) if walk else .7*np.sin(t),-1.8*sway,0)
    angle("Chest",1.5 if walk else .8*np.sin(t+.3),-7*sway if walk else -1.6*sway,-1.2*sway if walk else .8*sway)
    angle("Neck",-.9*np.sin(2*t) if walk else 0,.8*sway,0)
    angle("Head",-1.5+1.4*np.sin(2*t+.5) if walk else 1.1*np.sin(t+.65),1.1*sway,.65*sway)
    for side,s in (("L",1),("R",-1)):
        phase=t+(0 if s>0 else np.pi); sin=np.sin(phase); cos=np.cos(phase)
        if walk:
            swing=np.maximum(0,-sin)
            angle("UpperArm"+side,14*cos+2,0,-2.35*s)
            angle("Forearm"+side,-7-12*np.maximum(0,cos))
            angle("Hand"+side,5*sin,0,2*s*sin)
            angle("Thigh"+side,-24*cos-4,0,-1.3*s)
            knee=7+37*swing**1.35+8*np.maximum(0,sin)
            angle("Shin"+side,knee)
            angle("Foot"+side,10*cos-22*swing-2)
            angle("Ball"+side,-11*np.maximum(0,sin)**2)
        else:
            angle("UpperArm"+side,1.25*np.sin(t+.6*s),0,-1.2*s)
            angle("Forearm"+side,-4.5+1.4*np.sin(t+s))
            angle("Hand"+side,1.7*np.sin(t+s))
            angle("Thigh"+side,0,0,.45*sway)
            angle("Shin"+side,0);angle("Foot"+side,0);angle("Ball"+side,0)
    glb.doc["animations"].append(tracks)


def transfer_locmotion(glb, ids, names, parents, target, source):
    """Retarget the licensed walking pose and planted feet to our visitor."""
    raw=source.read_bytes()
    expected="9caacb49bc1bf22457d9152288f2e5c37ff52e6546706bdf7755102108c55a53"
    if hashlib.sha256(raw).hexdigest()!=expected:
        raise ValueError("The Quaternius source must match the verified asset hash.")
    n=struct.unpack_from("<I",raw,12)[0]; doc=json.loads(raw[20:20+n]); start=28+n
    nodes=doc["nodes"]
    source_ids={b["name"].lower():i for i,b in enumerate(nodes)}
    order=[]; owners={}
    def visit(i,owner=-1):
        order.append(i);owners[i]=owner
        for child in nodes[i].get("children",[]):visit(child,i)
    for i in doc["scenes"][0]["nodes"]:visit(i)
    rest_rotation=[Rotation.from_quat(node.get("rotation",[0,0,0,1])) for node in nodes]
    rest_position=[np.array(node.get("translation",[0,0,0]),dtype=float) for node in nodes]
    def sample(a):
        q=doc["accessors"][a];v=doc["bufferViews"][q["bufferView"]]
        count={"SCALAR":1,"VEC3":3,"VEC4":4}[q["type"]]
        return np.frombuffer(raw,"<f4",offset=start+v.get("byteOffset",0)+q.get("byteOffset",0),count=count*q["count"]).reshape(-1,count)
    def world(rotation,translation):
        rot={};pos={}
        for i in order:
            p=owners[i]
            rot[i]=rotation[i] if p<0 else rot[p]*rotation[i]
            pos[i]=translation[i] if p<0 else pos[p]+rot[p].apply(translation[i])
        return rot,pos
    b_rot,b_pos=world(rest_rotation,rest_position)
    root=source_ids["root"]; hips=source_ids["pelvis"]
    body={"Pelvis":"pelvis","Waist":"spine_01","Chest":"spine_03","Neck":"neck_01","Head":"head"}
    for side in "LR":
        for n,s in (("UpperArm","upperarm"),("Forearm","lowerarm"),("Hand","hand"),("Thigh","thigh"),
                    ("Shin","calf"),("Foot","foot"),("Ball","ball")):
            body[n+side]=s+"_"+side.lower()
    # Retarget spacing from rest pelvis-to-ankle heights.
    leg_ratio=(target[ids["Pelvis"],1]-target[ids["FootL"],1])/(b_pos[hips][1]-b_pos[source_ids["foot_l"]][1])
    local=np.array([v if parents[i]<0 else v-target[parents[i]] for i,v in enumerate(target)])
    def unit(x):return x/max(np.linalg.norm(x),1e-8)
    def swing(a,b):
        i,j=unit(a),unit(b)
        angle=np.arccos(np.clip(i@j,-1,1)); axis=np.cross(i,j)
        if np.linalg.norm(axis)<1e-7:
            axis=np.cross(i,[0,1,0] if abs(i[1])<.8 else [0,0,1])
        return Rotation.from_rotvec(unit(axis)*angle)
    def fix_sign(quats):
        for i in range(1,len(quats)):
            if np.dot(quats[i-1],quats[i])<0:quats[i]*=-1
        return quats
    for out_name, label in (("Visitor_Idle","Idle_Loop"),("Visitor_Walk","Walk_Loop"),
                            ("Visitor_Brisk","Jog_Fwd_Loop"),("Visitor_Talk","Idle_Talking_Loop")):
        clip=next(x for x in doc["animations"] if x["name"]==label)
        inputs=[sample(s["input"])[:,0] for s in clip["samplers"]]
        duration=max(x[-1] for x in inputs)
        times=np.linspace(0,duration,max(2,round(duration*30)+1))
        rotation={}; translation={}
        for ch in clip["channels"]:
            i=ch["target"]["node"];kind=ch["target"]["path"]; j=ch["sampler"]; raw_values=sample(clip["samplers"][j]["output"])
            if kind=="rotation":
                x=fix_sign(raw_values.copy())
                if len(x)>1:rotation[i]=Slerp(inputs[j],Rotation.from_quat(x))(np.clip(times,inputs[j][0],inputs[j][-1]))
                else:rotation[i]=[Rotation.from_quat(x[0])]*len(times)
            if kind=="translation":
                translation[i]=np.stack([np.interp(times,inputs[j],raw_values[:,k]) for k in range(3)],axis=1)
        tracks=np.empty((len(times),len(names),4)); hip_track=np.empty((len(times),3))
        for frame in range(len(times)):
            q,p=world([rotation[i][frame] if i in rotation else o for i,o in enumerate(rest_rotation)],
                      [translation[i][frame] if i in translation else o for i,o in enumerate(rest_position)])
            goal={}
            for name,s in body.items():
                i=source_ids[s]
                goal[name]=q[i]*b_rot[i].inv()
            for side in "LR":
                for bone,child in (("UpperArm","Forearm"),("Forearm","Hand")):
                    index=ids[bone+side]
                    si=source_ids[body[bone+side]]; ci=source_ids[body[child+side]]
                    direction=p[ci]-p[si]
                    base=local[ids[child+side]]
                    goal[bone+side]=swing(base,direction)
                    if bone=="Forearm":goal["Hand"+side]=goal[bone+side]
            shift=p[hips]-p[root]-b_pos[hips]
            # Match the authored ankle motion while the capsule moves at the
            # corresponding stride speed. Solve the original two segment legs.
            hip=target[0]+shift*leg_ratio
            hip[1]+= .032 if label.startswith("Jog") else .019
            hip_track[frame]=hip
            for side in "LR":
                thigh,shin,foot,bend=[ids[part+side] for part in ("Thigh","Shin","Foot","Ball")]
                s_thigh,s_shin,s_ankle=[source_ids[bone+"_"+side.lower()] for bone in ("thigh","calf","foot")]
                thigh_p=hip+goal["Pelvis"].apply(local[thigh])
                foot_p=target[foot]+(p[s_ankle]-p[root]-b_pos[s_ankle])*leg_ratio
                foot_axis=goal["Foot"+side].apply(local[bend])
                floor = max(.088, .015-foot_axis[1])
                foot_p[1]=max(foot_p[1],floor)
                segment=foot_p-thigh_p; direction=unit(segment)
                a=np.linalg.norm(local[shin]); b=np.linalg.norm(local[foot])
                length=np.clip(np.linalg.norm(segment),.10,a+b-.002)
                forward=(a*a-b*b+length*length)/(2*length)
                knee_bend=np.sqrt(max(1e-8,a*a-forward*forward))
                machine=p[s_shin]-p[s_thigh]
                pole=machine-direction*np.dot(machine,direction)
                if np.linalg.norm(pole)<.025: pole=np.array([0,0,1])-direction*direction[2]
                knee=thigh_p+direction*forward+unit(pole)*knee_bend
                goal["Thigh"+side]=swing(local[shin],knee-thigh_p)
                goal["Shin"+side]=swing(local[foot],thigh_p+direction*length-knee)
            for i,name in enumerate(names):
                a=goal[name] if parents[i]<0 else goal[names[parents[i]]].inv()*goal[name]
                tracks[frame,i]=a.as_quat()
        # The source is cyclical; close the final small retargeting differences.
        hip_track[-1]=hip_track[0]
        tracks[-1]=tracks[0]
        inp=glb.accessor(times,"<f4",5126,"SCALAR",bounds=True)
        result={"name":out_name,"samplers":[],"channels":[]}
        def add(j,path,values,typ):
            k=len(result["samplers"])
            result["samplers"].append({"input":inp,"output":glb.accessor(values,"<f4",5126,typ),"interpolation":"LINEAR"})
            result["channels"].append({"sampler":k,"target":{"node":j+2,"path":path}})
        add(0,"translation",hip_track,"VEC3")
        for j in range(len(names)):add(j,"rotation",fix_sign(tracks[:,j]),"VEC4")
        glb.doc["animations"].append(result)
        root_travel=translation.get(root)
        stride=np.linalg.norm(root_travel[-1]-root_travel[0])*leg_ratio/duration if root_travel is not None else 0
        print(label,"=>",out_name,"stride speed",round(stride,3),"metres/sec")


def main():
    p=ArgumentParser(description=__doc__)
    p.add_argument("source",type=Path,help="Directory containing base-pinned.obj, inspect-rig.json and body-rig-weights.json")
    p.add_argument("--locomotion",type=Path,help="Quaternius root-motion GLB for the supplied visit animations")
    args=p.parse_args()
    v,parts=parse_mesh(args.source/"base-pinned.obj")
    rig=args.source/"inspect-rig.json"; skin=args.source/"body-rig-weights.json"
    for path, expected in ((rig,"99f179bce0aa850b45d4191a1d0d234c5851f881c057439470ded3bddf729a24"),
                           (skin,"0f3641d651ae3d00ad6b4ccee43142edb109d3bd909d27d9e4139ef1beed8625")):
        if hashlib.sha256(path.read_bytes()).hexdigest()!=expected:
            raise ValueError(f"{path.name} does not match the pinned rig.")
    data=json.loads(rig.read_text())
    weights=json.loads(skin.read_text())["weights"]
    ids,names,parents,binds,weights,rest=make_rig(v,data,weights)
    restVertices, posedJoints, weights=rest_shape(v,binds,parents,rest,weights)
    glb=GLB();figure=build_figure(v,restVertices,weights,parts,ids,posedJoints)
    geometry_to_document(glb,figure)
    positions=add_skeleton(glb,posedJoints,parents,names)
    if args.locomotion:
        transfer_locmotion(glb,ids,names,parents,positions,args.locomotion)
    else:
        create_motion(glb,ids,positions);create_motion(glb,ids,positions,True)
    FILES.mkdir(parents=True,exist_ok=True)
    dest=FILES/"AntepVisitor.glb";glb.save(dest)
    vertices=sum(len(x[0]) for x in figure.groups.values())
    tris=sum(len(x) for x in figure.triangles.values())
    print(f"{dest}: {vertices} vertices, {tris} triangles, {len(names)} joints, {len(glb.doc['animations'])} animated clips; {dest.stat().st_size} bytes")


if __name__=="__main__":
    main()
