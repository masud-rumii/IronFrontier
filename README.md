# IronFrontier | Development blueprint v1.0

Status: proposed planning baseline, Phase 1 not started. No Unity game code or assets are included.

## Start here
1. Extract this folder and open it as the Antigravity workspace. Keep `AGENTS.md` at the workspace root. Initialize a private Git repository if one does not exist; do not overwrite an existing project.
2. Install a supported Unity 6 LTS editor and desktop build modules through Unity Hub (macOS and Windows; check platform toolchain availability). The actual editor patch is selected and recorded in IF-001; do not silently upgrade.
3. Open `prompts/START_PHASE_1.md`, copy its prompt into Gemini, and review its initial plan before authorizing implementation. Unity project belongs in `Game/` under this workspace.
4. Work on exactly one milestone at a time. Maintain `docs/STATUS.md`, test evidence, architecture decisions and a release report. Share that report and relevant evidence with ChatGPT for planning review.
5. Only the owner can approve a milestone and authorize the next one.

## Source of truth
`AGENTS.md` governs agent conduct; `docs/VISION.md` defines product goals; `docs/ARCHITECTURE.md` defines technical boundaries; `docs/ROADMAP.md` defines sequence; `docs/milestones/` defines acceptance; `docs/ASSETS.md` defines asset policy; `docs/QUALITY.md` defines verification; `docs/STATUS.md` is the current state. If contradictory, stop and request an owner decision rather than silently resolving it.

References (verified 2026-12-21):
- https://antigravity.google/docs/rules/ — workspace AGENTS.md discovery
- https://docs.unity3d.com/6000.0/Documentation/Manual/com.unity.netcode.gameobjects.html — Netcode for GameObjects

This is a planning repository. Gemini will create the real Unity project after approval. No Unity installation, compilation, platform build, networking or gameplay testing was performed by the blueprint author.
