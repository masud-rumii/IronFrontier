# Platform strategy
Windows and macOS PC first, keyboard/mouse with configurable controls later. Unity 6 URP and current accepted tooling are the baseline; confirm actual installed version and package lock. Do not upgrade engine or renderer merely for this blueprint. Use portable input abstractions, quality profiles, bounded resources and platform-neutral game logic. Avoid PC-only gameplay dependencies where feasible. Later Android/iOS requires a separate touch/UI, thermal, memory, asset and store validation plan. Consoles deferred until popularity and owner approval; no SDK, certification or platform commitments now.

## Verification matrix
- Development Mac: native build, default launch, graphics/audio, local multiplayer, performance. Record chip, RAM, OS, resolution, render scale and graphics API.
- Windows: install/build module if authorized; actual Windows execution required for certification. Cross-compiling or testing on Mac is not Windows validation. Record unavailable hardware as BLOCKED for required Windows release checks; interim Mac milestones may mark Windows N/A with scope justification.
- LAN/WAN: local multi-process is not multi-host or internet validation; defer certification to Phase 6.
- Future PC hardware targets: establish representative low/mid/high configurations before beta. No unsupported minimum system requirements.
