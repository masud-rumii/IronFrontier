# Architecture decision log
Baseline decisions:
- ADR-001 (accepted, 2026-12-21, owner authorization for IF-001): Unity 6 LTS `6000.7.1f1` (`d6f3d73be958`, Apple Silicon `arm64`) + URP `17.7.0`, standard Mono backend, Input System `6.7.0` (core package), Test Framework `1.9.0`, uGUI `2.7.0`, Visual Studio Editor `2.0.29`. Exact versions locked in `Game/Packages/packages-lock.json` and documented in `docs/SETUP.md`.
- ADR-002 (proposed): GameObject-based implementation; no DOTS/ECS in Phase 1.
- ADR-003 (proposed): Shared local/server simulation; Netcode for GameObjects + Unity Transport candidate for IF-004, local transport only.
- ADR-004 (accepted, 2026-12-21, owner authorization for IF-001): Zero paid assets; external assets only after provenance review.
- ADR-005 (proposed): macOS/Windows desktop target; actual architecture and testing matrix recorded during IF-002.

## Recorded entries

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
