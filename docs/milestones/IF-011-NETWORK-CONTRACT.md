# IronFrontier — IF-011 / `v0.20` Combat Networking Wire Contract *(Final Draft For Architect Review)*

**Status:** **APPROVED WITH ARCHITECT AMENDMENTS (2026-12-29) — IMPLEMENTING ON `if-011/combat-health-damage`**  
**Date:** `2026-12-29`  
**Branch:** `if-011/combat-health-damage` (branched from accepted `main` tag **`v0.18.4`** @ `76f9d49`)  
**Offline Baseline (Accepted):** `205 / 205` tests PASS (`115` EditMode, `90` PlayMode), `v0.20/IronFrontier.app` (`626.0 FPS` combat-bench, `439.5 FPS` abrams-bench `10v`, `0.0 B/f` sim/pres GC).

**Frozen Phase 2 Vehicle DTOs (Unchanged Byte-for-Byte):**
- `TrackedVehicleCommandNet`: **`21 bytes`** (`SerializedByteSize = 21`) — `u32 Sequence + f32 Throttle + f32 Steer + u8 Flags + f32 DesiredAimYawWorldDeg + f32 DesiredAimPitchWorldDeg`.
- `TrackedVehicleStateNet`: **`61 bytes`** (`SerializedByteSize = 61`) — existing quantized pose, velocity, turret/barrel, wheel compression, and metadata snapshot.

All new combat DTOs below use tight, unpadded little-endian NGO `FastBufferWriter` / `FastBufferReader` serialization via `BufferSerializer<T>.SerializeValue` (zero struct padding, zero Unity reference types).

---

## 1. Reliable Preservation of Individual Player Clicks (`CombatFireIntentNet`)

### 1.1 Why `Unreliable` Instead of `Reliable`?
- **`Reliable` risks head-of-line (HoL) blocking and phantom shots:** If a single `Reliable` fire RPC packet drops on a lossy link, the transport stalls subsequent combat intents and later delivers a stale click seconds after the player released the button — firing an unintended shot in an empty direction or after rounding a corner.
- **`Unreliable` + redundant edge counter (`FirePressId`) solves both problems:**
  - Each fresh `LMB` press increments a monotonic **`uint16 FirePressId`** (`1, 2, 3, ...`, wrapping `65535 → 1` or mod `65536` via signed delta).
  - After a single click, the client keeps `FlagHasFreshPress = 1` and echoes that same `FirePressId` inside **`CombatFireIntentNet`** for **`6` consecutive `60 Hz` ticks (`100 ms`)** (or until the client receives an authoritative `CombatShotEventNet` / `VehicleHealthSnapshotNet` advancing past that tick).
  - **Packet-loss resilience:** Even **`5` consecutive dropped packets (`83%` burst loss)** within `100 ms` still deliver the single click reliably with **zero HoL blocking**.
  - **Zero double-fire:** The server tracks `LastProcessedFirePressId` (`uint16`) per client. Once `FirePressId` `N` is accepted (or rejected as `Reloading` / `Disabled` / `BarrelObstructed`), the remaining redundant copies see `unchecked((short)(pressId - lastPressId)) <= 0` and are silently ignored without double-firing or inflating error counters.
  - **No phantom delayed shots:** If a click arrives while the server weapon is `Reloading`, `Disabled`, or `Neutralized`, it is **never queued**; the player must click again (or hold `LMB` with `allowHeldAutoFire = true`) when `Ready`.
  - **Complete loss caveat (explicit):** A complete loss of **all `6` redundant messages** (total packet blackout `> 100 ms`) **can result in a missed single click**. This bounded `Unreliable` redundancy is accepted for current development scope because it eliminates head-of-line blocking and phantom post-lag shots.
  - **Input lifecycle & acknowledgement isolation:**
    - `FirePressId` (`uint16`) starts at `0` (meaning "no click yet"); first active click sends **`1`**, wrapping **`65535 → 1`** (skipping reserved `0`). Same skip-zero rule applies to `EventId`, `ProjectileId`, and `CombatEntityId` (`uint.MaxValue → 1`).
    - Held-input timeout: server clears `FireHeld` automatically if no valid `CombatFireIntentNet` arrives within **`250 ms`**.
    - Focus loss, button release (`FireHeld = false`), disconnect, and arena reset immediately clear the client's pending press latch & redundancy window.
    - Pending `FirePressId` echo stops early **only** upon receiving an authoritative **`CombatShotEventNet` matching the owning shooter** (or after all `6` ticks elapse) — **never** terminated by unrelated health snapshots or another player's events.

---

## 2. Exact DTO Field Definitions & Serialization Sizes

### 2.1 `CombatFireIntentNet` — Client → Server (`Unreliable`, **`10 bytes`** exact)
Client transmits **intent only** — never muzzle pose, world target, projectile velocity, team ID, damage, hit claim, or sender identity (ownership is resolved strictly from NGO `RpcParams.Receive.SenderClientId`).

| Offset | Field | Type | Size | Rules / Validation |
|---:|---|---|---:|---|
| `0` | `Sequence` | `uint32` | `4 B` | Monotonic per-client input sequence (`RFC-1982` wrap-safe) |
| `4` | `FirePressId` | `uint16` | `2 B` | Monotonic fresh-click counter (`0` = no click yet; redundant over `6` ticks) |
| `6` | `ClientTickHint` | `uint16` | `2 B` | Advisory diagnostic tick only (never used for lag-comp authority) |
| `8` | `ProtocolVersion` | `uint8` | `1 B` | Must equal `CombatProtocolVersion` (`1`) |
| `9` | `Flags` | `uint8` | `1 B` | `bit 0`: `HasFreshPress`, `bit 1`: `FireHeld`; **`bits 2–7` MUST be `0`** (`AllowedFlagsMask = 0x03`) |
| **Total** | | | **`10 B`** | `60 Hz` cap = `600 B/s` max per client (burst limit: `12` msgs / `100 ms`) |

### 2.2 `CombatShotEventNet` — Server → All Clients (`Reliable`, **`28 bytes`** exact)
Authoritative shot confirmation. Clients spawn cosmetic tracers **only** upon receiving this event — never via local speculative prediction.

| Offset | Field | Type | Size | Notes |
|---:|---|---|---:|---|
| `0` | `ProjectileId` | `uint32` | `4 B` | Monotonic non-zero server projectile ID |
| `4` | `ShooterEntityId` | `uint32` | `4 B` | Session-lifetime mapped entity ID (`≥ 1000` for player vehicles) |
| `8` | `MuzzlePosX/Y/Z` | `float32 × 3` | `12 B` | Authoritative server muzzle world position at fire tick (must be finite) |
| `20` | `DirYawQ` | `uint16` | `2 B` | Quantized world yaw `[0, 360)` (`~0.00549°/step`) |
| `22` | `DirPitchQ` | `int16` | `2 B` | Quantized world pitch `[-89, +89]` (`~0.00272°/step`) |
| `24` | `ReloadDurationMs` | `uint16` | `2 B` | Server reload duration (default `2400 ms`) |
| `26` | `SpeedMpsQ` | `uint16` | `2 B` | Quantized launch speed `[0, 500] m/s` (`~0.00763 m/s/step`) |
| **Total** | | | **`28 B`** | Ordered per shooter; client ignores `ProjectileId == 0` or duplicate `ProjectileId` |

### 2.3 `CombatHitEventNet` — Server → All Clients (`Reliable`, **`32 bytes`** exact)
Authoritative impact and damage outcome. **Explicitly resolves the earlier `24 B` vs `32 B` inconsistency:** with three `float32` world-space impact coordinates (`12 B`), the exact unpadded size is **`32 bytes`**, not `24 bytes`. Clients **never** compute damage, decrement HP, or declare defeat independently.

| Offset | Field | Type | Size | Notes |
|---:|---|---|---:|---|
| `0` | `EventId` | `uint32` | `4 B` | Monotonic non-zero server combat event ID (wrap-safe dedupe) |
| `4` | `ProjectileId` | `uint32` | `4 B` | Links hit to active cosmetic tracer (retires matching tracer immediately) |
| `8` | `AttackerEntityId` | `uint32` | `4 B` | `0` = environment/system |
| `12` | `TargetEntityId` | `uint32` | `4 B` | `0` = terrain/non-entity environment; `1–6` = practice targets; `≥ 1000` = vehicles |
| `16` | `HitPointX/Y/Z` | `float32 × 3` | `12 B` | Exact server-resolved world impact position (finite) |
| `28` | `AppliedDamage` | `uint16` | `2 B` | Clamped damage actually subtracted (`0` for terrain / already-neutralized) |
| `30` | `HitKind` | `uint8` | `1 B` | `CombatHitKind` enum (`0..5`) |
| `31` | `Flags` | `uint8` | `1 B` | `bit 0`: `BecameNeutralized`, `bit 1`: `IsTargetVehicle`; **`bits 2–7` MUST be `0`** (`AllowedFlagsMask = 0x03`) |
| **Total** | | | **`32 B`** | Clients deduplicate via `64`-entry `(AttackerEntityId, EventId)` ring buffer |

### 2.4 `VehicleHealthSnapshotNet` — Server → All Clients (`Unreliable` `10 Hz` / `Reliable` baseline, **`20 bytes`** exact)
Unified entity health and reload synchronization for both player vehicles and practice targets.

| Offset | Field | Type | Size | Notes |
|---:|---|---|---:|---|
| `0` | `ServerTick` | `uint32` | `4 B` | Authoritative server simulation tick |
| `4` | `EntityId` | `uint32` | `4 B` | Stable match-lifetime `CombatEntityId` |
| `8` | `CurrentHp` | `uint16` | `2 B` | Bounded `[0, MaxHp]` |
| `10` | `MaxHp` | `uint16` | `2 B` | Default `1000` (vehicle) / `500` (practice target) |
| `12` | `ReloadRemainingMs` | `uint16` | `2 B` | Authoritative remaining reload (`0` when `Ready`) |
| `14` | `ReloadDurationMs` | `uint16` | `2 B` | Authoritative reload duration (`2400`) |
| `16` | `TeamId` | `uint8` | `1 B` | `0` = neutral target; `1..3` = player teams |
| `17` | `Role` | `uint8` | `1 B` | `EntityCombatRole` (`0` = Vehicle, `1` = PracticeTarget) |
| `18` | `HealthStatus` | `uint8` | `1 B` | `EntityHealthStatus` (`0` = Alive, `1` = Neutralized) |
| `19` | `ReloadStateAndFlags` | `uint8` | `1 B` | `bits 0–1`: `ReloadState` (`0..2`), `bit 2`: `IsBaselineSync`, `bits 3–7`: reserved (`0`) |
| **Total** | | | **`20 B`** | `3` vehicles × `10 Hz` = `600 B/s` Host TX; targets sent on change / join / reconnect |

---

## 3. Duplicate & Delayed Event Handling
- **Server (`CombatFireIntentNet`):**
  - Drop stale/out-of-order `Sequence` (`unchecked((int)(seq - lastSeq)) <= 0`) and increment `StaleOrDuplicate`.
  - Redundant `FirePressId` copies (`unchecked((short)(pressId - lastPressId)) <= 0`) are ignored cleanly (not counted as malicious invalid RPCs so normal loss-recovery echoes never look like attacks).
  - Delayed presses arriving when weapon is `Reloading`, `Disabled`, or `Neutralized` are rejected immediately and never queued.
- **Server (`EntityHealthSimulator`):**
  - Fixed `64`-entry ring buffer of `(AttackerId, EventId)` matches offline IF-011 identically.
- **Client (`CombatHitEventNet` & `CombatShotEventNet`):**
  - Fixed `64`-entry ring buffer of `(AttackerEntityId, EventId)` guarantees replayed/reordered events never double-spawn `-250` popups, hit markers, or vignette pulses.
  - Matching `ProjectileId` ring (`64` entries) prevents duplicate cosmetic tracers.
- **Bounded replay protection (explicit scope):** The fixed `64`-entry `(AttackerEntityId, EventId)` ring buffer provides **bounded short-window replay protection only**, *not* unlimited lifetime replay protection. It is paired with monotonic `lastAcceptedSeq` / `lastAcceptedTick` watermarks, stale-event rejection, and cleanup on disconnect/reset. Retired entity IDs are capped (`MaxRetiredIds = 256` FIFO) so session bookkeeping remains strictly `O(1)` bounded across arbitrary connect/disconnect cycles.
- **Same-tick & baseline freshness ordering:**
  - `Reliable` state snapshots are FIFO-ordered by NGO and **always** apply in arrival order even when two state changes happen in the **same `ServerTick`** (e.g., shot commit + simultaneous incoming damage).
  - `Unreliable` periodic `10 Hz` snapshots are dropped when `unchecked((int)(snap.ServerTick - lastAppliedTick)) <= 0` so a periodic unreliable packet can **never** overwrite a newer or same-tick reliable event.
  - `IsBaselineSync = 1` applies **only** when the client has no prior state for that entity **or** when `ArenaResetEpoch` advances — a delayed baseline packet can **never** overwrite newer state.
- **Entity mapping availability:** Vehicle `CombatEntityId` is replicated via `NetworkVariable<uint>` (guaranteed before/with `OnNetworkSpawn`) and targets use fixed scene IDs `1..6`, so mappings are present before dependent `CombatShotEventNet`, `CombatHitEventNet`, or `VehicleHealthSnapshotNet` events process. Unknown entity IDs are safely ignored/counted (zero crashes).
- **Explicit arena-reset boundary (`ArenaResetEpoch`):** Dev-only Host `F5` emits a `Reliable` `CombatArenaResetClientRpc(uint32 newEpoch)`. Both server and clients clear projectiles, visual tracers, hit popups, vignette, input latches, pending `FirePressId`, and dedupe rings, and drop any late message from an older epoch.
- **Reconnect policy scope:** Fresh-vehicle reconnect (`1000 HP`, new `CombatEntityId`) is explicitly a **development-only `IF-011` policy**. Competitive reconnect (persisting HP/cooldown/identity across disconnects) requires separate design in **Phase 6**.

---

## 4. Health & Reload State Synchronization
- **Server is sole authority** for `CurrentHp`, `MaxHp`, `HealthStatus`, `ReloadState`, and `ReloadRemainingMs`.
- **Publish cadence:**
  - Vehicles: **`10 Hz` `Unreliable`** `VehicleHealthSnapshotNet` + immediate **`Reliable`** snapshot on damage, neutralization, shot commit, join, and reconnect.
  - Practice targets: event-driven **`Reliable`** snapshot on damage, neutralization, join, reconnect, and `F5` arena reset (zero idle bandwidth for untouched targets!).
- **Client reload smoothing:** Between snapshots, the owning client steps its display-only reload countdown locally using `Time.unscaledDeltaTime`, clamped to `[0, ReloadDurationMs]`. On each authoritative snapshot:
  - If `ReloadState` differs, snap immediately to server state.
  - If `|localRem - serverRem| > 120 ms`, snap smoothly to `serverRem`.
  - Clients **never** fire based on local countdown alone; `Ready` only unlocks local feedback while the server validates actual cooldown.
- **Hit-event vs snapshot ordering:** If a `CombatHitEventNet` arrives slightly ahead of the updated `VehicleHealthSnapshotNet`, clients play the `-250` popup / hit flash immediately from the authoritative hit event without locally mutating authoritative HP state past the server snapshot.

---

## 5. Initial Connection & Reconnection Behaviour
- **Connection approval (`HandleConnectionApproval`):**
  - Validates `CombatProtocolVersion == 1` in `ConnectionData`, session capacity (`≤ 3` players), and clear spawn slot (`TrySelectSafeSpawnPosition`).
  - Assigns deterministic `TeamId` and fresh monotonic `CombatEntityId` (`≥ 1000`).
- **Initial join baseline:** Server transmits one `Reliable` `VehicleHealthSnapshotNet` (`IsBaselineSync = 1`) for **every** live vehicle + **every** practice target (`3 + 6 = 9` messages = `180 B` total).
- **Silent application rule:** On `IsBaselineSync = 1`, clients populate HP bars, neutralized target dims/tilts, and reload states **silently** — zero hit flashes, zero `-250` popups, zero red vignette pulses — and clear local dedupe buffers.
- **Mid-match reconnect:**
  - Disconnecting marks the old vehicle `CombatEntityId` **retired** (never reused; in-flight hits targeting retired IDs resolve as `0` damage no-op).
  - Reconnecting player receives a **fresh** vehicle (`1000 / 1000 HP`, `Alive`, `Ready`, **new** `CombatEntityId`) plus silent `IsBaselineSync = 1` snapshots for every existing vehicle's and practice target's **current** HP/status (damaged/neutralized targets stay damaged/neutralized — reconnecting never heals the arena).

---

## 6. Entity Identifier Lifetime & Sequence Wraparound
- **ID allocation (server-owned, never reused within session):**
  - `0`: reserved (none / terrain / environment / system).
  - `1..999`: static scene entities (practice targets `Target_01`–`Target_06` use `1..6`).
  - `1000..uint32.MaxValue`: dynamic player vehicles (`1000, 1001, 1002, ...` — matches the `PlayerEntityId = 1000UL` collision fix from offline IF-011!).
- **Bi-directional server registry:** `Dictionary<ulong, uint>` (`NetworkObjectId → CombatEntityId`) and `Dictionary<uint, CombatEntityRecord>` (`CombatEntityId → authority/target + TeamId + Alive/Retired`). Lookups never allocate per frame; retired entries remain marked non-reusable until session restart.
- **Wraparound rules (RFC-1982 modular signed deltas):**
  - `uint32` (`Sequence`, `EventId`, `ProjectileId`, `ServerTick`): `unchecked((int)(a - b)) > 0`.
  - `uint16` (`FirePressId`): `unchecked((short)(a - b)) > 0`.

---

## 7. Team Assignment & Friendly-Fire Rules
- `TeamId = 0`: neutral practice targets (always damageable by every player team).
- **`IF-011` `CombatNetworkTest` (3-player loopback FFA combat proof):** Each connected player slot receives a **distinct non-zero team ID** (`Slot 0 → Team 1`, `Slot 1 → Team 2`, `Slot 2 → Team 3`). All three players can damage each other and practice targets while keeping **`allowFriendlyFire = false` and `allowSelfDamage = false` strictly enforced** (verifying both rules remain live in multiplayer!).
- **Future team battles (Phase 6 `5v5`):** Teammates simply share `TeamId = 1` or `2`; `allowFriendlyFire = false` blocks teammate damage with zero wire-contract or simulation changes.
- **Authority rule:** Server always reads `AttackerTeamId` and `TargetTeamId` from its own registry — client DTOs carry **zero** team fields.

---

## 8. Neutralized Vehicle Behaviour Before `IF-013`
Full destruction visuals and respawn lifecycle belong to **`IF-013 / v0.24`**. When a vehicle reaches **`0 HP` (`EntityHealthStatus.Neutralized`)** during `IF-011`:
- **Weapon locked:** Server sets `ReloadState = Disabled` and rejects all `CombatFireIntentNet` with `FireRejectReason.Disabled`.
- **No further damage:** Server rejects incoming hits with `DamageRejectReason.AlreadyNeutralized`; HP remains clamped at `0`.
- **Movement & turret locked:** Server zeroes authoritative throttle/steer, engages parking brake (`ServiceBrake = true`), and freezes turret/barrel target heading at the last valid angle.
- **Solid collision preserved:** Vehicle footprint remains solid in the shared collision solver (no ghosting through neutralized hulls).
- **Minimal visual feedback (zero explosions/particles):** Subtle dimmed `MaterialPropertyBlock` tint on hull/turret + `NEUTRALIZED` readout on the owning player's HP bar and overhead status. No flames, smoke bursts, detached turret, or respawn timer.
- **Arena recovery in `IF-011`:** Reconnecting spawns a fresh vehicle, and a **dev-only Host `F5` arena reset** (`CombatNetworkTest`, gated to `IsHost && Debug.isDebugBuild`) restores all vehicles and targets cleanly to `Alive` (`1000 / 500 HP`).

---

## 9. Protocol Compatibility & Invalid-Message Rejection
- **`CombatProtocolVersion = 1`** checked at **both** connection approval (`ConnectionData`) and every `CombatFireIntentNet`.
- **Exact server rejection matrix (zero exceptions, zero crashes, all counted in `F9` / JSON metrics):**

| Condition | Action | Counter |
|---|---|---|
| Mismatched `CombatProtocolVersion` (approval) | Reject connection (`"Combat protocol mismatch (expected v1)."`) | `BadProtocol` |
| Mismatched `CombatProtocolVersion` (RPC) | Drop message | `BadProtocol` |
| Non-owner `SenderClientId` invokes vehicle RPC | Drop message | `Unauthorized` |
| Truncated / malformed buffer length | Drop message | `MalformedPayload` |
| Reserved flag bits set (`Flags & ~0x03 != 0`) | Drop message | `ReservedFlags` |
| Rate limit (`> 60` msgs/s or `> 12` in `100 ms`) | Drop message | `RateLimited` |
| Stale/duplicate `Sequence` (`(int)(s - last) <= 0`) | Drop message | `StaleOrDuplicate` |
| Redundant `FirePressId` (`(short)(p - last) <= 0`) | Ignore cleanly (expected loss-recovery echo) | `RedundantPressEcho` (info) |
| Weapon `Reloading` / `Disabled` / `Neutralized` | Reject shot (never queue) | `NotReadyOrDisabled` |
| `BarrelObstructed` or `PoolExhausted` | Reject shot without consuming cooldown | `BarrelObstructed` / `PoolExhausted` |
| Friendly-fire / self-damage / invalid target ID | Reject damage (`0 HP` applied) | `DamageRejected` |

Single malformed unreliable packets never kick a client; sustained protocol/rate abuse (`> 50` hard violations within `5 s`) logs and cleanly disconnects the offending client.

---

## 10. Three-Player Standalone Verification & Performance Budgets

### 10.1 Required `CombatNetworkTest` Scenarios (`3` Native macOS ARM64 Processes on `127.0.0.1:7777`)
Legacy `NetworkTest` and `TrackedNetworkTest` remain preserved and unmodified. After contract approval:
1. **`combat-3p-connect-and-baseline`:** 3 players join, receive `IsBaselineSync = 1` (`1000 HP` vehicles + `6 × 500 HP` targets), zero spurious hit popups.
2. **`combat-3p-damage-and-neutralize`:** Server-confirmed shots deal `250 HP`, neutralize target & player vehicle cleanly, lock neutralized weapon/movement, ignore extra hits, and restore on dev Host `F5`.
3. **`combat-3p-packet-loss-click-preservation`:** Injects deterministic `30%` (and burst `4`-frame) drop on unreliable `CombatFireIntentNet` frames; verifies single clicks still fire cleanly via `6`-tick `FirePressId` redundancy with **zero double-fires** and **zero post-reload phantom shots**.
4. **`combat-3p-rogue-and-invalid-rpc`:** Exercises forged sender, reserved flags (`0x04`/`0xFF`), wrong protocol version, rate flood, stale sequence, self/friendly damage, and already-neutralized shots — asserts every exact counter increments and zero HP desyncs occur.
5. **`combat-3p-disconnect-reconnect-and-host-shutdown`:** Player damages target (`250/500`), peer disconnects and reconnects → gets fresh `CombatEntityId`, `1000/1000 HP`, and silent `250/500` target state; clean exit code `0` across all processes.
6. **`combat-3p-soak-300s`:** Coordinated `300 s` live 3-player combat soak with continuous driving, aiming, firing, hits, and resets; asserts flat RSS, `0` errors, `0` HP/status desyncs, and complete finalized JSON reports from all 3 processes.

### 10.2 Bandwidth Accounting (Explicit Fan-Out) & Performance Targets (`3` Players, Apple M4 `1080p`)
- **Frozen vehicle DTOs (unchanged):** `~11.0 KB/s` aggregate Host TX (`30 Hz` state snapshots across `2` remote clients).
- **Combat traffic breakdown (distinguishing per-recipient vs aggregate vs transport):**
  - **Payload per remote client (`1` recipient):** `3 × 20 B × 10 Hz` (`600 B/s`) + event-driven `~1.25 shots/s × (28 + 32 B)` (`~75 B/s`) ≈ **`~675 B/s`** steady-state app payload.
  - **Aggregate Host wire TX (`2` remote clients fan-out; Host loopback excluded):** `2 × ~675 B/s` ≈ **`~1,350 B/s`** app payload (**before** UDP/IP/UTP/NGO framing overhead).
  - **Client wire TX (`10 B` `CombatFireIntentNet`):** `0 B/s` idle heartbeat or up to **`600 B/s`** max at `60 Hz` continuous input payload.
  - **Initial sync burst (per joining client):** `9 × 20 B` = **`180 B`** app payload (+ `NetworkVariable<uint>` entity IDs).
  - **Transport overhead:** UDP/IP + UTP + NGO headers (~`28–48 B`/datagram) are tracked separately from app payload bytes; actual measured numbers will be reported from live `3`-process runs before setting hard budgets.
- **CPU / GC / FPS / Memory:**
  - Combat simulation CPU: **`≤ 0.05 ms`/vehicle/tick** (offline `v0.20` measured: `0.0459 ms`/frame total for `10v`).
  - Steady-state combat sim & pool managed allocations: **`0.0 B/frame`** where practical (offline `v0.20` measured: **`0.0 B/f`**).
  - `10v` `1080p` rendered benchmark: preferred target **`~440 FPS`** (offline `v0.20` baseline: `439.5 FPS` abrams-bench, `626.0 FPS` combat-bench). **`400 FPS` is a review threshold, NOT an automatic pass condition.**
  - Soak memory: **`RSS ≤ 550 MiB`**, flat slope (bounded ring buffers and retired-ID bookkeeping).

### 10.3 Required Round-Trip & Serialization Unit Tests
1. Exact `FastBufferWriter` byte-size assertions: `CombatFireIntentNet = 10 B`, `CombatShotEventNet = 28 B`, `CombatHitEventNet = 32 B`, `VehicleHealthSnapshotNet = 20 B`, plus frozen regressions `TrackedVehicleCommandNet = 21 B` & `TrackedVehicleStateNet = 61 B`.
2. Full-field round-trip fidelity with zero trailing bytes and verified quantization error bounds.
3. `uint16` `FirePressId` (`65534 → 2`) and `uint32` `Sequence`/`EventId`/`ProjectileId`/`ServerTick` (`0xFFFFFFFE → 0x00000002`) wraparound ordering tests.
4. `6`-tick redundant `FirePressId` survival under simulated `5`-packet burst drop + zero double-fire.
5. Reserved-flag rejection (`0x04..0xFF`), `CombatProtocolVersion != 1` rejection, and `PlayerEntityId ≥ 1000` non-collision with targets `1..6`.
