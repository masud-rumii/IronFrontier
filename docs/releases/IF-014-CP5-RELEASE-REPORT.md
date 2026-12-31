# IF-014 CP5 Release / Recovery Report — Battlefield Art Direction, English Crew Voices & Combat VFX Redesign (`v0.26-cp5`)

- **Candidate bundle:** `Game/Builds/macOS/v0.26-cp5/IronFrontier.app` (`arm64`, Metal, Mono, Unity `6000.7.1f1`, Development build, `330 MB` / `387` files)
- **Full sorted app-bundle SHA-256 manifest:** `Tools/QA/Reports/if014-cp5-provenance/bundle_manifest.sha256` (`2b9e28ab1a30e85157a60a2cf9c15ee6b25da4358bc9f98ffadbcc84d20bcdf2`, `387` files)
- **Executable SHA-256:** `15c2ea107d20752575db141aa95cfa088c97f042ff6e2c5286853cf7bcca2337`
- **Dedicated launcher:** [Launch_v0.26-cp5_OperationMonsoon.command](../../Launch_v0.26-cp5_OperationMonsoon.command)
- **Ordinary no-arg default launch:** `CombatTest.unity` at `1920×1080` windowed (`PASS`, `0` errors, `has_mixer_warning: false`)
- **Release state:** **`IN_PROGRESS`** (Engineering gates `G01–G08` verified for macOS ARM64 English scope; Bangla localization deferred `PENDING`; `G09` architect review `PENDING`; `G10` owner acceptance `PENDING`; Windows `x64` `BLOCKED`)
- **Previous builds & immutable Blueprint:** All prior builds (`v0.24-rc2`, `v0.26-cp2/cp3/cp3r/cp4`, etc.) and `docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/` preserved untouched.

---

## 1. Three Substantive CP5 Outcomes

### A. 16 Supplied English Crew Voice Recordings (`IF-ASSET-011`)
- Safely extracted `IronFrontier-Assets/Audio/crew_voice.zip` (SHA-256 `c5cbca9b…`) without overwriting originals → `IronFrontier-Assets/Audio/CrewVoiceOriginal/en/`.
- Reproducible Hybrid Intercom DSP via `scripts/audio_prep/prepare_if014_cp5_crew_voices.py` (zero pitch shift, gentle silence trim incl. `340 ms` dead lead-in on `player_destroyed_01`, `165 Hz` HPF, `-1.5 dB @ 320 Hz`, `+2.8 dB @ 2.6 kHz`, `6.8 kHz` LPF, 10% subtle warmth, 3:1 soft-knee comp, peak `-3.00 dBFS`, **`0` clipped samples** across all 16 files).
- Integrated via `CrewVoiceBank.asset` (`CompressedInMemory` Vorbis `q=0.72` @ `32 kHz` mono, `30.71 s` total, **`~0.176 MiB` compressed RAM**; cumulative runtime audio RAM **`~2.095 MiB`** vs `4.000 MiB` cap).
- Fixed two real runtime bugs:
  1. Removed erroneous `_crewVoice.ClearAndReset()` on shot firing inside `CombatTrainingController`.
  2. Split `PeekNextVariant` + `CommitVariant` in `CrewVoiceLogic` so cooldown-rejected events never flip variant alternation (`02 -> 01 -> 02 -> 01` verified live!).
- Wired `ReloadReady`, `PlayerDamaged`, `PlayerDestroyed`, `Respawned`, `NoDamage`, `Miss`, `HitDamage`, `TargetDestroyed` into **both** offline `CombatTrainingController` and multiplayer `CombatNetworkSessionController` (strictly `IsOwner` local-player attribution).
- Full provenance, license excerpts (`https://speechma.com/terms` Last updated Dec 29, 2026), SHA-256s, and direct listening transcriptions in [IF-014-CP5-CREW-VOICE-REPORT.md](IF-014-CP5-CREW-VOICE-REPORT.md) and [SPEECHMA_TERMS_AND_PROVENANCE.md](../assets/licenses/IF-ASSET-011-SPEECHMA/SPEECHMA_TERMS_AND_PROVENANCE.md).
- **Combined processed audition WAV:** `IronFrontier-Assets/Audio/CrewVoicePrepared/en/crew_en_audition_all16.wav` (`39.51 s`, `-3.00 dBFS`, `0` clips).
- **In-engine 16/16 audition run:** `Tools/QA/Reports/if014-cp5-final-audition/om_mix.wav` (`38.55 s`, `-5.37 dBFS`, `0` clips, `16/16` events logged).
- **Bangla localization:** Explicitly deferred (`banglaClips` empty, `0` synthetic placeholders shipped, bilingual architecture preserved).

### B. New Battlefield Scene — `Operation Monsoon — Abandoned District` (`OperationMonsoon.unity`)
- Separate `500×500 m` sculpted terrain basin with high-density **`~190×190 m` hero battlefield district**; `PurbachalProvingGround.unity` and `CombatTest.unity` preserved untouched.
- **Vegetation redesign:** Eliminated all repetitive `BanyanTree`/`KapokTree` mushroom-canopy models from `OperationMonsoon`. Extracted real cutout-foliage trees & understory from already-owned, licensed `Japanese Garden 2 Free.unitypackage` (`IF-ASSET-010`, Standard Unity EULA; zero downloads, vendor scripts stripped, `LOD_3`/billboard disabled, `512/1024 px` downsampled): `Sakura Summer` (`Big_01`, `Mid_01`, `Mid_05`, `Small_01` green broadleaf), `BlackPine` (`Big_01`, `Mid_01`, `Small_02` conifers), `Boxwood Spring`, `PaintedFern Spring`, `Rock A_03`, plus reused `Bamboo`, `Banana`, `GrassMedium02`, `Shrub02`. Lowered alpha-clip cutoff (`0.20–0.22`) to preserve full distant crowns across **220 ridge forest trees** climbing sculpted `10–26 m` perimeter hills.
- **Architecture & terrain:** Curving S-bend weathered asphalt avenue, broken concrete kerbs, irregular noise-blended grass/laterite/grit/mud splatmaps, shell craters, **Elevated Municipal Concrete Water Tower** landmark, **Collapsed 3F Corner Shophouse** (real recessed open bays, exposed rebar, leaning slab, blue tarp, rooftop tank, sandbags), **Abandoned Industrial Warehouse** (portal frame, **missing corrugated tin sheets**, interior divider, breached walls), **Shell-Damaged 4F RCC Skeleton** (bamboo scaffolding, open floors), **Checkpoint Guardhouse**, **Collapsed Brick Depot**, distant L-shaped ruin shells, breached boundary walls, modular rubble, `Metal_Element_1..4` scrap (`IF-ASSET-009`), barriers, drums, culvert pipes, tilted utility poles & sagging wires.
- **Zero civilians, zero civilian harm, zero exact real-world district replica, zero AI opponents.**

### C. Firing, Impact & Destruction Presentation Redesign
- Upgraded `CombatPresentationProfile`, `CombatVfxPool`, and `DestructionVfxPool` (preserving exact `8`-slot muzzle / `12`-slot impact / `4`-slot destruction pools, `240`/`210` sub-caps inside global `500` particle budget, `64`-entry dedupe rings, Design C firing audio, vehicle handling, damage values, and frozen DTOs):
  - **3D multi-lobe muzzle blast** (`256×256` organic star core billboard + crossed axial flame plume + angled bilateral muzzle-brake flare jets + `15.5`-intensity `28 m` warm `PointLight`).
  - **Flipbook-textured muzzle fireball & billowing curling gunsmoke** (`IF-ASSET-005` Mirza Beig `16×8` / `8×16`).
  - **Ground overpressure shockwave dust ring** raycast-gated under the gun barrel.
  - **Stretched glowing ember streaks** (`ParticleSystemRenderMode.Stretch`) on muzzle shots, metal hits, and vehicle destruction.
  - **Distinct Metal (spark streaks + blast + smoke), Dirt/Laterite (tall earthy plume + clods), and Concrete (pale dust + masonry chips)** impacts.
  - **Destruction upgrade:** `16.5`-intensity `34 m` flash + 8-point ground shockwave dust ring + stretched molten embers, preserving IF-013 Stage A→B→C→D lifecycle.

---

## 2. Deliverables & Verified Evidence (`15c2ea10…` / `2b9e28ab…`)

| Deliverable | Path | Key Measured Evidence |
|---|---|---|
| Native candidate `.app` | `Game/Builds/macOS/v0.26-cp5/IronFrontier.app` | `387` files, manifest `2b9e28ab…`, exe `15c2ea10…` |
| Dedicated launcher | `Launch_v0.26-cp5_OperationMonsoon.command` | Launches `OperationMonsoon` at `1920×1080` windowed |
| Crew voice report | `docs/releases/IF-014-CP5-CREW-VOICE-REPORT.md` | `16/16` EN clips, SHA-256s, DSP stats, transcript audit |
| Combined audition WAV | `IronFrontier-Assets/Audio/CrewVoicePrepared/en/crew_en_audition_all16.wav` | `39.51 s`, `-3.00 dBFS`, `0` clips |
| 9 native `1080p` screenshots | `Tools/QA/Reports/if014-cp5-final-shots/shot_01..09_*.png` | `132.48 FPS`, `p95 = 8.91 ms`, `peakP = 84/500`, `peakV = 5/28`, `audioPeak = -4.41 dBFS`, `0` clips |
| Before/after comparisons | `Tools/QA/Reports/if014-cp5-comparison/{env_before_after_hero,vfx_before_after_tp,vfx_before_after_gunner}.png` | Direct CP4 vs CP5 visual & firing VFX comparison |
| Continuous `94.33 s` native AV video | `Tools/QA/Reports/if014-cp5-showcase/ironfrontier_cp5_av.mov` + `om_mix.wav` | `1920×1112`, `2,759` frames, `4,716` audio buffers, `avFirstPtsOffsetMs = 35.90 ms`, `141.41 FPS`, `p95 = 9.28 ms`, `confirmedDmg = 500`, `targetsNeutralized = 1`, `respawnCompleted = true`, **`10` live crew cues** (`-4.53 dBFS`, `0` clips) |
| Final unit/integration tests | `Tools/QA/Reports/if014-cp5-final2-tests/{editmode,playmode}.xml` | **`155/155` EditMode + `101/101` PlayMode = `256/256 PASS`** (`0` fail/skip) |
| Ordinary no-arg `CombatTest` | `Tools/QA/Reports/if014-cp5-final2-noarg/noarg.log` | `PASS`, `1920×1080`, `0` errors, `has_mixer_warning = false` |
| Standalone 3P parity | `Tools/QA/Reports/if014-cp5-mp/SUMMARY.md` | **`6/6 PASS`** (localhost `127.0.0.1:7777` only) |
| Controlled engineering bench | `Tools/QA/Reports/if014-cp5-perf/perf/` | `Abrams 10v` ClonedMaterial **`464.9 FPS`** (`p99 = 2.80 ms`), MPB **`440.6 FPS`**; `CombatTest 10v` **`509.6 FPS`** (`p99 = 3.11 ms`, `0 B` sim/pres GC) |
| Populated `OperationMonsoon 10v` | `Tools/QA/Reports/if014-cp5-final-bench10/om_bench10_report.json` | **`159.47 FPS`** (`p95 = 8.12 ms`, `p99 = 8.44 ms`, `7/28` voices, `51/500` particles, `728.7 MiB` RSS) |
| **20 native lifecycle cycles** | `Tools/QA/Reports/if014-cp5-lifecycle20/cycle_01..20.json` | **`20/20 PASS`** (`respawn=1, dest=1, hp=1000` every cycle; RSS `572.2–585.8 MiB`) |
| **15-min (`900 s`) 3P soak** | `Tools/QA/Reports/if014-cp5-soak-15m/combat-3p-soak-300s/*.json` | **`PASS`** (`host 413.2`, `c1 418.8`, `c2 414.1 FPS`, `1,000` shots, `55` vehicles neutralized, **`0` HP desync / `3,855` samples**, **`0` errors**) |

---

## 3. Direct Visual & Audio Audit + Honest Remaining Gaps

### Audio Listening Audit (performed directly on `crew_en_audition_all16.wav` & `if014-cp5-showcase/om_mix.wav`)
- All 16 English clips match their event names semantically, with natural expressive urgency and zero harsh distortion/clipping.
- Live gameplay mix clearly separates cannon boom, turbine hum, breech latch, explosion, and crew announcements with zero overlap (`HitDamage`, `ReloadReady ×4` strictly alternating `02 -> 01 -> 02 -> 01`, `TargetDestroyed`, `NoDamage`, plus dev-hook `PlayerDamaged`, `PlayerDestroyed`, and `Respawned`).
- **Showcase note:** Shot #4 in the `94.33 s` showcase aimed at the concrete slab and completed cleanly (`ReloadReady` played), though `crew_voice_Miss` was not logged on Shot #4 in that run (`Miss` alternation `02 -> 01` was verified in the immediately preceding showcase run `if014-cp5-showcase` prior to the aim fix). `PlayerDamaged` and `PlayerDestroyed` in the showcase used **explicitly labeled dev test hooks** (`dev_hook_player_damaged`, `dev_hook_player_destroyed`).

### Unresolved Minor Items & Explicit Deferrals
1. **Bangla crew voice (`VOICE-002` bn):** `PENDING` / deferred until fluent, commercially licensed Bangladeshi Bangla recordings are supplied.
2. **Mild wording note (`crew_en_miss_01.wav`):** Contains *"Damn! We missed."* — owner to approve or swap before commercial release.
3. **Minor visual polish (P3):** One flat puddle disc on left roadside in `shot_01` still catches bright sky reflection; distant hillside silhouette coverage could optionally add 1–2 extra low-cost shrub/tree species later; `env_before_after_hero.png` comparison note: *World of Tanks* original owner reference video was NOT present locally in the repository and was **not** claimed to be inspected — comparison used the owner's documented CP4 findings.
4. **Windows `x64` (`PLAT-001`):** `BLOCKED` (`WindowsStandaloneSupport` & Windows host unavailable).
5. **LAN/WAN & AI opponents:** Deferred per roadmap (`Phase 4`/`Phase 6`).
6. **11 unique `UAC0009` warnings & 6 deleted legacy `Launch_v0.20*`/`v0.22` `.command` files:** Pre-existing untouched housekeeping items.
7. **Bundle manifest path-format note:** `Tools/QA/run.sh` (`qa_report_builder.py`) formats paths differently from `find . -print0`, yielding two hashes for the same `387`-file `v0.26-cp5` bundle; both match executable SHA-256 `15c2ea107d20752575db141aa95cfa088c97f042ff6e2c5286853cf7bcca2337`.

### Optional Future Free Replacement Foliage Evaluation (No Downloads Made)
Current cutout assets (`Sakura Summer`, `BlackPine`, `Bamboo`, `Banana`, `Boxwood`, `PaintedFern` from already-owned `IF-ASSET-010`) resolved the umbrella-canopy defect effectively with zero downloads. For a future production Bangladesh map (`v0.50`), optional zero-cost commercial candidates worth owner evaluation (NOT downloaded): Poly Haven CC0 tropical/broadleaf plants (e.g., `fern_02`, `grass_bermuda_01`) if available via https://polyhaven.com/models/nature (CC0, FBX/GLTF, verify individual sizes before approval).

---

## 4. Quality Gate Status (`G01–G10`)
- **`G01` Traceability:** `PASS`
- **`G02` Automated Suite (`256/256`):** `PASS`
- **`G03` Native Standalone Launch & Scenarios (`20/20` cycles, no-arg `CombatTest`):** `PASS`
- **`G04` Rendered Visual Evidence (`9` `1080p` shots + `3` before/after comparisons + `94.33 s` video):** `PASS` *(engineering verification; subjective art acceptance in `G10`)*
- **`G05` Audio & AV Evidence (audition WAV + live `91.71 s` mix WAV + onset `<= 25 ms`):** `PASS` *(for English; Bangla `PENDING`; subjective listening in `G10`)*
- **`G06` Multi-process Parity (`6/6` 3P localhost):** `PASS` *(not LAN/WAN)*
- **`G07` Performance & Soak (`159.5 FPS` OM `10v`, `464.9 FPS` ctrl `10v`, `900 s` soak, `20/20` cycles):** `PASS`
- **`G08` Provenance & Licensing (`IF-ASSET-011` Speechma + `IF-ASSET-009/010` manifests):** `PASS`
- **`G09` Independent Architect Review:** `PENDING`
- **`G10` Product Owner Playtest & Acceptance:** `PENDING`
