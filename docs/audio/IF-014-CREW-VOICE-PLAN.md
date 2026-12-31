# IF-014 — English & Bangla Crew Voice Assessment, Script & Truth Table (`VOICE-001`–`004`)

## 1. Honest Commercial Licensing Assessment (`VOICE-002` — **`BLOCKED`** Pending Owner Source Decision)

| Candidate Source | Language Quality | Commercial Redistribution Rights | Cost | Verdict |
|---|---|---|---|---|
| **macOS `say` system TTS (`Piya bn_IN`, `Daniel en_GB`, `Samantha en_US`)** | Synthetic TTS; `Piya` is `bn_IN` (West Bengal Indian Bangla accent, robotic prosody) — NOT natural Bangladeshi Bangla acting | **NOT CLEARED.** Apple macOS Software License Agreement governs system voices for personal/system use and does **not** grant commercial redistribution rights for standalone game audio clips | `$0` | **REJECTED for shipping.** Used only in gitignored `IronFrontier-Assets/Audio/VoicePrototypes_NonShippable/` strictly for timing/duration/cadence prototyping (never imported into `Game/`). |
| **Owner / volunteer original recordings (Dhaka Bangla + English)** | Authentic natural Bangladeshi Bangla & English delivery with real crew urgency | **CLEARED** if signed/confirmed release from speaker(s) assigning commercial game use (or CC0 1.0) | `$0` | **RECOMMENDED.** Highest quality, zero legal ambiguity, full ownership. |
| **Verified open-weight / CC-licensed neural TTS (local offline, e.g., Piper / Coqui)** | Must be verified per model AND per voice dataset license (many checkpoints are CC BY-NC / research-only!) | Requires separate model + training-data + output license audit before approval | `$0` | **Not installed / not approved.** Do not download without explicit architect + owner approval. |
| **Paid cloud TTS / ElevenLabs / Azure** | High | Commercial tiers paid | `> $0` | **EXCLUDED** by zero-cost policy and no-runtime-cloud-API rule. |

> [!WARNING]
> **Status:** `VOICE-002` (production crew voice clips) is honestly **`BLOCKED`** until the product owner approves and provides either (a) original recorded Bangla + English voice clips or (b) an explicitly licensed zero-cost commercial source. No synthetic macOS `say` output will ever be disguised as a completed feature or bundled inside `Game/`.

---

## 2. Authoritative Outcome Truth Table (`VOICE-001` & `VOICE-003`)

Match victory/defeat lines are **explicitly reserved** for the later match system.

| Outcome ID | Authoritative Trigger Source | Priority | Cooldown (s) | Dedup Key | Interrupts Lower? | Allowed on Ambiguous / Timeout? |
|---|---|---|---|---|---|---|
| `player_destroyed` | Local `VehicleLifecycleStateMachine` → `Destroyed` | 100 | 3.0 | `(entityId, gen, eventId)` | Yes (clears queue) | **No** |
| `target_destroyed` | Confirmed hit event with `TargetDestroyed == true` | 90 | 1.5 | `(targetId, gen, eventId)` | Yes | **No** |
| `player_damaged` | Confirmed authoritative hit where `victim == local` and `damage > 0` | 80 | 2.0 | `(entityId, gen, eventId)` | Yes (< 80) | **No** |
| `hit_damage` | Confirmed authoritative hit where `attacker == local` and `damage > 0` | 70 | 1.2 | `(attackerId, eventId)` | Yes (< 70) | **No** |
| `no_damage` | Confirmed authoritative hit where `attacker == local` and `damage == 0` (ricochet / non-penetration) | 60 | 1.5 | `(attackerId, eventId)` | No | **No** |
| `miss` | Explicit authoritative shot resolution `CombatHitKind.Miss` / terrain / obstacle (never network silence!) | 50 | 2.0 | `(attackerId, eventId)` | No | **No — never infer from timeout** |
| `respawned` | Local lifecycle `Respawning` → `Active` | 40 | 4.0 | `(entityId, gen)` | Yes | **No** |
| `reload_ready` | Local `ReloadState` transition `Reloading` → `Ready` (throttled) | 20 | 8.0 | `(entityId, reloadSeq)` | No | **No** |

All pending/queued voice cues are cleared immediately on **F5 reset**, **disconnect**, **respawn**, or **scene unload**.

---

## 3. Recording Script — English & Bangladeshi Bangla (Short, Natural, Fictionalized)

Recommended recording spec: mono WAV, `44.1 kHz` / `16-bit` (or `24-bit`), dry close-mic (no heavy reverb), `-6` to `-3 dBFS` peaks, ~`0.6–1.6 s` per clip, `2` short takes per outcome = `16` clips per language (`32` total).

| Outcome ID | English Take A | English Take B | Bangla Take A (Draft — Owner/Fluent Review) | Bangla Take B (Draft — Owner/Fluent Review) |
|---|---|---|---|---|
| `hit_damage` | *"Good hit!"* | *"Target damaged."* | *"সরাসরি আঘাত!"* | *"টার্গেটে লেগেছে!"* |
| `miss` | *"Missed!"* | *"Shot went wide."* | *"লক্ষ্যভ্রষ্ট হয়েছে!"* | *"বাইরে গেছে!"* |
| `no_damage` | *"No damage confirmed."* | *"Round bounced off."* | *"ক্ষতি হয়নি।"* | *"গোলা ফসকে গেছে।"* |
| `target_destroyed` | *"Target destroyed!"* | *"Enemy knocked out!"* | *"টার্গেট ধ্বংস!"* | *"শেষ করে দিয়েছি!"* |
| `player_damaged` | *"We're hit!"* | *"Hull took damage!"* | *"আমরা আঘাত পেয়েছি!"* | *"ট্যাংকে লেগেছে!"* |
| `player_destroyed` | *"Vehicle lost!"* | *"We're knocked out!"* | *"ট্যাংক ধ্বংস হয়েছে!"* | *"বাইরে বেরোও!"* |
| `reload_ready` | *"Loaded."* | *"Ready to fire."* | *"প্রস্তুত!"* | *"লোড হয়েছে!"* |
| `respawned` | *"Back in action."* | *"Vehicle ready."* | *"আবার প্রস্তুত!"* | *"মাঠে ফিরলাম!"* |

---

## 4. Runtime Audio Memory Estimate vs `4.000 MiB` Budget (`VOICE-004`)

- Current `v0.24` runtime audio memory: **`1.913 MiB`** (`1.527 MiB` Abrams Design A + `0.386 MiB` Combat/Destruction).
- Remaining headroom inside `4.000 MiB`: **`2.087 MiB`**.
- `32` voice clips × `~1.1 s` avg = `~35.2 s` total audio:
  - As **uncompressed PCM (`24 kHz` mono 16-bit)**: `35.2 × 48,000 B = 1.690 MB (1.611 MiB)` → cumulative `3.524 MiB` (**fits** under `4.000 MiB`!).
  - As **`CompressedInMemory` Vorbis `q=0.55` (`~48 kbps` mono)**: `~0.211 MB (0.201 MiB)` → cumulative **`2.114 MiB`** (**comfortable** margin, keeping crisp voice intelligibility — verify per-clip after recording!).
