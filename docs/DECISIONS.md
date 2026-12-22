# Architecture decision log
Baseline decisions:
- ADR-001 (accepted, 2026-12-21, owner authorization for IF-001): Unity 6 LTS `6000.7.1f1` (`d6f3d73be958`, Apple Silicon `arm64`) + URP `17.7.0`, standard Mono backend, Input System `6.7.0` (core package), Test Framework `1.9.0`, uGUI `2.7.0`, Visual Studio Editor `2.0.29`. Exact versions locked in `Game/Packages/packages-lock.json` and documented in `docs/SETUP.md`.
- ADR-002 (proposed): GameObject-based implementation; no DOTS/ECS in Phase 1.
- ADR-003 (proposed): Shared local/server simulation; Netcode for GameObjects + Unity Transport candidate for IF-004, local transport only.
- ADR-004 (accepted, 2026-12-21, owner authorization for IF-001): Zero paid assets; external assets only after provenance review.
- ADR-005 (accepted for IF-002 matrix, 2026-12-22): Desktop targets are macOS (`ARM64`, Mono, Metal — built in IF-002; Intel/Universal deferred) and Windows (`x64`, Mono — build pipeline configured, module install and runtime test deferred/BLOCKED until authorized and Windows host available).

## Recorded entries

### ADR-008 — Standalone development startup flow (`BootstrapSceneTransition`)
- **Date:** 2026-12-22 (accepted 2026-12-23 at IF-002 closeout)
- **Status:** accepted
- **Context:** `Bootstrap.unity` must remain index `0` and minimal for IF-001 compatibility while standalone development builds should automatically enter `FoundationTest.unity` with a single active camera and audio listener.
- **Options:** (a) Replace `Bootstrap.unity` at index `0` with `FoundationTest.unity` (breaks IF-001 test); (b) Add a persistent singleton bootstrapper; (c) Add a minimal `BootstrapSceneTransition` component in `Bootstrap.unity` with `loadOnlyOutsideEditor = true` calling `SceneManager.LoadScene("FoundationTest", LoadSceneMode.Single)`.
- **Decision:** Option (c). Preserves all 6 IF-001 EditMode tests untouched, keeps `Bootstrap.unity` minimal in Editor Play Mode, avoids persistent singletons, and guarantees exactly one active camera and audio listener after transition.
- **Consequences:** Opening `FoundationTest.unity` directly works standalone in Editor Play Mode; launching the standalone `.app` enters `Bootstrap` then immediately transitions to `FoundationTest`.
- **Approving owner:** Project owner & architect (IF-002 approval and closeout, 2026-12-23)
- **Related milestone:** IF-002

### ADR-006 — Lean URP package manifest & Git/serialization baseline
- **Date:** 2026-12-21
- **Status:** accepted
- **Context:** Unity's local `com.unity.template.urp-blank-17.3.2.tgz` includes `com.unity.collab-proxy` (Unity Version Control) and `com.unity.ide.rider`, neither used on this Git + VS Code workstation. Early project setup also needs deterministic text serialization and safe ignores on a storage-constrained machine.
- **Options:** (a) Keep full template manifest; (b) Remove unused `collab-proxy` and `ide.rider` packages while preserving URP assets/GUIDs, explicitly pin `com.unity.test-framework`, enable Force Text + Visible Meta Files, and initialize Git on `main`.
- **Decision:** Option (b). Remove `com.unity.collab-proxy` and `com.unity.ide.rider`; keep URP assets and GUIDs untouched; explicitly list `com.unity.test-framework` `1.9.0`; enforce Force Text and Visible Meta Files; configure `.gitignore` and `.gitattributes`.
- **Consequences:** Cleaner 57-package graph (`Game/` = `1.0G` vs `1.2G` with auto-added extras) and no unused analytics/purchasing warnings. Any later package additions require explicit approval.
- **Approving owner:** Project owner (IF-001 implementation authorization, 2026-12-21)
- **Related milestone:** IF-001

### ADR-007 — `XDG_CACHE_HOME` for Unity `6000.7.1f1` CLI batchmode
- **Date:** 2026-12-21 (approved 2026-12-22)
- **Status:** accepted (scoped strictly to the Unity CLI process)
- **Context:** Running Unity `6000.7.1f1` batchmode script compilation from the macOS shell without `XDG_CACHE_HOME` failed in `Bee.Stevedore.Program.StevedoreConfig.GlobalConfig.get_CacheFolder()` with `'cache-folder' could not be inferred from environment`.
- **Options:** (a) Create a global `Stevedore.conf` outside the repo; (b) Pass `XDG_CACHE_HOME="$HOME/Library/Caches"` per Unity CLI invocation and document it in `docs/SETUP.md`.
- **Decision:** Option (b) — scoped strictly to the Unity CLI process invocation; no global shell profile, environment, or `Stevedore.conf` modification.
- **Consequences:** Reproducible CLI commands include `XDG_CACHE_HOME="$HOME/Library/Caches"`. Re-evaluate if a future approved Unity 6.7 patch resolves the issue.
- **Approving owner:** Project owner (IF-001 final acceptance audit instructions, 2026-12-22)
- **Related milestone:** IF-001

New entry format: ID, date, status (proposed/accepted/superseded), context, options, decision, consequences, approving owner, related milestone. Do not silently overwrite prior decisions.
