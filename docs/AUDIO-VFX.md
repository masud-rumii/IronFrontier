# IronFrontier — Vehicle Audio & Environmental VFX Architecture (IF-009 / v0.16)

Strictly read-only presentation layer consuming interpolated `TrackedVehicleAimStateSnapshot` states. Zero authoritative simulation, collision, handling, or network DTO changes.

---

## 1. Component Overview (`IronFrontier.Presentation` & `IronFrontier.UI`)

| Component | Path | Responsibility |
| --- | --- | --- |
| `TrackedVehicleAudioProfile` | [TrackedVehicleAudioProfile.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Presentation/Audio/TrackedVehicleAudioProfile.cs) | Asset-driven `ScriptableObject` holding turbine/diesel-agnostic clip slots, mix curves, pitch ranges, servo/event thresholds, cooldowns, spatial attenuation, and pure `ComputeTargetEngineIntensity()` helper. |
| `VehicleAudioMixer` | [VehicleAudioMixer.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Presentation/Audio/VehicleAudioMixer.cs) | Wraps Unity `AudioMixer` (`Master`, `Engine`, `Mechanical`, `Surfaces`, `Impacts`; `5` named exposed parameters `MasterVolumeDb`, `EngineVolumeDb`, `MechanicalVolumeDb`, `SurfaceVolumeDb`, `ImpactVolumeDb`, `0` warnings) with safe `LinearToDecibel()` mapping and linear fallback when unbound. |
| `VehicleAudioBudgetCoordinator` | [VehicleAudioBudgetCoordinator.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Presentation/Audio/VehicleAudioBudgetCoordinator.cs) | Scene-level arbitrator enforcing **`<= 28` active real audio voices** (inside `AudioManager.m_RealVoiceCount = 32`), **`<= 500` active particles**, distance-based priority, single-`AudioListener` count check, `GetLocalAudioRig()`, and pause vs focus-loss muting. |
| `TrackedVehicleAudioRig` | [TrackedVehicleAudioRig.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Presentation/Audio/TrackedVehicleAudioRig.cs) | Per-vehicle preallocated `AudioSource` pool (`7` loop + `3` one-shot slots): turbine idle/load crossfade, dedicated `_enginePreviewSrc` on `EngineGroup` with smooth duck/hold/resume (`J`/`K` immune to suspension interruption), mechanical tracks, neutral turn boost, prompt-stopping turret/barrel servos, budget-aware surface switching, event-gated suspension & collision thuds. |
| `TrackedVehicleVfxProfile` | [TrackedVehicleVfxProfile.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Presentation/Vfx/TrackedVehicleVfxProfile.cs) | `ScriptableObject` defining emission scaling, surface-dependent dust colors/scales (`Default`, `ConcreteRoad`, `DryEarth`, `GrassSoft`), neutral-turn boost, subtle turbine exhaust haze, and distance cull thresholds (`40–85 m`). |
| `TrackedVehicleVfxRig` | [TrackedVehicleVfxRig.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Presentation/Vfx/TrackedVehicleVfxRig.cs) | Persistent preallocated `ParticleSystem` rig (`leftDust`, `rightDust`, `leftDebris`, `rightDebris`, `exhaustHaze`). Grounded per-side gating, opposing neutral-turn directionality, teleport/`RecoveredThisTick` suppression, zero steady-state allocations. |
| `VehicleAudioVfxDiagnosticsHud` | [VehicleAudioVfxDiagnosticsHud.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/UI/VehicleAudioVfxDiagnosticsHud.cs) | Development-only collapsible overlay (`F9`, hidden by default): mute (`M`), VFX toggle (`V`), startup/shutdown preview (`J`/`K`, active with `F9` open or closed, targeting local rig only, `[*]` active highlight, live `Preview:` progress/ducking/blocked status), bus sliders, live voice/particle/listener/profile readout. |
| `AbramsAudioVfxBuilder` | [AbramsAudioVfxBuilder.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Editor/AbramsAudioVfxBuilder.cs) | Idempotent Editor builder configuring the `14` Design A audio importers, procedural `64×64` radial dust texture, URP particle material, `VehicleAudioMixer.mixer`, profiles, prefabs, and scenes. |

---

## 2. Key Architectural Guarantees

- **No simulation / network coupling:** `IronFrontier.Runtime.Simulation` and `TrackedNetworkDtos` remain untouched. Remote vehicles drive audio/VFX from `TrackedSnapshotInterpolator.LerpCoherent()` output and the existing single vehicle-level `DominantSurface`.
- **No false engine RPM or ignition mechanic:** `ComputeTargetEngineIntensity()` derives a smooth `[0..1]` presentation intensity from `EngineLoad`, speed fraction, and differential track demand (neutral turns raise turbine load naturally). Optional startup audio is non-blocking and never delays player control.
- **Global voice accounting (`<= 28`):** Every playing `AudioSource` — continuous loops, both halves of a `2`-source surface crossfade, and overlapping one-shots — is counted live by `VehicleAudioBudgetCoordinator`. When budget is tight, surface transitions switch cleanly to **single-source fade-out → clip swap → fade-in**; a hard per-frame clamp steals the farthest low-priority remote loop if transient triggers ever exceed `28`.
- **Single `AudioListener` invariant:** Prefabs contain **`0`** `AudioListener`s; `TrackedAimTest` and `TrackedNetworkTest` each maintain exactly **`1`** active listener.
- **Pause vs focus-loss policy:** User pause (`Esc` / `PlayerInputReader.IsPaused`) sets `AudioListener.pause = true`. Unfocused windows (`!Application.isFocused`) mute `AudioListener.volume = 0f` **by default**; development multi-window testing can pass `-ironfrontier-audio-unfocused`.
- **Phantom-event suppression & wall-press gating:** Spawn, reconnect, reset, `RecoveredThisTick`, and `> 2.0 m` position jumps suppress one-shots and clear particles. Obstacle thuds are edge-triggered (`!_prevBlocked && BlockedThisTick` or sharp speed drop) with a `0.45 s` cooldown — never repeating continuously while pressing against a wall.
- **Lifecycle cleanup:** `OnDisable()`, `OnDestroy()`, and `OnNetworkDespawn()` stop/release all voices, clear particles, and unregister from the coordinator.
- **Zero steady-state managed allocations:** Verified `0.0 B/frame` across simulation, visual, audio, and VFX rigs in `1v`, `3v`, and `10v` `1080p` benchmarks.

---

## 3. Production Asset Layout & Attribution

- Audio clips (`14` Design A mono WAV masters; exact reconciled runtime memory **`1,601,608 B` / `1.527 MiB`**: `9` `DecompressOnLoad` = `1,370,496 B` + `5` `CompressedInMemory` Vorbis = `231,112 B`): `Game/Assets/IronFrontier/Vehicles/Abrams/Audio/`
  - Short one-shots (`thud_01/02`, `suspension_creak_01/02`): `DecompressOnLoad`, `PCM`, `24 kHz`.
  - Engine & track loops (`idle`, `load`, `track`): `DecompressOnLoad`, `ADPCM`, `32 kHz`.
  - Servo loops (`turret`, `barrel`): `DecompressOnLoad`, `ADPCM`, `44.1 kHz` (preserves `> 2.5 kHz` motor detail).
  - Longer startup/shutdown & surface loops: `CompressedInMemory`, `Vorbis q=0.55`, `32 kHz`.
- Attribution & license notice bundled in builds: `Game/Assets/StreamingAssets/LICENSES/IF-ASSET-002-AUDIO-ATTRIBUTION.txt` (`CC BY 4.0` credits for Freesound `69203` `digifishmusic` and `128614` `smidoid`, plus CC0 provenance for the `8` CC0 source files).
- Excluded from `Game/`: raw downloaded recordings, alternative turbine Designs B & C, unused `565492`, and `12 s` preview sweeps.

---

## 4. IF-012 & IF-013 Combat/Destruction Audio & VFX (`v0.22`–`v0.24`)
- **Startup volume adjustment (`v0.20.2`–`v0.20.3`, accepted):** `startupVolume` reduced `0.36 → 0.18` and routed through `engineBusGain` (`0.72`).
- **Combat Audio Bank (`Game/Assets/IronFrontier/Audio/Combat/`, ALL `loadType=0` `DecompressOnLoad`):**
  - `IF-012 / v0.22` (5 CC0 clips, 0 clipped output samples, accepted tag `v0.22`): `combat_fire_main.wav` (`118,400 B` @ `32 kHz`), `combat_impact_env_concrete.wav` (`50,880 B` @ `24 kHz`), `combat_impact_ground_dirt.wav` (`23,040 B` @ `24 kHz`), `combat_impact_metal_01.wav` (`20,160 B` @ `24 kHz`), `combat_reload_latch.wav` (`38,400 B` @ `24 kHz`) → subtotal **`250,880 B` (`0.239 MiB`)**.
  - `IF-013 / v0.24` (1 CC0 clip, `PENDING` listening review): `combat_tank_explosion.wav` (`153,600 B` @ `24 kHz`, `3.20 s`) → `CombatAudioBank` total **`404,480 B` (`0.386 MiB`)**.
- **Exact Cumulative Audio Memory vs `4.000 MiB` Cap:**
  - Abrams runtime bank (`uniqueAudioClipRuntimeBytes`, 9 `DecompressOnLoad` + 5 `CompressedInMemory` Vorbis): `1,601,608 B` (`1.527 MiB`).
  - Cumulative runtime RAM (`Abrams` + `Combat/Destruction` decoded PCM): **`2,006,088 B` (`1.913 MiB`)** — well below **`4.000 MiB`**.
  - Worst-case all-20-clips-uncompressed PCM upper bound (if the 5 `CompressedInMemory` Vorbis clips were decoded simultaneously): `3,807,162 B` (`3.631 MiB` < `4.000 MiB`).
- **VFX Pools (bounded inside global `500`-particle cap):** `CombatVfxPool` (`8` muzzle + `12` impact slots, `64`-entry dedupe) and `DestructionVfxPool` (`4` simultaneous wreck slots, `210`-particle sub-budget, selective `2048×1024`/`2048×2048` Mirza Beig flipbooks, Stage A–D lifecycle, URP `Particles/Unlit` transparent/additive). See [IF-012.md](releases/IF-012.md), [IF-013.md](releases/IF-013.md), and [IF-013-VFX-PACKAGE-EVALUATION.md](asset-prep/IF-013-VFX-PACKAGE-EVALUATION.md).
