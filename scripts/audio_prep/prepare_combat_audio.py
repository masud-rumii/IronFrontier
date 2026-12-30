#!/usr/bin/env python3
"""
IronFrontier IF-012 Stage B — Deterministic Combat Audio Preparation Pipeline.

Pure Python 3 stdlib + macOS built-in afconvert.
Reads gitignored IronFrontier-Assets/Audio/CombatOriginal/ read-only and writes:
  - Normalized 44.1 kHz / 16-bit mono PCM WAV derivatives under IronFrontier-Assets/Audio/CombatPrepared/
  - Short listening previews under IronFrontier-Assets/Audio/CombatPrepared/previews/
  - Reproducible provenance & signal stats manifest at IronFrontier-Assets/Audio/CombatPrepared/manifest.json

Zero external dependencies, zero hardcoded workstation paths, deterministic SHA-256 outputs.
"""

from __future__ import annotations

import array
import hashlib
import json
import math
import subprocess
import tempfile
import wave
from pathlib import Path
from typing import List, Tuple

TARGET_SR = 44100


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def dbfs(val: float) -> float:
    return 20.0 * math.log10(max(val, 1e-12))


def decode_channels(src: Path, tmp_dir: Path) -> Tuple[List[List[float]], int]:
    dst = tmp_dir / (src.stem + "_dec.wav")
    subprocess.run(
        ["afconvert", "-f", "WAVE", "-d", f"LEI32@{TARGET_SR}", str(src), str(dst)],
        check=True,
    )
    with wave.open(str(dst), "rb") as w:
        ch = w.getnchannels()
        n = w.getnframes()
        raw = array.array("i")
        raw.frombytes(w.readframes(n))
    inv = 1.0 / 2147483648.0
    if ch == 1:
        return [[raw[i] * inv for i in range(n)]], TARGET_SR
    L = [raw[2 * i] * inv for i in range(n)]
    R = [raw[2 * i + 1] * inv for i in range(n)]
    return [L, R], TARGET_SR


def to_mono(channels: List[List[float]], mode: str = "avg") -> List[float]:
    if len(channels) == 1 or mode == "L":
        return list(channels[0])
    if mode == "R":
        return list(channels[1])
    L, R = channels[0], channels[1]
    return [0.5 * (L[i] + R[i]) for i in range(len(L))]


def trim(samples: List[float], sr: int, start_s: float, end_s: float) -> List[float]:
    a = max(0, int(round(start_s * sr)))
    b = min(len(samples), int(round(end_s * sr)))
    return samples[a:b]


def remove_dc(samples: List[float]) -> List[float]:
    if not samples:
        return samples
    mean = sum(samples) / len(samples)
    return [x - mean for x in samples]


def highpass_1pole(samples: List[float], sr: int, cutoff_hz: float) -> List[float]:
    if cutoff_hz <= 0.0 or not samples:
        return samples
    rc = 1.0 / (2.0 * math.pi * cutoff_hz)
    dt = 1.0 / sr
    alpha = rc / (rc + dt)
    out = [0.0] * len(samples)
    prev_y = 0.0
    prev_x = samples[0]
    for i, x in enumerate(samples):
        y = alpha * (prev_y + x - prev_x)
        out[i] = y
        prev_y = y
        prev_x = x
    return out


def soft_limit(samples: List[float], knee: float = 0.88) -> List[float]:
    """Smooth tanh soft-knee ceiling to tame source 0 dBFS clips cleanly."""
    out = []
    span = 1.0 - knee
    for x in samples:
        ax = abs(x)
        if ax <= knee:
            out.append(x)
        else:
            excess = (ax - knee) / max(1e-6, span)
            limited = knee + span * math.tanh(excess)
            out.append(math.copysign(limited, x))
    return out


def normalize_peak(samples: List[float], target_db: float) -> List[float]:
    peak = max((abs(x) for x in samples), default=0.0)
    if peak < 1e-9:
        return samples
    gain = (10.0 ** (target_db / 20.0)) / peak
    return [max(-0.9999, min(0.9999, x * gain)) for x in samples]


def apply_fades(samples: List[float], sr: int, fade_in_s: float, fade_out_s: float) -> List[float]:
    n = len(samples)
    out = list(samples)
    fi = min(n, int(round(fade_in_s * sr)))
    fo = min(n, int(round(fade_out_s * sr)))
    for i in range(fi):
        out[i] *= (i / max(1, fi))
    for i in range(fo):
        out[n - 1 - i] *= (i / max(1, fo))
    return out


def write_wav_mono16(path: Path, samples: List[float], sr: int = TARGET_SR) -> dict:
    path.parent.mkdir(parents=True, exist_ok=True)
    pcm = array.array("h", (max(-32767, min(32767, int(round(x * 32767.0)))) for x in samples))
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(sr)
        w.writeframes(pcm.tobytes())
    peak = max((abs(x) for x in samples), default=0.0)
    rms = math.sqrt(sum(x * x for x in samples) / max(1, len(samples)))
    clips = sum(1 for x in pcm if abs(x) >= 32767)
    return {
        "file": path.name,
        "duration_s": round(len(samples) / sr, 3),
        "bytes": path.stat().st_size,
        "peak_dbfs": round(dbfs(peak), 2),
        "rms_dbfs": round(dbfs(rms), 2),
        "clipped_samples": clips,
        "sha256": sha256_file(path),
    }


def concat_with_gaps(clips: List[List[float]], sr: int, gap_s: float = 0.65) -> List[float]:
    out: List[float] = []
    gap = [0.0] * int(round(gap_s * sr))
    for i, c in enumerate(clips):
        if i > 0:
            out.extend(gap)
        out.extend(c)
    return out


def blend(a: List[float], b: List[float], wa: float, wb: float) -> List[float]:
    n = max(len(a), len(b))
    out = [0.0] * n
    for i in range(n):
        va = a[i] if i < len(a) else 0.0
        vb = b[i] if i < len(b) else 0.0
        out[i] = va * wa + vb * wb
    return out


def main() -> None:
    repo_root = Path(__file__).resolve().parents[2]
    orig_dir = repo_root / "IronFrontier-Assets" / "Audio" / "CombatOriginal"
    out_dir = repo_root / "IronFrontier-Assets" / "Audio" / "CombatPrepared"
    preview_dir = out_dir / "previews"
    out_dir.mkdir(parents=True, exist_ok=True)
    preview_dir.mkdir(parents=True, exist_ok=True)

    sources = {
        "tank_fire": orig_dir / "168707__qubodup__tank-firing.flac",
        "cannon_shot": orig_dir / "187767__qubodup__cannon-shot.flac",
        "reload_handle": orig_dir / "459640__blaukreuz__handle_1.wav",
        "ricochet": orig_dir / "30932__aust_paul__bullet-ricochet.wav",
        "metal_concrete": orig_dir / "345080__metrostock99__fx-metal-clanking-on-concrete-501.wav",
        "rock_dirt": orig_dir / "319222__worthahep88__single-rock-hit-dirt.wav",
    }
    for k, p in sources.items():
        if not p.is_file():
            raise FileNotFoundError(f"Missing approved original audio: {p}")

    manifest = {
        "pipeline": "scripts/audio_prep/prepare_combat_audio.py",
        "sample_rate_hz": TARGET_SR,
        "format": "mono 16-bit PCM WAV",
        "originals": {},
        "derivatives": {},
        "previews": {},
    }

    with tempfile.TemporaryDirectory() as td:
        tmp = Path(td)
        decoded = {}
        for k, p in sources.items():
            manifest["originals"][k] = {
                "filename": p.name,
                "bytes": p.stat().st_size,
                "sha256": sha256_file(p),
            }
            decoded[k] = decode_channels(p, tmp)[0]

        # 1. Firing primary — qubodup 168707 (tight tank punch, 0 clips)
        fire_168 = trim(to_mono(decoded["tank_fire"], "avg"), TARGET_SR, 0.00, 0.85)
        fire_168 = apply_fades(normalize_peak(highpass_1pole(remove_dc(fire_168), TARGET_SR, 35.0), -1.5), TARGET_SR, 0.003, 0.14)
        manifest["derivatives"]["combat_fire_primary"] = write_wav_mono16(out_dir / "combat_fire_primary.wav", fire_168)

        # 2. Firing cannon boom — qubodup 187767 shot 1 (soft-limited to remove source 0 dBFS clip spikes)
        cannon_187 = trim(to_mono(decoded["cannon_shot"], "avg"), TARGET_SR, 0.10, 1.95)
        cannon_187 = apply_fades(normalize_peak(soft_limit(highpass_1pole(remove_dc(cannon_187), TARGET_SR, 30.0), 0.86), -1.8), TARGET_SR, 0.005, 0.45)
        manifest["derivatives"]["combat_fire_cannon_layer"] = write_wav_mono16(out_dir / "combat_fire_cannon_layer.wav", cannon_187)

        # 2b. Combined firing design (punchy 168707 + body/tail from 187767) — comfortable, rich main gun sound!
        fire_layered = blend(fire_168, cannon_187, 0.68, 0.48)
        fire_layered = apply_fades(normalize_peak(soft_limit(fire_layered, 0.90), -1.8), TARGET_SR, 0.003, 0.35)
        manifest["derivatives"]["combat_fire_main"] = write_wav_mono16(out_dir / "combat_fire_main.wav", fire_layered)

        # 3. Reload latch — blaukreuz 459640 (crisp metallic breech/handle sequence inside 2.4s cycle)
        reload_raw = to_mono(decoded["reload_handle"], "avg")
        reload_clip = trim(reload_raw, TARGET_SR, 0.68, 1.48)
        reload_clip = apply_fades(normalize_peak(highpass_1pole(remove_dc(reload_clip), TARGET_SR, 110.0), -3.5), TARGET_SR, 0.01, 0.10)
        manifest["derivatives"]["combat_reload_latch"] = write_wav_mono16(out_dir / "combat_reload_latch.wav", reload_clip)

        # 4. Metallic armor ricochet impacts — aust_paul 30932 (two clean individual pings)
        rico_raw = to_mono(decoded["ricochet"], "avg")
        rico_01 = trim(rico_raw, TARGET_SR, 0.91, 1.33)
        rico_01 = apply_fades(normalize_peak(highpass_1pole(remove_dc(rico_01), TARGET_SR, 120.0), -2.5), TARGET_SR, 0.004, 0.08)
        manifest["derivatives"]["combat_impact_metal_01"] = write_wav_mono16(out_dir / "combat_impact_metal_01.wav", rico_01)

        rico_02 = trim(rico_raw, TARGET_SR, 1.57, 1.99)
        rico_02 = apply_fades(normalize_peak(highpass_1pole(remove_dc(rico_02), TARGET_SR, 120.0), -2.5), TARGET_SR, 0.004, 0.08)
        manifest["derivatives"]["combat_impact_metal_02"] = write_wav_mono16(out_dir / "combat_impact_metal_02.wav", rico_02)

        # 5. Concrete / hard-surface metal impact — metrostock99 345080 (R-only avoids 23 L clips & 0.642 phase loss)
        conc_raw = to_mono(decoded["metal_concrete"], "R")
        conc_clip = trim(conc_raw, TARGET_SR, 0.56, 1.62)
        conc_clip = apply_fades(normalize_peak(soft_limit(highpass_1pole(remove_dc(conc_clip), TARGET_SR, 80.0), 0.88), -2.0), TARGET_SR, 0.004, 0.22)
        manifest["derivatives"]["combat_impact_env_concrete"] = write_wav_mono16(out_dir / "combat_impact_env_concrete.wav", conc_clip)

        # 6. Ground dirt impact — worthahep88 319222 (tight single dirt thud raised from -17.6 dBFS to -2.5 dBFS)
        dirt_raw = to_mono(decoded["rock_dirt"], "avg")
        dirt_clip = trim(dirt_raw, TARGET_SR, 0.20, 0.68)
        dirt_clip = apply_fades(normalize_peak(highpass_1pole(remove_dc(dirt_clip), TARGET_SR, 45.0), -2.5), TARGET_SR, 0.004, 0.12)
        manifest["derivatives"]["combat_impact_ground_dirt"] = write_wav_mono16(out_dir / "combat_impact_ground_dirt.wav", dirt_clip)

        # Listening previews for owner audition
        seq_all = concat_with_gaps([fire_layered, reload_clip, rico_01, conc_clip, dirt_clip], TARGET_SR, gap_s=0.60)
        manifest["previews"]["preview_combat_palette"] = write_wav_mono16(preview_dir / "preview_combat_palette.wav", seq_all)

        seq_fire = concat_with_gaps([fire_168, cannon_187, fire_layered], TARGET_SR, gap_s=0.70)
        manifest["previews"]["preview_fire_compare"] = write_wav_mono16(preview_dir / "preview_fire_compare.wav", seq_fire)

    manifest_path = out_dir / "manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2))
    print(f"Wrote {len(manifest['derivatives'])} derivatives + {len(manifest['previews'])} previews -> {out_dir}")
    for name, info in manifest["derivatives"].items():
        print(f"  {name:30s} {info['duration_s']:5.2f}s  {info['bytes']:7d}B  peak={info['peak_dbfs']:6.2f}dB  rms={info['rms_dbfs']:6.2f}dB  clips={info['clipped_samples']}")


if __name__ == "__main__":
    main()
