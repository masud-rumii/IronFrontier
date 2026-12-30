#!/usr/bin/env python3
"""
IronFrontier IF-013 — Deterministic Tank Explosion Audio Preparation.

Reads gitignored IronFrontier-Assets/Audio/CombatOriginal/231765__unfa__tank-explosion.flac read-only,
downsamples 192 kHz 24-bit stereo -> 44.1 kHz 16-bit mono PCM WAV, trims quiet tail beyond 3.20 s,
removes DC offset, applies 28 Hz 1-pole HPF, smooth soft-limit + peak normalize to -1.5 dBFS,
writes derivative + listening preview + manifest JSON. Pure Python stdlib + macOS afconvert.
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

TARGET_SR = 44100


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def dbfs(val: float) -> float:
    return 20.0 * math.log10(max(val, 1e-12))


def main() -> None:
    repo = Path(__file__).resolve().parents[2]
    src = repo / "IronFrontier-Assets" / "Audio" / "CombatOriginal" / "231765__unfa__tank-explosion.flac"
    out_dir = repo / "IronFrontier-Assets" / "Audio" / "CombatPrepared"
    out_dir.mkdir(parents=True, exist_ok=True)
    if not src.is_file():
        raise FileNotFoundError(f"Missing original explosion audio: {src}")

    with tempfile.TemporaryDirectory() as td:
        dec = Path(td) / "exp.wav"
        subprocess.run(["afconvert", "-f", "WAVE", "-d", f"LEI32@{TARGET_SR}", str(src), str(dec)], check=True)
        with wave.open(str(dec), "rb") as w:
            ch, n = w.getnchannels(), w.getnframes()
            raw = array.array("i")
            raw.frombytes(w.readframes(n))

    inv = 1.0 / 2147483648.0
    if ch == 1:
        mono = [raw[i] * inv for i in range(n)]
    else:
        mono = [0.5 * (raw[2 * i] + raw[2 * i + 1]) * inv for i in range(n)]

    # Trim to 3.20 s (captures crisp blast + rich outdoor rumble tail without 4 s dead silence).
    max_n = min(len(mono), int(round(3.20 * TARGET_SR)))
    mono = mono[:max_n]

    # DC block + 28 Hz high-pass filter.
    mean = sum(mono) / len(mono)
    mono = [x - mean for x in mono]
    rc = 1.0 / (2.0 * math.pi * 28.0)
    alpha = rc / (rc + (1.0 / TARGET_SR))
    hp = [0.0] * len(mono)
    prev_y = 0.0
    prev_x = mono[0]
    for i, x in enumerate(mono):
        y = alpha * (prev_y + x - prev_x)
        hp[i] = y
        prev_y = y
        prev_x = x

    # Smooth soft-knee ceiling + normalize peak to -1.5 dBFS.
    knee = 0.85
    span = 1.0 - knee
    lim = [x if abs(x) <= knee else math.copysign(knee + span * math.tanh((abs(x) - knee) / span), x) for x in hp]
    peak = max((abs(x) for x in lim), default=1e-9)
    gain = (10.0 ** (-1.5 / 20.0)) / peak
    out = [max(-0.9999, min(0.9999, x * gain)) for x in lim]

    # Short 3 ms fade-in & 0.55 s natural tail fade-out.
    fi = int(round(0.003 * TARGET_SR))
    fo = int(round(0.55 * TARGET_SR))
    for i in range(min(fi, len(out))):
        out[i] *= i / max(1, fi)
    for i in range(min(fo, len(out))):
        out[len(out) - 1 - i] *= i / max(1, fo)

    dst = out_dir / "combat_tank_explosion.wav"
    pcm = array.array("h", (max(-32767, min(32767, int(round(x * 32767.0)))) for x in out))
    with wave.open(str(dst), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(TARGET_SR)
        w.writeframes(pcm.tobytes())

    final_peak = max(abs(x) for x in out)
    final_rms = math.sqrt(sum(x * x for x in out) / len(out))
    clips = sum(1 for v in pcm if abs(v) >= 32767)
    info = {
        "source": src.name,
        "source_sha256": sha256_file(src),
        "output": dst.name,
        "output_sha256": sha256_file(dst),
        "duration_s": round(len(out) / TARGET_SR, 3),
        "bytes": dst.stat().st_size,
        "peak_dbfs": round(dbfs(final_peak), 2),
        "rms_dbfs": round(dbfs(final_rms), 2),
        "clipped_samples": clips,
    }
    (out_dir / "explosion_manifest.json").write_text(json.dumps(info, indent=2))
    print(json.dumps(info, indent=2))


if __name__ == "__main__":
    main()
