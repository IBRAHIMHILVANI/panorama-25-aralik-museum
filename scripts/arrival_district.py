"""Prepare the EXTERIOR editor bake from the project's OSM snapshot. Shapely >=2.1.
Run from the project root, then MuseumScenery.RefitDistrict in Unity.
All widths, facade styles and roof heights without an OSM level are estimates.
"""
import json
import math
import xml.etree.ElementTree as ET
from pathlib import Path

import shapely as shp
import numpy as np
from shapely import LineString, Polygon, Point
from shapely.affinity import translate
from shapely.geometry import shape
from shapely.geometry.polygon import orient

base = Path('references/geospatial')
geo = json.loads((base/'local-map.geojson').read_text())
meta = geo['metadata']
# East/north metres relative to the same disembarkation point as ArrivalParts.Geo.
ox, oy = -249.47007, -8.44800
scope = translate(shape(meta['scope_polygon']), -ox, -oy)
lon, lat = meta['origin_lon_lat']
osm = ET.parse(base/'osm-gaziantep-2026-10-25.osm')
nodes = {n.get('id'): ((float(n.get('lon'))-lon)*111320*math.cos(math.radians(lat))-ox,
                       (float(n.get('lat'))-lat)*110574-oy) for n in osm.findall('node')}
route = LineString([(0,0),(72,-21),(115,-17),(202,16),(204,8)])
out = {'source': '© OpenStreetMap contributors, ODbL https://www.openstreetmap.org/copyright',
       'blocks': [],'roads':[]}

def flatten(coords):
    return [round(v,3) for pair in coords for v in pair]

def polygons(g):
    for p in shp.get_parts(g):
        if isinstance(p, Polygon) and p.area>.003:
            yield orient(p,sign=1)

def faces(g):
    return [v for p in polygons(g) for tri in shp.get_parts(shp.constrained_delaunay_triangles(p))
            for v in flatten(orient(tri,sign=-1).exterior.coords[:3])]

# Use the complete closed ways, avoiding the artificial vertical cuts where
# Room00's sight-distance buffer used to bisect a block. Retain original physics.
near = {f['id'] for f in geo['features'] if 'building' in f['properties']}
for w in osm.findall('way'):
    props = {t.get('k'):t.get('v') for t in w.findall('tag')}
    i = int(w.get('id'))
    if i in (1005620788,1005620789,609880668,1005620794): continue
    if 'building' not in props and i != 237058550: continue
    pts = [nodes[n.get('ref')] for n in w.findall('nd')]
    if len(pts)<4 or pts[0]!=pts[-1]: continue
    poly = Polygon(pts).buffer(0)
    if i in (237058550,339888599):
        out['hill' if i==237058550 else 'fort'] = flatten(poly.simplify(.45).exterior.coords[:-1])
        continue
    if i not in near and (poly.distance(route)>305 or poly.area<53): continue
    for p in polygons(poly.simplify(.18)):
        if p.area<8: continue
        x,y=p.representative_point().coords[0]
        # Distinguish apartment streets, small masonry houses and civic buildings.
        kind = 'house' if p.area<180 else 'residence'
        h = 2 if p.area<130 else 3 if p.area<370 else 4
        if p.area>860: kind,h='office',5
        if props.get('building')=='mosque': kind,h='mosque',3
        if i==237059177: kind,h='school',3
        if i==237059449: kind,h='civic',5
        if i==1143847637: kind,h='depo',4
        if i==1143847638: kind,h='navy',4
        if i==1143847639: kind,h='ochre',4
        if i==1143846257: kind,h='stone',2
        if i in (1143846256,1143846255): kind,h='house',2
        if i==1143846254: kind,h='peach',3
        if i==1143813326: kind,h='bank',4
        if i in (1143852672,1143852684,1143852683): kind,h='residence',4
        h=int(props.get('building:levels',h))
        out['blocks'].append(dict(id=i, kind=kind, x=round(x,2), y=round(y,2), levels=h,
            dist=round(p.distance(route),1), edge=flatten(p.exterior.coords[:-1]), roof=faces(p)))
assert out.get('hill') and out.get('fort')
# Re-cut pavement from the original walkable surfaces. Keep the portal,
# underground voids, tram platforms and bridges in the source frame.
def author(v):
    a = math.radians(-130)
    return (math.cos(a)*v[0]-math.sin(a)*v[1]-28.426-ox,
            math.sin(a)*v[0]+math.cos(a)*v[1]-13.929-oy)
source=json.loads(Path('reconstruction/part00-scene.json').read_text())['objects']
def surface(prefix):
    polys=[]
    for obj in source:
        if not obj['name'].startswith(prefix): continue
        verts=[author(v) for v in obj['vertices']]
        for face in obj['faces']:
            p=Polygon([verts[j] for j in face])
            if p.is_valid and p.area>1e-6: polys.append(p)
    return shp.union_all(polys, grid_size=.001)
oldWalk=surface('Sidewalk_Floor_')
platforms=surface('Station_Platform_')
# Widen outwards on the tram alignment. A width centred blindly on the
# original road line intrudes into the platform at the eastern ramp.
widths = {
    47026584:(8.8,-.84), 245596926:(8.6,.72), 1149387413:(8.6,.72),
    1143415519:(11.6,0),1143415520:(9.8,0),340985756:(8.6,0),349801524:(8.6,0),
    1149387411:(8.5,-.68),1149387412:(9.4,0),47026578:(7.35,-.19),592129910:(7.9,0),
    1143750142:(7.2,0),1144460264:(6.8,0),1144460265:(6.8,0),1143750143:(5.5,0),
    210716366:(6.1,0),210716365:(5.9,0)}
# The north carriageway runs west, so a negative shift puts the extra asphalt north.
for key in (245596926,1149387413): widths[key]=(8.6,-.72)
new,old=[],[]
streetLines=[]
for f in geo['features']:
    i=f['id']
    if i not in widths:continue
    g=translate(shape(f['geometry']),-ox,-oy).intersection(scope)
    width,offset=widths[i]
    line=g.offset_curve(offset,join_style='round') if offset else g
    # The painted frontage is a distinct, stone-paved road after the bend.
    # Do not extend the asphalt over the pedestrian entrance apron.
    oldg=surface('Street_'+str(i)+'_')
    section=line.buffer(width*.5,cap_style='flat').intersection(scope)
    if i==47026578: section=section.intersection(shp.box(-20,-80,205,28))
    new.append(section.union(oldg))
    old.append(oldg)
    streetLines.append((i,line,width))
    out['roads'].append(dict(id=i,width=width))
asphalt=shp.union_all(new,grid_size=.002)
oldRoad=shp.union_all(old,grid_size=.002)
# Fill the triangular holes at the junction of the separate OSM ways.
junction=Polygon([(64,-22),(70,-28),(89,-30),(98,-25),(95,-11),(79,-6),(69,-12)])
asphalt=shp.union_all([asphalt,junction],grid_size=.002).difference(platforms.buffer(.04))
expanded=asphalt.difference(oldRoad)
# Add the outer pedestrian strip only where a previous sidewalk borders the road.
walk=shp.union_all([oldWalk,expanded.buffer(2.14).intersection(oldWalk.buffer(2.5))],grid_size=.002)
walk=walk.difference(asphalt).difference(platforms).intersection(scope)
# Keep the rail heads clear of raised paving on the junction.
rail=shp.union_all([translate(shape(f['geometry']),-ox,-oy) for f in geo['features']
                   if f['properties'].get('railway')=='tram']).buffer(1.31)
walk=walk.difference(rail.intersection(shp.box(39,-30,110,40))).simplify(.016)
walk=shp.union_all([p for p in polygons(walk) if p.area>.18],grid_size=.002)
out['walk']=faces(walk)
out['asphalt']=faces(asphalt.simplify(.008))
edges=[]
for poly in polygons(walk):
    for ring in [poly.exterior,*poly.interiors]:
        for a,b in zip(ring.coords,ring.coords[1:]):
            if math.dist(a,b)>.055: edges.extend(flatten([a,b]))
out['curbs']=edges
# Clip every paint stripe to the carriageway. No lane divisions inside the junction.
paint=[]
voids=shp.union_all([shp.box(62,-33,101,1),shp.box(111,-24,123,5),shp.box(134,-120,440,120)])
for i,g,width in streetLines:
    if width<7.2 or i in (1143750142,1149387413):continue
    stations=[0] if width<10.5 else [-width/6,width/6]
    for shift in stations:
        for line in shp.get_parts(g.offset_curve(shift) if shift else g):
            for k in range(1,int(line.length-3),7):
                paint.append(LineString([line.interpolate(k),line.interpolate(k+2.85)]).buffer(.062,cap_style=2))
dashes=shp.union_all(paint).difference(voids)
# Transverse paint in two runs on the south approach and another across the rails.
crossings=[]
for a,b,y in [(68.8,78.4,-31.1),(82.9,94.1,-31.1)]:
    for k in range(round((b-a)/.87)):
        x=a+.24+k*.87
        crossings.append(shp.box(x,y-1.46,x+.41,y+1.46))
for y in (-33.75,-28.7):
    crossings.append(shp.box(83 if y<-32 else 69,y,94 if y<-32 else 78.4,y+.36))
# The approach diagonals join the two refuges. No lane paint over rail heads.
for x,y,dx,dy,count in [(54.85,-16.8,.58,-.67,12),(96.45,-30.1,.69,.56,19)]:
    for k in range(count):
        a=x+k*dx
        b=y+k*dy
        crossings.append(LineString([(a-dy*1.82,b+dx*1.82),(a+dy*1.82,b-dx*1.82)]).buffer(.205,cap_style=2))

painted=shp.union_all([dashes,*crossings]).intersection(asphalt.buffer(-.19)).difference(rail)
out['paint']=faces(painted)
gauge=shp.union_all([translate(shape(f['geometry']),-ox,-oy).offset_curve(s*.7175).buffer(.065)
       for f in geo['features'] if f['properties'].get('railway')=='tram' for s in (-1,1)])
out['railsCross']=faces(shp.union_all([shp.box(48,-12+k*.90,51.45,-11.60+k*.90) for k in range(11)]).difference(walk).difference(gauge))
target=Path('unity/Assets/Editor/ArrivalDistrict.json')
target.write_text(json.dumps(out,separators=(',',':'))+'\n')
print('blocks',len(out['blocks']),'adjacent',sum(b['dist']<=110 for b in out['blocks']),'road and walk triangles',len(out['walk'])//6,len(out['asphalt'])//6)

# Vector lettering for two legible names. Only the final triangles ship.
from matplotlib.textpath import TextPath
from matplotlib.font_manager import FontProperties

def lettering(text, family):
    rings=TextPath((0,0),text,prop=FontProperties(family=family),size=1).to_polygons()
    g=shp.symmetric_difference_all([Polygon(r).buffer(0) for r in rings if len(r)>3])
    x0,y0,x1,y1=g.bounds
    g=translate(g,-(x0+x1)*.5,-y0)
    return faces(shp.affinity.scale(g,1/(y1-y0),1/(y1-y0),origin=(0,0)).simplify(.004))
letters={'city':lettering('GAZİANTEP BÜYÜKŞEHİR BELEDİYESİ','DejaVu Serif'),
         'station':lettering('İstasyon Cd.','DejaVu Sans'),
         'castle':lettering('Kale','DejaVu Sans'),
         'place':lettering('15 Temmuz','DejaVu Sans'),
         'park':lettering('Millet Bahçesi','DejaVu Sans')}
target.with_name('ArrivalLetters.json').write_text(json.dumps(letters,separators=(',',':'))+'\n')

# Retain the sample numbers used by saves, voice cues and scene streaming.
# Re-space the guided section by distance, with a short smooth turn at each island.
route_file=Path('unity/Assets/Models/Campaign/Route.json')
story=json.loads(route_file.read_text())
frames=story['samples']
start,end=894,1640
assert frames[start]['room']==frames[end]['room']==0
a=math.radians(-130)
rotation=np.array([[math.cos(a),-math.sin(a)],[math.sin(a),math.cos(a)]])
def key(i):return author(frames[i]['position'])
xy=np.array([key(start),(52.3,-15.48),(54.7,-16.79),(63.75,-27.27),
             (67.2,-31.13),(73,-31.13),(89,-31.13),(94.75,-31.13),
             (98,-29.1),(108,-20.7),(111.6,-17.4),key(end)])
for _ in range(4):
    smooth=[xy[0]]
    for first,last in zip(xy,xy[1:]):
        smooth.extend([first*.75+last*.25,first*.25+last*.75])
    xy=np.array([*smooth,xy[-1]])
path=LineString(xy)
def station(t):return path.interpolate(path.length*np.clip(t,0,1))
def grade(q):
    return -.08+.13*np.clip(.5+(q.distance(asphalt)-q.distance(walk))/.62,0,1)
def frame(i):
    q=station((i-start)/(end-start))
    return np.array([*((np.array(q.coords[0])+[ox+28.426,oy+13.929])@rotation), grade(q)])
def record(v):return [round(float(c),4) for c in v]
for i in range(start+1,end):
    q=frame(i)
    fwd=frame(i+28)[:2]-frame(i-11)[:2]
    fwd=5*fwd/np.linalg.norm(fwd)
    frames[i]['position']=record(q)
    frames[i]['look']=record(q+np.array([*fwd,-.226]))
route_file.write_text(json.dumps(story,separators=(',',':')))
print('Guide',round(path.length,1),'m across two pedestrian refuges, same sample range')
