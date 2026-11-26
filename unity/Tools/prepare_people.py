#!/usr/bin/env python3
"""Prepare the GENERATED people (pictures -> 3D service -> auto-rig) for the Unity cast.

Reads the listing Assets/Art/People/People.json. For every person that names a
`source` (a rigged GLB as the 3D service delivered it) it writes what
Assets/Editor/GeneratedPeople.cs expects, in one canonical layout whatever the
service's own conventions were:

    Assets/Art/People/<id>/<id>.glb         one root, the skinned mesh, the skeleton
    Assets/Art/People/<id>/<id>_color.jpg   the model's own colour picture, byte for byte
    Assets/Art/People/<id>/<id>_gloss.png   how shiny each part is (skin, cloth, leather, felt)

The canonical GLB differs from the delivery in these ways only:
  * armature scale is baked away: bone offsets are in metres, every node scale is 1
    (services deliver centimetre skeletons under a 0.01 node, or the reverse);
  * the embedded picture is taken out (Unity would otherwise hold it uncompressed)
    and so is every animation, camera, tangent, vertex colour and second UV set;
  * weights are normalised and limited to four bones a vertex;
  * when the delivered rest pose is not the pose the mesh was bound in (or the mesh is in
    other units than its skeleton), the vertices are written where the skin puts them at
    rest, so the file's vertices are always the figure as it stands, in metres.
Otherwise vertices, normals, UVs, triangles, bone names and the rest pose are untouched.

Before anything is written the skeleton must FIT the mesh (fit_check): the shoulder line
runs along the figure's arm span, each hand joint sits inside the skin at the end of its
arm, each foot joint low inside its own shoe under its own leg, the head joint near the
top. A rig fitted to a figure that faced another way (hand joints inside the hips, both
foot joints on one foot) is refused with the numbers that show it.

Running it again changes nothing unless a source changed, so Unity does not reimport.

    python3 Tools/prepare_people.py [--root DIR] [--out DIR] [id ...]
    python3 Tools/prepare_people.py --check FILE.glb [FILE.glb ...]    fit check only, nothing written

`--root` is the folder relative sources are resolved against (default: the repository,
the parent of the Unity project). Run it through the memory guard locally from the repository root:
    python3 unity/Tools/prepare_people.py ...
"""

import argparse
import io
import json
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image

UNITY = Path(__file__).resolve().parents[1]
PEOPLE = UNITY / "Assets" / "Art" / "People"
KINDS = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
WIDTH = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}
CODE = {np.dtype(v): k for k, v in KINDS.items()}

# Shine (URP smoothness, 0..1) of what a generated person is made of. One colour picture
# carries skin, wool, linen, leather and felt together; a single value for all of it is
# either plastic skin or dead leather.
GLOSS = {"cloth": .10, "skin": .34, "leather": .46, "felt": .07, "hair": .22, "metal": .55}
GLOSS_SIZE = 512


class Refusal(Exception):
    """The delivery cannot be used as it is; the message says what to ask the service for."""


def read_glb(path):
    src = path.read_bytes()
    if src[:4] != b"glTF":
        raise Refusal(f"{path} is not a binary glTF (.glb).")
    n = struct.unpack_from("<I", src, 12)[0]
    return json.loads(src[20:20 + n]), src[28 + n:]


def accessor(doc, data, index):
    a = doc["accessors"][index]
    if "sparse" in a:
        raise Refusal("sparse accessors are not supported; export the model without them.")
    view = doc["bufferViews"][a["bufferView"]]
    kind = np.dtype(KINDS[a["componentType"]])
    width = WIDTH[a["type"]]
    start = view.get("byteOffset", 0) + a.get("byteOffset", 0)
    stride = view.get("byteStride") or kind.itemsize * width
    if stride == kind.itemsize * width:
        out = np.frombuffer(data, dtype=kind, count=a["count"] * width, offset=start).reshape(a["count"], width)
    else:
        raw = np.frombuffer(data, dtype=np.uint8, count=stride * (a["count"] - 1) + kind.itemsize * width, offset=start)
        rows = np.lib.stride_tricks.as_strided(raw, shape=(a["count"], kind.itemsize * width), strides=(stride, 1))
        out = np.ascontiguousarray(rows).view(kind).reshape(a["count"], width)
    out = out.copy()
    if a.get("normalized") and kind.kind in "ui":
        out = out.astype(np.float32) / float(np.iinfo(kind).max)
    return out


def local_matrix(node):
    if "matrix" in node:
        return np.array(node["matrix"], dtype=np.float64).reshape(4, 4).T
    m = np.eye(4)
    if "scale" in node:
        m = np.diag(list(node["scale"]) + [1.0]) @ m
    if "rotation" in node:
        x, y, z, w = node["rotation"]
        r = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w), 0],
                      [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w), 0],
                      [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y), 0], [0, 0, 0, 1]])
        m = r @ m
    if "translation" in node:
        t = np.eye(4)
        t[:3, 3] = node["translation"]
        m = t @ m
    return m


def quaternion(r):
    """Unit quaternion (x, y, z, w) of a rotation matrix."""
    t = np.trace(r)
    if t > 0:
        s = np.sqrt(t + 1.0) * 2
        q = [(r[2, 1] - r[1, 2]) / s, (r[0, 2] - r[2, 0]) / s, (r[1, 0] - r[0, 1]) / s, .25 * s]
    else:
        i = int(np.argmax(np.diag(r)))
        j, k = (i + 1) % 3, (i + 2) % 3
        s = np.sqrt(1.0 + r[i, i] - r[j, j] - r[k, k]) * 2
        q = [0, 0, 0, (r[k, j] - r[j, k]) / s]
        q[i] = .25 * s
        q[j] = (r[j, i] + r[i, j]) / s
        q[k] = (r[k, i] + r[i, k]) / s
    q = np.array(q)
    q /= np.linalg.norm(q)
    return (q if q[3] >= 0 else -q).tolist()


def rigid(world):
    """The same placement without scale. Returns the matrix and the scale that was removed."""
    u, s, vt = np.linalg.svd(world[:3, :3])
    r = u @ vt
    if np.linalg.det(r) < 0:
        raise Refusal("a bone is mirrored (negative scale); ask for a rig without mirrored bones.")
    out = np.eye(4)
    out[:3, :3] = r
    out[:3, 3] = world[:3, 3]
    return out, s


class Writer:
    def __init__(self):
        self.blob = bytearray()
        self.views = []
        self.accessors = []

    def add(self, array, kind, target=None, bounds=False):
        array = np.ascontiguousarray(array)
        while len(self.blob) % 4:
            self.blob.append(0)
        view = {"buffer": 0, "byteOffset": len(self.blob), "byteLength": array.nbytes}
        if target:
            view["target"] = target
        self.blob += array.tobytes()
        self.views.append(view)
        item = {"bufferView": len(self.views) - 1, "componentType": CODE[array.dtype], "count": len(array), "type": kind}
        if bounds:
            item["min"] = array.min(0).astype(float).tolist()
            item["max"] = array.max(0).astype(float).tolist()
        self.accessors.append(item)
        return len(self.accessors) - 1


FINGER_WORDS = ("thumb", "index", "middle", "ring", "pinky", "little", "finger")


def plain(name):
    """A bone name without its namespace, lower case, letters and digits only (as GeneratedPeople.Plain)."""
    name = name.rsplit(":", 1)[-1]
    return "".join(c for c in name.lower() if c.isalnum())


def side(name):
    """-1 for a left bone, +1 for a right bone, 0 when the name does not say (as GeneratedPeople.Side)."""
    n = name.rsplit(":", 1)[-1].lower()
    if "left" in n:
        return -1
    if "right" in n:
        return 1
    for mark in "_. -":
        if n.endswith(mark + "l") or n.startswith("l" + mark):
            return -1
        if n.endswith(mark + "r") or n.startswith("r" + mark):
            return 1
    return 0


def human_bones(names, parent, overrides=()):
    """
    The few humanoid bones the fit check needs, found as GeneratedPeople.Map finds them: head, hands
    and feet by name (the listing's "bones" overrule), arms and legs from the skeleton's structure.
    Returns {human: joint slot}; raises Refusal when a bone cannot be found.
    """
    given = {o["human"]: o["bone"] for o in overrides or ()}
    found = {}

    def named(human, s, word, *nots):
        if human in given:
            if given[human] not in names:
                raise Refusal(f"the listing maps {human} to '{given[human]}', which is not in the skeleton.")
            return names.index(given[human])
        pool = [i for i, n in enumerate(names) if side(n) == s and word in plain(n) and not any(x in plain(n) for x in nots)]
        if not pool:
            raise Refusal(f"no bone is named like a {human}; name it in People.json under \"bones\". Bones: {', '.join(sorted(names))}.")
        return min(pool, key=lambda i: len(plain(names[i])))

    def up(slot, human):
        if human in given:
            return names.index(given[human])
        if slot is None or parent[slot] is None:
            raise Refusal(f"cannot find the {human} above '{names[slot]}'.")
        return parent[slot]

    found["Head"] = named("Head", 0, "head", "end", "top", "front", "nub")
    for s, label in ((-1, "Left"), (1, "Right")):
        found[label + "Hand"] = named(label + "Hand", s, "hand", *FINGER_WORDS)
        found[label + "LowerArm"] = up(found[label + "Hand"], label + "LowerArm")
        found[label + "UpperArm"] = up(found[label + "LowerArm"], label + "UpperArm")
        found[label + "Foot"] = named(label + "Foot", s, "foot", "toe", "ball", "end")
        found[label + "LowerLeg"] = up(found[label + "Foot"], label + "LowerLeg")
        found[label + "UpperLeg"] = up(found[label + "LowerLeg"], label + "UpperLeg")
    return found


def fit_check(names, parent, joint_at, points, carrier, overrides=()):
    """
    Does the skeleton FIT the mesh? Joints must lie inside the skin near the parts they are named
    for: the shoulder line along the figure's arm span, each hand at the outer end of its arm,
    each foot low inside its own shoe under its own leg and apart from the other, the head near
    the top. A rig fitted as if the figure faced another way fails several of these at once.

    names: joint names; parent: parent joint slot of each joint (None at the top); joint_at:
    (joints, 3) rest positions in metres; points: (vertices, 3) skinned rest positions;
    carrier: (vertices,) the joint slot that carries each vertex most.
    Returns (problems, facts): a list of sentences (empty when the rig fits) and a summary line.
    """
    h = {k: v for k, v in human_bones(names, parent, overrides).items()}
    at = {k: joint_at[v] for k, v in h.items()}
    low, high = points[:, 1].min(), points[:, 1].max()
    tall = high - low
    k = tall / 1.70                                   # thresholds are for a 1.70 m figure
    problems = []

    def flat(v):
        v = np.array(v, dtype=np.float64)
        v[1] = 0
        return v

    def chain(slot):
        """The joint and every joint below it."""
        out, todo = {slot}, [slot]
        while todo:
            s = todo.pop()
            for i, p in enumerate(parent):
                if p == s and i not in out:
                    out.add(i)
                    todo.append(i)
        return out

    def inside(p):
        return float(np.sqrt(((points - p) ** 2).sum(1)).min())

    # 1. The shoulder line runs along the arm span. A figure that faces +Z in an A-pose is about
    #    1.0 m across (X) and 0.37 m deep (Z); a rig fitted as if it faced +Z to a mesh that faces
    #    +X has its shoulders across the mesh's depth.
    across = flat(at["LeftUpperArm"] - at["RightUpperArm"])
    if np.linalg.norm(across) < 1e-4:
        across = flat(at["LeftUpperLeg"] - at["RightUpperLeg"])
    across /= max(1e-9, np.linalg.norm(across))
    ahead = np.cross(across, [0, 1, 0])
    along, deep = (points * across).sum(1), (points * ahead).sum(1)
    span = np.percentile(along, 99.5) - np.percentile(along, .5)
    depth = np.percentile(deep, 99.5) - np.percentile(deep, .5)
    sideways = span < 1.15 * depth
    if sideways:
        problems.append(f"the skeleton's shoulder line runs across {span:.2f} m of mesh but the mesh is {depth:.2f} m along the "
                        f"line the skeleton thinks is front to back: the arms of the figure lie where the rig expects its chest and back")
    if abs(across[0]) < .9:
        problems.append(f"the shoulder line runs along ({across[0]:+.2f}, {across[2]:+.2f}) instead of the X axis: the figure does not face +Z")

    centre = flat((at["LeftUpperLeg"] + at["RightUpperLeg"]) / 2)

    def out_(p, s):
        """How far p lies out from the middle of the hips toward side s (-1 left, +1 right)."""
        toward = across if s < 0 else -across
        return float((flat(p) - centre) @ toward)

    # 2. The head joint near the top, under the crown.
    head = at["Head"]
    share = (head[1] - low) / tall
    cap = points[points[:, 1] > low + .92 * tall]
    off = float(np.linalg.norm(flat(cap.mean(0)) - flat(head))) if len(cap) else 9.0
    if not .72 <= share <= .97:
        problems.append(f"the head joint is at {share:.2f} of the figure's height (wanted 0.72 to 0.97)")
    if off > .12 * k:
        problems.append(f"the head joint is {off:.2f} m to the side of the crown above it (wanted under {.12 * k:.2f} m)")

    # 3. Hands at the outer ends of the arms, inside the skin.
    reach = {}
    for s, label in ((-1, "Left"), (1, "Right")):
        hand, upper, lower = at[label + "Hand"], at[label + "UpperArm"], at[label + "LowerArm"]
        gap = inside(hand)
        if gap > .07 * k:
            problems.append(f"the {label.lower()} hand joint is {gap:.2f} m outside the skin")
        further = out_(hand, s) - out_(upper, s)
        reach[label] = out_(hand, s)
        if further < .08 * k:
            problems.append(f"the {label.lower()} hand joint is {out_(hand, s):+.2f} m out from the hips, only {further:+.2f} m further out "
                            f"than its shoulder joint: it is not at the end of an arm")
        toward = across if s < 0 else -across
        widest = float(np.percentile(((points[:, [0, 2]] - centre[[0, 2]]) * toward[[0, 2]]).sum(1), 99.8))
        if out_(hand, s) < .55 * widest:
            problems.append(f"the {label.lower()} hand joint is {out_(hand, s):.2f} m out from the hips but the figure reaches {widest:.2f} m "
                            f"out on that side: the hand joint is not at the end of the arm")
        skin = points[np.isin(carrier, list(chain(h[label + "Hand"])))]
        if len(skin) < 20:
            problems.append(f"the {label.lower()} hand bone carries {len(skin)} vertices")
        else:
            middle = skin.mean(0)
            if np.linalg.norm(middle - hand) > .15 * k or out_(middle, s) < out_(lower, s):
                problems.append(f"the skin the {label.lower()} hand bone carries is centred {np.linalg.norm(middle - hand):.2f} m from the "
                                f"hand joint and {out_(middle, s) - out_(lower, s):+.2f} m out from the forearm joint: the weights do not belong to a hand")

    # 4. Feet low, inside their own shoe, under their own leg, apart.
    soles = points[points[:, 1] < low + .02 * k]
    clusters = None
    if len(soles) >= 30:
        # Two shoes on the floor: split the floor contact into two groups along its longest spread.
        flat_soles = soles[:, [0, 2]]
        axis = np.linalg.svd(flat_soles - flat_soles.mean(0), full_matrices=False)[2][0]
        proj = ((flat_soles - flat_soles.mean(0)) * axis).sum(1)
        a, b = flat_soles[proj < 0].mean(0), flat_soles[proj >= 0].mean(0)
        for _ in range(12):
            near_a = ((flat_soles - a) ** 2).sum(1) < ((flat_soles - b) ** 2).sum(1)
            if near_a.all() or (~near_a).all():
                break
            a, b = flat_soles[near_a].mean(0), flat_soles[~near_a].mean(0)
        clusters = (a, b)
    shoe = {}
    for s, label in ((-1, "Left"), (1, "Right")):
        foot, thigh = at[label + "Foot"], at[label + "UpperLeg"]
        gap = inside(foot)
        if gap > .07 * k:
            problems.append(f"the {label.lower()} foot joint is {gap:.2f} m outside the skin")
        if foot[1] - low > .13 * tall:
            problems.append(f"the {label.lower()} foot joint is {foot[1] - low:.2f} m above the soles")
        under = float(np.linalg.norm(flat(foot) - flat(thigh)))
        if under > .16 * k:
            problems.append(f"the {label.lower()} foot joint is {under:.2f} m to the side of its hip joint: not under its own leg")
        if clusters is not None:
            d = [float(np.linalg.norm(foot[[0, 2]] - c)) for c in clusters]
            shoe[label] = int(np.argmin(d))
            if min(d) > .14 * k:
                problems.append(f"the {label.lower()} foot joint is {min(d):.2f} m from the nearest shoe on the floor")
    apart = out_(at["LeftFoot"], -1) + out_(at["RightFoot"], 1)
    if apart < .08 * k:
        problems.append(f"the foot joints are {apart:+.2f} m apart side to side (wanted at least {.08 * k:.2f}, left foot on the left)")
    if clusters is not None and len(shoe) == 2 and shoe["Left"] == shoe["Right"]:
        problems.append("both foot joints stand in the same shoe")

    facts = (f"fit: hands {reach['Left']:.2f}/{reach['Right']:.2f} m out at {at['LeftHand'][1] - low:.2f}/{at['RightHand'][1] - low:.2f} m, "
             f"feet {apart:.2f} m apart, head joint at {share:.2f} of {tall:.2f} m, span {span:.2f} m against depth {depth:.2f} m")
    return problems, facts


def fit_advice(problems):
    if any("shoulder line" in p for p in problems):
        return ("The rig was fitted as if the figure faced another way. Turn the mesh to face +Z, upload it and rig that "
                "(RECIPE-V2 section 3), or rig the Tripo generation itself.")
    return "Ask the service to rig the figure again; check it with RECIPE-V2 check C before preparing it."


def canonical(doc, data, name, overrides=(), prepared=False):
    """
    Returns (glb bytes, pictures {material index: (bytes, extension)}, facts, mesh parts for the gloss map).
    prepared: the file is one this script wrote (its picture is beside it, not inside).
    """
    nodes = doc["nodes"]
    scene = doc["scenes"][doc.get("scene", 0)]
    world, parent = {}, {}

    def walk(i, above, matrix):
        parent[i] = above
        world[i] = matrix @ local_matrix(nodes[i])
        for child in nodes[i].get("children", []):
            walk(child, i, world[i])
    for top in scene["nodes"]:
        walk(top, None, np.eye(4))

    skinned = [i for i in world if "mesh" in nodes[i] and "skin" in nodes[i]]
    if not skinned:
        raise Refusal("the model has no skinned mesh: it was not rigged. Ask the service for the rigged GLB.")
    skins = {nodes[i]["skin"] for i in skinned}
    if len(skins) != 1:
        raise Refusal(f"the model's meshes use {len(skins)} different skeletons; ask for one skeleton for the whole figure.")
    skin = doc["skins"][skins.pop()]
    joints = skin["joints"]
    order = {node: slot for slot, node in enumerate(joints)}
    bind = accessor(doc, data, skin["inverseBindMatrices"]).astype(np.float64).reshape(-1, 4, 4).transpose(0, 2, 1)

    # Placement of every joint without scale, and the bind matrix that leaves the rest pose as delivered.
    placed, binds, removed = [], [], []
    for slot, node in enumerate(joints):
        flat, scale = rigid(world[node])
        placed.append(flat)
        removed.append(scale)
        binds.append(np.linalg.inv(flat) @ world[node] @ bind[slot])
    removed = np.array(removed)
    if np.abs(removed / removed.mean(1, keepdims=True) - 1).max() > 2e-3:
        raise Refusal("a bone is scaled differently along its axes; ask for a rig with uniform bone scale.")

    def nearest(node):
        node = parent[node]
        while node is not None and node not in order:
            node = parent[node]
        return node

    first = 1 + len(skinned)
    out_nodes = [{"name": name, "children": list(range(1, first))}]
    for slot, node in enumerate(skinned):
        out_nodes.append({"name": nodes[node].get("name") or f"body{slot}", "mesh": slot, "skin": 0})
    for slot, node in enumerate(joints):
        above = nearest(node)
        local = placed[slot] if above is None else np.linalg.inv(placed[order[above]]) @ placed[slot]
        item = {"name": nodes[node].get("name") or f"bone{slot}", "translation": local[:3, 3].tolist(), "rotation": quaternion(local[:3, :3])}
        out_nodes.append(item)
        if above is None:
            out_nodes[0]["children"].append(first + slot)
        else:
            out_nodes[first + order[above]].setdefault("children", []).append(first + slot)
    names = [n["name"] for n in out_nodes[first:]]
    if len(set(names)) != len(names):
        raise Refusal("two bones share a name; the humanoid mapping needs unique bone names.")
    joint_parent = [None if nearest(node) is None else order[nearest(node)] for node in joints]
    joint_at = np.array([p[:3, 3] for p in placed])
    # Where the skin puts every vertex at rest: joint world matrix x inverse bind matrix, blended by weight.
    skinning = np.array([world[node] @ bind[slot] for slot, node in enumerate(joints)])

    writer = Writer()
    meshes, used, parts = [], [], []
    vertices = triangles = 0
    most = np.zeros(5, dtype=np.int64)
    low, high = np.full(3, np.inf), np.full(3, -np.inf)
    standing, carried, rebound = [], [], False
    for node in skinned:
        mesh = doc["meshes"][nodes[node]["mesh"]]
        if any("targets" in p for p in mesh["primitives"]):
            print(f"  note: {name} has morph targets (face shapes); they are dropped, the game does not drive them.")
        primitives = []
        for p in mesh["primitives"]:
            if p.get("mode", 4) != 4:
                raise Refusal("the mesh is not made of triangles.")
            at = p["attributes"]
            for need in ("POSITION", "NORMAL", "TEXCOORD_0", "JOINTS_0", "WEIGHTS_0"):
                if need not in at:
                    raise Refusal(f"the mesh has no {need}; ask for a textured, rigged export with normals.")
            if "JOINTS_1" in at:
                print(f"  note: {name} has more than four bones on some vertices; the four heaviest are kept.")
            position = accessor(doc, data, at["POSITION"]).astype(np.float32)
            normal = accessor(doc, data, at["NORMAL"]).astype(np.float32)
            uv = accessor(doc, data, at["TEXCOORD_0"]).astype(np.float32)
            bones = accessor(doc, data, at["JOINTS_0"]).astype(np.uint16)
            weight = accessor(doc, data, at["WEIGHTS_0"]).astype(np.float64)
            weight[weight < 1e-5] = 0
            total = weight.sum(1, keepdims=True)
            if (total <= 0).any():
                raise Refusal("some vertices follow no bone at all.")
            weight /= total
            bones[weight == 0] = 0
            index = accessor(doc, data, p["indices"]).astype(np.uint32).reshape(-1) if "indices" in p else np.arange(len(position), dtype=np.uint32)
            if bones.max() >= len(joints):
                raise Refusal("a vertex names a bone the skeleton does not have.")
            blend = np.einsum("vk,vkij->vij", weight, skinning[bones])
            rest = (np.einsum("vij,vj->vi", blend[:, :3, :3], position.astype(np.float64)) + blend[:, :3, 3])
            if np.abs(rest - position).max() > 1e-3:
                # The rest pose is not the bind pose, or the mesh is in other units than the skeleton:
                # write the figure as it stands, bound to the rigid joints.
                turned = np.einsum("vij,vj->vi", blend[:, :3, :3], normal.astype(np.float64))
                normal = (turned / np.maximum(1e-12, np.linalg.norm(turned, axis=1, keepdims=True))).astype(np.float32)
                position = rest.astype(np.float32)
                rebound = True
            standing.append(rest)
            carried.append(bones[np.arange(len(bones)), weight.argmax(1)])
            most += np.bincount((weight > 0).sum(1), minlength=5)[:5]
            vertices += len(position)
            triangles += len(index) // 3
            low, high = np.minimum(low, rest.min(0)), np.maximum(high, rest.max(0))
            material = p.get("material")
            if material is not None and material not in used:
                used.append(material)
            item = {"attributes": {
                "POSITION": writer.add(position, "VEC3", 34962, bounds=True), "NORMAL": writer.add(normal, "VEC3", 34962),
                "TEXCOORD_0": writer.add(uv, "VEC2", 34962),
                "JOINTS_0": writer.add(bones.astype(np.uint8) if len(joints) <= 256 else bones, "VEC4", 34962),
                "WEIGHTS_0": writer.add(weight.astype(np.float32), "VEC4", 34962)},
                "indices": writer.add(index.astype(np.uint16) if len(position) < 65536 else index, "SCALAR", 34963)}
            if material is not None:
                item["material"] = used.index(material)
            primitives.append(item)
            parts.append((position, uv, index.reshape(-1, 3), bones, weight, used.index(material) if material is not None else 0))
        meshes.append({"name": mesh.get("name") or name, "primitives": primitives})

    height = float(high[1] - low[1])
    if not .9 < height < 2.3:
        raise Refusal(f"the figure is {height:.2f} units tall at rest; it must be delivered in metres, standing on y = 0.")
    if abs(low[1]) > .03:
        raise Refusal(f"the soles are at y = {low[1]:.3f} m; the figure must stand on y = 0.")
    problems, fit = fit_check(names, joint_parent, joint_at, np.concatenate(standing), np.concatenate(carried), overrides)
    if problems:
        raise Refusal("the skeleton does not fit the mesh: " + "; ".join(problems) + ". " + fit_advice(problems))
    if rebound:
        # Vertices were written where the skin puts them at rest: bind each to its rigid joint.
        binds = [np.linalg.inv(p) for p in placed]

    pictures, materials = {}, []
    for slot, source in enumerate(used):
        m = doc["materials"][source]
        pbr = m.get("pbrMetallicRoughness", {})
        materials.append({"name": m.get("name") or f"material{slot}", "doubleSided": bool(m.get("doubleSided")),
                          "pbrMetallicRoughness": {"metallicFactor": pbr.get("metallicFactor", 1), "roughnessFactor": pbr.get("roughnessFactor", 1),
                                                   "baseColorFactor": pbr.get("baseColorFactor", [1, 1, 1, 1])}})
        if "baseColorTexture" in pbr:
            image = doc["images"][doc["textures"][pbr["baseColorTexture"]["index"]]["source"]]
            if "bufferView" not in image:
                raise Refusal("the colour picture is not inside the GLB; ask for a GLB with embedded textures.")
            view = doc["bufferViews"][image["bufferView"]]
            raw = bytes(data[view.get("byteOffset", 0):view.get("byteOffset", 0) + view["byteLength"]])
            kind = Image.open(io.BytesIO(raw)).format
            if kind not in ("JPEG", "PNG"):
                raise Refusal(f"the colour picture is {kind}; ask for JPEG or PNG.")
            pictures[slot] = (raw, ".jpg" if kind == "JPEG" else ".png")
    if 0 not in pictures and not prepared:
        raise Refusal("the model has no colour picture on its first material.")

    out = {"asset": {"version": "2.0", "generator": "antep prepare_people"}, "scene": 0, "scenes": [{"name": name, "nodes": [0]}],
           "nodes": out_nodes, "meshes": meshes, "materials": materials,
           "skins": [{"name": name, "joints": list(range(first, first + len(joints))), "skeleton": first,
                      "inverseBindMatrices": writer.add(np.array(binds).transpose(0, 2, 1).reshape(-1, 16).astype(np.float32), "MAT4")}],
           "accessors": writer.accessors, "bufferViews": writer.views, "buffers": [{"byteLength": len(writer.blob)}]}
    text = json.dumps(out, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    blob = bytes(writer.blob) + b"\0" * (-len(writer.blob) % 4)
    glb = b"glTF" + struct.pack("<II", 2, 28 + len(text) + len(blob)) + struct.pack("<I", len(text)) + b"JSON" + text \
        + struct.pack("<I", len(blob)) + b"BIN\0" + blob
    facts = {"triangles": triangles, "vertices": vertices, "bones": len(joints), "boneNames": names,
             "bonesPerVertex": {str(k): int(v) for k, v in enumerate(most) if k and v}, "height": round(height, 4),
             "removedScale": round(float(removed.mean()), 6), "fit": fit, "rebound": rebound}
    return glb, pictures, facts, (parts, names)


def gloss_map(parts, names, picture, size=GLOSS_SIZE, metal=False):
    """
    A small data picture for URP Lit's metallic slot: red = metal (always 0), alpha = smoothness.
    Each triangle is classed by the bone that carries it and by its own colour in the model's
    picture: shoes are leather, a face and hands are skin, a red cap on the head is felt, grey
    on the head is hair, everything else is cloth.

    Metal (brass shine) is given ONLY when the person's listing asks for it ("metal": true), and
    then to the brass-coloured parts of the body. Colour alone cannot tell brass from cloth:
    saffron stripes, mustard and olive cloth have the same hue, saturation and brightness as a
    brass button, and in a generated texture atlas a stripe is cut into pieces as small as a pen
    (22 Nov 2026: Bekir's sash stripes, 240-pixel pieces at value 0.76, are larger and brighter than
    Sabri's brass pen, 164 pixels at value 0.53; Gulsum's olive dress was 33 % "metal"). People who
    wear no metal therefore get none.
    """
    colour = np.asarray(Image.open(io.BytesIO(picture)).convert("RGB").resize((size, size), Image.BOX), dtype=np.float32) / 255
    value = colour.max(2)
    spread = value - colour.min(2)
    saturation = np.where(value > 1e-4, spread / np.maximum(value, 1e-4), 0)
    r, g, b = colour[..., 0], colour[..., 1], colour[..., 2]
    hue = np.zeros_like(value)
    top = spread > 1e-5
    red, green = top & (value == r), top & (value == g) & (value != r)
    blue = top & ~red & ~green
    hue[red] = ((g - b)[red] / spread[red]) % 6
    hue[green] = (b - r)[green] / spread[green] + 2
    hue[blue] = (r - g)[blue] / spread[blue] + 4
    hue *= 60
    skin_tone = (hue > 8) & (hue < 42) & (saturation > .16) & (saturation < .68) & (value > .30)
    felt_red = ((hue < 8) | (hue > 335)) & (saturation > .45) & (value > .12)
    brass = (hue > 30) & (hue < 60) & (saturation > .45) & (value > .35)

    region = np.zeros((size, size), dtype=np.uint8)     # 0 nothing drawn, 1 body, 2 head, 3 hand, 4 foot
    def kind(bone):
        low = bone.lower()
        if "foot" in low or "toe" in low or "ankle" in low:
            return 4
        if "hand" in low or "finger" in low or "thumb" in low or "wrist" in low:
            return 3
        if "head" in low or "neck" in low or "jaw" in low or "eye" in low:
            return 2
        return 1
    kinds = np.array([kind(n) for n in names], dtype=np.uint8)
    for position, uv, index, bones, weight, material in parts:
        if material != 0:
            continue
        carrier = kinds[bones[np.arange(len(bones)), weight.argmax(1)]]
        # A triangle belongs to a part when all its corners do; mixed ones are body.
        tri = carrier[index]
        tri_kind = np.where((tri[:, 0] == tri[:, 1]) & (tri[:, 1] == tri[:, 2]), tri[:, 0], 1)
        # glTF's v runs down the picture, like the rows of the image.
        pixel = (uv[index] % 1.0) * size
        a, b_, c = pixel[:, 0], pixel[:, 1], pixel[:, 2]
        area = np.abs((b_[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (b_[:, 1] - a[:, 1]) * (c[:, 0] - a[:, 0])) / 2
        count = np.clip(np.ceil(area * 6), 4, 6000).astype(int)
        tri = np.repeat(np.arange(len(index)), count)
        rng = np.random.default_rng(7)
        u, v = rng.random(len(tri)), rng.random(len(tri))
        flip = u + v > 1
        u[flip], v[flip] = 1 - u[flip], 1 - v[flip]
        point = a[tri] * (1 - u - v)[:, None] + b_[tri] * u[:, None] + c[tri] * v[:, None]
        x = np.clip(point[:, 0].astype(int), 0, size - 1)
        y = np.clip(point[:, 1].astype(int), 0, size - 1)
        sampled = tri_kind[tri]
        for k in (1, 2, 3, 4):          # the body first, so a face, a hand or a shoe wins its border
            chosen = sampled == k
            region[y[chosen], x[chosen]] = k
    gloss = np.full((size, size), GLOSS["cloth"], dtype=np.float32)
    head, hand, foot = region == 2, region == 3, region == 4
    gloss[foot] = GLOSS["leather"]
    gloss[(head | hand) & skin_tone] = GLOSS["skin"]
    gloss[head & felt_red] = GLOSS["felt"]
    gloss[head & ~skin_tone & ~felt_red & (saturation < .22)] = GLOSS["hair"]
    if metal:
        gloss[(region == 1) & brass] = GLOSS["metal"]
    # Soften the borders so no hard line of shine crosses a cheek or a cuff.
    soft = Image.fromarray((gloss * 255).astype(np.uint8), "L").resize((size // 2, size // 2), Image.BOX).resize((size, size), Image.BILINEAR)
    data = np.zeros((size, size, 4), dtype=np.uint8)
    data[..., 3] = np.asarray(soft)
    share = {name: round(float(((np.abs(gloss - level) < 1e-4) & (region > 0)).sum() / max(1, (region > 0).sum())), 3) for name, level in GLOSS.items()}
    buffer = io.BytesIO()
    Image.fromarray(data, "RGBA").save(buffer, format="PNG", optimize=True)
    return buffer.getvalue(), share


def write(path, content):
    if path.exists() and path.read_bytes() == content:
        return False
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(content)
    return True


def check_files(paths, overrides=()):
    """Fit check of each GLB (a delivery or a prepared file). Returns the number refused."""
    refused = 0
    for path in paths:
        try:
            doc, data = read_glb(path)
            facts = canonical(doc, data, path.stem, overrides, prepared=doc.get("asset", {}).get("generator") == "antep prepare_people")[2]
            print(f"{path}: fits. {facts['fit']}")
        except Refusal as why:
            print(f"{path}: REFUSED: {why}")
            refused += 1
    return refused


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--root", type=Path, default=UNITY.parent, help="folder relative sources are resolved against")
    ap.add_argument("--out", type=Path, default=PEOPLE)
    ap.add_argument("--check", action="store_true", help="the arguments are GLB files: run the fit check on each, write nothing")
    ap.add_argument("ids", nargs="*", help="only these people (default: everyone listed)")
    a = ap.parse_args()
    if a.check:
        sys.exit(check_files([Path(x) for x in a.ids]))
    listing = a.out / "People.json"
    if not listing.exists():
        sys.exit(f"{listing} is missing: list the people there first.")
    people = json.loads(listing.read_text(encoding="utf-8"))["people"]
    failed = 0
    for person in people:
        name = person["id"]
        if a.ids and name not in a.ids:
            continue
        source = person.get("source")
        if not source:
            print(f"{name}: no source listed, left as it is.")
            continue
        path = Path(source) if Path(source).is_absolute() else a.root / source
        if not path.exists():
            print(f"{name}: source {path} is not on disk, left as it is.")
            continue
        try:
            doc, data = read_glb(path)
            glb, pictures, facts, (parts, names) = canonical(doc, data, name, person.get("bones") or ())
        except Refusal as why:
            print(f"{name}: REFUSED: {why}")
            failed += 1
            continue
        folder = a.out / name
        changed = [write(folder / f"{name}.glb", glb)]
        for slot, (raw, extension) in sorted(pictures.items()):
            changed.append(write(folder / (f"{name}_color{extension}" if slot == 0 else f"{name}_color_{slot}{extension}"), raw))
        gloss, share = gloss_map(parts, names, pictures[0][0], metal=bool(person.get("metal")))
        changed.append(write(folder / f"{name}_gloss.png", gloss))
        size = Image.open(io.BytesIO(pictures[0][0])).size
        print(f"{name}: {'written' if any(changed) else 'unchanged'}  {facts['triangles']} triangles, {facts['vertices']} vertices, "
              f"{facts['bones']} bones, bones per vertex {facts['bonesPerVertex']}, {facts['height']:.3f} m tall, "
              f"armature scale removed x{facts['removedScale']:g}, colour {size[0]}x{size[1]}, gloss shares {share}"
              + ("; vertices re-posed to the rest pose" if facts["rebound"] else ""))
        print(f"  {facts['fit']}")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
