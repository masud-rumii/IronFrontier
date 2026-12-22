# Architecture baseline

## Stack
Unity 6 LTS (exact patch TBD), Universal Render Pipeline, C#, Input System, Unity Test Framework. For IF-004 evaluate/install compatible stable Netcode for GameObjects and Unity Transport. Multiplayer Play Mode is optional for local testing; use actual separate processes where needed. No cloud dependencies in Phase 1. Record exact versions in Packages/manifest.json, packages-lock.json and ProjectSettings/ProjectVersion.txt. No package upgrades without approval.

## Repository
Game/ is the Unity project. Under Game/Assets/IronFrontier/ create only folders in use: Runtime/Core, Runtime/Input, Runtime/Simulation, Runtime/Presentation, Runtime/Networking, Runtime/UI, Editor, Tests/EditMode, Tests/PlayMode, Scenes, Prefabs, Settings, Art, Audio. Vendor assets under Game/Assets/ThirdParty/. Docs and prompts remain outside Unity. Use assembly definitions as modules become meaningful; do not create empty assemblies merely to match a diagram. Dependency direction: presentation and networking depend on simulation contracts; simulation must not depend on networking, camera, UI or input device APIs; bootstrap composes dependencies. Editor code never ships in runtime.

## Shared authority
Human input adapter -> normalized command -> authority/session boundary -> shared fixed-step simulation -> read-only state -> presentation. Local authority runs same simulation in process. Online host/server accepts commands from owning client, validates sender/ranges/sequence and advances authoritative state; clients observe replicated state. Camera/UI are local presentation. Use lightweight command and state types, avoid duplicate game logic. Initial object is a primitive; no tank physics or damage in this phase. Use server-authoritative replication as a prototype; document that a player-host is not cheat-proof and dedicated hosting is a later decision. Do not promise lockstep or cross-platform deterministic physics. No custom prediction/reconciliation in Phase 1.

## Scene and build policy
Start with Bootstrap (or one minimal bootstrap/test scene if simpler) and FoundationTest. Add a dedicated NetworkTest scene only if necessary. Build profiles for macOS and Windows; choose supported target architectures and document actual build and runtime coverage. Build artifacts and logs outside tracked Unity assets. Commit project settings, package lock, assets/meta, docs and editor scripts. Ignore Library, Temp, Obj, Logs, UserSettings, Builds and local credentials; review asset licensing before Git/LFS use. Use Force Text and visible meta files. Keep test scene setup reproducible.

## Future boundaries (not implementation scope)
Vehicle control, turret/camera, damage, AI command adapter, match rules, audio/VFX, map system and HUD will be added in later phases. Server-owned combat and match state are architectural constraints, not current deliverables. Defer cloud lobby, relay, matchmaking, dedicated hosting and persistence until evidence supports them.
