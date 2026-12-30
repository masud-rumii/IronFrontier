# Evidence and reproducibility
All evidence belongs to a run ID and exact candidate. Record UTC/local offset, Git commit and dirty diff hash if applicable, branch, editor/package versions, host OS/hardware, candidate path and build settings, scenario/seed, commands, logs, test results and artifact hashes. Generate sorted SHA-256 manifest of all regular files in app bundle; record symlink targets separately, launcher hash and manifest hash. Rebuild invalidates earlier candidate evidence where affected; never mix logs from previous releases without labeling them baseline. Record any missing or unreadable artifact as blocked.

| Evidence | Minimum content |
|---|---|
| Automated | Test XML and counts, names, failures, skips with rationale, suite command and exit status |
| Native | Actual launch path, arguments, normal entry, result, separate logs and clean process exit |
| Visual | Captures with scenario/frame, camera and quality preset; inspect for rendering artifacts; source is actual game |
| Audio | Original/prepared hashes, clip inventory, comparable previews, actual mix recording or explicit blocker, peak/clipping/loudness results |
| AV sync | Shared event ID and dispatch timestamps plus actual recorded alignment; distinguish measured from perceived |
| Multiplayer | Separate process logs, role/state/event comparison, scenario assertions, reconnection/cleanup |
| Performance | Raw per-run samples and summarized frame times, FPS, resource peaks, memory/GC, hardware and settings |
| Licensing | Register rows, license evidence, notices and import inventory |
| Acceptance | Reviewer identity/role, build ID, rubric, issues, approved deferrals, decision/date |

Use short captures per scenario, at normal speed with sound plus slow review if useful; don't substitute a still for motion or a waveform for listening. Check streams, duration and content. No fabricated evidence, stock images or source-package screenshots represented as runtime. If native capture or audio inspection unsupported, document exact capability and seek a narrow human check. Keep owner-provided reference private. Do not publish artifacts automatically. Reports must include relative evidence paths and checksums so a reviewer can retrieve them. See templates for machine-readable output.
