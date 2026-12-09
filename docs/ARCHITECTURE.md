# Technical Architecture — Modeling & Unity 6 URP Implementation

This document details **how the Panorama 25 Aralık Museum application was modeled in 3D and engineered in Unity 6 (URP 17)**.

---

## 1. Procedural 3D Modeling Pipeline (Blender Python)

Rather than authoring a monolithic, unmaintainable mesh by hand, the entire museum and its exterior urban approach were reconstructed through a **modular, script-driven Blender Python (`bpy`) pipeline** grounded in **319 on-site reference photographs**.

![Blender Modular Construction](figures/blender.jpg)

### 1.1 Architectural Decomposition (9 Sequential Modules)

| Module | Scene ID | Spatial Scope | Builder Script |
| :--- | :--- | :--- | :--- |
| **Part 00** | `Museum00` | 15 Temmuz Tram Station, PT8 tram car, streets & surrounding city blocks | [`scripts/build_part00.py`](../scripts/build_part00.py), [`tram_interior.py`](../scripts/tram_interior.py) |
| **Part 01** | `Museum01` | Entrance stairs, flag-lined portal canopy, courtyard plaza & foliage | [`scripts/build_part01.py`](../scripts/build_part01.py), [`museum_landscape.py`](../scripts/museum_landscape.py) |
| **Part 02** | `Museum02` | Circular Atrium upper balcony, timeline wall & Gaziantep floor map | [`scripts/build_part02.py`](../scripts/build_part02.py) |
| **Part 03** | `Museum03` | Historical Archive hall, relief map, document vitrines & period attire | [`scripts/build_part03.py`](../scripts/build_part03.py), [`part03_figure_sources.py`](../scripts/part03_figure_sources.py) |
| **Part 04** | `Museum04` | Kastel subterranean stone corridor, alcoves & portrait gallery | [`scripts/build_part04.py`](../scripts/build_part04.py) |
| **Part 05** | `Museum05` | Large-format historical oil painting gallery | [`scripts/build_part05.py`](../scripts/build_part05.py) |
| **Part 06** | `Museum06` | Three 3D historical dioramas (workshop, transport cart, field hospital) | [`scripts/build_part06.py`](../scripts/build_part06.py), [`museum_diorama_props.py`](../scripts/museum_diorama_props.py) |
| **Part 07** | `Museum07` | 122 m circular 360° Panorama Dome, elevated viewing ring & foreground props | [`scripts/build_part07.py`](../scripts/build_part07.py), [`panorama_reference_details.py`](../scripts/panorama_reference_details.py) |
| **Part 08** | `Museum08` | Sinevizyon cinema hall, tiered seating & projection screen | [`scripts/build_part08.py`](../scripts/build_part08.py) |

### 1.2 Shared Parametric Libraries & Geometry Validation
- **Shared Geometry & Material Modules**: [`museum_architecture.py`](../scripts/museum_architecture.py), [`museum_geometry.py`](../scripts/museum_geometry.py), [`museum_exhibits.py`](../scripts/museum_exhibits.py), and [`museum_identity.py`](../scripts/museum_identity.py) guarantee exact doorway alignment, shared floor datums, consistent metric proportions, and standardized naming conventions (`Colliders`, exhibit planes, light fixtures) across all 9 parts.
- **Unified Assembly & Collision Layer**: [`combine_blender_parts.py`](../scripts/combine_blender_parts.py) and [`export_blender_parts.py`](../scripts/export_blender_parts.py) assemble all 9 modules into `Gaziantep_Museum_Combined.blend` (**3,227 meshes**) and export an explicit simplified physics layer (**1,559 collider surfaces**) alongside per-hall glTF/FBX modules for Unity.
- **Automated Spatial Verification**: Before importing into Unity, per-hall Node.js and Python verifiers (`verify_part00_navigation.mjs`–`verify_part08_navigation.mjs`, `verify_combined_colliders.py`, `verify_panorama_enclosure_rays.mjs`) raycast every corridor, doorway, and stair flight to ensure continuous walkability and zero light leaks in the Panorama Dome.
- **Coordinate Conversion**: Right-handed Blender world coordinates $(x, y, z)$ map deterministically into Unity left-handed coordinates via `MuseumRoute.Convert(p) => new Vector3(-p[0], p[2], -p[1])`.

---

## 2. Unity 6 (URP 17) Software Architecture

The runtime is structured under a single clean namespace (`AntepMuseum`, with editor automation isolated in `AntepMuseum.Editor`), targeting **Unity 6000.3.28f1** and **URP 17.3.0** with **zero runtime LINQ** and **zero per-frame heap allocations** in hot update loops.

```mermaid
flowchart TB
    subgraph Persistent["Memory.unity (Persistent Core Scene)"]
        MG["MuseumGame\nSession · Streaming · Tour Dolly"]
        VM["VisitorMotor\nCharacterController · Slope/Jump"]
        VC["VisitorCamera\n1st/3rd Spring-Arm Occlusion"]
        VW["VisitorWalk & Grounding\nGait Blend · Footfall Events"]
        UI["MuseumUI + MuseumKit\nProcedural uGUI · SDF Icons"]
        AUD["SoundForge / SoundRig / MuseumSound\nWorker-Thread DSP · RBJ Biquads"]
        MQ["MuseumQuality\nMetal/Vulkan Auto-Tiering"]
    end

    subgraph Additive["Additive Hall Scenes (max 4 resident in RAM)"]
        H0["Museum00..01 (Exterior)\nTramArrival · CourtyardBreeze"]
        H2["Museum02..08 (Interior Halls)\nMuseumLighting · GalleryAir · MuseumStroller · MuseumSite"]
    end

    MG --> VM
    MG --> VC
    MG --> UI
    VM --> VW
    VW -->|Footfall Event| AUD
    MG -->|LoadSceneAsync / UnloadSceneAsync| H0
    MG -->|LoadSceneAsync / UnloadSceneAsync| H2
    MQ -->|LampBudget · ShadowBudget · LOD · SSAO| H2
```

### 2.1 Additive Multi-Scene Streaming & Mobile Memory Budget
Mobile devices cannot comfortably keep all nine architectural halls and their high-resolution exhibit textures resident simultaneously.
- **Persistent Host (`Memory.unity`)**: Holds the player rig, camera, UI canvas, route spline (`Route.json`, **9,415 samples**), and audio controller.
- **O(1) Spatial Route Lookup**: On startup, route samples are indexed into a uniform `6 m × 6 m` spatial hash grid (`routeGrid`), allowing instant nearest-sample and room queries without scanning all 9,415 samples.
- **Doorway Hysteresis**: Crossing between rooms requires `RoomScans = 3` consecutive scans in the target hall (`votedRoom` / `roomVotes`) so standing on a threshold never flickers atmosphere, reflection probes, or room acoustics.
- **Sliding-Window Streaming**: `MuseumGame.SetRoom()` preloads immediate neighbors along the `Course` topology (`{0, 1, 2, 8, 2, 3, 4, 5, 6, 7}`) and unloads the farthest inactive halls whenever `rooms.Count > 4`. During guided tour playback at `2×` or `3×` speed, look-ahead preloading scales proportionally (`GuideLookAhead * pace / GuidePace`) so halls finish loading before arrival.

### 2.2 Custom URP 17 HLSL Shader Suite (`1,084` LOC)
Every shader in [`unity/Assets/Shaders/`](../unity/Assets/Shaders/) declares a strict `CBUFFER_START(UnityPerMaterial)` block for **SRP Batcher** compatibility, supports GPU instancing (`#pragma multi_compile_instancing`), and implements proper `ShadowCaster` and `DepthOnly` passes where required:

1. **World/Object Triplanar PBR ([`Surface.shader`](../unity/Assets/Shaders/Environment/Surface.shader))**: Architectural reconstruction meshes carry non-uniform or untextured UVs. `Surface.shader` projects stone, plaster, timber, and metal cleanly in world meters (or object space via `_PROJECTION_OBJECT` for moving geometry) from a single packed texture (`RG = tangent normal XY`, `B = tone variation`, `A = gloss variation`). When `_SURFACE_ALBEDO` is enabled, an optional sRGB albedo map shares `sampler_SurfacePack` — saving a dedicated texture sampler slot on mobile GLES/Vulkan hardware — and rotates through a per-hall yaw frame (`_ProjectionFrame`) so masonry courses align with diagonal walls.
2. **Analytical Wind Cloth ([`FlagCloth.shader`](../unity/Assets/Shaders/Exterior/FlagCloth.shader))**: Courtyard flags sway and ripple in the vertex shader driven by global uniforms (`_AntepBreeze`, `_AntepBreezeTime`) published by `CourtyardBreeze.cs`. Rather than distorting stale static normals, the vertex shader evaluates partial derivatives of the ripple and pendulum displacement (`slopeAcross`, `slopeDown`) to analytically recompute world-space normals for crisp dynamic sunlight shading.
3. **Analytical SDF Contact Shadows ([`ContactShade.shader`](../unity/Assets/Shaders/Scenery/ContactShade.shader))**: Renders soft grounded occlusion beneath museum display cases and benches using a single floor quad encoding object footprint extents and corner radius in `UV0`–`UV2`, blended multiplicatively onto the framebuffer with zero shadow-map cost.
4. **Volumetric Atmosphere ([`LightShaft.shader`](../unity/Assets/Shaders/Scenery/LightShaft.shader), [`DustMote.shader`](../unity/Assets/Shaders/Scenery/DustMote.shader))**: Gallery spotlight cones attenuate along axis UV, view-normal Fresnel silhouette, scene depth intersection (`_SoftDepth`), and camera proximity (`_NearFade`). Floating dust motes compute analytical soft discs directly from quad UVs with no particle texture fetches.
5. **Single-Draw-Call Horizon ([`Skyline.shader`](../unity/Assets/Shaders/Scenery/Skyline.shader))**: Renders the distant Gaziantep city ring and citadel mound in one draw call, clamping vertices inside the camera far plane along their true sight lines while applying true-distance altitude haze.

### 2.3 Dynamic Lighting Budget & Hardware Auto-Tiering
- **`MuseumQuality.cs`**: At startup, inspects `SystemInfo.graphicsDeviceType` (Metal/Vulkan) and `SystemInfo.systemMemorySize` to assign `Low`, `Medium`, or `High` tiers, configuring `renderScale` (`0.72` / `0.85` / `1.0`), MSAA (`1×` / `2×` / `4×`), shadow distance (`28 m` / `42 m` / `70 m`), cascades (`1` / `2` / `3`), Unity 6 `SkinnedMeshRenderer.meshLodSelectionBias`, SSAO renderer feature state, and active lamp/shadow budgets.
- **`MuseumLighting.cs`**: Evaluates lamp proximity at `5 Hz` using pre-allocated `distance[]` and `order[]` arrays (zero GC allocations). The closest `ShadowBudget` lamps (1–4 depending on tier) cast real-time shadows while remaining lights within `LampBudget` smoothly fade in/out by squared distance.

### 2.4 Procedural DSP Audio Engine (`unity/Assets/Scripts/Audio/`)
Rather than bundling hundreds of megabytes of static WAV effects, interactive sound effects and environmental textures are synthesized programmatically in C#:
- **[`SoundForge.cs`](../unity/Assets/Scripts/Audio/SoundForge.cs)**: Pure float-buffer DSP primitives designed to run safely off the main thread — deterministic xorshift `Rng`, transposed direct-form II **RBJ Cookbook `Biquad` filters** (`LowPass`, `HighPass`, `BandPass` with click-free `Retune`), and unit-RMS noise band/resonance generators at `44.1 kHz`.
- **[`SoundRecipes.cs`](../unity/Assets/Scripts/Audio/SoundRecipes.cs)** (`814` LOC): Physically inspired procedural recipes for footsteps across four acoustic surfaces (hall stone, cinema carpet, tram floor, exterior pavement), courtyard wind gusts, tram arrival mechanics, and soft UI feedback cues.
- **Enter-Play-Mode Hygiene**: Static audio subsystems (`SoundBank`, `SoundRig`, `MuseumHaptics`) register `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` hooks for clean resets without domain reload.

### 2.5 Camera, Locomotion & Procedural uGUI
- **`VisitorCamera.cs`**: Dual first-person and over-the-shoulder third-person rig with sphere-cast spring-arm obstacle pullback, narrow-aisle framing (cinema rows), open-air framing (station/courtyard), and damped gait bob.
- **`VisitorMotor.cs` & `VisitorWalk.cs`**: Grounded `CharacterController` motor with step-offset tuning, jump arc, one-thumb lateral steer-assist (`SteerFollow`), and procedural locomotion/gaze blending that fires `Footfall` events synced to animation stride phase.
- **Guided Tour Spline Dolly**: Arc-length parameterized (`routeLength[]`) spring-damped traversal along all 9,415 route samples with `1× / 2× / 3×` speed selector, look-around head offset with spring return, and seamless joystick/WASD instant hand-over (`TakeOverGuide`).
- **Procedural uGUI & SDF Icons**: Entire responsive safe-area interface (`MuseumUI`, `MuseumKit`, `MuseumUI.Panels`) is constructed in code with zero font-glyph dependency — `MuseumIcons.cs` rasterizes every pictogram once from analytical 2D Signed Distance Functions into mipmapped textures.

---

## 3. Automated Editor Pipeline & Headless QA Probes

Every hall scene (`Museum00`–`Museum08`) and the persistent scene (`Memory.unity`) are generated deterministically by [`CampaignScenes.cs`](../unity/Assets/Editor/CampaignScenes.cs), [`LookRig.cs`](../unity/Assets/Editor/LookRig.cs), and [`MuseumScenery.cs`](../unity/Assets/Editor/MuseumScenery.cs) — including automatic double-sided stair-lining mesh colliders (`Lining()`) that guarantee capsule containment along curved flights.

Regressions are caught automatically via headless batchmode probes:
- **`RouteProbe.cs`**: Sweeps a `0.28 m × 1.77 m` visitor capsule across all 9,415 route segments to verify zero collider obstructions.
- **`MoveProbe.cs`**: Simulates real `CharacterController` climbs up curved panorama stairs and ramps.
- **`HallLightProbe.cs`**: Renders offscreen hall frames under mobile lamp budgets and logs luminance percentiles (`mean`, `median`, `p10`, near-black/burnt ratios).
- **`CampaignChecks.cs`**: Validates touch stick curves, continuous floor raycast coverage (`>= 92.5%`), all 27 exhibit card sites, 8/8 panorama mural bindings, tram rig, lighting rigs, and reflection probes.
- **`MuseumWalkTest.cs`**: Runtime autonomous player (`-antep-walk`) that walks the full museum end-to-end through real physics and verifies zero stuck states.
