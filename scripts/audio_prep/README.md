# IF-009 Audio Preparation Pipeline (Stage B1)

Reproducible, non-destructive Python 3.13 + macOS `afconvert`/`afinfo` preparation pipeline for IronFrontier vehicle audio.

## Requirements

- macOS with built-in `/usr/bin/afconvert` and `/usr/bin/afinfo`
- Python 3.10+ (tested on Python 3.13.5 — stdlib only; no `aifc`, `audioop`, FFmpeg, or third-party packages)

## Usage

```bash
chmod +x scripts/audio_prep/run_audio_prep.sh
./scripts/audio_prep/run_audio_prep.sh
```

Override directories via `--orig-dir` and `--out-dir` if desired.

## Design Guarantees

- **Non-destructive:** Reads `IronFrontier-Assets/Audio/Original/` read-only; never modifies originals or `License/` screenshots.
- **Idempotent:** Deterministic output (fixed seed `42` for grass overlap-add synthesis). Re-running regenerates `IronFrontier-Assets/Audio/Prepared/` cleanly.
- **Stereo safety:** Explicit per-asset channel selection avoids negative-correlation cancellation (`824121` R-only) and source clipping (`263620` Hit 2 R-only).
- **Perceptual notice:** Automated stats verify clipping, DC, RMS, peak, and loop-endpoint continuity only — owner listening audition is required before Unity import.
