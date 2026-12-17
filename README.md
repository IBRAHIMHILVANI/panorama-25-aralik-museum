# Panorama 25 Aralık Museum — 3D Virtual Museum & Historical Story Game

**Real-time 3D architectural reconstruction, interactive virtual museum tour (Mode A), and two-level historical story & puzzle game (Mode B: *Posta Halil'in Defteri*) for the Panorama 25 Aralık Museum in Gaziantep — built with Blender Python and Unity 6 (URP 17, 10 custom HLSL shaders, procedural DSP audio, Turkish voiceovers).**

[![Unity](https://img.shields.io/badge/Unity-6000.3.28f1%20(URP%2017)-black?logo=unity)](unity/)
[![Shaders](https://img.shields.io/badge/Custom%20Shaders-11%20HLSL%20URP-blue)](unity/Assets/Shaders/)
[![Codebase](https://img.shields.io/badge/C%23%20Scripts-145%20(47.4k%20LOC)-indigo)](unity/Assets/Scripts/)
[![Release](https://img.shields.io/badge/Release-v1.0.0-brightgreen)](https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum/releases/tag/v1.0.0)

---

## Real Museum vs. Unity 6 (URP) Real-Time Render

Side-by-side comparison of on-site reference photography (`a`, `c`) and our live Unity 6 URP application (`b`, `d`) across the circular Atrium mezzanine and historical floor map:

![Real Museum vs Unity 6 URP Comparison](docs/figures/compare.jpg)

---

## Nine-Hall Real-Time Environment & Gaziantep Urban Approach

All nine sequential spaces — from the 15 Temmuz tram stop, İstasyon intersection, Kale Surları horizon, and flag-lined entrance plaza through the Map Atrium, Archive Hall, Kastel stone tunnels, Painting Gallery, Diorama Hall, Cinema Hall, and the 122-meter 360° Panorama Dome — streamed additively at runtime:

![Nine Museum Halls in Unity 6 URP](docs/figures/unity-halls.jpg)

---

## Engineering Highlights

| Subsystem | Implementation | Key Files |
| :--- | :--- | :--- |
| **3D Reconstruction & Urban Approach** | 9 modular Blender Python builders (`part00`–`part08`, **3,227 meshes** + **1,559 colliders**) from 319 field photos, plus OSM-grounded Gaziantep arrival district (459 building footprints, İstasyon intersection, Kale Surları citadel walls, Derekenarı stone road, museum perimeter). | [`scripts/build_part00.py`](scripts/build_part00.py)–[`build_part08.py`](scripts/build_part08.py), [`arrival_district.py`](scripts/arrival_district.py), [`museum_perimeter.py`](scripts/museum_perimeter.py) |
| **Additive 9-Hall Scene Streaming** | Persistent host scene (`Memory.unity`) streams `Museum00`–`Museum08` additively using an O(1) spatial hash grid (`6m` buckets), 3-scan doorway hysteresis, speed-scaled look-ahead preloading, and a 4-hall active RAM cap — with **zero runtime LINQ**. | [`MuseumGame.cs`](unity/Assets/Scripts/Gameplay/MuseumGame.cs), [`MuseumGame.Exterior.cs`](unity/Assets/Scripts/Gameplay/MuseumGame.Exterior.cs) |
| **Mode B: Story, 6 Puzzles & Finale** | Complete two-level narrative (*Posta Halil'in Defteri*): quest state machine (`Quest.cs`), 13 voiced historical characters with lip-sync portrait frames, 6 interactive historical puzzle boards (`CityBoard`, `MapBoard`, `SealBoard`, `SupplyBoard`, `TelegramBoard`, `WaterBoard`), 7 Sinevizyon cinema clips, kandil life/star system, interactive notebook, and 360° panorama finale. | [`Gameplay/Quest/`](unity/Assets/Scripts/Gameplay/Quest/), [`Gameplay/Puzzles/`](unity/Assets/Scripts/Gameplay/Puzzles/), [`Gameplay/Story/`](unity/Assets/Scripts/Gameplay/Story/) |
| **11 Custom URP 17 HLSL Shaders** | **1,581 lines** of SRP-Batcher-safe HLSL (`CBUFFER_START(UnityPerMaterial)`, GPU instancing, `ShadowCaster`/`DepthOnly`/`DepthNormals`): triplanar PBR (`Surface`), procedural cloudy sky dome (`GaziantepSky`), analytical wind cloth (`FlagCloth`), SSAO-enabled urban district blocks (`District`), traffic signals (`Signal`), foliage, SDF contact shadows, volumetric light shafts, SDF dust motes, skyline haze, and vitrine glass. | [`unity/Assets/Shaders/`](unity/Assets/Shaders/) |
| **Procedural DSP Audio & Turkish Voice** | Worker-thread audio synthesis (`44.1 kHz`, RBJ Cookbook biquads) for surface-aware footsteps (stone, carpet, tram, pavement), wind gusts, and ambience, paired with manifest-driven Turkish voice playback (`MuseumVoice.cs`, `VoicePlayer.cs`). | [`unity/Assets/Scripts/Audio/`](unity/Assets/Scripts/Audio/) |
| **Stride Grounding, Camera & HUD** | Dual 1st/3rd-person spring-arm camera (`VisitorCamera`), staircase & curb grounding (`VisitorStride`, `VisitorGrounding`, `EntranceStairs`, `VisitorMotor`), fixed virtual joystick with auto-sprint latch (`ArchiveTouch`), and procedural uGUI + SDF-rasterized icons (`MuseumIcons`). | [`unity/Assets/Scripts/Core/`](unity/Assets/Scripts/Core/), [`unity/Assets/Scripts/UI/`](unity/Assets/Scripts/UI/) |
| **Adaptive Mobile Quality & QA Probes** | Hardware auto-tiering (`MuseumQuality`), zero-allocation 5 Hz lamp/shadow sorting (`MuseumLighting`), and 15+ headless batchmode QA probes (`RouteProbe`, `MoveProbe`, `HallLightProbe`, `TourProbe.*`, `QuestChecks`, `FaceProbe`, `GazeProbe`, `SealProbe`). | [`unity/Assets/Editor/`](unity/Assets/Editor/) |

---

## System Architecture

> Full technical write-up of **how we modeled and coded the application**: **[`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)**

```mermaid
flowchart LR
    subgraph P1["1. 3D Modeling & Urban District (Python / Blender)"]
        Photos["319 Field Photos\n+ OSM Urban Layout"] --> Builders["build_part00..08.py\n+ arrival_district.py\n+ museum_perimeter.py"]
        Builders --> Combine["3,227 Hall Meshes\n+ 459 Street Footprints\n+ 1,559 Colliders"]
    end

    subgraph P2["2. Unity 6 Editor Automation (45 C# Scripts)"]
        Export["Modular glTF / FBX\n+ 9,415-Sample Route"] --> Gen["CampaignScenes · LookRig\nMuseumScenery.* · CampaignProps"]
        Gen --> Probes["Headless QA Probes\nRoute · Move · Footing · Perimeter\nHallLight · QuestChecks"]
    end

    subgraph P3["3. Unity 6 URP Runtime (100 C# Scripts, 0 Runtime LINQ)"]
        Core["Memory.unity\nMuseumGame · MuseumStory · VisitorMotor"]
        Core -->|"Additive Streaming\n(max 4 halls in RAM)"| Halls["Museum00..08\n27 Exhibits · 13 Keepers · 6 Puzzles"]
        Core --> Shaders["10 Custom HLSL Shaders\nTriplanar · Cloth · District · Signal"]
        Core --> Audio["Procedural DSP Audio\n+ Turkish Voice & Lip-Sync"]
        Core --> HUD["Procedural uGUI HUD\nStory · Notebook · 1x/2x/3x Tour"]
    end

    Combine --> Export
    Gen --> Core
```

---

## Custom URP 17 Shaders (`unity/Assets/Shaders/`)

All 11 shaders are SRP-Batcher compatible and written in HLSL for Unity 6 URP (`17.3.0`):

| Shader | File | Technique |
| :--- | :--- | :--- |
| **`Antep Museum/Surface`** | [`Environment/Surface.shader`](unity/Assets/Shaders/Environment/Surface.shader) | World/object triplanar PBR from packed RG-normal / B-tone / A-gloss textures + yaw-rotated sRGB albedo; shares one sampler slot for GLES/Vulkan efficiency. |
| **`Antep Museum/Exterior/Gaziantep Sky`** | [`Exterior/GaziantepSky.shader`](unity/Assets/Shaders/Exterior/GaziantepSky.shader) | Procedural Rayleigh/Mie sky dome with sun halo and multi-octave animated cumulus/cirrus clouds. |
| **`Antep Museum/Scenery/District`** | [`Scenery/District.shader`](unity/Assets/Shaders/Scenery/District.shader) | Exterior urban streetscape & paving with full `DepthOnly`/`DepthNormals` passes for URP SSAO, micro-grain masonry shading, and horizon haze. |
| **`Antep Museum/Scenery/Signal`** | [`Scenery/Signal.shader`](unity/Assets/Shaders/Scenery/Signal.shader) | Emissive pedestrian and vehicular traffic signal lens shader driven dynamically by `Intersection.cs`. |
| **`Antep Museum/Flag Cloth`** | [`Exterior/FlagCloth.shader`](unity/Assets/Shaders/Exterior/FlagCloth.shader) | Vertex-animated courtyard flags synced with global `_AntepBreeze` uniforms; recomputes lit cloth normals analytically from partial derivatives. |
| **`Antep Museum/Courtyard Leaves`** | [`Exterior/CourtyardLeaves.shader`](unity/Assets/Shaders/Exterior/CourtyardLeaves.shader) | Alpha-cutout foliage swaying with the shared courtyard gust model, including `DepthOnly` and `ShadowCaster` passes. |
| **`Antep Museum/Scenery/Contact Shade`** | [`Scenery/ContactShade.shader`](unity/Assets/Shaders/Scenery/ContactShade.shader) | Analytical SDF rounded-box contact occlusion under museum vitrines and benches via multiplicative blending (zero shadow-map cost). |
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
| **Phase 2** | **Game Concept & System Design** | Completed | Designed *25 Aralık: Antep'in Hafızası* covering **Mode A: Virtual Museum Tour** and **Mode B: Two-Level Historical Story Game** — [`docs/25_Aralik_Antepin_Hafizasi_Oyun_Konsepti_TR.pdf`](docs/25_Aralik_Antepin_Hafizasi_Oyun_Konsepti_TR.pdf). |
| **Phase 3** | **Unity 6 (URP) Virtual Museum Tour (Mode A)** | Completed | Full 9-hall additive streaming runtime, custom HLSL shaders, procedural DSP audio engine, dual 1st/3rd-person camera, 27 exhibit cards, and multi-speed guided tour. |
| **Phase 4** | **Two-Level Story, 6 Puzzles & Voice (Mode B)** | Completed | Complete *Posta Halil'in Defteri* narrative: 13 voiced characters with lip-sync, 6 interactive historical puzzles, 7 Sinevizyon cinema clips, interactive gates, notebook, and panorama finale. |
| **Phase 5** | **Urban Approach, Perimeter & Grounding Polish** | Completed | OSM-grounded Gaziantep arrival district (459 footprints), İstasyon traffic signals, Kale Surları horizon walls, Derekenarı perimeter hardscape, shoe/staircase grounding (`VisitorStride`), and full automated footing/walkway verification. |

---

## Quick Start (Open & Play in Unity 6)

Source code, shaders, scenes, materials, and project settings live directly in Git, while heavy binary asset packs (baked hall meshes, PBR finishes, exterior district geometry, voiceovers, cinema clips, and builds) are distributed via **GitHub Releases** (zero Git LFS quota limits).

```bash
# 1. Clone the repository
git clone https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum.git
cd panorama-25-aralik-museum

# 2. Download and unpack the Unity binary asset packs (base v0.2.0 + final v1.0.0)
bash unity/Tools/fetch_assets.sh
```

3. Open the `unity/` folder in **Unity 6000.3.28f1 (URP)**.
4. Open `Assets/Scenes/Campaign/Memory.unity` (or choose **Gaziantep → Showcase → Oyunu oynat (Play)**) and press **Play**.
5. To inspect all 9 halls simultaneously in the Editor Scene view, choose **Gaziantep → Showcase → Müzenin tamamını aç (9 salon)**.

See [`unity/README.md`](unity/README.md) for controls, build commands, headless QA probe execution, and shader/scene generation workflows.

---

## Releases & Downloadable Deliverables

| Release | Contents | Link |
| :--- | :--- | :--- |
| **`v1.0.0`** *(Latest)* | Final full-game deliverable (Mode A Tour + Mode B Story/Puzzles + Exterior District & Perimeter): `Unity_AssetPack_Exterior_and_Story_v1.0.0.zip`, playable **macOS** (`Antep_Museum_Final_macOS.zip`) & signed **Android ARM64 Vulkan APK** (`Antep_Museum_Final_Android.apk`), and full **Tram-to-Museum Walkthrough Video** (`Tram_to_Museum_Walkthrough_720p.mp4`). | [Release `v1.0.0`](https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum/releases/tag/v1.0.0) |
| **`v0.2.0`** | Base Unity 6 Binary Asset Packs (baked hall meshes, PBR surfaces, exhibits, animated characters), Blender 9-hall source package (`Blender_Gaziantep_Muze.zip`), Editor tour video, and Tour-only builds. | [Release `v0.2.0`](https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum/releases/tag/v0.2.0) |
| **`v0.1.0`** | Initial modular 3D FBX hall exports (`part00`–`part08`) and unified physics collision mesh (`Gaziantep_Museum_Combined_Colliders.fbx`). | [Release `v0.1.0`](https://github.com/IBRAHIMHILVANI/panorama-25-aralik-museum/releases/tag/v0.1.0) |

---

## Repository Layout

```text
├── unity/                          # Unity 6000.3.28f1 (URP 17) application
│   ├── Assets/
│   │   ├── Scripts/                # 100 Runtime C# scripts (27,351 LOC, zero runtime LINQ)
│   │   │   ├── Core/               # Camera, motor, gait, stride/grounding, stairs, lighting, quality
│   │   │   ├── Audio/              # Procedural DSP synth (RBJ biquads), Turkish voice & lip-sync, music
│   │   │   ├── Flythrough/         # Tram arrival, Istasyon intersection signals, station access, breeze
│   │   │   ├── Scenery/            # Gallery air, cinema screen, film reel, ambient strollers
│   │   │   ├── Gameplay/           # MuseumGame streaming, Mode B Story, Quest/, Puzzles/, Notebook
│   │   │   └── UI/                 # Procedural uGUI kit, SDF icon rasterizer, story/quest/photo HUD
│   │   ├── Shaders/                # 11 custom URP 17 HLSL shaders (1,581 LOC)
│   │   ├── Editor/                 # 45 Editor scripts (20,054 LOC): builders, LookRig, QA probes
│   │   ├── Scenes/                 # Persistent Memory.unity + additive Museum00..Museum08.unity
│   │   └── CampaignStage/          # Materials, reflection probes, story props, exterior materials
│   ├── ProjectSettings/ & Packages/
│   ├── Tools/                      # fetch_assets.sh, typecheck.sh, unity_batch.sh, build_campaign.sh
│   └── README.md                   # Unity engineering & build guide
├── scripts/                        # 50 Python builders (part00–08, arrival_district, museum_perimeter)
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
