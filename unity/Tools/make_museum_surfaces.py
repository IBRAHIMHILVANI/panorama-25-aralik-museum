#!/usr/bin/env python3
"""Small tileable albedo multipliers and normal maps for the shared Unity finishes."""

from pathlib import Path
import json
import numpy as np
from PIL import Image


ART = Path(__file__).resolve().parents[1] / "Assets" / "Art"
N = 256
v, u = np.mgrid[0:N, 0:N] / N


def noise(frequency, rng):
    grid = rng.random((frequency, frequency))
    x, y = u * frequency, v * frequency
    i, j = x.astype(int), y.astype(int)
    px, py = x - i, y - j
    sx, sy = px * px * (3 - 2 * px), py * py * (3 - 2 * py)
    a = grid[j, i] * (1 - sx) + grid[j, (i + 1) % frequency] * sx
    b = grid[(j + 1) % frequency, i] * (1 - sx) + grid[(j + 1) % frequency, (i + 1) % frequency] * sx
    return a * (1 - sy) + b * sy


def surface(kind, rng):
    tau = 2 * np.pi
    coarse, fine, micro = (noise(f, rng) for f in (7, 22, 67))
    if kind == "walnut":
        phase = tau * (v * 14 + .20 * np.sin(tau * u) + .34 * coarse)
        return .46 + .18 * np.sin(phase) + .09 * np.sin(phase * 2) + .18 * fine + .08 * micro
    if kind == "cloth":
        return .45 + .10 * np.sin(tau * u * 56) * np.sin(tau * v * 59) + .18 * fine + .13 * micro
    if kind in {"steel", "bronze"}:
        brush = np.cos(tau * (v * 83 + .08 * np.sin(tau * u * 5)))
        return .46 + .10 * brush + .20 * coarse + .12 * fine
    if kind == "bark":
        ridges = np.sin(tau * (u * 21 + .25 * np.sin(tau * v) + .20 * coarse))
        return .40 + .14 * ridges + .20 * coarse + .15 * fine + .07 * micro
    if kind in {"stone", "limestone", "earth"}:
        return .35 + .25 * coarse + .19 * fine + .15 * micro
    return .48 + .13 * coarse + .11 * fine + .075 * micro


def generate():
    profiles = json.loads((ART / "MuseumVisualDirection.json").read_text())["surfaceProfiles"]
    output = ART / "SurfaceLibrary"
    output.mkdir(parents=True, exist_ok=True)
    rng = np.random.default_rng(252006)
    for row in profiles:
        kind = row["id"]
        height = surface(kind, rng)
        # The Lit detail map interprets .5 linear as neutral.
        linear = np.clip(.5 + (height - height.mean()) * 1.1, .10, .88)
        map_rgb = np.power(linear, 1.0 / 2.2)
        Image.fromarray(np.uint8(np.round(map_rgb * 255)), "L").convert("RGB").save(output / f"{kind}-detail.png", optimize=True)
        x = (np.roll(height, 1, 1) - np.roll(height, -1, 1)) * 2.3
        y = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) * 2.3
        L = np.sqrt(x * x + y * y + 1.0)
        channels = np.stack((x / L, y / L, 1 / L), axis=2)
        normal = np.uint8(np.round((channels * .5 + .5) * 255))
        Image.fromarray(normal, "RGB").save(output / f"{kind}-normal.png", optimize=True)
    print(f"Generated {len(profiles)} detail textures and normal maps in {output}.")


if __name__ == "__main__":
    generate()
