#!/usr/bin/env python3
"""
IronFrontier IF-014 (AUD-001) — Deterministic Firing Audio Palette Generator.

Pure Python 3 stdlib + macOS built-in afconvert.
Reads approved CC0 originals in IronFrontier-Assets/Audio/CombatOriginal/ read-only and
writes three loudness-matched firing palettes + baseline + sequential comparison WAV under
IronFrontier-Assets/Audio/IF014_Palettes/:
  - baseline_v024_fire.wav             (current shipped v0.24 combat_fire_main.wav)
  - palette_A_natural_mechanical.wav   (crisp muzzle crack, metallic breech ring, tight outdoor tail)
  - palette_B_heavy_cinematic.wav      (deep sub-bass body, punchy chest transient, broad canyon tail)
  - palette_C_hybrid_balanced.wav      (layered mechanical transient + controlled sub-weight + med tail)
  - comparison_baseline_A_B_C_loudness_matched.wav  (equalized active RMS so owner compares character)
  - palettes_manifest.json             (SHA-256 provenance, peak/RMS dBFS, clipping, memory estimates)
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
from typing import Dict, List, Tuple

SR = 44100
REPO_ROOT = Path(__file__).resolve().parents[2]
ORIG_DIR = REPO_ROOT / "IronFrontier-Assets" / "Audio" / "CombatOriginal"
CUR_FIRE = REPO_ROOT / "Game" / "Assets" / "IronFrontier" / "Audio" / "Combat" / "combat_fire_main.wav"
OUT_DIR = REPO_ROOT / "IronFrontier-Assets" / "Audio" / "IF014_Palettes"


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def dbfs(val: float) -> float:
    return 20.0 * math.log10(max(val, 1e-12))


def decode_mono(src: Path, tmp_dir: Path) -> List[float]:
    dst = tmp_dir / (src.stem + "_dec.wav")
    subprocess.run(
        ["afconvert", "-f", "WAVE", "-d", f"LEI32@{SR}", str(src), str(dst)],
        check=True,
    )
    with wave.open(str(dst), "rb") as w:
        ch = w.getnchannels()
        n = w.getnframes()
        raw = array.array("i")
        raw.frombytes(w.readframes(n))
    inv = 1.0 / 2147483648.0
    if ch == 1:
        return [raw[i] * inv for i in range(n)]
    return [0.5 * (raw[2 * i] + raw[2 * i + 1]) * inv for i in range(n)]


def trim(samples: List[float], start_s: float, end_s: float) -> List[float]:
    a = max(0, int(round(start_s * SR)))
    b = min(len(samples), int(round(end_s * SR)))
    return samples[a:b]


def remove_dc(samples: List[float]) -> List[float]:
    if not samples:
        return samples
    mean = sum(samples) / len(samples)
    return [x - mean for x in samples]


def hp_1pole(samples: List[float], fc: float) -> List[float]:
    if fc <= 0.0 or not samples:
        return samples
    rc = 1.0 / (2.0 * math.pi * fc)
    dt = 1.0 / SR
    a = rc / (rc + dt)
    out = [0.0] * len(samples)
    y = 0.0
    xp = samples[0]
    for i, x in enumerate(samples):
        y = a * (y + x - xp)
        out[i] = y
        xp = x
    return out


def lp_1pole(samples: List[float], fc: float) -> List[float]:
    if fc <= 0.0 or not samples:
        return samples
    rc = 1.0 / (2.0 * math.pi * fc)
    dt = 1.0 / SR
    a = dt / (rc + dt)
    out = [0.0] * len(samples)
    y = samples[0]
    for i, x in enumerate(samples):
        y = y + a * (x - y)
        out[i] = y
    return out


def lp_2pole(samples: List[float], fc: float) -> List[float]:
    return lp_1pole(lp_1pole(samples, fc), fc)


def pitch_resample(samples: List[float], ratio: float) -> List[float]:
    """ratio < 1.0 lowers pitch and lengthens duration (linear interp)."""
    out_len = max(1, int(len(samples) / ratio))
    out = [0.0] * out_len
    n = len(samples)
    for i in range(out_len):
        pos = i * ratio
        idx = int(pos)
        if idx >= n - 1:
            out[i] = samples[-1]
        else:
            frac = pos - idx
            out[i] = samples[idx] * (1.0 - frac) + samples[idx + 1] * frac
    return out


def apply_fade(samples: List[float], fade_in_ms: float, fade_out_ms: float) -> List[float]:
    out = list(samples)
    n_in = min(len(out), int(SR * fade_in_ms / 1000.0))
    n_out = min(len(out), int(SR * fade_out_ms / 1000.0))
    for i in range(n_in):
        out[i] *= i / max(1, n_in)
    for i in range(n_out):
        idx = len(out) - 1 - i
        out[idx] *= i / max(1, n_out)
    return out


def mix_layers(layers: List[Tuple[List[float], float, float]], length_s: float) -> List[float]:
    """layers: (samples, gain, delay_s)."""
    n = int(round(length_s * SR))
    out = [0.0] * n
    for smp, gain, delay_s in layers:
        d = int(round(delay_s * SR))
        limit = min(len(smp), n - d)
        for i in range(max(0, limit)):
            out[d + i] += smp[i] * gain
    return out


def simple_comb_tail(samples: List[float], delays_ms: List[float], decay: float, wet: float) -> List[float]:
    """Lightweight deterministic outdoor reflection comb network (no external deps)."""
    out = list(samples)
    n = len(out)
    for d_ms in delays_ms:
        d = max(1, int(round(d_ms * SR / 1000.0)))
        buf = [0.0] * n
        for i in range(n):
            fb = buf[i - d] * decay if i >= d else 0.0
            buf[i] = samples[i] + fb
        for i in range(n):
            out[i] += buf[i] * wet
    return out


def soft_limit(samples: List[float], knee: float = 0.80) -> List[float]:
    out = [0.0] * len(samples)
    span = 1.0 - knee
    for i, x in enumerate(samples):
        ax = abs(x)
        if ax <= knee:
            out[i] = x
        else:
            out[i] = math.copysign(knee + span * math.tanh((ax - knee) / max(1e-6, span)), x)
    return out


def active_rms(samples: List[float], gate_db: float = -40.0) -> float:
    gate = 10.0 ** (gate_db / 20.0)
    sq = [x * x for x in samples if abs(x) >= gate]
    if not sq:
        return math.sqrt(sum(x * x for x in samples) / max(1, len(samples)))
    return math.sqrt(sum(sq) / len(sq))


def match_active_rms(samples: List[float], target_rms_db: float, max_peak_db: float = -1.2) -> List[float]:
    cur_rms = active_rms(samples)
    target_rms = 10.0 ** (target_rms_db / 20.0)
    gain = target_rms / max(cur_rms, 1e-8)
    scaled = [x * gain for x in samples]
    # Gentle soft limit if transient pokes above ceiling while keeping loudness matched.
    ceil_lin = 10.0 ** (max_peak_db / 20.0)
    limited = soft_limit(scaled, knee=ceil_lin * 0.82)
    peak = max((abs(x) for x in limited), default=0.0)
    if peak > ceil_lin:
        g2 = ceil_lin / peak
        limited = [x * g2 for x in limited]
    return limited


def measure_stats(samples: List[float]) -> Dict[str, object]:
    peak = max((abs(x) for x in samples), default=0.0)
    rms_all = math.sqrt(sum(x * x for x in samples) / max(1, len(samples)))
    rms_act = active_rms(samples)
    clips = sum(1 for x in samples if abs(x) >= 0.9995)
    dur_s = len(samples) / SR
    # Estimate Unity decoded PCM runtime bytes (mono 16-bit at 32 kHz import target & 44.1 kHz).
    return {
        "duration_s": round(dur_s, 3),
        "samples": len(samples),
        "peak_dbfs": round(dbfs(peak), 2),
        "rms_full_dbfs": round(dbfs(rms_all), 2),
        "rms_active_dbfs": round(dbfs(rms_act), 2),
        "clipped_samples": clips,
        "est_unity_pcm_32khz_mono_bytes": int(round(dur_s * 32000 * 2)),
        "est_unity_pcm_44khz_mono_bytes": len(samples) * 2,
    }


def write_wav(path: Path, samples: List[float]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    pcm = array.array("h", [max(-32767, min(32767, int(round(x * 32767.0)))) for x in samples])
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)

    src_paths = {
        "tank_fire_168707": ORIG_DIR / "168707__qubodup__tank-firing.flac",
        "cannon_shot_187767": ORIG_DIR / "187767__qubodup__cannon-shot.flac",
        "tank_explosion_231765": ORIG_DIR / "231765__unfa__tank-explosion.flac",
        "breech_handle_459640": ORIG_DIR / "459640__blaukreuz__handle_1.wav",
        "baseline_v024": CUR_FIRE,
    }
    for k, p in src_paths.items():
        if not p.exists():
            raise FileNotFoundError(f"Missing required audio source ({k}): {p}")

    with tempfile.TemporaryDirectory() as td:
        tmp = Path(td)
        tank_fire = remove_dc(decode_mono(src_paths["tank_fire_168707"], tmp))
        cannon = remove_dc(decode_mono(src_paths["cannon_shot_187767"], tmp))
        expl = remove_dc(decode_mono(src_paths["tank_explosion_231765"], tmp))
        breech = remove_dc(decode_mono(src_paths["breech_handle_459640"], tmp))
        baseline_raw = remove_dc(decode_mono(src_paths["baseline_v024"], tmp))

    # Extract clean reusable CC0 layers
    tf_punch = apply_fade(soft_limit(hp_1pole(trim(tank_fire, 0.0, 0.85), 45.0), 0.78), 1.0, 120.0)
    cn_body = apply_fade(soft_limit(hp_1pole(trim(cannon, 0.08, 1.95), 35.0), 0.75), 1.0, 260.0)
    cn_low = lp_2pole(pitch_resample(trim(cannon, 0.08, 1.45), 0.72), 210.0)
    cn_low = apply_fade(cn_low, 1.5, 320.0)
    ex_sub = lp_2pole(hp_1pole(pitch_resample(trim(expl, 0.0, 1.80), 0.88), 28.0), 180.0)
    ex_sub = apply_fade(ex_sub, 2.0, 480.0)
    breech_clack = apply_fade(hp_1pole(trim(breech, 0.68, 1.18), 180.0), 2.0, 80.0)

    # Target active RMS for fair loudness-matched character comparison (headroom well below -1 dBFS)
    target_rms_db = -14.5
    max_peak_db = -1.2

    baseline = match_active_rms(apply_fade(baseline_raw, 0.5, 80.0), target_rms_db, max_peak_db)

    # Palette A — Natural Mechanical Realism: crisp transient crack, mid-forward breech clack, tight outdoor decay
    pal_a_raw = mix_layers(
        [
            (tf_punch, 0.92, 0.000),
            (cn_body, 0.42, 0.004),
            (breech_clack, 0.24, 0.090),
        ],
        length_s=1.45,
    )
    pal_a_raw = simple_comb_tail(pal_a_raw, [47.0, 83.0], decay=0.22, wet=0.10)
    pal_a_raw = apply_fade(hp_1pole(pal_a_raw, 40.0), 0.5, 220.0)
    pal_a = match_active_rms(pal_a_raw, target_rms_db, max_peak_db)

    # Palette B — Heavy Cinematic Presentation: deep sub-bass body, wide atmospheric tail, authoritative chest punch
    pal_b_raw = mix_layers(
        [
            (tf_punch, 0.72, 0.000),
            (cn_body, 0.62, 0.006),
            (cn_low, 0.95, 0.002),
            (ex_sub, 0.78, 0.008),
            (breech_clack, 0.14, 0.125),
        ],
        length_s=2.45,
    )
    pal_b_raw = simple_comb_tail(pal_b_raw, [71.0, 118.0, 189.0], decay=0.34, wet=0.14)
    pal_b_raw = apply_fade(hp_1pole(pal_b_raw, 28.0), 0.5, 420.0)
    pal_b = match_active_rms(pal_b_raw, target_rms_db, max_peak_db)

    # Palette C — Hybrid Natural & Cinematic: sharp mechanical crack + controlled weighted sub + natural medium tail
    pal_c_raw = mix_layers(
        [
            (tf_punch, 0.88, 0.000),
            (cn_body, 0.55, 0.005),
            (cn_low, 0.58, 0.003),
            (ex_sub, 0.42, 0.010),
            (breech_clack, 0.22, 0.095),
        ],
        length_s=1.95,
    )
    pal_c_raw = simple_comb_tail(pal_c_raw, [58.0, 109.0], decay=0.28, wet=0.12)
    pal_c_raw = apply_fade(hp_1pole(pal_c_raw, 32.0), 0.5, 320.0)
    pal_c = match_active_rms(pal_c_raw, target_rms_db, max_peak_db)

    outputs = {
        "baseline_v024_fire": (OUT_DIR / "baseline_v024_fire.wav", baseline, "Current v0.24 combat_fire_main.wav loudness-matched for comparison"),
        "palette_A_natural_mechanical": (OUT_DIR / "palette_A_natural_mechanical.wav", pal_a, "A: Crisp mechanical transient + metallic breech clack + tight outdoor tail (1.45s)"),
        "palette_B_heavy_cinematic": (OUT_DIR / "palette_B_heavy_cinematic.wav", pal_b, "B: Deep sub-bass body + layered explosion low-end + broad atmospheric tail (2.45s)"),
        "palette_C_hybrid_balanced": (OUT_DIR / "palette_C_hybrid_balanced.wav", pal_c, "C: Sharp mechanical crack + controlled weighted sub-punch + natural medium tail (1.95s)"),
    }
    for _, (path, smp, _) in outputs.items():
        write_wav(path, smp)

    # Build sequential comparison WAV: Baseline -> 1.1s gap -> A -> 1.1s gap -> B -> 1.1s gap -> C
    gap = [0.0] * int(round(1.1 * SR))
    lead = [0.0] * int(round(0.35 * SR))
    comparison = lead + baseline + gap + pal_a + gap + pal_b + gap + pal_c + lead
    cmp_path = OUT_DIR / "comparison_baseline_A_B_C_loudness_matched.wav"
    write_wav(cmp_path, comparison)

    manifest = {
        "milestone": "IF-014",
        "requirement": "AUD-001",
        "pipeline": "scripts/audio_prep/prepare_if014_fire_palettes.py",
        "sample_rate_hz": SR,
        "format": "mono 16-bit PCM WAV",
        "loudness_matching_target_active_rms_dbfs": target_rms_db,
        "peak_ceiling_dbfs": max_peak_db,
        "note": "All palettes synthesized strictly from existing verified CC0 1.0 originals (zero new downloads, zero proprietary game audio).",
        "sources": {
            k: {"path": str(p.relative_to(REPO_ROOT)), "bytes": p.stat().st_size, "sha256": sha256_file(p)}
            for k, p in src_paths.items()
        },
        "derivatives": {},
        "comparison_sequence": {
            "file": str(cmp_path.relative_to(REPO_ROOT)),
            "order": ["baseline_v024_fire", "palette_A_natural_mechanical", "palette_B_heavy_cinematic", "palette_C_hybrid_balanced"],
            "gap_seconds": 1.1,
            "sha256": sha256_file(cmp_path),
            **measure_stats(comparison),
        },
    }
    for k, (path, smp, desc) in outputs.items():
        manifest["derivatives"][k] = {
            "file": str(path.relative_to(REPO_ROOT)),
            "description": desc,
            "sha256": sha256_file(path),
            **measure_stats(smp),
        }

    manifest_path = OUT_DIR / "palettes_manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Wrote {len(outputs)} palettes + comparison WAV + manifest to {OUT_DIR}")


if __name__ == "__main__":
    main()
