# Panorama 25 Aralık Museum — 3D Virtual Museum & Interactive Application

**Real-time 3D architectural reconstruction and mobile/desktop interactive virtual museum for the Panorama 25 Aralık Museum (Gaziantep), built with Blender Python (procedural modeling) and Unity 6 (URP 17, custom HLSL shaders, procedural DSP audio).**

[![Unity](https://img.shields.io/badge/Unity-6000.3.28f1%20(URP%2017)-black?logo=unity)](unity/)
[![Shaders](https://img.shields.io/badge/Custom%20Shaders-8%20HLSL%20URP-blue)](unity/Assets/Shaders/)
[![Blender](https://img.shields.io/badge/3D%20Pipeline-Blender%20Python%20(9%20Halls)-orange)](scripts/)
[![Platforms](https://img.shields.io/badge/Targets-iOS%20%7C%20Android%20%7C%20macOS-green)](https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum/releases)

---

## Real Museum vs. Unity 6 (URP) Real-Time Render

Side-by-side comparison of on-site reference photography (`a`, `c`) and our live Unity 6 URP application (`b`, `d`) across the circular Atrium mezzanine and historical floor map:

![Real Museum vs Unity 6 URP Comparison](docs/figures/compare.jpg)

---

## Nine-Hall Real-Time Environment (Unity 6 URP)

All nine sequential spaces — from the exterior Gaziantep 15 Temmuz tram stop and flag-lined entrance plaza through the Map Atrium, Archive Hall, Kastel stone tunnels, Painting Gallery, Diorama Hall, Cinema Hall, and the 122-meter 360° Panorama Dome — streamed additively at runtime:

![Nine Museum Halls in Unity 6 URP](docs/figures/unity-halls.jpg)

---

## Engineering Highlights

| Subsystem | Implementation | Key Files |
| :--- | :--- | :--- |
| **3D Procedural Reconstruction** | 9 modular Blender Python builders (`part00`–`part08`) from **319 field photos** -> **3,227 meshes** + unified **1,559-surface physics collision layer**, validated by automated raycast clearance scripts. | [`scripts/build_part00.py`](scripts/build_part00.py)–[`build_part08.py`](scripts/build_part08.py), [`combine_blender_parts.py`](scripts/combine_blender_parts.py) |
| **Additive 9-Hall Scene Streaming** | Persistent core scene (`Memory.unity`) streams `Museum00`–`Museum08` additively using an O(1) spatial hash grid (`6m` buckets), 3-scan doorway hysteresis, speed-scaled look-ahead preloading, and a 4-hall active memory cap. | [`MuseumGame.cs`](unity/Assets/Scripts/Gameplay/MuseumGame.cs) |
| **8 Custom URP 17 HLSL Shaders** | **1,084 lines** of SRP-Batcher-safe HLSL (`CBUFFER_START(UnityPerMaterial)`, GPU instancing, `ShadowCaster`/`DepthOnly`): triplanar PBR with shared mobile samplers, analytical cloth wind with partial-derivative normals, SDF contact shadows, volumetric light shafts, textureless SDF dust motes, and single-draw-call skyline haze. | [`unity/Assets/Shaders/`](unity/Assets/Shaders/) |
| **Procedural DSP Audio Engine** | Worker-thread audio synthesis (`44.1 kHz`) using deterministic xorshift PRNG and transposed direct-form II **RBJ Cookbook biquad filters** (LP/HP/BP) for material-aware footsteps (stone, carpet, tram, pavement), wind gusts, ambient acoustics, and UI cues. | [`SoundForge.cs`](unity/Assets/Scripts/Audio/SoundForge.cs), [`SoundRecipes.cs`](unity/Assets/Scripts/Audio/SoundRecipes.cs), [`SoundRig.cs`](unity/Assets/Scripts/Audio/SoundRig.cs) |
| **Dual-View Locomotion & Mobile HUD** | Smooth 1st/3rd-person spring-arm collision-aware camera (`VisitorCamera.cs`), slope/stair `CharacterController` motor (`VisitorMotor.cs`), procedural gait blending (`VisitorWalk.cs`), fixed virtual joystick with slide-to-sprint lock (`ArchiveTouch.cs`), and SDF-rasterized UI icons (`MuseumIcons.cs`). | [`unity/Assets/Scripts/Core/`](unity/Assets/Scripts/Core/), [`unity/Assets/Scripts/UI/`](unity/Assets/Scripts/UI/) |
| **Adaptive Mobile Quality & Lighting** | Auto-detects Metal/Vulkan and device RAM (`MuseumQuality.cs`) to scale `renderScale`, MSAA, shadow cascades, Unity 6 Mesh LOD bias, SSAO, and dynamic 5 Hz lamp/shadow budgeting (`MuseumLighting.cs`, zero per-frame allocations). | [`MuseumQuality.cs`](unity/Assets/Scripts/Core/MuseumQuality.cs), [`MuseumLighting.cs`](unity/Assets/Scripts/Core/MuseumLighting.cs) |
| **Automated Editor Pipeline & QA Probes** | Programmatic scene assembly, double-sided stair-lining collider generation, reflection probe baking, and headless verification suites (`RouteProbe`, `MoveProbe`, `HallLightProbe`, `TourProbe`, `FlagProbe`, `CampaignChecks`, `MuseumWalkTest`). | [`unity/Assets/Editor/`](unity/Assets/Editor/) |

---

## System Architecture

> Full technical write-up of **how we modelled and coded the application**: **[`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)**

```mermaid
flowchart LR
    subgraph P1["1. 3D Modeling Pipeline (Blender Python)"]
        Photos["319 Field Photos\n+ EXIF / OCR"] --> Builders["build_part00..08.py\n3,227 Meshes"]
        Builders --> Combine["combine_blender_parts.py\n+ 1,559 Colliders"]
        Combine --> QA["Raycast Navigation &\nClearance Verifiers"]
    end

    subgraph P2["2. Unity 6 Editor Pipeline (C#)"]
        Export["Modular glTF / FBX\n+ 9,415-Sample Route"] --> Gen["CampaignScenes.cs\nLookRig.cs · MuseumScenery.cs"]
        Gen --> Probes["Headless QA Probes\nRouteProbe · MoveProbe · HallLightProbe"]
    end

    subgraph P3["3. Unity 6 URP Mobile / Desktop Runtime"]
        Core["Memory.unity\nMuseumGame · VisitorMotor · VisitorCamera"]
        Core -->|"Additive Streaming\n(max 4 halls in RAM)"| Halls["Museum00 .. Museum08\n27 Exhibit Cards · Ambient Strollers"]
        Core --> Shaders["8 Custom HLSL Shaders\nTriplanar PBR · Wind Cloth · SDF Shadows"]
        Core --> Audio["Procedural DSP Audio\nRBJ Biquads · Worker Thread"]
        Core --> HUD["Procedural uGUI HUD\nFixed Stick · 1x/2x/3x Guided Tour"]
    end

    QA --> Export
    Gen --> Core
```

---

## Custom URP 17 Shaders (`unity/Assets/Shaders/`)

All custom shaders are SRP-Batcher compatible and written directly in HLSL for Unity 6 URP (`17.3.0`):

| Shader | File | Technique |
| :--- | :--- | :--- |
| **`Antep Museum/Surface`** | [`Environment/Surface.shader`](unity/Assets/Shaders/Environment/Surface.shader) | World-space & object-space triplanar PBR from packed RG-normal / B-tone / A-gloss textures + yaw-rotated optional sRGB albedo; shares one sampler slot for GLES/Vulkan efficiency. |
| **`Antep Museum/Flag Cloth`** | [`Exterior/FlagCloth.shader`](unity/Assets/Shaders/Exterior/FlagCloth.shader) | Vertex-animated courtyard flags synced with global `_AntepBreeze` uniforms; recomputes lit cloth normals analytically from surface slope partial derivatives. |
| **`Antep Museum/Courtyard Leaves`** | [`Exterior/CourtyardLeaves.shader`](unity/Assets/Shaders/Exterior/CourtyardLeaves.shader) | Alpha-cutout foliage swaying with the shared courtyard gust model, including `DepthOnly` and `ShadowCaster` passes. |
| **`Antep Museum/Scenery/Contact Shade`** | [`Scenery/ContactShade.shader`](unity/Assets/Shaders/Scenery/ContactShade.shader) | Analytical SDF rounded-box contact darkening under museum vitrines and benches via multiplicative blending (zero shadow-map overhead). |
| **`Antep Museum/Scenery/Light Shaft`** | [`Scenery/LightShaft.shader`](unity/Assets/Shaders/Scenery/LightShaft.shader) | Additive volumetric gallery spotlight cones with Fresnel silhouette roll-off, scene depth soft-fade, and camera near-fade. |
| **`Antep Museum/Scenery/Dust Mote`** | [`Scenery/DustMote.shader`](unity/Assets/Shaders/Scenery/DustMote.shader) | Textureless procedural SDF glowing particle discs with depth and near-camera fading. |
| **`Antep Museum/Scenery/Skyline`** | [`Scenery/Skyline.shader`](unity/Assets/Shaders/Scenery/Skyline.shader) | Single-draw-call distant Gaziantep skyline and citadel silhouette with far-plane sight-line clamping and altitude haze. |
| **`Antep Museum/Archive Glass`** | [`Archive/AmbientGlass.shader`](unity/Assets/Shaders/Archive/AmbientGlass.shader) | Fresnel grazing-angle reflection shader for display cabinets and archival vitrines. |

---

## Gameplay Views & Controls

### Third-Person Exploration (Tram Platform & 360° Panorama Ring)
![Third Person Exploration](docs/figures/visitor.jpg)

### Free-Roam & Multi-Speed Guided Tour HUD (`1× / 2× / 3×` + Instant Hand-Over)
![Tour HUD and Guided Bar](docs/figures/hud.jpg)

---

## Project Milestones

| Phase | Milestone | Status | Summary |
| :--- | :--- | :--- | :--- |
| **Phase 1** | **3D Blender Museum Reconstruction** | Completed | Modeled all 9 halls (`part00`–`part08`, 3,227 meshes) + unified physics colliders (`1,559` surfaces) procedurally in Blender Python from 319 field photos. |
| **Phase 2** | **Game Concept & System Design** | Completed | Designed *25 Aralık: Antep'in Hafızası* covering **Mode A: 3D Virtual Museum Tour** and **Mode B: Two-Level Historical Story Game** — [`docs/25_Aralik_Antepin_Hafizasi_Oyun_Konsepti_TR.pdf`](docs/25_Aralik_Antepin_Hafizasi_Oyun_Konsepti_TR.pdf). |
| **Phase 3** | **Unity 6 (URP) Virtual Museum Tour (Mode A)** | Completed | Full 9-hall additive streaming runtime, 8 custom HLSL shaders, procedural DSP audio engine, dual 1st/3rd-person camera, mobile/desktop HUD, 27 exhibit cards, automated QA probes, and cross-platform builds (macOS / Android / iOS). |
| **Phase 4** | **Two-Level Story & Historical Puzzles (Mode B)** | In Development | Interactive historical narrative modules and puzzle gameplay layers targeting final graduation defense. |

---

## Quick Start (Open & Play in Unity 6)

Because large binary mesh/texture packs exceed Git's standard per-file limit, source code, shaders, scenes, materials, and settings live directly in Git (`~57 MB`), while baked mesh & texture packs are distributed via **GitHub Releases** (no Git LFS bandwidth limits).

```bash
# 1. Clone the repository
git clone https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum.git
cd panorama-25-aralik-museum

# 2. Download and unpack the Unity binary asset packs (meshes, PBR finishes, exhibits, characters)
bash unity/Tools/fetch_assets.sh
```

3. Open the `unity/` folder in **Unity 6000.3.28f1 (URP)**.
4. Open `Assets/Scenes/Campaign/Memory.unity` (or choose **Gaziantep → Showcase → Oyunu oynat (Play)**) and press **Play**.
5. To inspect all 9 halls simultaneously in the Editor Scene view, choose **Gaziantep → Showcase → Müzenin tamamını aç (9 salon)**.

See [`unity/README.md`](unity/README.md) for detailed build commands, headless QA probe execution, and shader/scene generation workflows.

---

## Releases & Downloadable Deliverables

| Release | Contents | Link |
| :--- | :--- | :--- |
| **`v0.2.0`** *(Latest)* | Unity 6 Binary Asset Packs (drop-in for `unity/`), complete Blender 9-hall source package (`Blender_Gaziantep_Muze.zip`), Unity Editor 9-hall tour video (`Unity_Editor_Museum_Tour.mp4`), and playable Tour builds (macOS & Android). | [Release `v0.2.0`](https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum/releases/tag/v0.2.0) |
| **`v0.1.0`** | Initial modular 3D FBX hall exports (`part00`–`part08`) and unified physics collision mesh (`Gaziantep_Museum_Combined_Colliders.fbx`). | [Release `v0.1.0`](https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum/releases/tag/v0.1.0) |

---

## Repository Layout

```text
├── unity/                          # Unity 6000.3.28f1 (URP 17) application
│   ├── Assets/
│   │   ├── Scripts/
│   │   │   ├── Core/               # Camera, motor, gait, grounding, lighting, quality, touch
│   │   │   ├── Audio/              # Procedural DSP synth (RBJ biquads), acoustics, music, haptics
│   │   │   ├── Flythrough/         # Animated tram arrival & shared courtyard wind driver
│   │   │   ├── Scenery/            # Volumetric gallery air, cinema screen, ambient strollers
│   │   │   ├── Gameplay/           # MuseumGame additive streaming loop, tour menus, walk test
│   │   │   └── UI/                 # Procedural uGUI kit, SDF icon rasterizer, panels, tour HUD
│   │   ├── Shaders/                # 8 custom URP 17 HLSL shaders (1,084 LOC)
│   │   ├── Editor/                 # Scene builders, LookRig, MotionForge, headless QA probes
│   │   ├── Scenes/                 # Persistent Memory.unity + additive Museum00..Museum08.unity
│   │   └── CampaignStage/          # Materials, reflection probes, route JSON (9,415 samples)
│   ├── ProjectSettings/ & Packages/
│   ├── Tools/                      # fetch_assets.sh, typecheck.sh, asset prep scripts
│   └── README.md                   # Unity engineering & build guide
├── scripts/                        # Blender Python 3D builders (part00–08) & raycast verifiers
├── docs/
│   ├── ARCHITECTURE.md             # Deep dive: 3D modeling & Unity 6 engineering architecture
│   ├── figures/                    # Real vs. Unity renders, 9-hall overview, HUD & Blender views
│   └── 25_Aralik_Antepin_Hafizasi_Oyun_Konsepti_TR.pdf
├── reconstruction/                 # Geometry metadata, hall inventories & layout specs
└── review/qa/                      # Whole-cycle QA reports and tour path validation metadata
```

---

## Team Members

- **Ibrahim Hilvani** — [@IBRAHIMHILVANI](https://github.com/IBRAHIMHILVANI)
- **Nourullah Almohamad** — [@faa1n](https://github.com/faa1n)
- **Muhammed Alfath Bnshe** — [@MUHAMMEDALFATH](https://github.com/MUHAMMEDALFATH)
