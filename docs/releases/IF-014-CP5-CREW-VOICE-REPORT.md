# IF-014 CP5 — English Crew Voice Asset & Event Mapping Report (`IF-ASSET-011`)

- **Status:** `PASS` for English (`16/16` clips integrated, audible, zero overlap, zero clipping); **Bangla:** `PENDING` / explicitly deferred (`0` placeholder clips shipped, bilingual architecture preserved).
- **Source archive:** `IronFrontier-Assets/Audio/crew_voice.zip` (owner-supplied Speechma outputs; SHA-256 `c5cbca9b34dd40d0fe4f62ca0f76cc3039e18b8b67bb790ad81a0380aa7ef415`).
- **Originals preserved untouched:** `IronFrontier-Assets/Audio/CrewVoiceOriginal/en/` (gitignored).
- **Processed derivatives:** `IronFrontier-Assets/Audio/CrewVoicePrepared/en/` and `Game/Assets/IronFrontier/Audio/CrewVoice/en/` (referenced by `Game/Assets/IronFrontier/Resources/CrewVoiceBank.asset`).
- **Combined processed audition WAV:** `IronFrontier-Assets/Audio/CrewVoicePrepared/en/crew_en_audition_all16.wav` (`39.51 s`, peak `-3.00 dBFS`, `0` clips, SHA-256 `783b671804eda9b64505d5985fad1ade94fafcd93e33c45ff19ed7163de0997a`).
- **License evidence:** [SPEECHMA_TERMS_AND_PROVENANCE.md](../assets/licenses/IF-ASSET-011-SPEECHMA/SPEECHMA_TERMS_AND_PROVENANCE.md) (Speechma Terms Last updated Dec 29, 2026 — worldwide, non-exclusive, perpetual, royalty-free commercial license; no unauthorized voice cloning attested; zero runtime TTS or cloud dependency).
- **Runtime attribution bundled:** `Game/Assets/StreamingAssets/LICENSES/IF-ASSET-011-CREW-VOICE-ATTRIBUTION.txt`.
- **Processing profile:** `HybridIntercom_v1 (zero pitch shift; HPF 165Hz, -1.5dB@320Hz, +2.8dB@2.6kHz, LPF 6.8kHz, 10% soft warmth, 3:1 soft-knee comp, peak <= -3.0 dBFS)`.
- **Runtime audio memory (`VOICE-004`):** `CompressedInMemory` Vorbis `q=0.72` @ `32 kHz` mono (`~0.176 MiB` compressed RAM; cumulative vehicle `1.527` + combat `0.392` + crew `0.176` = **`~2.095 MiB`**, well under `4.000 MiB` cap; `1.874 MiB` if decoded PCM32k).

## Exact 16-Clip Mapping, Hashes, Levels & Direct Listening Verification

| Source File | Derivative File | Outcome | Src→Proc Dur | Peak (dBFS) | Active RMS | Clips | Spoken Line (Audition Verified) | Src SHA-256 (12) | Deriv SHA-256 (12) |
|---|---|---|---:|---:|---:|---:|---|---|---|
| `Successful hit 1.wav` | `crew_en_hit_damage_01.wav` | `hit_damage` | 2.30s → 2.21s | -0.92 → -3.00 | -15.21 → -17.99 | 0 | Beautiful shot! Right on target. | `eab2d5e90fef` | `101c5485e7f0` |
| `Successful hit 2.wav` | `crew_en_hit_damage_02.wav` | `hit_damage` | 1.90s → 1.72s | -0.81 → -3.00 | -17.05 → -20.46 | 0 | That's a solid hit! | `2aa0383c9118` | `6ff559894bfb` |
| `Missed shot 1.wav` | `crew_en_miss_01.wav` | `miss` | 1.66s → 1.51s | -0.97 → -3.00 | -16.31 → -17.37 | 0 | Damn! We missed. | `56143d512316` | `40ed6b682152` |
| `Missed shot 2.wav` | `crew_en_miss_02.wav` | `miss` | 2.54s → 2.40s | -0.86 → -3.00 | -16.00 → -19.19 | 0 | Missed the target! Steady now. | `e1ed2c70d25e` | `89503843a575` |
| `Hit without damage 1.wav` | `crew_en_no_damage_01.wav` | `no_damage` | 1.90s → 1.85s | -0.85 → -3.00 | -14.65 → -17.94 | 0 | No damage? Unbelievable! | `12fe8ee3d3b0` | `94add5d9aa2b` |
| `Hit without damage 2.wav` | `crew_en_no_damage_02.wav` | `no_damage` | 1.10s → 1.03s | -0.93 → -3.00 | -16.87 → -18.26 | 0 | That didn't hurt them. | `5cf5d1a1ad7a` | `6bbe2d758e54` |
| `Enemy destroyed 1.wav` | `crew_en_target_destroyed_01.wav` | `target_destroyed` | 2.30s → 2.22s | -0.90 → -3.00 | -16.10 → -19.58 | 0 | Target destroyed! Excellent work. | `27f60f3844c9` | `8e01411ff7f9` |
| `Enemy destroyed 2.wav` | `crew_en_target_destroyed_02.wav` | `target_destroyed` | 2.62s → 2.44s | -0.85 → -3.00 | -15.60 → -20.39 | 0 | Ha! That's one less to worry about. | `c75fc889ad87` | `b21a3d5e87d8` |
| `Player receives damage 1.wav` | `crew_en_player_damaged_01.wav` | `player_damaged` | 1.58s → 1.51s | -0.91 → -3.00 | -15.12 → -17.29 | 0 | We're hit! Stay sharp. | `0d2d7615abd8` | `b1b9507c5a14` |
| `Player receives damage 2.wav` | `crew_en_player_damaged_02.wav` | `player_damaged` | 2.21s → 2.17s | -0.89 → -3.00 | -15.80 → -17.24 | 0 | We've taken a hit! Hold it together. | `a252aa93fa55` | `d93d10728ffe` |
| `Player vehicle destroyed 1.wav` | `crew_en_player_destroyed_01.wav` | `player_destroyed` | 2.45s → 2.14s | -0.77 → -3.00 | -14.32 → -16.53 | 0 | We're done! Vehicle disabled. | `9540ab4b539d` | `6ca1b702e2e0` |
| `Player vehicle destroyed 2.wav` | `crew_en_player_destroyed_02.wav` | `player_destroyed` | 2.21s → 2.16s | -0.92 → -3.00 | -15.54 → -18.38 | 0 | That's it crew! We're out of action. | `0a1cfb8f1eb1` | `4d7e23db6ce6` |
| `Reload complete 1.wav` | `crew_en_reload_ready_01.wav` | `reload_ready` | 1.90s → 1.84s | -0.89 → -3.00 | -14.17 → -18.23 | 0 | Loaded! Ready to fire. | `44b484ddd0e0` | `ae3151e290ff` |
| `Reload complete 2.wav` | `crew_en_reload_ready_02.wav` | `reload_ready` | 0.77s → 0.73s | -0.36 → -3.00 | -14.60 → -16.56 | 0 | We're ready. | `346ac8c0c230` | `d0dd80729d79` |
| `Respawn 1.wav` | `crew_en_respawned_01.wav` | `respawned` | 2.62s → 2.50s | -0.66 → -3.00 | -14.83 → -18.59 | 0 | We're back in action! Let's move. | `256f203f05cc` | `638eb585ca24` |
| `Respawn 2.wav` | `crew_en_respawned_02.wav` | `respawned` | 2.45s → 2.29s | -0.89 → -3.00 | -15.14 → -17.64 | 0 | Crew ready! Let's make it count. | `7033c202f37f` | `2e4a74658e00` |

> Mild profanity note: `crew_en_miss_01.wav` says "Damn! We missed." Flagged for owner preference prior to commercial release.

## Coordinator Rules & Runtime Verification
- **No consecutive repeats:** Fixed subtle bug where cooldown-rejected `ReloadReady` mutated `_lastVariantIndex` prior to `TrySubmit`; split into `PeekNextVariant` + `CommitVariant` (unit-tested in `IF014Checkpoint5EditModeTests`).
- **No overlaps / priority / stale rejection:** Single 2D cockpit `AudioSource` registered with `VehicleAudioBudgetCoordinator`; `PlayerDestroyed (100) > TargetDestroyed (90) > PlayerDamaged (80) > HitDamage (70) > NoDamage (60) > Miss (50) > Respawned (40) > ReloadReady (20)`; stale generations and pre-reset timestamps rejected (`RejectedStale`).
- **Removed firing-reset bug:** Removed erroneous `_crewVoice.ClearAndReset()` call inside `CombatTrainingController` shot firing path.
- **Multiplayer local attribution:** Wired `CrewVoiceCoordinator` into `CombatNetworkSessionController` strictly on `IsOwner` local-player events (`HitDamage`, `TargetDestroyed`, `NoDamage`, `Miss`, `PlayerDamaged`, `PlayerDestroyed`, `ReloadReady`, `Respawned`).
- **In-engine 16/16 audition verified:** `Tools/QA/Reports/if014-cp5-final-audition/om_mix.wav` (`38.55 s`, peak `-5.37 dBFS`, `0` clips, `16/16` events logged).
- **Continuous showcase listening verified:** `Tools/QA/Reports/if014-cp5-showcase/om_mix.wav` (`91.71 s`, peak `-4.53 dBFS`, `0` clips, `10` live cues heard clearly above Design C cannon, turbine hum, breech latch, and explosion). Note: `PlayerDamaged` and `PlayerDestroyed` in showcase used explicitly labeled dev test hooks; `HitDamage`, `TargetDestroyed`, `NoDamage`, `ReloadReady` (`×4`), and `Miss` (prior run `02 -> 01`) used ordinary gameplay projectile/target events.
- **Owner listening gate (`G10`):** Subjective owner listening approval remains `PENDING`.
