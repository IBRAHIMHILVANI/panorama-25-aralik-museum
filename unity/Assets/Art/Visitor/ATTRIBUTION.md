# Antep visitor

The contemporary visitor's jacket, bag, clothing finishes, footwear and hair
were designed for Antep’in Hafızası. The six guides share the visitor rig with
individual jacket colors and roles.

Underlying CC0 assets: MakeHuman hm08 body, default skeleton joint positions
and weights, by the MakeHuman team (makehumancommunity/makehuman), pinned at
commit [a8bc2d54ff0ac92e78ff71431b1023eda42bf482](https://github.com/makehumancommunity/makehuman/tree/a8bc2d54ff0ac92e78ff71431b1023eda42bf482).
The upstream CC0 1.0 text is included here as `LICENSE.ASSETS.md`.

| Generator filename | Upstream input |
|---|---|
| `base-pinned.obj` | `makehuman/data/3dobjs/base.obj` |
| `inspect-rig.json` | `makehuman/data/rigs/default.mhskel` |
| `body-rig-weights.json` | `makehuman/data/rigs/default_weights.mhw` |

The idle, walk, jog and gesture clips are retargeted from Quaternius’s
[Universal Animation Library](https://quaternius.com/packs/universalanimationlibrary.html),
licensed CC0. The supplied clips are `Idle_Loop`, `Walk_Loop`, `Jog_Fwd_Loop`
and `Idle_Talking_Loop`. The source GLB has SHA-256
`9caacb49bc1bf22457d9152288f2e5c37ff52e6546706bdf7755102108c55a53`.

`python3 unity/Tools/make_visitor.py INPUT_DIRECTORY --locomotion UAL1_RM.glb`
regenerates the binary with Python, NumPy and SciPy. The generated GLB includes
the clips, clothing meshes, skin and rig for import into Unity.
