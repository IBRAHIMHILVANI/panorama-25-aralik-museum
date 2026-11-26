#!/usr/bin/env python3
"""Generate small original surface textures for the archive furniture."""

from pathlib import Path
import numpy as np
from PIL import Image


DESTINATION = Path(__file__).resolve().parents[1] / "Assets" / "Art" / "Archive"
N = 256
rng = np.random.default_rng(270125)
x, y = np.meshgrid(np.linspace(0, 2 * np.pi, N, endpoint=False),
                   np.linspace(0, 2 * np.pi, N, endpoint=False))


def save(name, luminance, tint):
    # These are tint multipliers; the base colours live in the Unity materials.
    pixels = np.clip(luminance[:, :, None] * np.asarray(tint)[None, None, :], 0, 255)
    image = Image.fromarray(pixels.astype(np.uint8), "RGB")
    image.save(DESTINATION / name, quality=92, subsampling=0, optimize=True)


DESTINATION.mkdir(parents=True, exist_ok=True)
fine = rng.normal(0, 1, (N, N))
phase = 14 * y + .47 * np.sin(2 * x + y) + .72 * np.sin(x - y / 1.0)
wood = (209 + 19 * np.sin(phase) + 8 * np.sin(2 * phase + x)
        + 6 * np.sin(54 * y + 1.7 * np.cos(3 * x)) + 3.3 * fine)
save("Walnut.jpg", wood, (1, .953, .885))
metal = (213 + 5 * np.sin(41 * y + .13 * np.cos(3 * x))
         + 4 * np.cos(77 * y) + 6 * np.sin(5 * y + 3 * x) + 2.6 * fine)
save("Metal.jpg", metal, (1, .988, .956))
flecks = rng.normal(0, 1, (N, N))
felt = 221 + 5.5 * np.sin(56 * y) * np.sin(57 * x) + 6.6 * flecks + 3 * np.sin(7 * y - 4 * x)
save("Felt.jpg", felt, (.975, 1, .959))
