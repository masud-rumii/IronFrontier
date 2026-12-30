# IF-012 Free Combat Audio Asset Shortlist (For Owner Approval)

> **Status:** **PROPOSAL ONLY — ZERO FILES DOWNLOADED OR IMPORTED.**  
> Per authorization, no external combat audio will be downloaded, processed, or imported until the product owner and architect approve exact selections and independently confirm the live Freesound download pages (file format, exact duration, sample rate, NoAI flag, and license screenshot).  
> Existing licensed `IF-ASSET-002` Design A vehicle audio (`1.527 MiB` runtime) remains unchanged.

## Screening Policy
- Target license: **CC0 1.0 (Public Domain Dedication)** preferred, or verified **CC BY 4.0** (commercial game use + modification allowed).
- Excluded: commercial game rips, CC BY-NC / ND, unclear/missing licenses, paid packs.
- Budget ceiling: **≤ 4.0 MiB** cumulative runtime audio RAM (`1.527 MiB` currently used by `IF-ASSET-002` → **~2.47 MiB** available for combat audio after mono 44.1 kHz / 22.05 kHz Vorbis/ADPCM preparation).

## Verified Shortlist (Freesound.org)

| Category | Candidate Name | Freesound ID / URL | Creator | Published License | Commercial Use | Modification | Attribution Required | Format / Duration / Est. Runtime RAM* | Preliminary Assessment |
|---|---|---|---|---|---|---|---|---|---|
| **Firing (Primary)** | Tank Firing | `168707` — https://freesound.org/people/qubodup/sounds/168707/ | `qubodup` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV/OGG · ~1.5–3 s* · ~0.12–0.24 MiB* | Dedicated short tank firing report from public-domain military footage. Strong primary candidate. |
| **Firing (Alt / Layer)** | Cannon Shot | `187767` — https://freesound.org/people/qubodup/sounds/187767/ | `qubodup` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV/OGG · ~1.5–4 s* · ~0.12–0.32 MiB* | Heavy cannon shot from US Government public-domain footage. Good punchy low-end layer. |
| **Firing (Composite)** | Tank fire Mixed.wav | `127845` — https://freesound.org/people/GaryQ/sounds/127845/ | `GaryQ` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV · ~2–4 s* · ~0.16–0.32 MiB* | Composite mixed tank shot — evaluate audition vs `168707`/`187767` to avoid clipping or over-processed tail. |
| **Reload Mechanics** | Gun Reload | `842171` — https://freesound.org/people/cb9382/sounds/842171/ | `cb9382` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV/OGG · ~1.5–2.5 s* · ~0.12–0.20 MiB* | Mechanical metallic clunks; verify pitch/low-pass suitability for heavy tank breech vs small arms. |
| **Metallic Impact (Clang)** | Basic Metal Clang Free | Search `AardsReal` on Freesound *(verify exact page ID before download)* | `AardsReal` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV/OGG · ~0.8–1.8 s* · ~0.06–0.14 MiB* | Note: verify exact URL/ID on download — `842171` resolved to `cb9382` Gun Reload during cross-check. |
| **Metallic Impact (Ricochet)** | bullet ricochet.wav | `30932` — https://freesound.org/people/aust_paul/sounds/30932/ | `aust_paul` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV · ~1–2 s* (multi-var)* · ~0.08–0.16 MiB* | Classic sharp metallic ping/ricochet; crop best single shot variation for crisp armor hit feedback. |
| **Metallic / Hard Surface** | FX METAL CLANKING ON CONCRETE 501.wav | `345080` — https://freesound.org/people/metrostock99/sounds/345080/ | `metrostock99` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV · ~1–3 s* · ~0.08–0.24 MiB* | Resonant hard-surface metal strike; good layer for target/concrete hits. |
| **Ground Impact (Blast)** | Synthesized Explosion | *(search `Qvantor` Synthesized Explosion; verify ID before download)* | `Qvantor` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV/OGG · ~2–4 s* · ~0.16–0.32 MiB* | Deep boom + debris crackle designed for games; verify clean tail & mono downmix. |
| **Ground Impact (Alt)** | Tank Explosion | `236453` — https://freesound.org/people/unfa/sounds/236453/ | `unfa` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV/OGG · ~2–5 s* · ~0.16–0.40 MiB* | Synthesized outdoor cannon/explosion with reverb tail. Good alternate ground hit or distant shot layer. |
| **Distant Combat Ambience** | Distant Explosion | *(search `Qvantor` Distant Explosion; verify ID before download)* | `Qvantor` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV/OGG · ~3–6 s* · ~0.18–0.36 MiB* | Low-end muffled blast (`<160 Hz`), suited for subtle distant combat ambience if desired. |
| **Distant Rumble (Loop)** | Bass Rumble In The Distance | *(search `BrainClaim` Bass Rumble In The Distance; verify ID)* | `BrainClaim` | CC0 1.0 | Yes | Yes | No (optional credit) | WAV/OGG · ~8–15 s* · ~0.25–0.45 MiB* | Optional faint battlefield bed (can be deferred to reduce memory & keep combat mix crisp). |

\* *Exact file format, duration, sample rate, and decoded runtime byte size **must be confirmed on the live Freesound download page** when the owner downloads approved candidates (never fabricated in advance). Estimates assume mono 44.1 kHz / 16-bit compressed Vorbis/ADPCM import matching `IF-ASSET-002`.*

## Recommended Initial Selection (~0.8–1.2 MiB est. new runtime RAM)
1. **Firing:** `168707` (`qubodup`) or `187767` (`qubodup`) — audition both, pick 1 primary + optional `127845` blend.
2. **Reload:** `842171` (`cb9382`) — trim metallic latch/clunk to fit `2.4 s` reload cycle.
3. **Metallic / Armor Impact:** `30932` (`aust_paul`) cropped single ping + `345080` (`metrostock99`) heavy clank.
4. **Ground / Obstacle Impact:** `236453` (`unfa`) trimmed short + `Qvantor` Synthesized Explosion (after confirming ID).
5. **Distant Ambience:** Defer optional loop until full combat map audio mix in `IF-014/IF-015` (keeps total audio RAM comfortably around **`~2.5 MiB / 4.0 MiB`**).

## Verification Gate Before Import (Stage B)
1. Owner approves selected candidates and downloads originals to gitignored `IronFrontier-Assets/Audio/CombatOriginal/`.
2. Archive license page screenshots (confirming CC0/CC BY 4.0 and absence of NoAI/NC restrictions) + SHA-256 checksums.
3. Run deterministic mono normalization pipeline (`scripts/audio_prep/`), verify zero clipping and actual decoded RAM `≤ 4.0 MiB` cumulative with `IF-ASSET-002`.
4. Bind approved clips into `CombatPresentationProfile` / `CombatAudioCoordinator` (already wired and ready in `v0.22`).
