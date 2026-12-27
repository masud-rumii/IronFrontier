#!/usr/bin/env python3
"""
IronFrontier IF-009 Stage B1 — Reproducible Audio Preparation Pipeline.

Pure Python 3.13 stdlib + macOS built-in afconvert/afinfo.
Reads IronFrontier-Assets/Audio/Original/ read-only and writes normalized
44.1 kHz / 16-bit mono PCM WAV derivatives + manifest to
IronFrontier-Assets/Audio/Prepared/.

No external dependencies, no workstation-specific hardcoded paths.
"""

from __future__ import annotations

import argparse
import array
import datetime
import hashlib
import json
import math
import os
import random
import shutil
import subprocess
import tempfile
import wave
from pathlib import Path
from typing import Dict, List, Tuple

TARGET_SR = 44100
PEAK_CEILING_DB = -1.0
PEAK_CEILING = 10.0 ** (PEAK_CEILING_DB / 20.0)


# ---------------------------------------------------------------------------
# Low-level I/O & DSP helpers (pure Python stdlib)
# ---------------------------------------------------------------------------

def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def dbfs(val: float) -> float:
    return 20.0 * math.log10(max(val, 1e-12))


def decode_to_pcm32(src: Path, dst_wav: Path, target_sr: int = TARGET_SR) -> Tuple[int, int, int, array.array]:
    """Decode any CoreAudio-supported format (WAV/AIFF/MP3/FLAC/M4A) to LEI32 WAV."""
    cmd = [
        "afconvert",
        "-f", "WAVE",
        "-d", f"LEI32@{target_sr}",
        str(src),
        str(dst_wav),
    ]
    subprocess.run(cmd, check=True)
    with wave.open(str(dst_wav), "rb") as w:
        ch = w.getnchannels()
        sr = w.getframerate()
        sw = w.getsampwidth()
        n = w.getnframes()
        if sw != 4:
            raise RuntimeError(f"Expected 32-bit PCM from afconvert, got {sw * 8}-bit for {src.name}")
        raw = w.readframes(n)
    arr = array.array("i")
    arr.frombytes(raw)
    return ch, sr, n, arr


def to_mono(ch: int, n: int, arr: array.array, mode: str = "sum") -> List[float]:
    scale = 1.0 / 2147483648.0
    if ch == 1:
        return [x * scale for x in arr]
    if mode == "L":
        return [arr[2 * i] * scale for i in range(n)]
    if mode == "R":
        return [arr[2 * i + 1] * scale for i in range(n)]
    if mode == "sum":
        return [0.5 * (arr[2 * i] + arr[2 * i + 1]) * scale for i in range(n)]
    raise ValueError(f"Unknown mono mode: {mode}")


def remove_dc(sig: List[float]) -> List[float]:
    if not sig:
        return sig
    mean = sum(sig) / len(sig)
    return [x - mean for x in sig]


def slice_sec(sig: List[float], sr: int, start_s: float, end_s: float) -> List[float]:
    i0 = max(0, min(len(sig), int(round(start_s * sr))))
    i1 = max(i0, min(len(sig), int(round(end_s * sr))))
    return sig[i0:i1]


def one_pole_lpf(sig: List[float], sr: int, fc: float) -> List[float]:
    if fc <= 0.0 or fc >= sr * 0.49 or not sig:
        return sig[:]
    a = 1.0 - math.exp(-2.0 * math.pi * fc / sr)
    y = sig[0]
    out = [0.0] * len(sig)
    for i, x in enumerate(sig):
        y += a * (x - y)
        out[i] = y
    return out


def one_pole_hpf(sig: List[float], sr: int, fc: float) -> List[float]:
    if fc <= 0.0 or not sig:
        return sig[:]
    lp = one_pole_lpf(sig, sr, fc)
    return [sig[i] - lp[i] for i in range(len(sig))]


def hpf_2nd(sig: List[float], sr: int, fc: float) -> List[float]:
    """Cascaded two 1-pole HPFs for 12 dB/oct rumble rolloff."""
    return one_pole_hpf(one_pole_hpf(sig, sr, fc), sr, fc)


def lpf_2nd(sig: List[float], sr: int, fc: float) -> List[float]:
    return one_pole_lpf(one_pole_lpf(sig, sr, fc), sr, fc)


def high_shelf_approx(sig: List[float], sr: int, fc: float, boost_db: float) -> List[float]:
    """Simple additive 1-pole high-band lift/cut."""
    if abs(boost_db) < 1e-4:
        return sig[:]
    gain = 10.0 ** (boost_db / 20.0) - 1.0
    hi = one_pole_hpf(sig, sr, fc)
    return [sig[i] + gain * hi[i] for i in range(len(sig))]


def resample_linear(sig: List[float], rate: float) -> List[float]:
    """Pitch-shift by constant playback rate (>1 raises pitch & shortens)."""
    if abs(rate - 1.0) < 1e-6 or len(sig) < 2:
        return sig[:]
    out_len = max(1, int(len(sig) / rate))
    last = len(sig) - 1
    out = [0.0] * out_len
    for i in range(out_len):
        pos = i * rate
        idx = int(pos)
        if idx >= last:
            out[i] = sig[last]
        else:
            frac = pos - idx
            out[i] = sig[idx] * (1.0 - frac) + sig[idx + 1] * frac
    return out


def make_loop_crossfade(sig: List[float], sr: int, xfade_s: float) -> List[float]:
    """Equal-power wraparound crossfade: blends tail xfade_s into head xfade_s."""
    xf = int(round(xfade_s * sr))
    if xf < 16 or len(sig) <= xf * 3:
        return sig[:]
    body_len = len(sig) - xf
    out = sig[:body_len]
    for i in range(xf):
        t = i / float(xf - 1)
        g_in = math.sin(0.5 * math.pi * t)
        g_out = math.cos(0.5 * math.pi * t)
        # Head fades in while tail fades out, so end of out meets start seamlessly
        out[i] = sig[i] * g_in + sig[body_len + i] * g_out
    return out


def fit_loop_len(sig: List[float], sr: int, target_s: float, xfade_s: float = 0.35) -> List[float]:
    """Repeat/trim/crossfade a loopable segment cleanly to target_s."""
    target_n = int(round(target_s * sr))
    xf = int(round(xfade_s * sr))
    need = target_n + xf
    if len(sig) >= need:
        return make_loop_crossfade(sig[:need], sr, xfade_s)
    # Extend via equal-power overlap-add tile
    cur = sig[:]
    while len(cur) < need:
        cur = make_loop_crossfade(cur + sig, sr, min(xfade_s, len(sig) * 0.25 / sr))
    return make_loop_crossfade(cur[:need], sr, xfade_s)


def apply_fades(sig: List[float], sr: int, fade_in_s: float, fade_out_s: float) -> List[float]:
    out = sig[:]
    fi = min(len(out), int(round(fade_in_s * sr)))
    fo = min(len(out), int(round(fade_out_s * sr)))
    for i in range(fi):
        out[i] *= math.sin(0.5 * math.pi * (i / max(1, fi)))
    for i in range(fo):
        out[len(out) - 1 - i] *= math.sin(0.5 * math.pi * (i / max(1, fo)))
    return out


def normalize_rms(sig: List[float], target_rms_db: float, max_peak_db: float = PEAK_CEILING_DB) -> Tuple[List[float], float]:
    """Normalize RMS to target_rms_db while respecting max_peak_db hard ceiling."""
    if not sig:
        return sig, 0.0
    rms = math.sqrt(sum(x * x for x in sig) / len(sig))
    pk = max(abs(x) for x in sig)
    if rms < 1e-10 or pk < 1e-10:
        return sig[:], 0.0
    gain = (10.0 ** (target_rms_db / 20.0)) / rms
    max_gain = (10.0 ** (max_peak_db / 20.0)) / pk
    if gain > max_gain:
        gain = max_gain
    gain_db = 20.0 * math.log10(gain)
    return [x * gain for x in sig], gain_db


def normalize_peak(sig: List[float], target_peak_db: float = -2.0) -> Tuple[List[float], float]:
    if not sig:
        return sig, 0.0
    pk = max(abs(x) for x in sig)
    if pk < 1e-10:
        return sig[:], 0.0
    gain = (10.0 ** (target_peak_db / 20.0)) / pk
    return [x * gain for x in sig], 20.0 * math.log10(gain)


def mix_tracks(layers: List[Tuple[List[float], float]], sr: int) -> List[float]:
    """Mix mono layers of matching length (or loop shorter ones) with linear weights."""
    n = max(len(s) for s, _ in layers)
    out = [0.0] * n
    for sig, w in layers:
        ln = len(sig)
        for i in range(n):
            out[i] += sig[i % ln] * w
    return out


def soft_spool_down(src_loop: List[float], sr: int, dur_s: float = 4.8,
                    start_rate: float = 1.0, end_rate: float = 0.28) -> List[float]:
    """Derived turbine spool-down: exponential pitch drop + progressive LPF + decay."""
    out_n = int(round(dur_s * sr))
    out = [0.0] * out_n
    ln = len(src_loop)
    pos = 0.0
    lp_y = 0.0
    for i in range(out_n):
        u = i / float(max(1, out_n - 1))
        # Smooth exponential rate decay
        rate = start_rate * ((end_rate / start_rate) ** (u ** 1.15))
        idx = int(pos) % ln
        nxt = (idx + 1) % ln
        frac = pos - math.floor(pos)
        s = src_loop[idx] * (1.0 - frac) + src_loop[nxt] * frac
        pos += rate
        # Progressive darkening from ~8000 Hz down to ~220 Hz
        fc = 8000.0 * ((220.0 / 8000.0) ** (u ** 0.9))
        a = 1.0 - math.exp(-2.0 * math.pi * fc / sr)
        lp_y += a * (s - lp_y)
        # Amplitude envelope: quick initial presence, steady drop, smooth zero tail
        env = ((1.0 - u) ** 1.35)
        if i < int(0.03 * sr):
            env *= math.sin(0.5 * math.pi * (i / max(1, int(0.03 * sr))))
        out[i] = lp_y * env
    return apply_fades(out, sr, 0.02, 0.25)


def make_turbine_preview_sweep(idle_loop: List[float], load_loop: List[float], sr: int) -> List[float]:
    """
    12 s owner-audition sweep:
      0.0-2.5s: steady idle
      2.5-5.5s: spool-up crossfade + slight pitch rise to load
      5.5-8.5s: steady load
      8.5-12.0s: spool-down crossfade back to idle + gentle fade-out
    """
    out_n = int(round(12.0 * sr))
    out = [0.0] * out_n
    li, ll = len(idle_loop), len(load_loop)
    pi = 0.0
    pl = 0.0
    for i in range(out_n):
        t = i / float(sr)
        if t < 2.5:
            blend = 0.0
            ri, rl = 1.0, 0.85
        elif t < 5.5:
            blend = (t - 2.5) / 3.0
            ri = 1.0 + 0.14 * blend
            rl = 0.85 + 0.15 * blend
        elif t < 8.5:
            blend = 1.0
            ri, rl = 1.14, 1.0
        else:
            u = (t - 8.5) / 3.5
            blend = max(0.0, 1.0 - u * 1.15)
            ri = 1.0 + 0.14 * blend
            rl = 0.85 + 0.15 * blend
        g_i = math.cos(0.5 * math.pi * blend)
        g_l = math.sin(0.5 * math.pi * blend)
        si = idle_loop[int(pi) % li]
        sl = load_loop[int(pl) % ll]
        pi += ri
        pl += rl
        val = si * g_i + sl * g_l
        if t > 11.2:
            val *= math.cos(0.5 * math.pi * ((t - 11.2) / 0.8))
        out[i] = val
    return apply_fades(out, sr, 0.02, 0.05)


def measure_stats(sig: List[float], sr: int) -> Dict[str, object]:
    n = len(sig)
    pk = max(abs(x) for x in sig) if n else 0.0
    rms = math.sqrt(sum(x * x for x in sig) / n) if n else 0.0
    dc = sum(sig) / n if n else 0.0
    clips = sum(1 for x in sig if abs(x) >= 0.9999)
    seam = abs(sig[0] - sig[-1]) if n > 1 else 0.0
    # Spectral energy bands (Low<250, Mid 250-2500, Hi>2500)
    seg = sig[:min(n, sr * 8)]
    l1 = one_pole_lpf(seg, sr, 250.0)
    l2 = one_pole_lpf(seg, sr, 2500.0)
    el = sum(v * v for v in l1)
    em = sum((l2[i] - l1[i]) ** 2 for i in range(len(seg)))
    eh = sum((seg[i] - l2[i]) ** 2 for i in range(len(seg)))
    tot = el + em + eh + 1e-18
    return {
        "frames": n,
        "dur_s": round(n / float(sr), 3),
        "pk_db": round(dbfs(pk), 2),
        "rms_db": round(dbfs(rms), 2),
        "crest_db": round(dbfs(pk) - dbfs(rms), 2),
        "dc": round(dc, 6),
        "clips": clips,
        "seam_delta": round(seam, 6),
        "bands_pct_low_mid_hi": [round(100.0 * el / tot, 1), round(100.0 * em / tot, 1), round(100.0 * eh / tot, 1)],
    }


def write_wav_pcm16_mono(path: Path, sig: List[float], sr: int = TARGET_SR) -> Dict[str, object]:
    path.parent.mkdir(parents=True, exist_ok=True)
    clamped = []
    clips_post = 0
    for x in sig:
        if x > 0.99996:
            clips_post += 1
            x = 0.99996
        elif x < -0.99996:
            clips_post += 1
            x = -0.99996
        clamped.append(int(round(x * 32767.0)))
    arr = array.array("h", clamped)
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(sr)
        w.writeframes(arr.tobytes())
    stats = measure_stats(sig, sr)
    stats["file_bytes"] = path.stat().st_size
    stats["sha256"] = sha256_file(path)
    stats["pcm16_clips"] = clips_post
    stats["est_vorbis_96k_bytes"] = int(round((len(sig) / float(sr)) * 12000.0))
    stats["est_24k_pcm16_bytes"] = int(round((len(sig) / float(sr)) * 24000.0 * 2))
    return stats


# ---------------------------------------------------------------------------
# Main pipeline
# ---------------------------------------------------------------------------

def build_grass_loop(grass_src: List[float], sr: int, target_s: float = 4.0) -> List[float]:
    """
    Assemble a continuous, non-periodic soft-ground crunch loop from the
    verified scrape/scuff clusters in 556042 (clusters ~48.8..58.4 s & 60.0..67.4 s).
    Uses deterministic seed 42 for exact reproducibility.
    """
    rng = random.Random(42)
    scrape_windows = [
        (48.75, 49.25),
        (49.85, 50.45),
        (50.95, 51.55),
        (52.25, 52.85),
        (53.55, 54.05),
        (54.65, 55.25),
        (55.85, 56.25),
        (56.75, 57.35),
        (57.85, 58.45),
        (61.55, 61.85),
        (62.45, 62.75),
        (64.45, 64.75),
        (65.45, 65.75),
        (67.25, 67.45),
    ]
    grains: List[List[float]] = []
    for t0, t1 in scrape_windows:
        g = slice_sec(grass_src, sr, t0, t1)
        g = remove_dc(g)
        g = hpf_2nd(g, sr, 90.0)
        # Pitch slightly lower (0.82x) so mountain-boot scrape reads as heavier tread
        g = resample_linear(g, 0.82)
        g = apply_fades(g, sr, 0.06, 0.08)
        g, _ = normalize_rms(g, -20.0, -3.0)
        grains.append(g)

    out_n = int(round(target_s * sr))
    pad_n = int(round(0.6 * sr))
    buf = [0.0] * (out_n + pad_n)
    cursor = 0
    while cursor < out_n + pad_n // 2:
        g = grains[rng.randrange(len(grains))]
        gain = rng.uniform(0.75, 1.05)
        for i, v in enumerate(g):
            pos = cursor + i
            if pos < len(buf):
                buf[pos] += v * gain
        # Dense overlap (38-55% of grain length) eliminates footsteps rhythm
        step = int(len(g) * rng.uniform(0.35, 0.52))
        cursor += max(int(0.10 * sr), step)
    buf = lpf_2nd(buf, sr, 5500.0)
    return make_loop_crossfade(buf[:out_n + int(0.35 * sr)], sr, 0.35)


def run_pipeline(repo_root: Path, orig_dir: Path, out_dir: Path) -> None:
    if out_dir.exists():
        shutil.rmtree(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    source_map = {
        "542582": ("542582__adr1911__start-up-sound-us-army-m1a1-tank-gas-turbine-engine.mp3", "sum", "CC0 1.0", "adr1911", "https://freesound.org/people/adr1911/sounds/542582/"),
        "69203":  ("69203__digifishmusic__qantas-city-flyer-670-preflight-idle.wav", "sum", "CC BY 4.0", "digifishmusic", "https://freesound.org/people/digifishmusic/sounds/69203/"),
        "128614": ("128614__smidoid__jetengine-loop.aiff", "sum", "CC BY 4.0", "smidoid", "https://freesound.org/people/smidoid/sounds/128614/"),
        "565492": ("565492__jakegwizdak__turbine-loop.wav", "sum", "CC0 1.0", "Jakegwizdak", "https://freesound.org/people/Jakegwizdak/sounds/565492/"),
        "121531": ("121531__cognito-perceptu__tracked-vehicle.wav", "sum", "CC0 1.0", "cognito perceptu", "https://freesound.org/people/cognito%20perceptu/sounds/121531/"),
        "824121": ("824121__derjuli__servomotor.wav", "R", "CC0 1.0", "derjuli", "https://freesound.org/people/derjuli/sounds/824121/"),
        "86234":  ("86234__nmscher__car_suspension_creak.aiff", "sum", "CC0 1.0", "nmscher", "https://freesound.org/people/nmscher/sounds/86234/"),
        "263620": ("263620__zaneclampett__metal-thud.wav", "sum", "CC0 1.0", "zaneclampett", "https://freesound.org/people/zaneclampett/sounds/263620/"),
        "341069": ("341069__seth-m__gravel-road.wav", "sum", "CC0 1.0", "seth-m", "https://freesound.org/people/seth-m/sounds/341069/"),
        "591079": ("591079__orlandorizo__car-rolling-on-asphalt.wav", "sum", "CC0 1.0", "orlandorizo", "https://freesound.org/people/orlandorizo/sounds/591079/"),
        "556042": ("556042__nox_sound__footsteps_mountain_boots_grass_mono.wav", "sum", "CC0 1.0", "Nox_Sound", "https://freesound.org/people/Nox_Sound/sounds/556042/"),
    }

    originals_meta: Dict[str, dict] = {}
    decoded: Dict[str, List[float]] = {}
    decoded_lr: Dict[str, Tuple[List[float], List[float]]] = {}

    with tempfile.TemporaryDirectory(prefix="if009_audio_") as tmp:
        tmp_path = Path(tmp)
        for sid, (fname, mono_mode, lic, creator, url) in source_map.items():
            src = orig_dir / fname
            if not src.is_file():
                raise FileNotFoundError(f"Missing required original: {src}")
            dst = tmp_path / f"{sid}.wav"
            ch, sr, n, arr = decode_to_pcm32(src, dst, TARGET_SR)
            sig = remove_dc(to_mono(ch, n, arr, mode=mono_mode))
            decoded[sid] = sig
            if ch == 2:
                decoded_lr[sid] = (remove_dc(to_mono(ch, n, arr, "L")), remove_dc(to_mono(ch, n, arr, "R")))
            originals_meta[sid] = {
                "filename": fname,
                "sha256": sha256_file(src),
                "bytes": src.stat().st_size,
                "decoded_sr": sr,
                "orig_channels": ch,
                "mono_mode_used": mono_mode,
                "license": lic,
                "creator": creator,
                "url": url,
                "pre_stats": measure_stats(sig, sr),
            }

    outputs: Dict[str, dict] = {}

    def emit(rel: str, sig: List[float], sources: List[str], notes: str, loop: bool, gain_db: float = 0.0) -> List[float]:
        out_path = out_dir / rel
        st = write_wav_pcm16_mono(out_path, sig, TARGET_SR)
        outputs[rel] = {
            "sources": sources,
            "is_loop": loop,
            "applied_gain_db": round(gain_db, 2),
            "notes": notes,
            "stats": st,
        }
        print(f"  WROTE {rel:52s} | {st['dur_s']:6.3f}s | pk={st['pk_db']:6.2f} rms={st['rms_db']:6.2f} | seam={st['seam_delta']:.5f} | {st['file_bytes']//1024:4d} KB")
        return sig

    print("=== Generating IF-009 Stage B1 Prepared Derivatives ===")

    # 1. Startup one-shots (542582 authentic M1A1 turbine)
    s_full = slice_sec(decoded["542582"], TARGET_SR, 2.02, 23.80)
    s_full = hpf_2nd(remove_dc(s_full), TARGET_SR, 45.0)
    s_full = apply_fades(s_full, TARGET_SR, 0.04, 0.65)
    s_full, g = normalize_rms(s_full, -15.5, -1.0)
    emit("oneshots/engine_startup_full.wav", s_full, ["542582"], "Full M1A1 startup ignition-to-idle plateau (2.02..23.80s, DC removed, 45Hz HPF)", False, g)

    s_short = slice_sec(decoded["542582"], TARGET_SR, 2.02, 13.50)
    s_short = hpf_2nd(remove_dc(s_short), TARGET_SR, 45.0)
    s_short = apply_fades(s_short, TARGET_SR, 0.04, 0.90)
    s_short, g = normalize_rms(s_short, -15.5, -1.0)
    emit("oneshots/engine_startup_compact.wav", s_short, ["542582"], "Compact 11.5s M1A1 startup ramp (2.02..13.50s) for faster gameplay spin-up", False, g)

    # 2. Core turbine component loops (normalized to -18.0 dBFS RMS)
    m1a1_idle_raw = slice_sec(decoded["542582"], TARGET_SR, 17.80, 22.85)
    m1a1_idle_raw = hpf_2nd(remove_dc(m1a1_idle_raw), TARGET_SR, 55.0)
    m1a1_idle_loop = fit_loop_len(m1a1_idle_raw, TARGET_SR, 4.0, 0.45)
    m1a1_idle_loop, g = normalize_rms(m1a1_idle_loop, -18.0, -1.5)
    emit("loops/turbine_m1a1_plateau_idle_loop.wav", m1a1_idle_loop, ["542582"], "Authentic M1A1 idle plateau (17.80..22.85s, CC0; note 83 kbps MP3 origin)", True, g)

    apu_raw = slice_sec(decoded["69203"], TARGET_SR, 139.00, 145.50)
    apu_raw = hpf_2nd(remove_dc(apu_raw), TARGET_SR, 45.0)
    apu_idle_loop = fit_loop_len(apu_raw, TARGET_SR, 5.0, 0.50)
    apu_idle_loop, g = normalize_rms(apu_idle_loop, -18.0, -1.5)
    emit("loops/turbine_apu_idle_loop.wav", apu_idle_loop, ["69203"], "Qantas tail APU idle window (139.00..145.50s, steadiest 0.55dB window, CC BY 4.0)", True, g)

    jet_raw = hpf_2nd(remove_dc(decoded["128614"]), TARGET_SR, 40.0)
    jet_load_loop = fit_loop_len(jet_raw, TARGET_SR, 4.5, 0.35)
    jet_load_loop, g = normalize_rms(jet_load_loop, -18.0, -1.5)
    emit("loops/turbine_jet_load_loop.wav", jet_load_loop, ["128614"], "Mustang C510 jet load loop (full 5.0s trimmed to 4.5s xfade, CC BY 4.0)", True, g)

    turb_alt_raw = hpf_2nd(remove_dc(decoded["565492"]), TARGET_SR, 50.0)
    turb_alt_loop = fit_loop_len(turb_alt_raw, TARGET_SR, 3.4, 0.35)
    turb_alt_loop, g = normalize_rms(turb_alt_loop, -18.0, -1.5)
    emit("loops/turbine_alt_cc0_loop.wav", turb_alt_loop, ["565492"], "Jakegwizdak Turbine Loop (DC removed, 0.35s equal-power xfade, CC0)", True, g)

    # 3. Derived shutdown one-shots (spool-down from authentic M1A1 & APU)
    sd_m1a1 = soft_spool_down(m1a1_idle_loop, TARGET_SR, dur_s=4.8, start_rate=1.0, end_rate=0.26)
    sd_m1a1, g = normalize_rms(sd_m1a1, -18.5, -1.5)
    emit("oneshots/engine_shutdown_derived_m1a1.wav", sd_m1a1, ["542582"], "Derived spool-down (1.0->0.26x rate + progressive LPF 8k->220Hz) from M1A1 idle plateau", False, g)

    sd_apu = soft_spool_down(apu_idle_loop, TARGET_SR, dur_s=5.0, start_rate=1.0, end_rate=0.28)
    sd_apu, g = normalize_rms(sd_apu, -18.5, -1.5)
    emit("oneshots/engine_shutdown_derived_apu.wav", sd_apu, ["69203"], "Derived spool-down (1.0->0.28x rate + progressive LPF) from Qantas APU idle", False, g)

    # 4. Mechanical track loops
    trk_raw = slice_sec(decoded["121531"], TARGET_SR, 2.00, 7.60)
    trk_full = fit_loop_len(hpf_2nd(remove_dc(trk_raw), TARGET_SR, 45.0), TARGET_SR, 4.5, 0.45)
    trk_full, g = normalize_rms(trk_full, -17.0, -1.5)
    emit("loops/track_roll_loop.wav", trk_full, ["121531"], "Tracked construction vehicle steady window (2.0..7.6s, 45Hz HPF, CC0)", True, g)

    trk_hpf = fit_loop_len(hpf_2nd(remove_dc(trk_raw), TARGET_SR, 240.0), TARGET_SR, 4.5, 0.45)
    trk_hpf, g = normalize_rms(trk_hpf, -18.0, -1.5)
    emit("loops/track_clatter_hpf_loop.wav", trk_hpf, ["121531"], "Same window with 240Hz HPF to isolate metallic clatter from diesel bleed", True, g)

    # 5. Turret & barrel servo loops (R-channel ONLY to eliminate -0.35..-0.64 phase cancellation!)
    srv_turret_raw = slice_sec(decoded["824121"], TARGET_SR, 0.55, 3.45)
    # Slight 0.85x pitch down for heavier turret ring motor feel
    srv_turret_p = resample_linear(hpf_2nd(remove_dc(srv_turret_raw), TARGET_SR, 120.0), 0.85)
    srv_turret = fit_loop_len(srv_turret_p, TARGET_SR, 2.6, 0.30)
    srv_turret, g = normalize_rms(srv_turret, -20.0, -2.0)
    emit("loops/turret_servo_loop.wav", srv_turret, ["824121"], "R-channel only (avoids stereo phase cancellation), 0.55..3.45s, 0.85x pitch for heavy ring", True, g)

    srv_barrel_raw = slice_sec(decoded["824121"], TARGET_SR, 4.55, 7.95)
    srv_barrel_p = resample_linear(hpf_2nd(remove_dc(srv_barrel_raw), TARGET_SR, 150.0), 1.0)
    srv_barrel = fit_loop_len(srv_barrel_p, TARGET_SR, 2.6, 0.30)
    srv_barrel, g = normalize_rms(srv_barrel, -21.0, -2.0)
    emit("loops/barrel_servo_loop.wav", srv_barrel, ["824121"], "R-channel only, quieter 4.55..7.95s window at 1.0x pitch for elevation actuator", True, g)

    # 6. Suspension creak one-shots
    susp1 = slice_sec(decoded["86234"], TARGET_SR, 0.72, 1.38)
    susp1 = apply_fades(hpf_2nd(remove_dc(susp1), TARGET_SR, 80.0), TARGET_SR, 0.02, 0.10)
    susp1, g = normalize_peak(susp1, -3.0)
    emit("oneshots/suspension_creak_01.wav", susp1, ["86234"], "Primary creak burst (0.72..1.38s, 80Hz HPF, peak -3 dBFS)", False, g)

    susp2 = slice_sec(decoded["86234"], TARGET_SR, 5.18, 5.95)
    susp2 = apply_fades(hpf_2nd(remove_dc(susp2), TARGET_SR, 80.0), TARGET_SR, 0.02, 0.12)
    susp2, g = normalize_peak(susp2, -3.0)
    emit("oneshots/suspension_creak_02.wav", susp2, ["86234"], "Secondary creak burst (5.18..5.95s, 80Hz HPF, peak -3 dBFS)", False, g)

    # 7. Obstacle-contact thud one-shots (Hit 1 clean mono; Hit 2 R-channel ONLY to avoid 14 clipped L samples!)
    thud1 = slice_sec(decoded["263620"], TARGET_SR, 0.28, 0.88)
    thud1 = apply_fades(hpf_2nd(remove_dc(thud1), TARGET_SR, 40.0), TARGET_SR, 0.005, 0.12)
    thud1, g = normalize_peak(thud1, -2.0)
    emit("oneshots/obstacle_thud_01.wav", thud1, ["263620"], "Hit 1 (0.28..0.88s, unclipped stereo sum, peak -2 dBFS)", False, g)

    thud2_r = decoded_lr["263620"][1]
    thud2 = slice_sec(thud2_r, TARGET_SR, 1.48, 2.28)
    thud2 = apply_fades(hpf_2nd(remove_dc(thud2), TARGET_SR, 40.0), TARGET_SR, 0.005, 0.15)
    thud2, g = normalize_peak(thud2, -2.0)
    emit("oneshots/obstacle_thud_02.wav", thud2, ["263620"], "Hit 2 from R-channel ONLY (1.48..2.28s; L channel has 14 clipped samples at 0.0 dBFS)", False, g)

    # 8. Surface loops
    grav_raw = hpf_2nd(remove_dc(decoded["341069"]), TARGET_SR, 45.0)
    grav_loop = make_loop_crossfade(grav_raw, TARGET_SR, 0.30)
    grav_loop, g = normalize_rms(grav_loop, -18.0, -1.5)
    emit("loops/surface_gravel_loop.wav", grav_loop, ["341069"], "Full gravel loop with 0.30s equal-power xfade to remove raw 0.032 endpoint jump", True, g)

    conc_raw = slice_sec(decoded["591079"], TARGET_SR, 21.75, 27.75)
    conc_raw = high_shelf_approx(hpf_2nd(remove_dc(conc_raw), TARGET_SR, 55.0), TARGET_SR, 600.0, 6.0)
    conc_loop = fit_loop_len(conc_raw, TARGET_SR, 4.5, 0.45)
    conc_loop, g = normalize_rms(conc_loop, -19.0, -1.5)
    emit("loops/surface_concrete_loop.wav", conc_loop, ["591079"], "Steadiest asphalt window (21.75..27.75s), 55Hz HPF + 6dB shelf >600Hz to counter cabin boom", True, g)

    grass_loop = build_grass_loop(decoded["556042"], TARGET_SR, target_s=4.0)
    grass_loop, g = normalize_rms(grass_loop, -20.0, -2.0)
    emit("loops/surface_grass_loop.wav", grass_loop, ["556042"], "Continuous grass loop built from 14 scrape/scuff clusters (0.82x pitch, overlap-add, seed=42)", True, g)

    # 9. Three alternative layered turbine sound designs for owner comparison
    # Design A: Authentic M1A1 Hybrid (542582 + 69203 + 128614)
    a_idle_m = fit_loop_len(high_shelf_approx(m1a1_idle_loop, TARGET_SR, 1200.0, 2.0), TARGET_SR, 4.0, 0.35)
    a_idle_apu = fit_loop_len(apu_idle_loop, TARGET_SR, 4.0, 0.35)
    a_idle, ga1 = normalize_rms(make_loop_crossfade(mix_tracks([(a_idle_m, 0.65), (a_idle_apu, 0.35)], TARGET_SR), TARGET_SR, 0.25), -17.5, -1.5)
    a_load_j = fit_loop_len(resample_linear(jet_load_loop, 1.12), TARGET_SR, 4.0, 0.35)
    a_load_m = fit_loop_len(hpf_2nd(resample_linear(m1a1_idle_loop, 1.22), TARGET_SR, 180.0), TARGET_SR, 4.0, 0.35)
    a_load, ga2 = normalize_rms(make_loop_crossfade(mix_tracks([(a_load_j, 0.65), (a_load_m, 0.35)], TARGET_SR), TARGET_SR, 0.25), -16.5, -1.5)
    emit("turbine_designs/Design_A_M1A1_Hybrid/idle_loop.wav", a_idle, ["542582", "69203"], "65% M1A1 plateau + 35% Qantas APU (retains authentic whine, masks 83kbps MP3)", True, ga1)
    emit("turbine_designs/Design_A_M1A1_Hybrid/load_loop.wav", a_load, ["128614", "542582"], "65% jetengine +12% pitch + 35% M1A1 +22% pitch HPF 180Hz", True, ga2)
    emit("turbine_designs/Design_A_M1A1_Hybrid/preview_sweep_12s.wav", make_turbine_preview_sweep(a_idle, a_load, TARGET_SR), ["542582", "69203", "128614"], "12s audition sweep: idle -> spool-up -> load -> spool-down", False, 0.0)

    # Design B: Clean Hi-Fi APU + Jet (69203 + 128614, zero 83kbps MP3!)
    b_idle_apu = fit_loop_len(apu_idle_loop, TARGET_SR, 4.0, 0.35)
    b_idle_jet = fit_loop_len(lpf_2nd(resample_linear(jet_load_loop, 0.85), TARGET_SR, 650.0), TARGET_SR, 4.0, 0.35)
    b_idle, gb1 = normalize_rms(make_loop_crossfade(mix_tracks([(b_idle_apu, 0.72), (b_idle_jet, 0.28)], TARGET_SR), TARGET_SR, 0.25), -17.5, -1.5)
    b_load_j = fit_loop_len(resample_linear(jet_load_loop, 1.10), TARGET_SR, 4.0, 0.35)
    b_load_apu = fit_loop_len(hpf_2nd(resample_linear(apu_idle_loop, 1.20), TARGET_SR, 380.0), TARGET_SR, 4.0, 0.35)
    b_load, gb2 = normalize_rms(make_loop_crossfade(mix_tracks([(b_load_j, 0.78), (b_load_apu, 0.22)], TARGET_SR), TARGET_SR, 0.25), -16.5, -1.5)
    emit("turbine_designs/Design_B_CleanAPU_Jet/idle_loop.wav", b_idle, ["69203", "128614"], "72% Qantas APU + 28% jetengine -15% LPF 650Hz (cleanest 44.1/48kHz, zero MP3)", True, gb1)
    emit("turbine_designs/Design_B_CleanAPU_Jet/load_loop.wav", b_load, ["128614", "69203"], "78% jetengine +10% + 22% APU +20% HPF 380Hz", True, gb2)
    emit("turbine_designs/Design_B_CleanAPU_Jet/preview_sweep_12s.wav", make_turbine_preview_sweep(b_idle, b_load, TARGET_SR), ["69203", "128614"], "12s audition sweep: idle -> spool-up -> load -> spool-down", False, 0.0)

    # Design C: CC0-Only Zero-Attribution (542582 + 565492)
    c_idle_m = fit_loop_len(m1a1_idle_loop, TARGET_SR, 4.0, 0.35)
    c_idle_t = fit_loop_len(lpf_2nd(resample_linear(turb_alt_loop, 0.88), TARGET_SR, 900.0), TARGET_SR, 4.0, 0.35)
    c_idle, gc1 = normalize_rms(make_loop_crossfade(mix_tracks([(c_idle_m, 0.72), (c_idle_t, 0.28)], TARGET_SR), TARGET_SR, 0.25), -17.5, -1.5)
    c_load_t = fit_loop_len(resample_linear(turb_alt_loop, 1.15), TARGET_SR, 4.0, 0.35)
    c_load_m = fit_loop_len(hpf_2nd(resample_linear(m1a1_idle_loop, 1.22), TARGET_SR, 160.0), TARGET_SR, 4.0, 0.35)
    c_load, gc2 = normalize_rms(make_loop_crossfade(mix_tracks([(c_load_t, 0.55), (c_load_m, 0.45)], TARGET_SR), TARGET_SR, 0.25), -16.5, -1.5)
    emit("turbine_designs/Design_C_CC0_Only/idle_loop.wav", c_idle, ["542582", "565492"], "72% M1A1 plateau + 28% Turbine Loop -12% LPF 900Hz (100% CC0, zero attribution)", True, gc1)
    emit("turbine_designs/Design_C_CC0_Only/load_loop.wav", c_load, ["565492", "542582"], "55% Turbine Loop +15% + 45% M1A1 +22% HPF 160Hz (100% CC0)", True, gc2)
    emit("turbine_designs/Design_C_CC0_Only/preview_sweep_12s.wav", make_turbine_preview_sweep(c_idle, c_load, TARGET_SR), ["542582", "565492"], "12s audition sweep: idle -> spool-up -> load -> spool-down", False, 0.0)

    # Compute core-set runtime budget totals (assuming Design A + compact startup + 1 shutdown + 1 thud + 2 susp + tracks + 2 servo + 3 surfaces)
    core_set = [
        "oneshots/engine_startup_compact.wav",
        "oneshots/engine_shutdown_derived_m1a1.wav",
        "turbine_designs/Design_A_M1A1_Hybrid/idle_loop.wav",
        "turbine_designs/Design_A_M1A1_Hybrid/load_loop.wav",
        "loops/track_roll_loop.wav",
        "loops/turret_servo_loop.wav",
        "loops/barrel_servo_loop.wav",
        "oneshots/suspension_creak_01.wav",
        "oneshots/suspension_creak_02.wav",
        "oneshots/obstacle_thud_01.wav",
        "oneshots/obstacle_thud_02.wav",
        "loops/surface_gravel_loop.wav",
        "loops/surface_concrete_loop.wav",
        "loops/surface_grass_loop.wav",
    ]
    tot_pcm44 = sum(outputs[k]["stats"]["file_bytes"] - 44 for k in core_set)
    tot_pcm24 = sum(outputs[k]["stats"]["est_24k_pcm16_bytes"] for k in core_set)
    tot_vorb96 = sum(outputs[k]["stats"]["est_vorbis_96k_bytes"] for k in core_set)
    tot_dur = sum(outputs[k]["stats"]["dur_s"] for k in core_set)

    # Attribution notice file
    attr_text = """IronFrontier — IF-009 Audio Asset Attribution & Modifications Notice
Generated: {date}

Note: Only assets marked CC BY 4.0 require attribution if selected for the
shipped build. CC0 1.0 assets do not legally require attribution, but full
provenance is retained here for auditability.

[CC BY 4.0 — ATTRIBUTION REQUIRED IF SELECTED]
1. Qantas City Flyer 670 - Preflight Idle.wav
   Creator: digifishmusic
   Source: https://freesound.org/people/digifishmusic/sounds/69203/
   License: Creative Commons Attribution 4.0 (https://creativecommons.org/licenses/by/4.0/)
   Modifications: Extracted 139.00-145.50s window, DC removed, 45 Hz HPF, mono fold-down,
                  equal-power crossfade loop, RMS normalized; derived spool-down and layered
                  turbine Design A/B mixes.

2. jetengine loop.aif
   Creator: smidoid
   Source: https://freesound.org/people/smidoid/sounds/128614/
   License: Creative Commons Attribution 4.0 (https://creativecommons.org/licenses/by/4.0/)
   Modifications: Decoded to 44.1 kHz 16-bit mono PCM WAV, DC removed, 40 Hz HPF,
                  0.35s equal-power crossfade loop, RMS normalized; pitch-shifted and
                  layered in turbine Design A/B mixes.

[CC0 1.0 — PUBLIC DOMAIN DEDICATION (NO ATTRIBUTION REQUIRED)]
- 542582 — Start-up Sound - U.S. Army M1A1 Tank - Gas Turbine Engine.mp3 by adr1911
  https://freesound.org/people/adr1911/sounds/542582/
  Modifications: Trimmed, DC removed, 45/55 Hz HPF, mono, normalized; extracted 17.80-22.85s
                 idle plateau; derived pitch-down/LPF shutdown one-shot; layered in Design A/C.
- 565492 — Turbine Loop by Jakegwizdak
  https://freesound.org/people/Jakegwizdak/sounds/565492/
  Modifications: DC removed, 50 Hz HPF, mono, equal-power loop xfade, normalized; Design C layer.
- 121531 — tracked vehicle.wav by cognito perceptu
  https://freesound.org/people/cognito%20perceptu/sounds/121531/
  Modifications: Trimmed 2.00-7.60s, DC removed, 45 Hz / 240 Hz HPF variants, mono, xfade loop.
- 824121 — ServoMotor.wav by derjuli
  https://freesound.org/people/derjuli/sounds/824121/
  Modifications: Right-channel only (to avoid negative stereo phase cancellation), trimmed
                 0.55-3.45s (0.85x pitch) and 4.55-7.95s (1.0x), HPF, xfade loops.
- 86234 — Car_Suspension_Creak.aif by nmscher
  https://freesound.org/people/nmscher/sounds/86234/
  Modifications: Extracted bursts 0.72-1.38s & 5.18-5.95s, 80 Hz HPF, fades, peak normalized.
- 263620 — metal thud by zaneclampett
  https://freesound.org/people/zaneclampett/sounds/263620/
  Modifications: Hit 1 (0.28-0.88s) mono sum; Hit 2 (1.48-2.28s) right-channel only to avoid
                 14 clipped samples on left channel; 40 Hz HPF, fades, peak normalized.
- 341069 — gravel road by seth-m
  https://freesound.org/people/seth-m/sounds/341069/
  Modifications: DC removed, 45 Hz HPF, mono, 0.30s equal-power xfade, RMS normalized.
- 591079 — Car rolling on asphalt .wav by orlandorizo
  https://freesound.org/people/orlandorizo/sounds/591079/
  Modifications: Extracted 21.75-27.75s, 55 Hz HPF, +6 dB shelf >600 Hz, mono, xfade loop.
- 556042 — Footsteps_Mountain_Boots_Grass_Mono.wav by Nox_Sound
  https://freesound.org/people/Nox_Sound/sounds/556042/
  Modifications: Extracted 14 scrape/scuff clusters, 90 Hz HPF, 0.82x pitch, deterministic
                 overlap-add (seed=42), 5.5 kHz LPF, 0.35s equal-power xfade, RMS normalized.

Perceptual quality notice: Audio preparation verified signal integrity and math
metrics only. Owner listening audition is required before Unity import (Stage B2).
""".format(date=datetime.date.today().isoformat())
    (out_dir / "ATTRIBUTION_AUDIO.txt").write_text(attr_text, encoding="utf-8")

    manifest = {
        "generated_utc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "target_sample_rate_hz": TARGET_SR,
        "target_format": "PCM 16-bit mono WAV (LEI16)",
        "python_version": subprocess.check_output(["python3", "--version"], text=True).strip(),
        "originals": originals_meta,
        "prepared_outputs": outputs,
        "estimated_core_set_budget": {
            "clip_count": len(core_set),
            "clips": core_set,
            "total_duration_s": round(tot_dur, 2),
            "decoded_44k_pcm16_bytes": tot_pcm44,
            "decoded_44k_pcm16_mib": round(tot_pcm44 / (1024 * 1024), 3),
            "projected_24k_pcm16_bytes": tot_pcm24,
            "projected_24k_pcm16_mib": round(tot_pcm24 / (1024 * 1024), 3),
            "estimated_vorbis_96k_bytes": tot_vorb96,
            "estimated_vorbis_96k_mib": round(tot_vorb96 / (1024 * 1024), 3),
        },
        "perceptual_audition_status": "NOT RUN — requires owner listening feedback",
    }
    (out_dir / "audio_prep_manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")

    print(f"\n=== Core 14-clip Budget Summary (Design A + compact startup) ===")
    print(f"  Duration: {tot_dur:.2f} s | 44.1k PCM16: {tot_pcm44/(1024*1024):.3f} MiB | 24k PCM16 proj: {tot_pcm24/(1024*1024):.3f} MiB | Est Vorbis 96k: {tot_vorb96/(1024*1024):.3f} MiB")
    print(f"  Manifest: {out_dir / 'audio_prep_manifest.json'}")


def main() -> None:
    parser = argparse.ArgumentParser(description="IronFrontier IF-009 Stage B1 audio prep pipeline")
    default_root = Path(__file__).resolve().parents[2]
    parser.add_argument("--repo-root", type=Path, default=default_root)
    parser.add_argument("--orig-dir", type=Path, default=None)
    parser.add_argument("--out-dir", type=Path, default=None)
    args = parser.parse_args()
    root = args.repo_root.resolve()
    orig = (args.orig_dir or (root / "IronFrontier-Assets/Audio/Original")).resolve()
    out = (args.out_dir or (root / "IronFrontier-Assets/Audio/Prepared")).resolve()
    run_pipeline(root, orig, out)


if __name__ == "__main__":
    main()
