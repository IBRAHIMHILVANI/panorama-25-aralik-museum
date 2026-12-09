# Unity 6 (URP) Application — Panorama 25 Aralık Museum

This directory contains the **Unity 6000.3.28f1 (Universal Render Pipeline 17.3.0)** project implementing the interactive 3D virtual museum across all nine halls (`Museum00`–`Museum08`) with cross-platform support for **iOS**, **Android (ARM64 / IL2CPP / Vulkan)**, and **macOS**.

---

## Setup & Running in the Unity Editor

1. Install **Unity 6000.3.28f1** with **Universal Render Pipeline** (and iOS / Android Build Support if exporting mobile builds).
2. Download the binary mesh, texture, and character asset packs from GitHub Release `v0.2.0` from the repository root:

```bash
bash unity/Tools/fetch_assets.sh
```

3. Open `unity/` in **Unity Hub**.
4. Use the Editor menu **Gaziantep → Showcase**:
   - **Oyunu oynat (Play)** — loads `Assets/Scenes/Campaign/Memory.unity` cleanly and enters Play mode (the runtime loads and unloads halls `Museum00`–`Museum08` additively).
   - **Müzenin tamamını aç (9 salon)** — opens all nine additive hall scenes together in the Scene view for architectural inspection.
   - **Salonlar → 0..8** — jumps the Scene camera directly into any hall with its lighting and reflection probe active.
   - **Otomatik tur** — runs an automated Editor Scene-view camera tour through all nine halls.

> **Important:** Always enter Play mode from `Memory.unity` alone (never while all 9 additive scenes are pre-loaded in the Hierarchy), because `MuseumGame` streams halls dynamically via `SceneManager.LoadSceneAsync(..., LoadSceneMode.Additive)`.

---

## Controls

| Action | Desktop (macOS) | Mobile (iOS / Android) |
| :--- | :--- | :--- |
| **Walk / Strafe** | `W` `A` `S` `D` | Fixed bottom-left virtual joystick |
| **Sprint / Auto-Sprint** | Hold `Shift` | Push stick past rim / slide onto upper sprint badge to lock |
| **Look Around** | Hold Right Mouse Button + Drag (or `←` `→`) | Drag anywhere on right/open screen area |
| **Jump** | `Space` | Bottom-right jump button |
| **Inspect Exhibit Card** | `E` (when near an exhibit) | Tap contextual button or world exhibit pin |
| **Toggle 1st / 3rd Person** | `V` | Camera toggle icon |
| **Station Directory (12 Stops)** | `Tab` | Top-right map icon |
| **Guided Tour Controls** | `Space` (Pause), `←`/`→` (Prev/Next stop), `↑`/`↓` (1×/2×/3× speed), `WASD` (Instant hand-over) | Bottom transport bar + joystick instant hand-over |
| **Pause / Settings** | `Esc` | Top-right pause icon |

---

## Codebase Structure (`Assets/`)

- **`Scripts/Core/`** (`11` scripts) — Locomotion (`VisitorMotor`, `VisitorWalk`, `VisitorGrounding`), spring-arm occlusion camera (`VisitorCamera`), dynamic budgeted hall lighting & mood grading (`MuseumLighting`, `MuseumAtmosphere`), mobile hardware auto-tiering (`MuseumQuality`), and multi-touch input (`ArchiveTouch`).
- **`Scripts/Audio/`** (`7` scripts) — Worker-thread procedural DSP synthesizer (`SoundForge` with xorshift PRNG and RBJ Cookbook biquads), acoustic recipes (`SoundRecipes`, `SoundRig`, `SoundBank`), ambient score mixer (`MuseumMusic`), and haptics (`MuseumHaptics`).
- **`Scripts/Flythrough/`** (`2` scripts) — `TramArrival` (15 Temmuz station arrival sequence) and `CourtyardBreeze` (global wind shader uniform `_AntepBreeze` & `_AntepBreezeTime` controller synced to wind audio).
- **`Scripts/Scenery/`** (`3` scripts) — `GalleryAir` (volumetric spotlight shafts & floating dust motes), `MuseumStroller` (ambient patrolling visitors), and `CinemaFilm` (Sinevizyon projection screen cross-fade controller).
- **`Scripts/Gameplay/`** (`8` scripts) — `MuseumGame` (additive streaming core loop, 6m spatial hash grid, 3-scan doorway hysteresis, spring-damped guided tour dolly), `TourMenus`, `TourViews`, `TourScript`, `MuseumRoute`, `MuseumSite`, `ExhibitLog` (27 collectible museum cards), and automated `MuseumWalkTest` / `MuseumShowcase`.
- **`Scripts/UI/`** (`13` scripts) — Procedural uGUI framework (`MuseumKit`, `MuseumSprites`, `MuseumMotion`), analytical SDF icon rasterizer (`MuseumIcons`), panels/exhibit cards (`MuseumUI.Panels`), and guided-tour HUD (`MuseumUI.Tour`).
- **`Shaders/`** (`8` HLSL shaders, `1,084` LOC) — SRP-Batcher-compatible URP 17 shaders: triplanar PBR (`Surface.shader`), vertex-animated wind cloth with analytical normal derivatives (`FlagCloth.shader`), foliage (`CourtyardLeaves.shader`), SDF contact shadows (`ContactShade.shader`), volumetric light shafts (`LightShaft.shader`), SDF dust motes (`DustMote.shader`), single-draw-call horizon skyline (`Skyline.shader`), and Fresnel vitrine glass (`AmbientGlass.shader`).
- **`Editor/`** (`28` scripts) — Programmatic hall generation (`CampaignScenes`, `LookRig`, `MuseumScenery`, `CampaignStrollers`, `MotionForge`, `CharacterCast`, `GeneratedPeople`) and headless QA probes (`RouteProbe`, `MoveProbe`, `HallLightProbe`, `TourProbe`, `FlagProbe`, `StrollerProbe`, `CampaignChecks`).

---

## Automated Verification & Type-Checking

### Fast C# Type-Check (No Unity Editor Lock)
Compiles Game, Editor, and Standalone Player targets directly with Unity 6's bundled Roslyn compiler:

```bash
GAZIANTEP_UNITY_APP="/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app" bash unity/Tools/typecheck.sh
```

### Headless Editor Verification Probes
All probes run in Unity `-batchmode` and emit pass/fail metrics under `unity/Logs/`:

- `AntepMuseum.Editor.CampaignScenes.Verify` — full collider, floor-raycast (`>=92.5%` continuous support), capsule passage clearance, panorama mural binding, lighting rig, and avatar checks.
- `AntepMuseum.Editor.RouteProbe.Run` — sweeps the visitor capsule along all 9,415 route samples to detect geometry obstructions.
- `AntepMuseum.Editor.MoveProbe.Run` — verifies stair climbs, ramps, and double-sided stair-lining colliders.
- `AntepMuseum.Editor.HallLightProbe.Run` — measures luminance histograms and shadow-budget distribution per hall.
- `AntepMuseum.Editor.TourProbe.Run` — verifies free-roam spawn framing, 1×/2×/3× guided tour pacing, and exhibit card coverage.
- Runtime full-route walk test: launch the standalone player with `-antep-walk` to autonomously walk all 9,415 samples through the real `CharacterController`.

### Cross-Platform Builds (Batchmode)
- macOS Tour Build: `-executeMethod AntepMuseum.Editor.CampaignScenes.BuildMacTour`
- Android ARM64 IL2CPP Build: set `ANTEP_ANDROID_SDK` and `ANTEP_ANDROID_JDK`, then invoke `-executeMethod AntepMuseum.Editor.CampaignScenes.BuildAndroid`
- iOS Xcode Project Export: `-executeMethod AntepMuseum.Editor.CampaignScenes.BuildIos`
