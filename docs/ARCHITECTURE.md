# Technical Architecture — Modeling & Unity 6 URP Implementation

This document details **how the Panorama 25 Aralık Museum application (`v1.0.0`) was modeled in 3D and engineered in Unity 6 (URP 17)**, covering both the virtual museum tour (Mode A), the two-level historical story and puzzle game (Mode B), and the reconstructed Gaziantep urban approach.

---

## 1. Procedural 3D Modeling & Urban District Pipeline (Python / Blender)

Rather than authoring a monolithic mesh by hand, the entire museum and its exterior urban approach were reconstructed through a **modular, script-driven Python pipeline** grounded in **319 on-site reference photographs** and **OpenStreetMap urban footprint geometry**.

![Blender Modular Construction](figures/blender.jpg)

### 1.1 Architectural Decomposition (9 Sequential Modules + Urban Approach)

| Module | Scene ID | Spatial Scope | Builder Script |
| :--- | :--- | :--- | :--- |
| **District & Perimeter** | `Museum00`–`01` | 459 OSM urban building footprints, İstasyon intersection, Kale Surları citadel walls, Derekenarı stone road & perimeter hardscape | [`scripts/arrival_district.py`](../scripts/arrival_district.py), [`scripts/museum_perimeter.py`](../scripts/museum_perimeter.py) |
| **Part 00** | `Museum00` | 15 Temmuz Tram Station, PT8 tram car, card-reader gates & approach streets | [`scripts/build_part00.py`](../scripts/build_part00.py), [`tram_interior.py`](../scripts/tram_interior.py) |
| **Part 01** | `Museum01` | Entrance stairs, flag-lined portal canopy, courtyard plaza & foliage | [`scripts/build_part01.py`](../scripts/build_part01.py), [`museum_landscape.py`](../scripts/museum_landscape.py) |
| **Part 02** | `Museum02` | Circular Atrium upper balcony, timeline wall & Gaziantep floor map | [`scripts/build_part02.py`](../scripts/build_part02.py) |
| **Part 03** | `Museum03` | Historical Archive hall, relief map, document vitrines & period attire | [`scripts/build_part03.py`](../scripts/build_part03.py), [`part03_figure_sources.py`](../scripts/part03_figure_sources.py) |
| **Part 04** | `Museum04` | Kastel subterranean stone corridor, alcoves & portrait gallery | [`scripts/build_part04.py`](../scripts/build_part04.py) |
| **Part 05** | `Museum05` | Large-format historical oil painting gallery | [`scripts/build_part05.py`](../scripts/build_part05.py) |
| **Part 06** | `Museum06` | Three 3D historical dioramas (workshop, transport cart, field hospital) | [`scripts/build_part06.py`](../scripts/build_part06.py), [`museum_diorama_props.py`](../scripts/museum_diorama_props.py) |
| **Part 07** | `Museum07` | 122 m circular 360° Panorama Dome, elevated viewing ring & foreground props | [`scripts/build_part07.py`](../scripts/build_part07.py), [`panorama_reference_details.py`](../scripts/panorama_reference_details.py) |
| **Part 08** | `Museum08` | Sinevizyon cinema hall, tiered seating & projection screen | [`scripts/build_part08.py`](../scripts/build_part08.py) |

### 1.2 Shared Parametric Libraries & Geometry Validation
- **Shared Geometry & Material Modules**: [`museum_architecture.py`](../scripts/museum_architecture.py), [`museum_geometry.py`](../scripts/museum_geometry.py), [`museum_exhibits.py`](../scripts/museum_exhibits.py), and [`museum_identity.py`](../scripts/museum_identity.py) guarantee exact doorway alignment, shared floor datums, consistent metric proportions, and standardized naming conventions across all 9 parts.
- **Unified Assembly & Collision Layer**: [`combine_blender_parts.py`](../scripts/combine_blender_parts.py) and [`export_blender_parts.py`](../scripts/export_blender_parts.py) assemble all 9 modules (**3,227 visible meshes**) and export an explicit simplified physics layer (**1,559 collider surfaces**) alongside per-hall glTF/FBX modules.
- **OSM Urban Geometry & Perimeter Generation**: [`arrival_district.py`](../scripts/arrival_district.py) and [`museum_perimeter.py`](../scripts/museum_perimeter.py) use Shapely/NumPy to export verified JSON footprint and hardscape geometry (`ArrivalDistrict.json`, `ArrivalLetters.json`, `MuseumPerimeter.json`) consumed directly by `MuseumScenery.Arrival/District/Frontage/Perimeter.cs`.
- **Coordinate Conversion**: Right-handed Blender world coordinates $(x, y, z)$ map deterministically into Unity left-handed space via `(-x, z, -y)` across all meshes, cameras, and 9,415 route samples.

---

## 2. Unity 6 (URP 17) Software Architecture

The runtime comprises **100 C# scripts (`27,351` LOC)** under namespace `AntepMuseum` (plus **45 Editor scripts, `20,054` LOC**, in `AntepMuseum.Editor`), targeting **Unity 6000.3.28f1** and **URP 17.3.0** with **zero runtime LINQ** and **zero per-frame heap allocations** in hot update loops.

```mermaid
flowchart TB
    subgraph Persistent["Memory.unity (Persistent Host Scene)"]
        MG["MuseumGame + MuseumStory\nStreaming · Tour Dolly · Mode B Controller"]
        QP["Quest & Puzzles Layer\nQuest.Rules · 6 Puzzle Boards · Notebook"]
        VM["VisitorMotor · VisitorStride · Grounding\nCharacterController · Curb & Stair Physics"]
        VC["VisitorCamera\n1st/3rd Spring-Arm Occlusion"]
        UI["MuseumUI + MuseumKit\nProcedural uGUI · SDF Icons · Lip-Sync HUD"]
        AUD["SoundForge (DSP) + MuseumVoice\nWorker-Thread RBJ Biquads · Turkish Voice"]
        MQ["MuseumQuality\nMetal/Vulkan Auto-Tiering"]
    end

    subgraph Additive["Additive Hall Scenes (max 4 resident in RAM)"]
        H0["Museum00..01 (Exterior District)\nTramArrival · Intersection · EntranceStairs · Breeze"]
        H2["Museum02..08 (Interior Halls)\nMuseumLighting · GalleryAir · Keepers · Gates · FilmReel"]
    end

    MG --> QP
    MG --> VM
    MG --> VC
    MG --> UI
    VM -->|Footfall Event| AUD
    QP -->|Dialogue / Lip-Sync| AUD
    MG -->|LoadSceneAsync / UnloadSceneAsync| H0
    MG -->|LoadSceneAsync / UnloadSceneAsync| H2
    MQ -->|LampBudget · ShadowBudget · LOD · SSAO| H2
```

### 2.1 Additive Multi-Scene Streaming & Mobile Memory Budget
- **Persistent Host (`Memory.unity`)**: Holds the player rig, camera, UI canvas, route spline (`Route.json`, **9,415 samples**), story state, and audio/voice controllers.
- **O(1) Spatial Route Lookup**: On startup, route samples are indexed into a uniform `6 m × 6 m` spatial hash grid (`routeGrid`), allowing instant nearest-sample and room queries without scanning all 9,415 samples.
- **Doorway Hysteresis**: Crossing between rooms requires `RoomScans = 3` consecutive scans in the target hall (`votedRoom` / `roomVotes`) so standing on a threshold never flickers atmosphere, reflection probes, or acoustics.
- **Sliding-Window Streaming**: `MuseumGame.SetRoom()` preloads immediate neighbors along the `Course` topology (`{0, 1, 2, 8, 2, 3, 4, 5, 6, 7}`) and unloads the farthest inactive halls whenever `rooms.Count > 4`. During guided tour playback at `2×` or `3×` speed, look-ahead preloading scales proportionally (`GuideLookAhead * pace / GuidePace`).

### 2.2 Mode B Narrative, Six Puzzles & Interactive Finale
- **Pure State & Rule Layer (`Quest/`)**: `Quest.cs`, `Quest.Rules.cs`, `Quest.Gates.cs`, `Quest.Lives.cs`, and `Quest.Quiz.cs` keep game progression rules pure and unit-testable outside Unity scenes (verified headlessly by `QuestChecks.cs`).
- **World Bindings**: When any additive hall reloads, `MuseumGame` re-applies live quest state onto serialized `MuseumGate`, `MuseumKeeper`, `MuseumBox`, `MuseumPast`, and `MuseumSubject` components (`ApplyGates()`, `AnnounceHall()`).
- **Six Procedural Puzzle Boards (`Puzzles/`)**: `CityBoard`, `MapBoard`, `SealBoard`, `SupplyBoard`, `TelegramBoard`, and `WaterBoard` share procedural rendering primitives (`BoardArt`, `BoardGlyphs`, `BoardMotion`).
- **Cinema & Panorama Finale**: `FilmReel.cs` plays 7 synchronized historical video clips in the Sinevizyon hall (`Museum08`), while `MuseumFinale.cs` and `MuseumGaze.cs` orchestrate the culminating 360° Panorama Dome observation sequence (`Museum07`).
- **Edition Switching (`MuseumEdition.cs`)**: The same codebase compiles cleanly into either the full game or a standalone Tour-only build (`-define:ANTEP_TOUR` or `-antep-tour`).

### 2.3 Custom URP 17 HLSL Shader Suite (`11` Shaders, `1,581` LOC)
Every shader in [`unity/Assets/Shaders/`](../unity/Assets/Shaders/) declares a strict `CBUFFER_START(UnityPerMaterial)` block for **SRP Batcher** compatibility, supports GPU instancing (`#pragma multi_compile_instancing`), and implements `ShadowCaster`, `DepthOnly`, and `DepthNormals` passes where required:

1. **World/Object Triplanar PBR ([`Surface.shader`](../unity/Assets/Shaders/Environment/Surface.shader))**: Projects stone, plaster, timber, and metal in world meters (or object space via `_PROJECTION_OBJECT`) from packed RG-normal / B-tone / A-gloss maps, sharing `sampler_SurfacePack` with optional sRGB albedo to conserve mobile sampler slots.
2. **Procedural Cloudy Sky Dome ([`GaziantepSky.shader`](../unity/Assets/Shaders/Exterior/GaziantepSky.shader))**: Renders a warm Gaziantep sky gradient, directional Mie sun halo, and multi-octave animated cumulus/cirrus clouds fading cleanly into horizon haze with zero texture memory.
3. **SSAO-Enabled Urban Streetscape & Signals ([`District.shader`](../unity/Assets/Shaders/Scenery/District.shader), [`Signal.shader`](../unity/Assets/Shaders/Scenery/Signal.shader))**: Renders the 459 surrounding Gaziantep building facades and harmonized exterior paving with full `DepthOnly`/`DepthNormals` SSAO contact shading, micro-grain stone variation, and dynamic İstasyon intersection signal lenses.
3. **Analytical Wind Cloth ([`FlagCloth.shader`](../unity/Assets/Shaders/Exterior/FlagCloth.shader))**: Vertex-animated flags driven by global `_AntepBreeze` uniforms with partial-derivative normal recomputation for accurate dynamic sunlight highlights.
4. **Analytical SDF Contact Shadows ([`ContactShade.shader`](../unity/Assets/Shaders/Scenery/ContactShade.shader))**: Grounded occlusion under display cases and benches via multiplicative blending with zero shadow-map cost.
5. **Volumetric Atmosphere & Horizon ([`LightShaft.shader`](../unity/Assets/Shaders/Scenery/LightShaft.shader), [`DustMote.shader`](../unity/Assets/Shaders/Scenery/DustMote.shader), [`Skyline.shader`](../unity/Assets/Shaders/Scenery/Skyline.shader), [`CourtyardLeaves.shader`](../unity/Assets/Shaders/Exterior/CourtyardLeaves.shader), [`AmbientGlass.shader`](../unity/Assets/Shaders/Archive/AmbientGlass.shader))**: Procedural spotlight cones, textureless SDF dust motes, single-draw-call Gaziantep citadel skyline, swaying foliage, and Fresnel vitrine glass.

### 2.4 Procedural DSP Audio, Turkish Voice & Adaptive Mobile Performance
- **[`SoundForge.cs`](../unity/Assets/Scripts/Audio/SoundForge.cs) & [`SoundRecipes.cs`](../unity/Assets/Scripts/Audio/SoundRecipes.cs)**: Pure float-buffer DSP synthesis on a worker thread (`44.1 kHz`, deterministic xorshift `Rng`, transposed direct-form II RBJ Cookbook biquads) generating surface-aware footsteps (stone, carpet, tram, pavement), wind gusts, and UI feedback with zero WAV bloat.
- **[`MuseumVoice.cs`](../unity/Assets/Scripts/Audio/MuseumVoice.cs) & [`MuseumUI.Face.cs`](../unity/Assets/Scripts/UI/MuseumUI.Face.cs)**: Manifest-indexed Turkish voice playback synced to 8-phoneme (`X`, `A`–`G`) portrait mouth frames.
- **`MuseumQuality.cs` & `MuseumLighting.cs`**: Auto-detects Metal/Vulkan and device RAM (`Low`/`Medium`/`High`) to scale `renderScale`, MSAA, shadow cascades, Unity 6 `SkinnedMeshRenderer.meshLodSelectionBias`, SSAO, and zero-allocation 5 Hz lamp/shadow sorting.

### 2.5 Stride Grounding, Camera & Procedural uGUI
- **`VisitorStride.cs`, `VisitorGrounding.cs`, `EntranceStairs.cs`, `VisitorMotor.cs`**: Measures exact clip foot-contact velocity to prevent foot sliding, snaps shoe soles cleanly across exterior curbs and entrance staircases, and handles slope/jump physics through `CharacterController`.
- **`VisitorCamera.cs`**: Dual first-person and third-person spring-arm collision camera with exterior plaza framing and narrow-aisle cinema pullback.
- **Procedural uGUI & SDF Icons**: Entire responsive safe-area interface (`MuseumUI.*`, `MuseumKit`, `MuseumIcons`) is generated in code with analytical 2D SDF pictograms rasterized once into mipmapped sprites.

---

## 3. Automated Editor Pipeline & Headless QA Probes

Every hall scene (`Museum00`–`Museum08`), exterior district, and `Memory.unity` are assembled deterministically by [`CampaignScenes.cs`](../unity/Assets/Editor/CampaignScenes.cs), [`CampaignProps.cs`](../unity/Assets/Editor/CampaignProps.cs), [`LookRig.cs`](../unity/Assets/Editor/LookRig.cs), and `MuseumScenery.*.cs` — including double-sided stair-lining mesh colliders (`Lining()`).

Regressions are verified headlessly in batchmode:
- **`RouteProbe.cs` & `MoveProbe.cs`**: Capsule sweep across all 9,415 route samples, inverse gate-block verification, and curved stair climb checks.
- **`TourProbe.Walkways.cs`, `TourProbe.Footing.cs`, `TourProbe.Perimeter.cs`, `TourProbe.Approach.cs`**: Validates 44 exterior walkway routes, 0.25 m perimeter height grids, and 520 shoe-contact samples across sidewalks and entrance stairs.
- **`QuestChecks.cs`, `FaceProbe.cs`, `GazeProbe.cs`, `SealProbe.cs`**: Verifies all Mode B story rules, lip-sync portrait coverage, 360° panorama gaze targets, and wax seal visuals.
- **`HallLightProbe.cs` & `CampaignChecks.cs`**: Offscreen luminance histograms under mobile lamp budgets, floor raycast support (`>=92.5%`), all 27 exhibits, 8/8 panorama murals, 9/9 reflection probes, and voice manifests.
- **`typecheck.sh`**: Invokes Unity 6 Roslyn `csc` directly across Game, Editor, and Player assemblies (`0` errors verified).
