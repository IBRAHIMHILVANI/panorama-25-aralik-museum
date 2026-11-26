#!/usr/bin/env python3
"""Create Unity's part03 import inputs without editing the museum master."""

import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import sys
import tempfile

from PIL import Image, ImageOps


UNITY = Path(__file__).resolve().parents[1]
ROOT = UNITY.parent
SOURCE = ROOT / "output" / "Gaziantep-Museum-2026-10-25"
MODEL = "Gaziantep_03_Archives_Uniforms_Weapons.fbx"
DESTINATION = UNITY / "Assets" / "Models" / "Archive"
sys.dont_write_bytecode = True
sys.path.insert(0, str(ROOT / "scripts"))
from fbx_io import FBX


def props(node):
    table = node.child("Properties70")
    return {p.values()[0]: p.values()[4:] for p in table.children} if table else {}


def label(node):
    return node.values()[1].split("\0")[0]


def media_name(node):
    field = node.child("RelativeFilename") or node.child("Filename")
    return field.values()[0].replace("\\", "/").rsplit("/", 1)[-1]


def renderer_materials(fbx):
    objects = fbx.root("Objects").children
    rows = {item.values()[0]: label(item) for item in objects if item.name == "Model"}
    finishes = {item.values()[0]: label(item) for item in objects if item.name == "Material"}
    result = {}
    for c in fbx.root("Connections").children:
        kind, source, target, *_ = c.values()
        if kind != "OO" or source not in finishes or target not in rows:
            continue
        if rows[target] in result:
            raise ValueError(f"Archive mesh has multiple source materials: {rows[target]}")
        result[rows[target]] = finishes[source]
    if len(result) != len(rows):
        raise ValueError("Some archive meshes lack source material assignments.")
    return [{"name": name, "material": mat} for name, mat in sorted(result.items())]


def read_source():
    fbx = FBX(SOURCE / MODEL)
    verification = json.loads((SOURCE / "part03-verification.json").read_text())
    checksum = hashlib.sha256(fbx.data).hexdigest()
    if checksum != verification["fbx_sha256"]:
        raise ValueError("Archive FBX differs from its verified source; review before importing.")
    scene = json.loads((ROOT / "reconstruction" / "part03-scene.json").read_text())
    if scene["units"] != "metres" or scene["up"] != "Z":
        raise ValueError("Archive coordinates no longer match the stage-one navigation data.")
    objects = fbx.root("Objects").children
    source_models = [obj for obj in objects if obj.name == "Model"]
    if len(source_models) != verification["visible_meshes"]:
        raise ValueError("The FBX model count does not match the export report.")
    if any(props(m).get("review_hidden") == [1] or props(m).get("review_only") == [1]
           for m in source_models):
        raise ValueError("The archive contains review geometry not intended for the game.")
    return fbx, scene, checksum


def prepare(output):
    fbx, scene, checksum = read_source()
    materials, media, textures = {}, {}, {}
    for obj in fbx.root("Objects").children:
        kind, identifier = obj.name, obj.values()[0]
        if kind == "Video":
            name = media_name(obj)
            content = obj.child("Content")
            if not content or not content.props:
                raise ValueError(f"Missing embedded texture: {name}")
            media[name] = content.props[0].value
        elif kind == "Texture":
            textures[identifier] = media_name(obj)
        elif kind == "Material":
            name = label(obj)
            original = scene["materials"].get(name)
            rgba = original["color"] + [original["alpha"]] if original else [1, 1, 1, 1]
            materials[identifier] = {
                "name": name,
                "rgba": rgba,
                "smoothness": min(0.75, 1 - original["roughness"]) if original else 0.2,
                "metallic": original["metallic"] if original else 0.0,
                "emission": original["emission"] if original else 0.0,
                "texture": "",
            }
    for connection in fbx.root("Connections").children:
        _, source, target, *property_path = connection.values()
        if source in textures and target in materials and property_path == ["DiffuseColor"]:
            materials[target]["texture"] = textures[source]
    if not materials or any(m["texture"] and m["texture"] not in media for m in materials.values()):
        raise ValueError("Could not resolve the archive's diffuse textures.")
    texture_output = output / "Textures"
    texture_output.mkdir(parents=True)
    for name, blob in sorted(media.items()):
        if not re.fullmatch(r"[A-Za-z0-9_.-]+\.(jpe?g|png)", name, re.IGNORECASE):
            raise ValueError(f"Unexpected embedded image name: {name}")
        with Image.open(io.BytesIO(blob)) as raw:
            photo = ImageOps.exif_transpose(raw)
            photo.thumbnail((1024, 1024), Image.Resampling.LANCZOS)
            if name.lower().endswith(".png"):
                photo.save(texture_output / name, "PNG", optimize=True)
            else:
                photo.convert("RGB").save(texture_output / name, "JPEG", quality=86, optimize=True)

    # Review viewpoints are in reconstructed model coordinates.
    views = {v["id"]: v for v in scene["views"]}
    barrier = next(o for o in scene["objects"] if o["name"] == "REVIEW_Part04_Boundary")
    vertices = barrier["vertices"]
    end_center = [(min(q) + max(q)) / 2 for q in zip(*vertices)]
    left = [(vertices[0][i] + vertices[2][i]) / 2 for i in range(3)]
    right = [(vertices[1][i] + vertices[3][i]) / 2 for i in range(3)]
    collision_names = [o["name"] for o in scene["objects"]
                       if o["collision"] and not o.get("review_only") and not o.get("hidden")]
    data = {
        "sourceSha256": checksum,
        "spawn": views["archives"]["position"],
        "spawnTarget": views["archives"]["target"],
        "exhibit": views["documents"]["target"],
        "exhibitView": views["documents"]["position"],
        "endCenter": end_center,
        "endLeft": left,
        "endRight": right,
        "collisionNames": sorted(collision_names),
        "materials": sorted(materials.values(), key=lambda m: m["name"]),
        "rendererMaterials": renderer_materials(fbx),
        "lights": [{"position": l["position"], "color": l.get("color", [1, 0.88, 0.72])}
                   for l in scene["lights"]],
    }
    (output / "ArchiveImport.json").write_text(json.dumps(data, indent=2) + "\n")
    (output / MODEL).write_bytes(fbx.data)
    return data, len(media)


def furnishing_layout(scene):
    source = {o["name"]: o["vertices"] for o in scene["objects"]}

    def center(vertices):
        return [sum(axis) / len(vertices) for axis in zip(*vertices)]

    def pair(first, second):
        return [b - a for a, b in zip(first, second)]

    def placement(name):
        points = source[name]
        return {"name": name, "center": center(points), "across": pair(points[0], points[1]),
                "front": pair(points[2], points[0])}

    cases = [placement(f"Document_Display_Case_{i}_Tray_Rim") for i in range(1, 4)]
    frames = [placement(f"Original_Document_{r}_{c}") for r in (1, 2) for c in range(1, 12)]
    # Frames all face the visitor, perpendicular to the original wall.
    outer = pair(*[source["Document_Wall_Back"][i] for i in (2, 0)])
    for frame in frames:
        frame["front"] = outer
    return {"cases": cases, "frames": frames}


def prepare_furnishings():
    scene_path = ROOT / "reconstruction" / "part03-scene.json"
    scene = json.loads(scene_path.read_text())
    layout = furnishing_layout(scene)
    DESTINATION.mkdir(parents=True, exist_ok=True)
    (DESTINATION / "FurnishingLayout.json").write_text(json.dumps(layout, indent=2) + "\n")
    print(f"Recorded {len(layout['cases'])} case frames and {len(layout['frames'])} document mounts.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify", action="store_true", help="Verify existing import input without writing.")
    parser.add_argument("--furnishings", action="store_true", help="Generate positions for the archive furnishing pass.")
    args = parser.parse_args()
    if args.furnishings:
        prepare_furnishings()
        return
    if args.verify or (DESTINATION / "ArchiveImport.json").is_file():
        metadata = DESTINATION / "ArchiveImport.json"
        data = json.loads(metadata.read_text())
        with (DESTINATION / MODEL).open("rb") as model:
            if hashlib.file_digest(model, "sha256").hexdigest() != data["sourceSha256"]:
                raise ValueError("Unity archive model differs from the prepared source.")
        for material in data["materials"]:
            if material["texture"] and not (DESTINATION / "Textures" / material["texture"]).is_file():
                raise FileNotFoundError(material["texture"])
        if not data.get("rendererMaterials"):
            if args.verify:
                raise ValueError("Run prepare_archive.py without --verify to refresh source material assignments.")
            data["rendererMaterials"] = renderer_materials(FBX(DESTINATION / MODEL))
            updated = metadata.with_suffix(".json.tmp")
            updated.write_text(json.dumps(data, indent=2) + "\n")
            updated.replace(metadata)
        print(f"Archive verified: {len(data['materials'])} materials, "
              f"{len(data['rendererMaterials'])} renderer assignments, "
              f"{len(data['collisionNames'])} collision source names.")
        return

    DESTINATION.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="archive-import-", dir=UNITY) as stage:
        generated = Path(stage) / "Archive"
        data, count = prepare(generated)
        if DESTINATION.exists():
            raise FileExistsError(f"Refusing to replace existing Unity assets: {DESTINATION}")
        generated.rename(DESTINATION)
    prepare_furnishings()
    print(f"Prepared {len(data['materials'])} materials and {count} mobile textures: {DESTINATION}")


if __name__ == "__main__":
    main()
