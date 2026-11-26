#!/usr/bin/env python3
# Crops and bakes high-resolution exhibit panel textures from source photography.
# (bake_exhibits.py md5 2fc7113e before this comment, walls.py md5 aa924d04); the earlier cut step is in
# backups/2026-11-22-pre-exhibits/unity/Tools/bake_exhibits.py. Cuts, scale and offset are unchanged for
# every surface cut before; surfaces with only a restored picture are now listed too.
"""Cuts each exhibit surface's own picture out of the sharpest copy of its photograph.

The reviewed museum models carry every wall photograph as one whole 2048 px picture and
point each exhibit at a part of it, so a painting two metres wide is drawn from about a
thousand pixels. The camera originals are 5712 px. This step leaves the models alone and
writes, for every exhibit surface, the same part of the picture taken from the original:

  Assets/Art/Exhibits/<hall>/<surface>.jpg     the surface's own picture
  Assets/Art/Exhibits/Exhibits.json            where each picture sits on its surface

The scene generator (ExhibitPictures.cs) then gives that surface its own material. A file
in Assets/Art/Exhibits/Enhanced/<hall>/<surface>.png, when present, replaces the plain
cut for that surface; it must show the same picture at the same framing (walls.py bake
makes such a picture from a wall picture, walls.py check proves it).

Since the wall-space toolkit (walls.py, next to this file):
  * the framing (box, photograph, size) comes from walls.frame, the single source of truth;
  * every surface of halls 2 to 8 that has an Enhanced picture is listed, also when it has no
    camera original or its plain cut is not worth writing: its "file" is then the Enhanced
    picture itself and no plain cut is written;
  * "metres" is the surface's true size, width x height (it was the axis-aligned extent);
  * --out writes everything into another Exhibits folder (its Enhanced subfolder is read);
  * a surface whose texture coordinates leave the photograph, or whose mesh has triangles with
    no area in the texture, is never listed from an Enhanced picture alone (walls.bakeable);
  * an Enhanced picture whose sides are not powers of two up to 4096 is reported;
  * duplicate file names are numbered as before (over the surfaces that get a cut).
For surfaces cut before, cut files, scale and offset are byte- and number-identical.

Where it writes: installed in unity/Tools, the Unity project's Exhibits folder (the build calls it
that way); run from anywhere else, only where --out says (or the Unity project with --install).

  python3 bake_exhibits.py --out <Exhibits folder> [--sheets <folder>] [--only 5,7]
  --only takes hall numbers separated by commas (5, 05, 5,6); the halls not named keep their
  records from the listing already in the output folder.
"""

import argparse
import io
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parent))
import walls  # noqa: E402

UNITY = walls.UNITY
LOOK = walls.LOOK
OUT = walls.EXHIBITS
LONGEST, DENSITY, MARGIN, WORTH = walls.LONGEST, walls.DENSITY, walls.MARGIN, walls.WORTH
Image.MAX_IMAGE_PIXELS = None


def bake(room, sheets):
    found = walls.surfaces(room)
    pictures = {}
    records = []
    for surface in found:
        name = surface["material"]
        stem = surface["stem"]
        fr = walls.frame(surface)
        better = OUT / "Enhanced" / f"{room:02}" / (stem + ".png")
        box, (width, height) = fr["box"], fr["photograph"]
        u0, v0, u1, v1 = box[0] / width, box[1] / height, box[2] / width, box[3] / height
        if better.is_file():
            _report_size(better)
        if not fr["cut"]:
            if not better.is_file():
                continue
            refused = walls.bakeable(surface, fr)
            if refused:
                # A picture at a frame cannot be shown right here; the surface keeps its model material.
                print(f"   {room:02}/{stem}: Enhanced picture not listed: {refused}", file=sys.stderr)
                continue
            # No plain cut, but a restorer made this surface's picture: list it as the file itself.
            size = list(Image.open(better).size)
            records.append(dict(
                room=room, node=surface["node"], material=name,
                file=f"Assets/Art/Exhibits/Enhanced/{room:02}/{stem}.png",
                enhanced=f"Assets/Art/Exhibits/Enhanced/{room:02}/{stem}.png",
                scale=[1 / (u1 - u0), 1 / (v1 - v0)], offset=[-u0 / (u1 - u0), -(1 - v1) / (v1 - v0)],
                pixels=size, detail=size, before=fr["before"],
                metres=[round(m, 3) for m in surface["size"]], origin="enhanced", box=box, photograph=[width, height]))
            continue
        if name not in pictures:
            pictures[name] = walls.reference_picture(surface)
        picture = pictures[name]
        cut = picture.crop(box)
        size = tuple(fr["size"])
        if size != cut.size:
            cut = cut.resize(size, Image.Resampling.LANCZOS)
        folder = OUT / f"{room:02}"
        folder.mkdir(parents=True, exist_ok=True)
        target = folder / (stem + ".jpg")
        stream = io.BytesIO()
        cut.save(stream, "JPEG", quality=93, subsampling=0, optimize=True)
        if not target.is_file() or target.read_bytes() != stream.getvalue():
            target.write_bytes(stream.getvalue())
        # Where the cut sits inside the whole photograph, as glTF texture coordinates (v downward).
        records.append(dict(
            room=room, node=surface["node"], material=name,
            file=f"Assets/Art/Exhibits/{room:02}/{stem}.jpg",
            enhanced=f"Assets/Art/Exhibits/Enhanced/{room:02}/{stem}.png" if better.is_file() else "",
            # Unity reads v upward: uv' = uv * scale + offset maps the used part onto the whole cut.
            scale=[1 / (u1 - u0), 1 / (v1 - v0)], offset=[-u0 / (u1 - u0), -(1 - v1) / (v1 - v0)],
            pixels=list(cut.size), detail=fr["detail"], before=fr["before"],
            metres=[round(m, 3) for m in surface["size"]], origin=fr["source"], box=box, photograph=[width, height]))
        if sheets:
            compare(sheets, room, stem, walls.model_texture(surface), picture, box)
    # A cut that is no longer wanted must not linger in the project.
    wanted = {Path(r["file"]).name for r in records}
    folder = OUT / f"{room:02}"
    if folder.is_dir():
        for stale in folder.glob("*.jpg"):
            if stale.name not in wanted:
                stale.unlink()
                Path(str(stale) + ".meta").unlink(missing_ok=True)
    return records, len(found)


def _report_size(path):
    width, height = Image.open(path).size
    if width & (width - 1) or height & (height - 1) or max(width, height) > LONGEST:
        print(f"   {path.name}: {width}x{height}: each side should be a power of two, at most {LONGEST} "
              f"(the importer keeps only those compressed with smaller copies); walls.py check says the same",
              file=sys.stderr)


def compare(sheets, room, stem, shown, picture, box):
    """Side by side at the same framing: what the hall showed, and the new cut."""
    sheets.mkdir(parents=True, exist_ok=True)
    width, height = picture.size
    old = shown.crop([round(box[0] / width * shown.width), round(box[1] / height * shown.height),
                      round(box[2] / width * shown.width), round(box[3] / height * shown.height)])
    new = picture.crop(box)
    # A detail from the middle at the new cut's own pixels shows the gain honestly.
    side = min(new.width, new.height, 720)
    left, top = (new.width - side) // 2, (new.height - side) // 2
    detail_new = new.crop((left, top, left + side, top + side))
    ratio = old.width / new.width
    detail_old = old.crop((round(left * ratio), round(top * ratio), round((left + side) * ratio), round((top + side) * ratio))
                          ).resize((side, side), Image.Resampling.BICUBIC)
    whole = new.copy(); whole.thumbnail((720, 720))
    sheet = Image.new("RGB", (whole.width + 2 * side + 24, max(whole.height, side)), (16, 16, 16))
    sheet.paste(whole, (0, 0)); sheet.paste(detail_old, (whole.width + 12, 0)); sheet.paste(detail_new, (whole.width + side + 24, 0))
    sheet.save(sheets / f"{room:02}_{stem}.jpg", quality=88)


def main():
    global OUT
    options = argparse.ArgumentParser(description="Cuts each exhibit surface's picture and lists it for Unity.")
    options.add_argument("--out", type=Path, help="Exhibits folder to write (its Enhanced/ subfolder is read). "
                                                   "Default: the Unity project's, only when this file is installed in unity/Tools")
    options.add_argument("--install", action="store_true", help="write into the Unity project's Exhibits folder from here")
    options.add_argument("--sheets", type=Path, help="also write before/after sheets of each cut into this folder")
    options.add_argument("--only", help="hall numbers separated by commas, e.g. 5 or 05 or 5,6; other halls keep their "
                                        "records from the existing listing")
    options.add_argument("--if-stale", action="store_true", help="do nothing when the cuts are newer than everything they come from")
    chosen = options.parse_args()
    installed = UNITY.resolve() in Path(__file__).resolve().parents
    if chosen.out:
        OUT = chosen.out.resolve()
    elif not (installed or chosen.install):
        options.error(f"this copy is not installed in {UNITY / 'Tools'}: say where to write with --out <folder> "
                      f"(or --install to write into {OUT})")
    rooms = [int(x) for x in chosen.only.split(",")] if chosen.only else range(2, 9)
    listing = OUT / "Exhibits.json"
    if chosen.if_stale and listing.is_file():
        inputs = [Path(__file__), Path(walls.__file__)] + [LOOK / f"part{room:02}.glb" for room in range(2, 9)] + list((OUT / "Enhanced").rglob("*.png"))
        if (OUT / "Enhanced").is_dir():
            inputs += [p for p in (OUT / "Enhanced").rglob("*") if p.is_dir()] + [OUT / "Enhanced"]
        if listing.stat().st_mtime >= max(p.stat().st_mtime for p in inputs):
            print(f"Exhibit pictures are up to date ({len(json.loads(listing.read_text())['surfaces'])} surfaces).")
            return
    kept = [] if not listing.is_file() else [r for r in json.loads(listing.read_text())["surfaces"] if r["room"] not in rooms]
    for room in rooms:
        records, total = bake(room, chosen.sheets)
        kept += records
        gain = [r["detail"][0] / max(1, r["before"][0]) for r in records if r["origin"] != "enhanced"]
        enhanced_only = sum(r["origin"] == "enhanced" for r in records)
        print(f"hall {room}: {len(records) - enhanced_only} of {total} picture surfaces cut from the originals"
              + (f"; {min(gain):.1f}x to {max(gain):.1f}x sharper" if gain else "")
              + (f"; {enhanced_only} listed from their Enhanced picture alone" if enhanced_only else ""))
    kept.sort(key=lambda r: (r["room"], r["file"]))
    OUT.mkdir(parents=True, exist_ok=True)
    listing.write_text(json.dumps({"surfaces": kept}, ensure_ascii=False, indent=1))
    print(f"{len(kept)} surfaces listed in {listing}")


if __name__ == "__main__":
    main()
