#!/usr/bin/env python3
"""Package the museum's validated review models and route for the Unity campaign."""

from collections import defaultdict
import hashlib
import io
import json
from pathlib import Path
import struct

from PIL import Image


UNITY = Path(__file__).resolve().parents[1]
ROOT = UNITY.parent
LOOK = ROOT / "review" / "walkthrough"
OUT = UNITY / "Assets" / "Models" / "Campaign"
SOURCE_ROUTE = ROOT / "reconstruction" / "full-tour-path-2026-10-26.json"
ROOMS = (
    ("Tramvay ve çevresi", "15 Temmuz İstasyonu", "traminterior"),
    ("Müze avlusu", "Bahçe ve giriş", "courtyard"),
    ("Harita salonu", "Antep'in kuşbakışı haritası", "maphall"),
    ("Arşiv", "Belgeler ve giysiler", "documents"),
    ("Kastel ve yazışmalar", "Taş geçit ve telgraf", "kastel"),
    ("Resim galerisi", "Şehrin hikâyesini anlatan resimler", "paintings"),
    ("Dioramalar", "Atölye, ulaşım ve yardım", "dioramas"),
    ("Panorama", "Şehre dairesel bakış", "panorama"),
    ("Sinevizyon", "Bir ailenin defteri", "cinema"),
)


def write_if_changed(path, data):
    if path.exists() and hashlib.sha256(path.read_bytes()).digest() == hashlib.sha256(data).digest():
        return
    tmp = path.with_suffix(path.suffix + ".tmp")
    tmp.write_bytes(data)
    tmp.replace(path)


def read_glb(path):
    source = path.read_bytes()
    magic, version, length, js, marker = struct.unpack_from("<4s4I", source)
    if magic != b"glTF" or version != 2 or length != len(source) or marker != 0x4E4F534A:
        raise ValueError(f"Unexpected glTF container: {path}")
    document = json.loads(source[20:20 + js])
    data = memoryview(source)[28 + js:]
    return source, document, data


def mobile_glb(document, data):
    """Keep authored geometry intact; repack only texture pixels for mobile."""
    payload = bytearray()
    image_views = {image["bufferView"]: image for image in document.get("images", []) if "bufferView" in image}
    # Exhibit photographs, paintings and the panorama mural are what visitors walk up
    # to and read: they keep 2048 px. Incidental surface textures stay at 1024 px.
    exhibits = set()
    for material in document.get("materials", []):
        texture = material.get("pbrMetallicRoughness", {}).get("baseColorTexture")
        if texture is not None and material.get("name", "").startswith("Photo_"):
            exhibits.add(document["images"][document["textures"][texture["index"]]["source"]].get("bufferView"))
    for index, view in enumerate(document.get("bufferViews", [])):
        start = view.get("byteOffset", 0)
        block = data[start:start + view["byteLength"]]
        if index in image_views:
            entry = image_views[index]
            with Image.open(io.BytesIO(block.tobytes())) as original:
                limit = 2048 if index in exhibits else 1024
                original.thumbnail((limit, limit), Image.Resampling.LANCZOS)
                stream = io.BytesIO()
                if original.mode == "RGBA":
                    original.save(stream, "PNG", optimize=True)
                    entry["mimeType"] = "image/png"
                else:
                    original.convert("RGB").save(stream, "JPEG", quality=90, optimize=True)
                    entry["mimeType"] = "image/jpeg"
                block = stream.getvalue()
        payload.extend(b"\0" * (-len(payload) % 4))
        view["byteOffset"] = len(payload)
        view["byteLength"] = len(block)
        payload.extend(block)
    payload.extend(b"\0" * (-len(payload) % 4))
    document["buffers"][0]["byteLength"] = len(payload)
    desc = json.dumps(document, ensure_ascii=False, separators=(",", ":")).encode()
    desc += b" " * (-len(desc) % 4)
    return (struct.pack("<4sIIII", b"glTF", 2, 28 + len(desc) + len(payload), len(desc), 0x4E4F534A) +
            desc + struct.pack("<II", len(payload), 0x004E4942) + payload)


def same(values, fallback):
    return values if values is not None else fallback


def model_info(document):
    shapes = []
    for node in document["nodes"]:
        if "mesh" not in node:
            continue
        extra = node.get("extras", {})
        shapes.append({
            "name": node["name"],
            "collision": bool(extra.get("collision")),
            "hidden": bool(extra.get("review_hidden") or extra.get("review_only")),
            "temporary": bool(extra.get("temporary_until"))
        })
    return shapes


def write_material_textures(room, document, payload):
    folder = OUT / "Textures" / f"{room:02}"
    for material in document.get("materials", []):
        texture = material.get("pbrMetallicRoughness", {}).get("baseColorTexture")
        if texture is None:
            continue
        index = document["textures"][texture["index"]]["source"]
        image = document["images"][index]
        if "bufferView" not in image:
            raise ValueError(f"Expected embedded texture for room {room}: {material['name']}")
        view = document["bufferViews"][image["bufferView"]]
        offset = view.get("byteOffset", 0)
        name = "".join(c if c.isalnum() else "_" for c in material["name"])
        suffix = {"image/jpeg": ".jpg", "image/png": ".png"}[image["mimeType"]]
        folder.mkdir(parents=True, exist_ok=True)
        write_if_changed(folder / (name + suffix), payload[offset:offset + view["byteLength"]])


def route_json(data):
    floor = data["physics"]["eye_height_m"]
    def entry(s):
        return {
            "room": int(s["part"][-1]),
            "position": [round(x, 4) for x in s["position"]],
            "look": [round(x, 4) for x in s["look_target"]],
            "t": round(s["t"], 3)
        }
    return {"eyeHeight": floor, "samples": [entry(s) for s in data["samples"]]}


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    route = json.loads(SOURCE_ROUTE.read_bytes())
    if not route["validation"]["passed"]:
        raise ValueError("The geometry route did not pass its source checks.")
    layout = {"rooms": [], "tram": None}
    for i, (name, subtitle, anchor) in enumerate(ROOMS):
        pid = f"part{i:02}"
        source, doc, bin_data = read_glb(LOOK / (pid + ".glb"))
        checksum = hashlib.sha256(source).hexdigest()
        if checksum != route["validation"]["glb_sha256"][pid]:
            raise ValueError(f"Unverified route geometry: {pid} ({checksum}).")
        views = json.loads((LOOK / (pid + "-views.json")).read_bytes())
        if anchor not in {x["id"] for x in views}:
            raise KeyError(anchor)
        shapes = model_info(doc)
        layout["rooms"].append(dict(id=i, source=pid, title=name, subtitle=subtitle, anchor=anchor, views=views, shapes=shapes))
        mobile_path = OUT / f"Room{i:02}.glb"
        key = OUT / f"Room{i:02}.source"
        revision = checksum + ":exhibits2048-repack-v2"
        if not mobile_path.is_file() or not key.is_file() or key.read_text() != revision:
            write_if_changed(mobile_path, mobile_glb(doc, bin_data))
            key.write_text(revision)
        _, mobile_document, mobile_payload = read_glb(mobile_path)
        write_material_textures(i, mobile_document, mobile_payload)
        print(f"{pid}: {len(shapes)} source objects; {mobile_path.stat().st_size / 2**20:.1f} MiB.")
    tram = json.loads((ROOT / "reconstruction" / "part00-notes.json").read_bytes())
    origin = tram["tram_local_frame"]["origin_author"]
    layout["tram"] = dict(origin=origin,
                          yaw=tram["tram_local_frame"]["yaw_author_rad"],
                          floor=origin[2] + tram["tram_local_frame"]["floor_above_rail_m"])
    write_if_changed(OUT / "Route.json", json.dumps(route_json(route), separators=(",", ":")).encode())
    write_if_changed(OUT / "Layout.json", json.dumps(layout, ensure_ascii=False, separators=(",", ":")).encode())
    print(f"Validated all 9 source hashes and {len(route['samples'])} guide samples.")


if __name__ == "__main__":
    main()
