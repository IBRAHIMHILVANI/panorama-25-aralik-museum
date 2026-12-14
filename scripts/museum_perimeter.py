"""Build the above-ground edge of the museum in Unity X,Z metres.

Run after arrival_district.py. Ground here is a strip around the actual walls,
not a lid across the stairwell of the galleries below. Shapely 2.1 or newer.
"""
import json
from pathlib import Path
import numpy as np
import shapely as sh
from shapely.affinity import affine_transform

editor = Path(__file__).resolve().parents[1]/'unity/Assets/Editor'
site = json.loads((editor/'ArrivalDistrict.json').read_text())
transform = [.642788,.766044,-.766044,.642788,-137.886,172.853]

def planar(values):
    triangles=np.asarray(values).reshape(-1,3,2)
    return affine_transform(sh.union_all(sh.polygons(triangles),grid_size=.001), transform)

def coords(points):
    return np.round(np.asarray(points),4).reshape(-1).tolist()

def floor(shape):
    return coords([p for tri in sh.get_parts(sh.constrained_delaunay_triangles(shape))
                   if tri.area>.00001 for p in tri.exterior.coords[:3]])

def edges(shape):
    pairs=[]
    for p in sh.get_parts(shape):
        if not isinstance(p,sh.Polygon):continue
        p=sh.orient_polygons(p)
        for ring in [p.exterior,*p.interiors]:
            pairs.extend([v for a,b in zip(ring.coords,ring.coords[1:]) for v in (a,b)])
    return coords(pairs)

# First two segments are the flat returns at each side of the open passage.
# The west ground-storey glazing is recessed behind its projecting fascia.
line=np.array([[-4.37,18.32],[-10.45,18.32],[-25.4,10.72],[-31.1,12.9],[-36.2,9.4],
               [-40.4,5.3],[-44,-.5],[-46.7,-7],[-48.4,-14],[-49.2,-21],[-48.9,-28],
               [-47.7,-35],[-45.2,-42],[-41.3,-49],[-35.1,-56.2],[-28.3,-62.5],
               [-17,-66.5],[-.2,-68.1]])
west=[[-4.22,18.12],[-10.45,18.12]]
for k in range(1,len(line)-1):
    a,b=line[k:k+2]
    t=(a-b)/np.linalg.norm(a-b)
    off=np.array([-t[1],t[0]])*(.43 if k<3 else 1.88)
    west.extend([a-off,b-off])
# The former massing stopped at the north-east quadrant. Return masonry follows
# the mapped rear outline, keeping space between Depo and the east neighbours.
rear=[west[-1],[5,-67.6],[10,-69.5],[17,-67.8],[23.4,-64.5],[29.6,-59.8],
      [34.8,-53.9],[38,-47.5],[41.1,-37.3],[44.1,-27.7],[45.9,-19.1],[46.17,-13]]
a=np.linspace(-np.pi,-.91,46)
drum=np.array([26-20.19*np.cos(a),-13-20.19*np.sin(a)]).T
link=[drum[-1],[11.9,10.5],[10.75,18.12]]
hull=sh.Polygon([*west,*rear[1:],*drum,*link[1:],[4.21,18.12]]).buffer(0)
assert hull.is_valid,sh.is_valid_reason(hull)
street=planar(site['asphalt'])
# Protect the entire bank. Keep all real roads and the canal outside the strip.
outer=sh.Polygon([(-58,8),(-54,-21),(-54,-61),(-11,-78),(35,-78),(55,-63),
                  (56,-10),(52,11),(10,23.1),(-32,42),(-57,37)])
porch=sh.box(-10.98,20.0,10.98,30.98)
nav=hull.buffer(-.28,join_style='mitre')
pad=outer.difference(street.buffer(.10)).union(porch).difference(nav)
pad=sh.union_all([p for p in sh.get_parts(pad) if p.area>1]).simplify(.018,preserve_topology=True)
# A separate flat collar under the kerbs meets the road at its true level.
# All outer vertices are outside the navigable inner stairwell.
base=outer.buffer(.55).difference(hull.buffer(-.56)).simplify(.012)
stairwell=sh.box(-42.45,-13.55,-39.75,-.75)
# Near the lower landing the floor is already more than 2.1 m below the street.
# Assert the same overhead clearance on each vertex inside its projection.
for x,z in sh.get_coordinates(base.intersection(stairwell)):
    assert -1.755-(-4.2+4.2*(-z-1)/12.4)>1.71
assert not base.intersects(sh.box(-42.4,-13.55,-39.75,-3.5))
# Probe the outer wall every 20 cm. The samples are editor-only QA data.
def path(poly):
    line=poly.exterior
    return coords([line.interpolate(d).coords[0] for d in np.arange(0,line.length,.2)])
out=dict(probes=path(hull.buffer(.92)),ring=path(hull.buffer(2.88)),west=coords(west),rear=coords(rear),drum=coords(drum),link=coords(link),
         pavement=floor(pad),kerbs=edges(pad),foundation=floor(base))
(editor/'MuseumPerimeter.json').write_text(json.dumps(out,separators=(',',':'))+'\n')
print('enclosure',round(hull.length,2),'paved area',round(pad.area,2),'m2')
