# IF-009 Stage B1 — Audio Preparation Report

**Date:** `2026-12-27`  
**Baseline preserved:** `main` at `a7b34ffb247948a7ce691b3fcf5395b9103f9329` (`tag: v0.14`)  
**Pipeline:** [prepare_audio.py](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/scripts/audio_prep/prepare_audio.py) / [run_audio_prep.sh](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/scripts/audio_prep/run_audio_prep.sh) (Python `3.13.5` stdlib + macOS built-in `afconvert` / `afinfo`; zero external installs)  
**Outputs:** `IronFrontier-Assets/Audio/Prepared/` (gitignored; `28` normalized `44.1 kHz / 16-bit` mono PCM WAV files + `audio_prep_manifest.json` + `ATTRIBUTION_AUDIO.txt`)  
**Idempotency:** **PASS** (`28/28` identical SHA-256 hashes across two consecutive runs)  
**Originals integrity:** **PASS** (all `11` originals in `IronFrontier-Assets/Audio/Original/` untouched; SHA-256 verified before and after)

> [!IMPORTANT]
> **Perceptual quality notice:** Automated DSP metrics verify clipping, DC offset, RMS/peak levels, channel phase, and loop-endpoint continuity only. **Perceptual audio quality and listening audition are `NOT RUN`.** Owner listening approval is required before Stage B2 Unity import.

---

## 1. Original Downloads, Reconciliation & License Evidence (`11/11 PASS`)

Every downloaded file in `IronFrontier-Assets/Audio/Original/` matches the Stage A live verification manifest and has a matching owner-captured Freesound screenshot visually verified in `IronFrontier-Assets/Audio/License/`:

| ID | Original Filename | Creator | Verified License | Screenshot (`IronFrontier-Assets/Audio/License/`) | Bytes | SHA-256 (prefix) | Ch → Mono | Pre Peak / RMS / DC / Clips / Seam |
| --- | --- | --- | --- | --- | ---: | --- | --- | --- |
| `542582` | `542582__adr1911__start-up-sound-us-army-m1a1-tank-gas-turbine-engine.mp3` | `adr1911` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.38.42 PM.png` (`06d5122a…`) | `324,415` | `9e9e9f249a7395c6…` | 2ch → sum (`r=1.000`) | `-2.74` / `-16.22` / `+0.0079` raw* / `0` / `0.00000` |
| `69203` | `69203__digifishmusic__qantas-city-flyer-670-preflight-idle.wav` | `digifishmusic` | **CC BY 4.0** | `Screenshot 2026-12-27 at 7.38.30 PM.png` (`dd6bfa71…`) | `39,320,808` | `c5fda6c5c854ef22…` | 2ch → sum (`r=0.943`) | `-2.22` / `-26.33` / `0.0000` / `0` / `0.00084` |
| `128614` | `128614__smidoid__jetengine-loop.aiff` | `smidoid` | **CC BY 4.0** | `Screenshot 2026-12-27 at 7.38.14 PM.png` (`6b60fac0…`) | `1,920,080` | `628b2087758c674e…` | 2ch → sum (`r=1.000`) | `-7.21` / `-18.96` / `+0.0003` raw* / `0` / `0.00003` |
| `565492` | `565492__jakegwizdak__turbine-loop.wav` | `Jakegwizdak` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.38.03 PM.png` (`803c67d3…`) | `1,012,752` | `fb0d2a6a75a2e0de…` | 2ch → sum (`r=1.000`) | `-0.12` / `-15.88` / `+0.0027` raw* / `0` / `0.02595` |
| `121531` | `121531__cognito-perceptu__tracked-vehicle.wav` | `cognito perceptu` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.37.55 PM.png` (`18de192a…`) | `1,661,936` | `b5fac8583630bf7c…` | 2ch → sum (`r=0.599`) | `-1.01` / `-17.60` / `-0.0001` / `0` / `0.01027` |
| `824121` | `824121__derjuli__servomotor.wav` | `derjuli` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.37.43 PM.png` (`b48dfe0f…`) | `3,478,298` | `6f4827139a3e1cb4…` | **2ch → `R` only** (`r=-0.351`) | `-3.92` / `-28.96` / `0.0000` / `0` / `0.00257` |
| `86234` | `86234__nmscher__car_suspension_creak.aiff` | `nmscher` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.37.33 PM.png` (`69ef75df…`) | `2,172,882` | `68db3f4868c86757…` | 1ch | `-14.88` / `-40.62` / `0.0000` / `0` / `0.00002` |
| `263620` | `263620__zaneclampett__metal-thud.wav` | `zaneclampett` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.37.20 PM.png` (`d78e4d66…`) | `818,534` | `3cd49f9648bbb9ba…` | Hit 1: sum / **Hit 2: `R` only** | L has **`14` clips @ `0.0 dBFS`**; R peak `-2.20` (`0` clips) |
| `341069` | `341069__seth-m__gravel-road.wav` | `seth-m` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.37.02 PM.png` (`73edb8e3…`) | `1,420,494` | `72c00e676ef35fc1…` | 2ch → sum (`r=0.909`) | `-6.85` / `-26.61` / `+0.0001` / `0` / `0.01873` |
| `591079` | `591079__orlandorizo__car-rolling-on-asphalt.wav` | `orlandorizo` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.36.46 PM.png` (`3b30fc3c…`) | `25,598,448` | `be7dae67649d7d62…` | 2ch → sum (`r=0.683`) | `-6.89` / `-27.82` / `0.0000` / `0` / `0.02622` |
| `556042` | `556042__nox_sound__footsteps_mountain_boots_grass_mono.wav` | `Nox_Sound` | **CC0 1.0** | `Screenshot 2026-12-27 at 7.35.15 PM.png` (`04672f81…`) | `9,979,932` | `2bfc1c7010ac0f63…` | 1ch | `-8.40` / `-41.93` / `0.0000` / `0` / `0.00000` |

*\*DC offset measured prior to removal; `prepare_audio.py` removes DC before measuring `pre_stats` in `audio_prep_manifest.json`.* *(Screenshot filenames on disk use macOS narrow no-break space `\u202f` before `PM`.)*

### Key Waveform Findings Corrected by the Pipeline

1. **`263620` (`metal-thud.wav`) — Left-channel clipping:** Hit 2 (`1.48–2.28 s`) clips **`14` samples at `0.00 dBFS` on Left** (`R` peak `-2.20 dBFS`, `0` clips). `obstacle_thud_01.wav` extracts unclipped Hit 1 (`0.28–0.88 s`, stereo sum), and `obstacle_thud_02.wav` extracts Hit 2 from **Right channel only** (`0` clips).
2. **`824121` (`servomotor.wav`) — Phase-inverted stereo:** Overall L/R correlation **`-0.3507`** (and `-0.64` on loud start/stop clicks), causing ~`6 dB` phase cancellation if summed blindly. Both servo loops extract **Right channel only** from clean steady windows (`0.55–3.45 s` @ `0.85×` pitch; `4.55–7.95 s` @ `1.0×`).
3. **`542582` (`M1A1 startup.mp3`) — Silence, DC offset, & hidden idle plateau:** Leading silence (`0–2.02 s`), trailing silence (`23.85–31.20 s`), DC offset `+0.007882` removed. Discovered a **`5.0 s` rock-steady authentic M1A1 idle plateau (`17.80–22.85 s`, `1.21 dB` RMS spread)** — reused for `turbine_m1a1_plateau_idle_loop.wav`, derived spool-down shutdown, and Turbine Designs A & C.
4. **`591079` (`asphalt.wav`) — Sub-bass cabin tilt:** Original energy is **`93.4% < 250 Hz` / `6.5%` mid / `0.1%` high** with scattered manhole bumps. Selected steadiest bump-free window (`21.75–27.75 s`) and applied `55 Hz` HPF + `+6 dB` shelf `> 600 Hz` → **`81.3% / 18.0% / 0.7%`**.
5. **`556042` (`grass footsteps`) — Discrete events:** Synthesized a continuous `4.0 s` loop by deterministically overlap-adding (`seed=42`, `0.82×` pitch-down, `90 Hz` HPF, `5.5 kHz` LPF) the `14` scrape/scuff clusters (`48.75–67.45 s`).
6. **`565492` (`turbine-loop.wav`) — Peak headroom & DC:** Raw peak `-0.12 dBFS`, DC `+0.002651`, endpoint jump `0.02595`; DC removed, `50 Hz` HPF, equal-power crossfaded, capped at `-1.50 dBFS`.
7. **`69203` (`Qantas APU`) — Best steady window:** Selected `139.00–145.50 s` (`0.55 dB` RMS spread across `222.9 s` source).

---

## 2. Prepared Derivatives (`28` Files — All `44.1 kHz / 16-bit` Mono PCM WAV, `0` Clips, `|DC| ≤ 0.000006`)

| Output Path (`IronFrontier-Assets/Audio/Prepared/…`) | Sources | Type | Dur | Bytes | Peak dBFS | RMS dBFS | Seam Δ | Seam / RMS step | Bands (L/M/H %) |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| `oneshots/engine_startup_full.wav` | `542582` | One-shot | `21.780 s` | `1,921,040` | `-2.97` | `-15.50` | `0.00000` | — | `32.9 / 51.7 / 15.4` |
| `oneshots/engine_startup_compact.wav` | `542582` | One-shot | `11.480 s` | `1,012,580` | `-2.57` | `-15.50` | `0.00000` | — | `32.9 / 51.7 / 15.4` |
| `oneshots/engine_shutdown_derived_m1a1.wav` | `542582` | One-shot | `4.800 s` | `423,404` | `-2.43` | `-18.50` | `0.00000` | — | `46.3 / 50.6 / 3.1` |
| `oneshots/engine_shutdown_derived_apu.wav` | `69203` | One-shot | `5.000 s` | `441,044` | `-2.13` | `-18.50` | `0.00000` | — | `74.5 / 24.6 / 0.9` |
| `oneshots/suspension_creak_01.wav` | `86234` | One-shot | `0.660 s` | `58,256` | `-3.00` | `-21.67` | `0.00000` | — | `54.1 / 43.2 / 2.7` |
| `oneshots/suspension_creak_02.wav` | `86234` | One-shot | `0.770 s` | `67,958` | `-3.00` | `-22.85` | `0.00000` | — | `69.3 / 29.7 / 1.0` |
| `oneshots/obstacle_thud_01.wav` | `263620` | One-shot | `0.600 s` | `52,964` | `-2.00` | `-21.91` | `0.00000` | — | `41.1 / 53.2 / 5.7` |
| `oneshots/obstacle_thud_02.wav` | `263620` | One-shot | `0.800 s` | `70,604` | `-2.00` | `-21.33` | `0.00000` | — | `37.7 / 56.1 / 6.2` |
| `loops/turbine_m1a1_plateau_idle_loop.wav` | `542582` | Loop | `4.000 s` | `352,844` | `-7.59` | `-18.00` | `0.01396` | **`0.95×`** | `37.5 / 57.5 / 5.0` |
| `loops/turbine_apu_idle_loop.wav` | `69203` | Loop | `5.000 s` | `441,044` | `-5.46` | `-18.00` | `0.00946` | **`0.90×`** | `68.5 / 29.9 / 1.5` |
| `loops/turbine_jet_load_loop.wav` | `128614` | Loop | `4.500 s` | `396,944` | `-5.59` | `-18.00` | `0.00168` | **`0.40×`** | `73.4 / 26.0 / 0.6` |
| `loops/turbine_alt_cc0_loop.wav` | `565492` | Loop | `3.400 s` | `299,924` | `-1.50` | `-19.68` | `0.02652` | **`1.38×`** | `41.3 / 48.8 / 9.9` |
| `loops/track_roll_loop.wav` | `121531` | Loop | `4.500 s` | `396,944` | `-1.72` | `-17.00` | `0.00745` | **`0.32×`** | `29.4 / 62.9 / 7.7` |
| `loops/track_clatter_hpf_loop.wav` | `121531` | Loop | `4.500 s` | `396,944` | `-1.50` | `-18.03` | `0.01363` | **`0.55×`** | `17.4 / 71.7 / 10.9` |
| `loops/turret_servo_loop.wav` | `824121` | Loop | `2.600 s` | `229,364` | `-3.24` | `-20.00` | `0.06075` | **`0.86×`** | `2.7 / 25.6 / 71.7` |
| `loops/barrel_servo_loop.wav` | `824121` | Loop | `2.600 s` | `229,364` | `-5.17` | `-21.00` | `0.00543` | **`0.07×`** | `2.6 / 22.5 / 74.9` |
| `loops/surface_gravel_loop.wav` | `341069` | Loop | `7.098 s` | `626,104` | `-1.50` | `-23.56` | `0.00737` | **`0.78×`** | `28.3 / 65.9 / 5.8` |
| `loops/surface_concrete_loop.wav` | `591079` | Loop | `4.500 s` | `396,944` | `-6.00` | `-19.00` | `0.00294` | **`0.62×`** | `81.3 / 18.0 / 0.7` |
| `loops/surface_grass_loop.wav` | `556042` | Loop | `4.000 s` | `352,842` | `-2.00` | `-22.39` | `0.01378` | **`0.75×`** | `28.1 / 58.7 / 13.2` |
| `turbine_designs/Design_A_M1A1_Hybrid/idle_loop.wav` | `542582,69203` | Loop | `3.750 s` | `330,794` | `-6.20` | `-17.50` | `0.01140` | **`0.70×`** | `42.4 / 52.7 / 4.9` |
| `turbine_designs/Design_A_M1A1_Hybrid/load_loop.wav` | `128614,542582` | Loop | `3.750 s` | `330,794` | `-3.83` | `-16.50` | `0.00308` | **`0.28×`** | `63.2 / 34.9 / 2.0` |
| `turbine_designs/Design_A_M1A1_Hybrid/preview_sweep_12s.wav` | `542582,69203,128614` | Sweep | `12.000 s` | `1,058,444` | `-3.83` | `-17.09` | `0.00000` | — | `54.5 / 42.3 / 3.2` |
| `turbine_designs/Design_B_CleanAPU_Jet/idle_loop.wav` | `69203,128614` | Loop | `3.750 s` | `330,794` | `-4.65` | `-17.50` | `0.00591` | **`0.55×`** | `69.8 / 28.9 / 1.4` |
| `turbine_designs/Design_B_CleanAPU_Jet/load_loop.wav` | `128614,69203` | Loop | `3.750 s` | `330,794` | `-4.08` | `-16.50` | `0.00804` | **`1.26×`** | `70.0 / 29.2 / 0.8` |
| `turbine_designs/Design_B_CleanAPU_Jet/preview_sweep_12s.wav` | `69203,128614` | Sweep | `12.000 s` | `1,058,444` | `-3.88` | `-17.06` | `0.00000` | — | `70.1 / 28.8 / 1.1` |
| `turbine_designs/Design_C_CC0_Only/idle_loop.wav` | `542582,565492` | Loop | `3.750 s` | `330,794` | `-6.08` | `-17.50` | `0.00571` | **`0.37×`** | `38.4 / 56.6 / 4.9` |
| `turbine_designs/Design_C_CC0_Only/load_loop.wav` | `565492,542582` | Loop | `3.750 s` | `330,794` | `-1.50` | `-17.19` | `0.00498` | **`0.19×`** | `32.3 / 57.3 / 10.4` |
| `turbine_designs/Design_C_CC0_Only/preview_sweep_12s.wav` | `542582,565492` | Sweep | `12.000 s` | `1,058,444` | `-1.44` | `-17.43` | `0.00000` | — | `35.2 / 57.1 / 7.7` |

*(Every loop's `seam / rms_step` ratio sits between **`0.07×` and `1.38×`** — endpoint transitions are mathematically smaller than or comparable to normal adjacent-sample oscillation. `turret_servo_loop.wav` has higher raw `seam = 0.06075` only because `71.7%` of its energy is `>2.5 kHz` high-frequency motor whine; its wrap ratio is `0.86×`.)*

---

## 3. Alternative Layered Turbine Designs (For Owner Listening Comparison)

- **Design A — `Design_A_M1A1_Hybrid`** *(CC0 + CC BY 4.0)*: `65%` authentic M1A1 plateau + `35%` Qantas APU (idle); `65%` Mustang C510 jet `+12%` + `35%` M1A1 `+22%` HPF `180 Hz` (load). Targets authentic Abrams character while softening `83 kbps` MP3 artifacts.
- **Design B — `Design_B_CleanAPU_Jet`** *(CC BY 4.0)*: `72%` Qantas APU + `28%` jet `-15%` LPF `650 Hz` (idle); `78%` jet `+10%` + `22%` APU `+20%` HPF `380 Hz` (load). Zero `83 kbps` MP3 source material — cleanest lossless origin.
- **Design C — `Design_C_CC0_Only`** *(100% CC0, zero attribution required)*: `72%` M1A1 plateau + `28%` `565492` `-12%` LPF `900 Hz` (idle); `55%` `565492` `+15%` + `45%` M1A1 `+22%` HPF `160 Hz` (load).

---

## 4. Shared Audio Clip Memory Budget Projection (`14`-clip Core Set)

Assuming Design A (or B/C) + compact startup + `1` shutdown + `1` track loop + `2` servo loops + `2` suspension creaks + `2` thuds + `3` surface loops (`51.91 s` total):

| Format / Unity Import Setting | Exact / Projected Bytes | MiB | vs `4.0 MiB` Target |
| --- | ---: | ---: | --- |
| Uncompressed `44.1 kHz / 16-bit` mono PCM (masters on disk) | `4,578,300 B` | **`4.366 MiB`** | Slightly over if *all* 14 kept uncompressed at 44.1 kHz |
| Projected `24 kHz / 16-bit` mono PCM (`Decompress On Load`) | `2,491,592 B` | **`2.376 MiB`** | **PASS (`59%` of budget)** |
| Estimated Vorbis `~96 kbps` (`Compressed In Memory`) | `~622,898 B` | **`~0.594 MiB`** | **PASS (`15%` of budget)** |

*Stage B2 recommendation:* Import startup/shutdown & `5–7 s` loops as Vorbis (`quality ~0.5`, `Compressed In Memory`) and tiny one-shots (`thud`, `suspension`) as `ADPCM`/`PCM` (`Decompress On Load`) — measure exact runtime decoded & compressed allocations in Unity Profiler during Stage B2!

---

## 5. Attribution Records (For Stage B2 `templates/ASSET_REGISTER.csv` & `StreamingAssets/LICENSES/`)

Full generated notice saved to `IronFrontier-Assets/Audio/Prepared/ATTRIBUTION_AUDIO.txt`. **Tracked `templates/ASSET_REGISTER.csv` was NOT edited** to preserve the `v0.14` baseline.

- **Attribution REQUIRED if selected (`CC BY 4.0`):**
  - `69203` — *Qantas City Flyer 670 - Preflight Idle.wav* by `digifishmusic`, [Freesound](https://freesound.org/people/digifishmusic/sounds/69203/), CC BY 4.0 (modified: slice, HPF, mono, loop crossfade, derived spool-down, Design A/B mix).
  - `128614` — *jetengine loop.aif* by `smidoid`, [Freesound](https://freesound.org/people/smidoid/sounds/128614/), CC BY 4.0 (modified: PCM WAV decode, HPF, mono, loop crossfade, pitch-shift, Design A/B mix).
- **No attribution legally required (`CC0 1.0`, provenance retained):** `542582` (`adr1911`), `565492` (`Jakegwizdak`), `121531` (`cognito perceptu`), `824121` (`derjuli`), `86234` (`nmscher`), `263620` (`zaneclampett`), `341069` (`seth-m`), `591079` (`orlandorizo`), `556042` (`Nox_Sound`).

---

## 6. Owner Local Playback Instructions (`afplay` — No Extra Software)

Run from the repository root in Terminal:

```bash
# 1. Compare the 3 layered turbine designs (12s each: idle -> accel -> load -> decel)
afplay IronFrontier-Assets/Audio/Prepared/turbine_designs/Design_A_M1A1_Hybrid/preview_sweep_12s.wav
afplay IronFrontier-Assets/Audio/Prepared/turbine_designs/Design_B_CleanAPU_Jet/preview_sweep_12s.wav
afplay IronFrontier-Assets/Audio/Prepared/turbine_designs/Design_C_CC0_Only/preview_sweep_12s.wav

# 2. Startup & derived shutdown one-shots
afplay IronFrontier-Assets/Audio/Prepared/oneshots/engine_startup_full.wav
afplay IronFrontier-Assets/Audio/Prepared/oneshots/engine_startup_compact.wav
afplay IronFrontier-Assets/Audio/Prepared/oneshots/engine_shutdown_derived_m1a1.wav
afplay IronFrontier-Assets/Audio/Prepared/oneshots/engine_shutdown_derived_apu.wav

# 3. Seamless loop check (plays each loop 3x back-to-back to listen for clicks/seams)
for f in \
  IronFrontier-Assets/Audio/Prepared/loops/track_roll_loop.wav \
  IronFrontier-Assets/Audio/Prepared/loops/track_clatter_hpf_loop.wav \
  IronFrontier-Assets/Audio/Prepared/loops/turret_servo_loop.wav \
  IronFrontier-Assets/Audio/Prepared/loops/barrel_servo_loop.wav \
  IronFrontier-Assets/Audio/Prepared/loops/surface_gravel_loop.wav \
  IronFrontier-Assets/Audio/Prepared/loops/surface_concrete_loop.wav \
  IronFrontier-Assets/Audio/Prepared/loops/surface_grass_loop.wav \
  IronFrontier-Assets/Audio/Prepared/turbine_designs/Design_A_M1A1_Hybrid/idle_loop.wav \
  IronFrontier-Assets/Audio/Prepared/turbine_designs/Design_A_M1A1_Hybrid/load_loop.wav
do
  echo ">>> LOOP x3: $f"
  afplay "$f"; afplay "$f"; afplay "$f"
done

# 4. Suspension & obstacle-contact one-shots
afplay IronFrontier-Assets/Audio/Prepared/oneshots/suspension_creak_01.wav
afplay IronFrontier-Assets/Audio/Prepared/oneshots/suspension_creak_02.wav
afplay IronFrontier-Assets/Audio/Prepared/oneshots/obstacle_thud_01.wav
afplay IronFrontier-Assets/Audio/Prepared/oneshots/obstacle_thud_02.wav
```

*(Quick tip: note `afplay` launches fresh processes so a tiny OS gap may occur between `afplay` invocations; for true sample-accurate looping, open any loop in QuickTime/Audacity/Unity during Stage B2 or press `Ctrl+C` to skip.)*

**Owner feedback requested:**
1. Preferred turbine design (`A: M1A1 Hybrid`, `B: Clean APU+Jet`, or `C: CC0-Only`).
2. Startup clip (`full 21.8s` vs `compact 11.5s`) and derived shutdown (`m1a1` vs `apu` — or request a dedicated CC-BY real shutdown like `434672` if derived pitch-drop feels artificial).
3. Track loop preference (`track_roll_loop` vs `track_clatter_hpf_loop` — note `121531` includes construction-vehicle engine bleed).
4. Surface realism (`gravel`, `concrete`, `grass`) and servo/creak/thud acceptability (especially whether `542582` `83 kbps` MP3 artifacts bother you on headphones).

---

## 7. Housekeeping — `scratch/AbramsImportValidation/` Archived & Deleted (`PASS`)

Archived before deletion to [docs/asset-prep/unity-validation/archive/](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/archive) (SHA-256 verified identical):

| File | SHA-256 |
| --- | --- |
| `ValidateAbramsImport.cs` | `314b497d7f7dfb2997d5b0bd68d07b6cec55b360c03d9be95965156d73bce7b5` |
| `ValidateAbramsImport.cs.meta` | `7397fd73e6b2ed89d075d18e6612ec75a5445f0d10fc453b6cfbd33eb815a70e` |
| `unity_validation6.log` | `f697af58e456c5c8b1723d3643ba067d525bad5f432ff21eb017bdb6b2734c25` |
| `unity_import_exception.txt` | `7ea4a3a6146939ac70c1c75cd4d0988f31b28fca2b9db3d45286691e69874d7b` |

Deleted `scratch/AbramsImportValidation/` (`1.5 GiB` reclaimed; `/System/Volumes/Data` now **`39 GiB` free**). Confirmed `ValidationOutput/` matched tracked `docs/asset-prep/unity-validation/` with zero missing files.
