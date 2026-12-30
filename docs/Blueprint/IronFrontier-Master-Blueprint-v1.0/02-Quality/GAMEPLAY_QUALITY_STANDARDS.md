# Gameplay and presentation acceptance standards
Use these stable anchor/subrequirement IDs and concrete checks in milestone specs. Numeric tolerances below are initial engineering proposals unless already an accepted baseline; calibrate on actual hardware and freeze before implementation. Subjective judgments must be explicitly reviewed, not inferred from test success.

| ID | Acceptance requirement | Automatic / actual evidence |
|---|---|---|
| MOVE-001 | Existing Agile C acceleration/turn/brake/contact response preserved; no visible slide on flat | Compare accepted recorded input traces; native flat route |
| MOVE-002 | Tracks and wheel motion follow visual movement; hull/suspension react smoothly to terrain; no ground penetration or hovering beyond approved tolerance | Terrain route, telemetry, side-view recording; owner weight check |
| MOVE-003 | No visual animation influences authoritative movement or collision | State comparison with presentation enabled/disabled |
| CAM-001 | Smooth third-person orbit and zoom with responsive input and stable horizon | Repeated input route, camera transform trace, capture |
| CAM-002 | Camera avoids solid geometry and recovers after obstruction; no near-wall clipping or invalid transforms | Generic obstruction fixtures at several zooms, screen evidence |
| CAM-003 | Gunner transitions preserve intended game aim; no duplicate listener; shake bounded and decoupled from authority | Mode changes while moving/firing; one listener and state equality |
| FIRE-001 | One confirmed fictional firing event schedules corresponding audio/flash/recoil once; no denied or duplicate event triggers | Shared event IDs, event timeline, duplicate/stale tests |
| FIRE-002 | Perceived heavy, natural recoil and recovery with non-disruptive camera response; no snapping | Native slow review + normal speed recording; owner rating |
| FIRE-003 | Muzzle flash briefly illuminates locally; smoke expands, fades and clears; no opaque quads or magenta | Rendered multi-frame captures, peak light/particle counts |
| FIRE-004 | Audio/VFX dispatch same presentation frame where practical; record exceptions; validate actual AV onset separately | Monotonic event stamps plus capture with audio; proposed AV onset difference <= 50 ms, calibrate before use |
| FIRE-005 | Own/remote presentation follows same event semantics; effects deduplicate across reset/respawn | Actual 3-process logs and native captures |
| AUD-001 | Compare three prepared, loudness-matched original palettes: A mechanical, B cinematic, C hybrid; owner chooses or explicitly delegates | Same sequence and monitoring volume, WAV previews, loudness/peak data |
| AUD-002 | No clipping, excessive startup, or abrupt gain discontinuities; firing remains distinguishable without overpowering voice | Digital peak/clipped sample checks, actual mix capture, listening; proposed peak <= -1 dBFS on captured mix |
| AUD-003 | Local/distant and camera perspective feel coherent; environmental acoustic variation configurable, not full simulation | Position/camera matrix, spatial playback checks, actual recordings |
| AUD-004 | Master, vehicle, combat and crew gains/mute independent and persisted; pause/focus behavior correct | Settings isolation tests; native audio checks |
| AIM-001 | Reticle/aim state/range correct and responsive; preserve approved MinimalDynamic | Fixed fixtures and input recordings, target-range consistency |
| AIM-002 | Indicators belong to correct vehicle; visibility respects game occlusion policy; no accidental through-wall reveal | Two-vehicle overlap/occlusion and moving camera cases |
| VFX-001 | Fictional surface-dependent impacts distinct (metal, ground, concrete); one valid result produces feedback; miss does not invent target hit | Generic surface fixtures, captured frames, event correlation |
| VFX-002 | Destroyed appearance distinct: flash/fire/smoke, blackened wreck, expiry; no effects on surviving shared material | Simultaneous lifecycle scenarios and screenshots/recording |
| VFX-003 | Effects bounded, pooled, clean on reset/respawn/disconnect; no debris gameplay damage | Resource counts and repeated lifecycle, compare authority state |
| VOICE-001 | Accurate outcome from final authoritative game event (confirmed hit, miss, no damage, destruction, received hit); no false success | Outcome truth table, duplicates, late result and reset tests |
| VOICE-002 | Natural original Bangla and English, short intelligible lines; selected language and fallback documented | Fluent listening review, clip inventory and licenses |
| VOICE-003 | Priority, cooldown, deduplication and interruption; no repetitive reload spam; no stale voice after reset | Event burst/queue tests and mixed audio recording |
| VOICE-004 | Crew gain/mute independent; no runtime paid/cloud dependency; audio budget measured | Offline launch, settings tests, memory report |
| PLAY-001 | Training exercises teach driving, camera, targeting, damage and recovery with clear prompts and completion | Start-to-finish native run; manual beginner check |
| UI-001 | MinimalDynamic HUD preserved, readable in supported resolution; clear state and no input obstruction | Resolution/state screenshot matrix and functional tests |
| ENV-001 | Small local scene has cohesive scale, plausible materials and varied surface/terrain/lighting; no obvious placeholder presentation in hero review areas | Native route, day lighting capture, local owner review |

## Voice outcome rules
Only use game outcomes actually available. A confirmed hit with damage can say "Good hit!"; confirmed no-damage says "No damage confirmed." A miss is emitted only when the game knows the outcome, not merely because no response arrived. Destruction supersedes lower-priority messages; damage received distinct from damage inflicted. Reload ready optional and rate limited; target acquisition must not reveal information the player cannot legitimately see. Victory/defeat reserved for match milestones. Example Bangla originals: “সরাসরি আঘাত!”, “লক্ষ্যভ্রষ্ট হয়েছে!”, “প্রস্তুত!”, “মিশন সফল!”; owner/fluent reviewer approves wording and pronunciation. Do not copy reference recordings or clone a specific person's voice without rights.

## Subjective rubric
Rate each applicable dimension 1–5: 1 broken/obviously artificial, 2 distracting, 3 coherent but needs refinement, 4 convincing and enjoyable, 5 excellent for target scope. Dimensions: weight, camera responsiveness, audio character, synchronization, impact clarity, smoke/destruction, voice naturalness, environment identity, UI readability. Proposed acceptance: each core dimension in milestone >=4 from owner or explicitly approved reviewer; no unresolved P0/P1. A score is not a claim of parity with the reference game. Compare to accepted baseline and record a sentence of reasoning. Keep reduced-shake and volume controls available; no requirement to make the experience uncomfortable.
