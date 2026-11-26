#!/usr/bin/env python3
"""Tileable finish packs for the triplanar 'Antep Museum/Surface' shader.

One RGBA PNG per finish in Assets/Art/SurfaceLibrary/<id>-pack.png:
  R,G = tangent normal XY (0.5 neutral)   B = tone variation (0.5 neutral)
  A   = gloss variation (0.5 neutral: brighter is smoother)
The meshes have no UVs, so the shader projects these in metres.
"""

from pathlib import Path
import numpy as np
from PIL import Image

OUT = Path(__file__).resolve().parents[1] / "Assets" / "Art" / "SurfaceLibrary"
N = 512
TAU = 2 * np.pi
v, u = np.mgrid[0:N, 0:N] / N


def value(frequency, rng):
    """Periodic value noise: integer lattice frequency keeps it seamless."""
    grid = rng.random((frequency, frequency))
    x, y = u * frequency, v * frequency
    i, j = x.astype(int) % frequency, y.astype(int) % frequency
    px, py = x - np.floor(x), y - np.floor(y)
    sx, sy = px * px * (3 - 2 * px), py * py * (3 - 2 * py)
    i1, j1 = (i + 1) % frequency, (j + 1) % frequency
    a = grid[j, i] * (1 - sx) + grid[j, i1] * sx
    b = grid[j1, i] * (1 - sx) + grid[j1, i1] * sx
    return a * (1 - sy) + b * sy


def stretched(fu, fv, rng, x=None, y=None):
    """Periodic value noise with its own lattice frequency along u and v (integer, so it wraps);
    x, y (in tile units, default u, v) may be warped by any periodic offset."""
    grid = rng.random((fv, fu))
    x = (u if x is None else x) * fu
    y = (v if y is None else y) * fv
    i, j = np.floor(x).astype(int) % fu, np.floor(y).astype(int) % fv
    px, py = x - np.floor(x), y - np.floor(y)
    sx, sy = px * px * (3 - 2 * px), py * py * (3 - 2 * py)
    i1, j1 = (i + 1) % fu, (j + 1) % fv
    a = grid[j, i] * (1 - sx) + grid[j, i1] * sx
    b = grid[j1, i] * (1 - sx) + grid[j1, i1] * sx
    return a * (1 - sy) + b * sy


def fbm(base, octaves, rng, gain=.5):
    total, amplitude, norm = 0, 1.0, 0
    for o in range(octaves):
        total = total + amplitude * value(base * 2 ** o, rng)
        norm += amplitude
        amplitude *= gain
    return total / norm


def ridged(base, octaves, rng):
    return 1 - np.abs(fbm(base, octaves, rng) * 2 - 1)


def pits(count, radius, rng):
    """Small round cavities, wrapped across the tile edges."""
    out = np.zeros((N, N))
    cx, cy, r = rng.random(count), rng.random(count), radius * (.5 + rng.random(count))
    for x, y, s in zip(cx, cy, r):
        dx = np.minimum(np.abs(u - x), 1 - np.abs(u - x))
        dy = np.minimum(np.abs(v - y), 1 - np.abs(v - y))
        out = np.maximum(out, np.clip(1 - np.sqrt(dx * dx + dy * dy) / s, 0, 1) ** 1.5)
    return out


def finish(kind, rng):
    """Returns (height 0..1, tone 0..1, gloss 0..1, relief strength)."""
    if kind == "plaster":
        sweep = fbm(3, 3, rng); grain = fbm(48, 3, rng)
        h = .55 * sweep + .45 * grain
        return h, .5 + (sweep - .5) * .55 + (grain - .5) * .25, .5 + (grain - .5) * .5, 1.1
    if kind == "stone":            # honed floor stone: cloudy, veined, lightly pitted
        cloud = fbm(3, 5, rng); vein = ridged(4, 4, rng) ** 9; pit = pits(260, .006, rng)
        h = .5 + (fbm(24, 3, rng) - .5) * .25 - pit * .5 - vein * .12
        tone = .5 + (cloud - .5) * .95 - vein * .22 - pit * .18
        return h, tone, .56 + (cloud - .5) * .3 - pit * .5 - vein * .25, 1.0
    if kind == "limestone":        # porous cut block
        body = fbm(5, 5, rng); pit = pits(520, .009, rng); grain = fbm(64, 2, rng)
        h = .55 + (body - .5) * .5 + (grain - .5) * .22 - pit * .7
        return h, .5 + (body - .5) * .8 - pit * .3 + (grain - .5) * .15, .42 - pit * .35 + (body - .5) * .2, 1.6
    if kind == "asphalt":
        stones = fbm(96, 2, rng); wear = fbm(4, 4, rng)
        h = .5 + (stones - .5) * .9
        return h, .5 + (stones - .5) * .55 + (wear - .5) * .55, .4 + (wear - .5) * .45, 1.5
    if kind == "paver":            # sawn concrete paver face
        body = fbm(6, 4, rng); grit = fbm(110, 2, rng); pit = pits(180, .005, rng)
        h = .5 + (grit - .5) * .5 - pit * .5
        return h, .5 + (body - .5) * .8 + (grit - .5) * .3 - pit * .2, .42 + (body - .5) * .3, 1.3
    if kind == "walnut":
        warp = fbm(3, 3, rng)
        phase = TAU * (v * 22 + .9 * warp + .25 * np.sin(TAU * u))
        rings = .5 + .5 * np.sin(phase); pores = fbm(140, 1, rng) * (.5 + .5 * np.sin(TAU * v * 90))
        h = .5 + (rings - .5) * .35 - pores * .18
        return h, .5 + (rings - .5) * .75 + (warp - .5) * .35, .55 + (rings - .5) * .3 - pores * .2, .8
    if kind in ("steel", "bronze"):
        brush = fbm(2, 1, rng) * 0 + (value(256, rng).mean(axis=1, keepdims=True) * np.ones((1, N)))
        brush = (brush - brush.mean()) / (brush.std() + 1e-6) * .12 + .5
        blot = fbm(4, 4, rng)
        h = .5 + (brush - .5) * .8
        amount = .7 if kind == "bronze" else .35
        return h, .5 + (blot - .5) * amount + (brush - .5) * .2, .55 + (blot - .5) * amount * .9 + (brush - .5) * .3, .7
    if kind == "cloth":
        weave = np.sin(TAU * u * 96) * np.sin(TAU * v * 96); nap = fbm(6, 4, rng)
        h = .5 + weave * .32 + (fbm(120, 1, rng) - .5) * .25
        return h, .5 + weave * .12 + (nap - .5) * .5, .4 + (nap - .5) * .25, 1.2
    if kind == "carpet":
        tuft = fbm(128, 2, rng); nap = fbm(5, 4, rng)
        h = .5 + (tuft - .5) * 1.0
        return h, .5 + (tuft - .5) * .5 + (nap - .5) * .55, .3 + (nap - .5) * .2, 1.6
    if kind == "earth":
        clump = fbm(6, 5, rng); stone = pits(90, .02, rng); grit = fbm(90, 2, rng)
        h = .45 + (clump - .5) * .7 + stone * .45 + (grit - .5) * .25
        return h, .5 + (clump - .5) * .95 + stone * .25 + (grit - .5) * .2, .3 + stone * .2, 1.9
    if kind == "grass":
        blade = fbm(160, 2, rng) * (.5 + .5 * np.sin(TAU * (u * 70 + fbm(8, 2, rng) * 3))); patch = fbm(5, 4, rng)
        h = .4 + blade * .6
        return h, .5 + (patch - .5) * .9 + (blade - .5) * .5, .28 + (patch - .5) * .1, 1.8
    if kind == "bark":
        ridge = ridged(4, 4, rng); warp = fbm(3, 2, rng)
        lines = .5 + .5 * np.sin(TAU * (u * 18 + warp * 1.6))
        h = .35 + lines * .4 + ridge * .25
        return h, .5 + (lines - .5) * .7 + (ridge - .5) * .4, .25 + (ridge - .5) * .1, 2.0
    if kind == "grain":
        # Straight-grained timber or veneer, grain along u (horizontal in the tile): fine fibre streaks of
        # irregular spacing, slowly wandering, with pore dashes; no growth-ring sine, so nothing reads as
        # stripes. The tone channel keeps the streaks weak against its soft clouds, because the shader also
        # reads it 7.3x enlarged as the large-scale variation.
        wander = (stretched(2, 3, rng) - .5) * .02 + (stretched(5, 7, rng) - .5) * .006
        y = v + wander
        fibre = .6 * stretched(3, 150, rng, y=y) + .4 * stretched(6, 410, rng, y=y)
        streak = stretched(2, 26, rng, y=y)
        pores = np.clip((stretched(90, 700, rng, y=y) - .72) * 4, 0, 1)
        cloud = fbm(3, 3, rng)
        h = .5 + (fibre - .5) * .35 - pores * .25
        tone = .5 + (cloud - .5) * .45 + (streak - .5) * .45 + (fibre - .5) * .35 - pores * .18
        return h, tone, .55 + (fibre - .5) * .2 - pores * .3, .6
    if kind == "dressed":
        # Hand-dressed soft limestone face (Kastel ashlar, IMG_2087 / IMG_2116): soft cloudy mottling, a fine
        # tooled grain, sparse small pores. Not the porous crater field of 'limestone'. No chisel-stroke term:
        # a regular sine of strokes read as corduroy hatching on the projected walls (review 2026-11-21);
        # the real tooling waits for the generated limestone-kastel picture.
        body = fbm(4, 5, rng); grain = fbm(48, 3, rng); tooth = fbm(96, 2, rng)
        pit = pits(70, .005, rng)
        h = .5 + (body - .5) * .3 + (grain - .5) * .18 + (tooth - .5) * .08 - pit * .45
        tone = .5 + (body - .5) * .75 + (grain - .5) * .12 - pit * .2
        return h, tone, .45 + (body - .5) * .15 - pit * .3, 1.0
    # paint: lacquered or matte coating with a faint orange peel
    peel = fbm(40, 2, rng); cloud = fbm(3, 3, rng)
    h = .5 + (peel - .5) * .5
    return h, .5 + (cloud - .5) * .35, .5 + (cloud - .5) * .35 + (peel - .5) * .15, .5


# New kinds go at the end: each kind draws from one random sequence, so the earlier packs stay identical.
KINDS = ["plaster", "stone", "limestone", "asphalt", "paver", "walnut", "steel", "bronze",
         "cloth", "carpet", "earth", "grass", "bark", "paint", "grain", "dressed"]


def generate():
    OUT.mkdir(parents=True, exist_ok=True)
    rng = np.random.default_rng(19211225)
    kept = []
    for kind in KINDS:
        h, tone, gloss, relief = finish(kind, rng)   # always drawn: the random sequence of later kinds stays the same
        if (OUT / f"{kind}-albedo.png").exists():
            # A colour picture is installed for this finish (Tools/Imaging/install_finish.py):
            # its pack was made from that picture and must not be replaced by the drawn one.
            kept.append(kind)
            continue
        gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * N / 64 * relief
        gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * N / 64 * relief
        length = np.sqrt(gx * gx + gy * gy + 1)
        nx, ny = -gx / length, -gy / length
        tone = .5 + (tone - tone.mean())
        gloss = .5 + (gloss - gloss.mean())
        rgba = np.stack((nx * .5 + .5, ny * .5 + .5, np.clip(tone, 0, 1), np.clip(gloss, 0, 1)), axis=2)
        Image.fromarray(np.uint8(np.round(np.clip(rgba, 0, 1) * 255)), "RGBA").save(OUT / f"{kind}-pack.png", optimize=True)
    print(f"Generated {len(KINDS) - len(kept)} finish packs in {OUT}" + (f"; kept the picture packs of {', '.join(kept)}" if kept else ""))


if __name__ == "__main__":
    generate()
