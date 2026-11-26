import os
#!/usr/bin/env python3
"""Prepare the scanned people who play the visitor and the six guides.

Reads Microsoft Rocketbox avatars (MIT licence) from a download cache laid out as

    <cache>/<Name>/Export/<Name>.fbx
    <cache>/<Name>/Textures/<prefix>_{body,head}_{color,normal,specular}.tga
    <cache>/<Name>/Textures/<prefix>_opacity_color.tga

and writes what the Unity cast expects (Assets/Editor/CharacterCast.cs):

    Assets/Art/Characters/<Name>/<Name>.fbx
    Assets/Art/Characters/<Name>/<prefix>_body_color.jpg     colour, 1024
    Assets/Art/Characters/<Name>/<prefix>_body_normal.png    tangent normals, 1024
    Assets/Art/Characters/<Name>/<prefix>_body_specular.png  gloss in alpha, no colour
    ... the same three for the head ...
    Assets/Art/Characters/<Name>/<prefix>_opacity_color.png  hair and lashes with alpha

A role whose person is not in the cache is left alone: the game casts the motion
library's mannequin for it. Running the script again changes nothing unless a
source changed, so Unity does not reimport.

    python3 Tools/prepare_characters.py [--source DIR] [--out DIR] [--size 1024] [Name ...]
"""

import argparse
import hashlib
import io
from pathlib import Path
import sys

from PIL import Image

UNITY = Path(__file__).resolve().parents[1]
OUT = UNITY / "Assets" / "Art" / "Characters"
CACHE = Path(os.environ.get("ANTEP_CHARACTER_CACHE", "tmp/character-cache"))

# Role order and names match the Cast table in CharacterCast.cs.
ROLES = (
    ("visitor", "Male_Adult_07"),
    ("archive witness", "Male_Adult_03"),
    ("desk witness", "Female_Adult_06"),
    ("textile witness", "Male_Adult_14"),
    ("workshop hand", "Female_Adult_09"),
    ("carter", "Male_Adult_08"),
    ("field nurse", "Female_Adult_15"),
    ("museum attendant of today", "Female_Adult_02"),
    ("schoolteacher", "Male_Adult_05"),
    ("keeper at the balcony", "Female_Adult_11"),
    ("weaver", "Male_Adult_11"),
    ("young messenger", "Male_Child_01"),
)

# suffix -> (kind, required). The cast cannot dress a person without both colour maps.
MAPS = (
    ("_body_color", "color", True),
    ("_head_color", "color", True),
    ("_body_normal", "normal", False),
    ("_head_normal", "normal", False),
    ("_body_specular", "gloss", False),
    ("_head_specular", "gloss", False),
    ("_opacity_color", "cutout", False),
)

NOTICE = """# Scanned people

The models and textures in the folders beside this file are adapted from the
Microsoft Rocketbox Avatar Library (https://github.com/microsoft/Microsoft-Rocketbox).
Textures were resized and repacked by `Tools/prepare_characters.py`.

MIT License

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
"""


class Unusable(Exception):
    """A person in the cache that cannot be prepared, with the reason."""


def write_if_changed(path, data):
    """Returns True when the file was written. Unchanged files keep their timestamp."""
    if path.exists() and hashlib.sha256(path.read_bytes()).digest() == hashlib.sha256(data).digest():
        return False
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_suffix(path.suffix + ".tmp")
    tmp.write_bytes(data)
    tmp.replace(path)
    return True


def fit(image, size):
    """Scales the longer side down to `size`; never enlarges."""
    longest = max(image.size)
    if longest <= size:
        return image
    scale = size / longest
    return image.resize((max(1, round(image.width * scale)), max(1, round(image.height * scale))), Image.LANCZOS)


def encode(image, kind, size):
    """Returns (extension, bytes, note) for one map."""
    out = io.BytesIO()
    if kind == "color":
        fit(image.convert("RGB"), size).save(out, "JPEG", quality=92, subsampling=0, optimize=True)
        return ".jpg", out.getvalue(), ""
    if kind == "normal":
        fit(image.convert("RGB"), size).save(out, "PNG", optimize=True)
        return ".png", out.getvalue(), ""
    if kind == "gloss":
        # URP reads metal from the red channel and smoothness from alpha. Rocketbox
        # specular maps are brightness only: keep it as smoothness and write no metal.
        gloss = fit(image.convert("L"), size)
        zero = Image.new("L", gloss.size, 0)
        Image.merge("RGBA", (zero, zero, zero, gloss)).save(out, "PNG", optimize=True)
        return ".png", out.getvalue(), ""
    # Hair and lash cards. Resize with colour premultiplied by alpha so the empty
    # texels around each strand do not bleed dark fringes into it.
    if "A" not in image.getbands():
        fit(image.convert("RGB"), size).save(out, "PNG", optimize=True)
        return ".png", out.getvalue(), "no alpha channel: hair will draw as solid cards"
    fit(image.convert("RGBA").convert("RGBa"), size).convert("RGBA").save(out, "PNG", optimize=True)
    return ".png", out.getvalue(), ""


def find_map(folder, suffix):
    """The source image whose name ends with `suffix`, whatever its case or format."""
    found = sorted(p for p in folder.iterdir()
                   if p.is_file() and p.suffix.lower() in (".tga", ".png", ".jpg", ".jpeg", ".tif", ".tiff")
                   and p.stem.lower().endswith(suffix))
    return found[0] if found else None


def prepare(name, source, target, size):
    """Copies one person into `target`. Returns (files written, notes)."""
    model = source / "Export" / f"{name}.fbx"
    textures = source / "Textures"
    if not model.is_file():
        raise Unusable(f"{model} is missing")
    if not textures.is_dir():
        raise Unusable(f"{textures} is missing")
    data = model.read_bytes()
    if not data.startswith(b"Kaydara FBX Binary") and b"FBXHeaderExtension" not in data[:4096]:
        raise Unusable(f"{model} is not an FBX file")
    sources = {suffix: find_map(textures, suffix) for suffix, _, _ in MAPS}
    missing = [suffix for suffix, _, required in MAPS if required and not sources[suffix]]
    if missing:
        raise Unusable(f"{textures} has no {' / '.join('*' + m for m in missing)} image")

    # Everything is converted before anything is written, so a source that
    # cannot be read never leaves half a person in the project.
    notes, outputs = [], [(f"{name}.fbx", data)]
    for suffix, kind, _ in MAPS:
        path = sources[suffix]
        if not path:
            notes.append(f"no *{suffix} map")
            continue
        with Image.open(path) as image:
            image.load()
            extension, encoded, note = encode(image, kind, size)
        # Unity matches maps by suffix; lower-case names keep that exact on any disk.
        outputs.append((path.stem.lower() + extension, encoded))
        if note:
            notes.append(f"{outputs[-1][0]}: {note}")
    written = sum(write_if_changed(target / output, encoded) for output, encoded in outputs)
    keep = {output for output, _ in outputs}
    # A map prepared earlier under another format would be found twice by the cast.
    for stale in target.iterdir():
        if stale.suffix.lower() in (".jpg", ".png") and stale.name not in keep:
            stale.unlink()
            meta = stale.with_name(stale.name + ".meta")
            if meta.exists():
                meta.unlink()
            notes.append(f"removed stale {stale.name}")
    return written, notes


def main():
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("names", nargs="*", help="only these people (default: every role)")
    parser.add_argument("--source", type=Path, default=CACHE, help=f"download cache (default: {CACHE})")
    parser.add_argument("--out", type=Path, default=OUT, help="character folder inside the Unity project")
    parser.add_argument("--size", type=int, default=1024, help="longest texture side in pixels (default: 1024)")
    args = parser.parse_args()
    if not 64 <= args.size <= 4096:
        parser.error("--size must be between 64 and 4096 pixels")
    known = {name for _, name in ROLES}
    unknown = [n for n in args.names if n not in known]
    if unknown:
        parser.error(f"not a cast member: {', '.join(unknown)}. Cast: {', '.join(sorted(known))}")

    print(f"Characters from {args.source}")
    people, failed = 0, 0
    for role, (title, name) in enumerate(ROLES):
        label = f"  {role} {title:<16} {name:<16}"
        present = (args.out / name / f"{name}.fbx").is_file()
        if args.names and name not in args.names:
            print(f"{label} skipped ({'person already in the project' if present else 'mannequin'})")
            people += present
            continue
        source = args.source / name
        if not source.is_dir():
            if present:
                print(f"{label} person already in the project (not in the cache, left as it is)")
                people += 1
            else:
                print(f"{label} mannequin (not in the cache)")
            continue
        try:
            written, notes = prepare(name, source, args.out / name, args.size)
        except (Unusable, OSError) as problem:
            failed += 1
            people += present
            print(f"{label} FAILED: {problem}. " +
                  ("The copy already in the project is unchanged." if present else "The mannequin plays this role."))
            continue
        people += 1
        state = f"{written} file(s) updated" if written else "up to date"
        print(f"{label} person, {state}" + "".join(f"\n      {note}" for note in notes))

    if people:
        write_if_changed(args.out / "ATTRIBUTION.md", NOTICE.encode("utf-8"))
    print(f"{people} of {len(ROLES)} roles are played by scanned people; the motion library's mannequin plays the other {len(ROLES) - people}.")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
