# Unity 6 (URP) Application — Panorama 25 Aralık Museum

This directory contains the complete **Unity 6000.3.28f1 (Universal Render Pipeline 17.3.0)** project implementing both **Mode A (Virtual Museum Tour)** and **Mode B (*Posta Halil'in Defteri* Historical Story & Puzzles)** across all nine halls (`Museum00`–`Museum08`) and the reconstructed Gaziantep arrival district, targeting **iOS**, **Android (ARM64 / IL2CPP / Vulkan)**, and **macOS**.

---

## Setup & Running in the Unity Editor

1. Install **Unity 6000.3.28f1** with **Universal Render Pipeline** (and iOS / Android Build Support if exporting mobile builds).
2. Download and extract the binary asset packs (base `v0.2.0` + final `v1.0.0`) from the repository root:

```bash
bash unity/Tools/fetch_assets.sh
```

3. Open `unity/` in **Unity Hub**.
4. Use the Editor menu **Gaziantep → Showcase**:
   - **Oyunu oynat (Play)** — loads `Assets/Scenes/Campaign/Memory.unity` cleanly and enters Play mode (the runtime streams `Museum00`–`Museum08` additively).
   - **Müzenin tamamını aç (9 salon)** — opens all nine additive hall scenes together in the Scene view for architectural inspection.
   - **Salonlar → 0..8** — jumps the Scene camera directly into any hall with its lighting and reflection probe active.
   - **Otomatik tur** — runs an automated Editor Scene-view camera tour through all nine halls.

> **Important:** Always enter Play mode from `Memory.unity` alone (never while all 9 additive scenes are open simultaneously in the Hierarchy), because `MuseumGame` loads and unloads hall scenes dynamically via `SceneManager.LoadSceneAsync(..., LoadSceneMode.Additive)`.

---

## Controls

| Action | Desktop (macOS) | Mobile (iOS / Android) |
| :--- | :--- | :--- |
| **Walk / Strafe** | `W` `A` `S` `D` | Fixed bottom-left virtual joystick |
| **Sprint / Auto-Sprint** | Hold `Shift` | Push stick past rim / slide onto upper sprint badge to lock |
| **Look Around** | Hold Right Mouse Button + Drag (or `←` `→`) | Drag anywhere on right/open screen area |
| **Jump** | `Space` | Bottom-right jump button |
| **Interact / Talk / Inspect** | `E` (when near a keeper, exhibit, or puzzle) | Tap contextual action button or world marker |
| **Camera Viewfinder (Story Photo)** | `C` / Contextual photo action | Camera viewfinder HUD button |
| **Toggle 1st / 3rd Person** | `V` | Camera toggle icon |
| **Notebook / Station Directory** | `Tab` | Top-right notebook / map icon |
| **Guided Tour Controls** | `Space` (Pause), `←`/`→` (Prev/Next stop), `↑`/`↓` (1×/2×/3× speed), `WASD` (Instant hand-over) | Bottom transport bar + joystick instant hand-over |
| **Pause / Settings** | `Esc` | Top-right pause icon |

---

## Codebase Structure (`Assets/`)

- **`Scripts/Core/`** (`13` scripts) — Locomotion (`VisitorMotor`, `VisitorWalk`, `VisitorStride`, `VisitorGrounding`, `EntranceStairs`), spring-arm occlusion camera (`VisitorCamera`), dynamic budgeted hall lighting & mood grading (`MuseumLighting`, `MuseumAtmosphere`), mobile hardware auto-tiering (`MuseumQuality`), and multi-touch input (`ArchiveTouch`).
- **`Scripts/Audio/`** (`11` scripts) — Worker-thread procedural DSP synthesizer (`SoundForge` with xorshift PRNG and RBJ Cookbook biquads), acoustic recipes (`SoundRecipes`, `SoundRig`, `SoundBank`), ambient score mixer (`MuseumMusic`), haptics (`MuseumHaptics`), and Turkish voice playback & lip-sync driver (`MuseumVoice`, `VoicePlayer`, `VoiceKey`, `MuseumUI.Voice`).
- **`Scripts/Flythrough/`** (`4` scripts) — `TramArrival` (15 Temmuz station arrival sequence), `Intersection` (pedestrian-priority traffic signal controller and moving vehicles), `StationAccess` (platform card-reader entry gates), and `CourtyardBreeze` (global `_AntepBreeze` shader wind clock synced to audio).
- **`Scripts/Scenery/`** (`4` scripts) — `GalleryAir` (volumetric spotlight shafts & dust motes), `MuseumStroller` (ambient patrolling visitors), `CinemaFilm` (Sinevizyon projection stills), and `FilmReel` (7 historical video playback shots).
- **`Scripts/Gameplay/`** (`48` scripts) —
  - Core & streaming: `MuseumGame`, `MuseumGame.Exterior`, `MuseumGame.Hooks`, `MuseumGame.Memory`, `MuseumGame.Quest`, `MuseumStory`, `PanoramaGame`, `Journey`, `Notebook`, `MuseumEdition`, `MuseumSite`, `MuseumShowcase`, `MuseumWalkTest`.
  - **`Story/`**: `StoryScript`, `StoryScript.Quest`, `StoryViews`, `ExhibitLog` (27 collectible museum cards).
  - **`Quest/`**: `Quest`, `Quest.Rules`, `Quest.Gates`, `Quest.Lives`, `Quest.Quiz`, `MuseumQuest`, `MuseumKeepers`, `MuseumKeeper`, `MuseumGates`, `MuseumGate`, `MuseumLives`, `MuseumMoments`, `MuseumPast`, `MuseumPhoto`, `MuseumSubject`, `MuseumFilm`, `MuseumBox`, `MuseumFinale`, `MuseumGaze`, `MuseumNotebook`.
  - **`Puzzles/`**: `MuseumPuzzles`, `CityBoard`, `MapBoard`, `SealBoard`, `SupplyBoard`, `TelegramBoard`, `WaterBoard`, `BoardArt`, `BoardGlyphs`, `BoardMotion`.
- **`Scripts/UI/`** (`20` scripts) — Procedural uGUI framework (`MuseumKit`, `MuseumSprites`, `MuseumMotion`, `MuseumPlate`), analytical SDF icon rasterizer (`MuseumIcons`), exhibit/settings panels (`MuseumUI.Panels`), guided-tour bar (`MuseumUI.Wave`), and Mode B dialogue, choices, lip-sync portraits, photo viewfinder, and kandil/quest overlays (`MuseumUI.Story`, `Choices`, `Face`, `Photo`, `Picture`, `Quest`, `Seam`).
- **`Shaders/`** (`11` HLSL shaders, `1,581` LOC) — SRP-Batcher-compatible URP 17 shaders: triplanar PBR (`Surface.shader`), procedural cloudy sky dome (`GaziantepSky.shader`), SSAO-enabled exterior streetscape (`District.shader`), traffic signal lenses (`Signal.shader`), analytical wind cloth (`FlagCloth.shader`), foliage (`CourtyardLeaves.shader`), SDF contact shadows (`ContactShade.shader`), volumetric light shafts (`LightShaft.shader`), SDF dust motes (`DustMote.shader`), horizon skyline (`Skyline.shader`), and Fresnel vitrine glass (`AmbientGlass.shader`).
- **`Editor/`** (`45` scripts, `20,054` LOC) — Programmatic hall & district builders (`CampaignScenes`, `CampaignProps`, `LookRig`, `MuseumScenery`, `MuseumScenery.Arrival/District/Frontage/Perimeter`, `CampaignStrollers`, `MotionForge`, `CharacterCast`, `GeneratedPeople`, `VoiceAssets`, `FaceAssets`) and headless QA probes (`RouteProbe`, `MoveProbe`, `HallLightProbe`, `TourProbe`, `TourProbe.Approach/Footing/Perimeter/Stance/Walkways`, `QuestChecks`, `FaceProbe`, `GazeProbe`, `SealProbe`, `FlagProbe`, `StrollerProbe`, `CampaignChecks`).

---

## Automated Verification & Type-Checking

### Fast C# Type-Check (No Unity Editor Lock)
Compiles Game, Editor, and Standalone Player targets directly with Unity 6's bundled Roslyn compiler:

```bash
GAZIANTEP_UNITY_APP="/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app" bash unity/Tools/typecheck.sh
```

### Headless Editor Verification Probes
All probes run in Unity `-batchmode` via `unity/Tools/unity_batch.sh` and emit pass/fail metrics under `unity/Logs/`:

- `AntepMuseum.Editor.CampaignScenes.Verify` — full collider, floor-raycast (`>=92.5%` continuous support), capsule clearance, panorama mural binding, lighting rig, voice/face manifest, and avatar checks.
- `AntepMuseum.Editor.QuestChecks.Run` — unit verification of all Mode B story rules, gates, kandil lives, quiz doors, and finale states.
- `AntepMuseum.Editor.RouteProbe.Run` — sweeps the visitor capsule along all 9,415 route samples + inverse gate-blocking verification.
- `AntepMuseum.Editor.MoveProbe.Run` — verifies curved panorama stair climbs and double-sided stair-lining colliders.
- `AntepMuseum.Editor.TourProbe.Walkways` & `TourProbe.Footing` — verifies 44 exterior walkway routes and shoe-to-ground contact clearances on curbs and entrance stairs.
- `AntepMuseum.Editor.HallLightProbe.Run` — measures luminance percentiles across halls and 1920 memory transitions under mobile lamp budgets.
- Runtime full-route walk test: launch the standalone player with `-antep-walk` to walk all 9,415 samples autonomously through real `CharacterController` physics.

### Cross-Platform Builds (Batchmode)
- Full macOS & Android builds: `bash unity/Tools/build_campaign.sh` (or `bash unity/Tools/build_campaign.sh tour` for Mode A Tour-only `ANTEP_TOUR` builds).
- Android ARM64 IL2CPP Build: set `ANDROID_HOME` (or `ANTEP_ANDROID_SDK`) and `ANTEP_ANDROID_JDK`, then invoke `-executeMethod AntepMuseum.Editor.CampaignScenes.BuildAndroid`.
- iOS Xcode Project Export: `-executeMethod AntepMuseum.Editor.CampaignScenes.BuildIos`.
