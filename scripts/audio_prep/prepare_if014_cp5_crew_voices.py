#!/usr/bin/env python3
"""
IronFrontier IF-014 CP5 — Deterministic English Crew Voice Preparation Script.

Reads original Speechma WAV recordings from:
    IronFrontier-Assets/Audio/CrewVoiceOriginal/en/
Applies a subtle, expressive-delivery-preserving Hybrid Intercom DSP profile:
  - Gentle leading/trailing silence trim (30 ms pre, 60 ms post; smooth fade-in/out)
  - Zero pitch shift, zero heavy distortion, preserves original speaker acting
  - DC blocker + 2nd-order Butterworth HPF @ 165 Hz (clears engine/cannon sub-rumble)
  - Subtle peaking EQ: -1.5 dB @ 320 Hz (anti-mud), +2.8 dB @ 2600 Hz (intelligibility)
  - 2nd-order Butterworth LPF @ 6800 Hz (gentle tank headset character)
  - Ultra-subtle intercom warmth (10% wet soft saturation)
  - Moderate RMS soft-knee compressor (threshold -18 dBFS, ratio 3.0:1, 8ms/90ms)
  - Active RMS loudness matching toward -16.5 dBFS, peak-limited to ~-3.0 dBFS (0 clips)

Outputs:
  - IronFrontier-Assets/Audio/CrewVoicePrepared/en/crew_en_<event>_<01|02>.wav
  - IronFrontier-Assets/Audio/CrewVoicePrepared/en/crew_en_audition_all16.wav
  - IronFrontier-Assets/Audio/CrewVoicePrepared/en/crew_en_manifest.json
  - Copies all 16 processed WAVs into Game/Assets/IronFrontier/Audio/CrewVoice/en/
"""

import hashlib
import json
import math
import os
import shutil
import struct
import wave
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
ORIG_DIR = REPO_ROOT / "IronFrontier-Assets" / "Audio" / "CrewVoiceOriginal" / "en"
PREP_DIR = REPO_ROOT / "IronFrontier-Assets" / "Audio" / "CrewVoicePrepared" / "en"
UNITY_DIR = REPO_ROOT / "Game" / "Assets" / "IronFrontier" / "Audio" / "CrewVoice" / "en"
ZIP_PATH = REPO_ROOT / "IronFrontier-Assets" / "Audio" / "crew_voice.zip"

MAPPING = [
    ("Successful hit 1.wav", "crew_en_hit_damage_01.wav", "hit_damage", 1),
    ("Successful hit 2.wav", "crew_en_hit_damage_02.wav", "hit_damage", 2),
    ("Missed shot 1.wav", "crew_en_miss_01.wav", "miss", 1),
    ("Missed shot 2.wav", "crew_en_miss_02.wav", "miss", 2),
    ("Hit without damage 1.wav", "crew_en_no_damage_01.wav", "no_damage", 1),
    ("Hit without damage 2.wav", "crew_en_no_damage_02.wav", "no_damage", 2),
    ("Enemy destroyed 1.wav", "crew_en_target_destroyed_01.wav", "target_destroyed", 1),
    ("Enemy destroyed 2.wav", "crew_en_target_destroyed_02.wav", "target_destroyed", 2),
    ("Player receives damage 1.wav", "crew_en_player_damaged_01.wav", "player_damaged", 1),
    ("Player receives damage 2.wav", "crew_en_player_damaged_02.wav", "player_damaged", 2),
    ("Player vehicle destroyed 1.wav", "crew_en_player_destroyed_01.wav", "player_destroyed", 1),
    ("Player vehicle destroyed 2.wav", "crew_en_player_destroyed_02.wav", "player_destroyed", 2),
    ("Reload complete 1.wav", "crew_en_reload_ready_01.wav", "reload_ready", 1),
    ("Reload complete 2.wav", "crew_en_reload_ready_02.wav", "reload_ready", 2),
    ("Respawn 1.wav", "crew_en_respawned_01.wav", "respawned", 1),
    ("Respawn 2.wav", "crew_en_respawned_02.wav", "respawned", 2),
]

TARGET_PEAK_DBFS = -3.0
TARGET_ACTIVE_RMS_DBFS = -16.5


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def read_wav_mono(path: Path):
    with wave.open(str(path), "rb") as w:
        ch = w.getnchannels()
        sw = w.getsampwidth()
        sr = w.getframerate()
        nf = w.getnframes()
        raw = w.readframes(nf)
    if sw != 2:
        raise ValueError(f"Expected 16-bit PCM WAV, got {sw*8}-bit: {path}")
    vals = struct.unpack("<" + "h" * (len(raw) // 2), raw)
    if ch == 1:
        return [v / 32768.0 for v in vals], sr, ch, sw * 8
    # Fold down safely if ever stereo
    out = []
    for i in range(0, len(vals), ch):
        out.append(sum(vals[i : i + ch]) / (ch * 32768.0))
    return out, sr, ch, sw * 8


def write_wav_mono_16(path: Path, samples, sr: int):
    path.parent.mkdir(parents=True, exist_ok=True)
    pcm = [max(-32767, min(32767, int(round(s * 32767.0)))) for s in samples]
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(sr)
        w.writeframes(struct.pack("<" + "h" * len(pcm), *pcm))


def analyze(samples, sr: int):
    if not samples:
        return {"durSec": 0.0, "peakDbfs": -120.0, "rmsDbfs": -120.0, "activeRmsDbfs": -120.0, "clips": 0, "leadMs": 0.0, "trailMs": 0.0, "dcOffset": 0.0}
    peak = max(abs(x) for x in samples)
    peak_db = 20.0 * math.log10(peak) if peak > 1e-9 else -120.0
    rms = math.sqrt(sum(x * x for x in samples) / len(samples))
    rms_db = 20.0 * math.log10(rms) if rms > 1e-9 else -120.0
    active = [x for x in samples if abs(x) > 0.015]
    a_rms = math.sqrt(sum(x * x for x in active) / len(active)) if active else rms
    a_rms_db = 20.0 * math.log10(a_rms) if a_rms > 1e-9 else -120.0
    clips = sum(1 for x in samples if abs(x) >= 0.9995)
    dc = sum(samples) / len(samples)
    lead = next((i for i, x in enumerate(samples) if abs(x) > 0.01), len(samples))
    last = next((i for i in range(len(samples) - 1, -1, -1) if abs(x := samples[i]) > 0.01), 0)
    return {
        "durSec": round(len(samples) / sr, 4),
        "peakDbfs": round(peak_db, 2),
        "rmsDbfs": round(rms_db, 2),
        "activeRmsDbfs": round(a_rms_db, 2),
        "clips": clips,
        "leadMs": round((lead / sr) * 1000.0, 1),
        "trailMs": round(((len(samples) - 1 - last) / sr) * 1000.0, 1),
        "dcOffset": round(dc, 6),
    }


def apply_biquad(samples, b0, b1, b2, a1, a2):
    out = [0.0] * len(samples)
    x1 = x2 = y1 = y2 = 0.0
    for i, x in enumerate(samples):
        y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
        x2, x1 = x1, x
        y2, y1 = y1, y
        out[i] = y
    return out


def biquad_hpf(fc, q, sr):
    w0 = 2.0 * math.pi * fc / sr
    c, s = math.cos(w0), math.sin(w0)
    alpha = s / (2.0 * q)
    a0 = 1.0 + alpha
    return ((1.0 + c) / 2.0 / a0, -(1.0 + c) / a0, (1.0 + c) / 2.0 / a0, -2.0 * c / a0, (1.0 - alpha) / a0)


def biquad_lpf(fc, q, sr):
    w0 = 2.0 * math.pi * fc / sr
    c, s = math.cos(w0), math.sin(w0)
    alpha = s / (2.0 * q)
    a0 = 1.0 + alpha
    return ((1.0 - c) / 2.0 / a0, (1.0 - c) / a0, (1.0 - c) / 2.0 / a0, -2.0 * c / a0, (1.0 - alpha) / a0)


def biquad_peaking(fc, q, gain_db, sr):
    A = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * math.pi * fc / sr
    c, s = math.cos(w0), math.sin(w0)
    alpha = s / (2.0 * q)
    a0 = 1.0 + alpha / A
    b0 = (1.0 + alpha * A) / a0
    b1 = (-2.0 * c) / a0
    b2 = (1.0 - alpha * A) / a0
    a1 = (-2.0 * c) / a0
    a2 = (1.0 - alpha / A) / a0
    return (b0, b1, b2, a1, a2)


def trim_silence(samples, sr: int, thresh=0.008, pre_ms=30.0, post_ms=60.0):
    first = next((i for i, x in enumerate(samples) if abs(x) > thresh), 0)
    last = next((i for i in range(len(samples) - 1, -1, -1) if abs(samples[i]) > thresh), len(samples) - 1)
    start = max(0, first - int(sr * pre_ms / 1000.0))
    end = min(len(samples), last + int(sr * post_ms / 1000.0) + 1)
    trimmed = samples[start:end]
    # Gentle fade-in (8 ms) and fade-out (16 ms)
    fi = min(len(trimmed) // 4, int(sr * 0.008))
    fo = min(len(trimmed) // 4, int(sr * 0.016))
    for i in range(fi):
        trimmed[i] *= (i / fi)
    for i in range(fo):
        trimmed[-1 - i] *= (i / fo)
    return trimmed


def compress_soft_knee(samples, sr: int, thresh_db=-18.0, ratio=3.0, knee_db=4.0, attack_ms=8.0, release_ms=90.0):
    att = math.exp(-1.0 / max(1.0, sr * attack_ms / 1000.0))
    rel = math.exp(-1.0 / max(1.0, sr * release_ms / 1000.0))
    env = 0.0
    out = [0.0] * len(samples)
    half_k = knee_db * 0.5
    slope = (1.0 / ratio) - 1.0
    for i, x in enumerate(samples):
        ax = abs(x)
        if ax > env:
            env = att * env + (1.0 - att) * ax
        else:
            env = rel * env + (1.0 - rel) * ax
        env_db = 20.0 * math.log10(max(env, 1e-9))
        if env_db <= thresh_db - half_k:
            gain_db = 0.0
        elif env_db >= thresh_db + half_k:
            gain_db = (env_db - thresh_db) * slope
        else:
            d = env_db - (thresh_db - half_k)
            gain_db = slope * (d * d) / (2.0 * knee_db)
        out[i] = x * (10.0 ** (gain_db / 20.0))
    return out


def process_hybrid_intercom(samples, sr: int):
    # 1. Remove DC offset
    mean = sum(samples) / max(1, len(samples))
    x = [s - mean for s in samples]

    # 2. Gentle silence trim (keeps full speech envelope intact)
    x = trim_silence(x, sr)

    # 3. Hybrid Intercom EQ (clear headset intelligibility, zero pitch shift!)
    x = apply_biquad(x, *biquad_hpf(165.0, 0.707, sr))
    x = apply_biquad(x, *biquad_peaking(320.0, 1.0, -1.5, sr))
    x = apply_biquad(x, *biquad_peaking(2600.0, 1.1, +2.8, sr))
    x = apply_biquad(x, *biquad_lpf(6800.0, 0.707, sr))

    # 4. Ultra-subtle analog intercom warmth (10% wet soft tanh, no noticeable distortion)
    norm_k = math.tanh(1.15)
    x = [0.90 * s + 0.10 * (math.tanh(s * 1.15) / norm_k) for s in x]

    # 5. Moderate soft-knee compression for consistent perceived loudness
    x = compress_soft_knee(x, sr, thresh_db=-18.0, ratio=3.0, knee_db=4.0, attack_ms=8.0, release_ms=90.0)

    # 6. Loudness match toward -16.5 dBFS active RMS, then gentle ceiling limit to -3.0 dBFS peak
    target_peak = 10.0 ** (TARGET_PEAK_DBFS / 20.0)  # ~0.7079
    active = [s for s in x if abs(s) > 0.015]
    a_rms = math.sqrt(sum(s * s for s in active) / len(active)) if active else 0.0
    target_rms = 10.0 ** (TARGET_ACTIVE_RMS_DBFS / 20.0)
    if a_rms > 1e-6:
        gain = target_rms / a_rms
        # Cap makeup gain to avoid pulling up noise floor on very quiet takes
        gain = min(gain, 10.0 ** (9.0 / 20.0))
        x = [s * gain for s in x]

    # Soft peak safety pass before exact ceiling normalization at -3.0 dBFS
    cur_peak = max(abs(s) for s in x) if x else 0.0
    if cur_peak > target_peak:
        scale = target_peak / cur_peak
        x = [s * scale for s in x]
    elif cur_peak > 1e-6:
        # Ensure consistent crisp presence right around -3.0 to -3.5 dBFS
        boost = min(target_peak / cur_peak, 10.0 ** (4.0 / 20.0))
        x = [s * boost for s in x]

    return x


def main():
    PREP_DIR.mkdir(parents=True, exist_ok=True)
    UNITY_DIR.mkdir(parents=True, exist_ok=True)

    manifest = {
        "assetId": "IF-ASSET-011",
        "sourceArchive": str(ZIP_PATH.relative_to(REPO_ROOT)),
        "sourceArchiveSha256": sha256_file(ZIP_PATH),
        "provider": "Speechma (https://speechma.com/terms, https://speechma.com/voice-design)",
        "language": "en",
        "profile": "HybridIntercom_v1 (zero pitch shift; HPF 165Hz, -1.5dB@320Hz, +2.8dB@2.6kHz, LPF 6.8kHz, 10% soft warmth, 3:1 soft-knee comp, peak <= -3.0 dBFS)",
        "clips": [],
    }

    audition_samples = []
    audition_sr = 48000
    gap_samples = int(audition_sr * 0.55)
    audition_cues = []
    cursor_samples = 0

    for src_name, dst_name, outcome, variant in MAPPING:
        src_path = ORIG_DIR / src_name
        if not src_path.exists():
            raise FileNotFoundError(f"Missing original WAV: {src_path}")

        orig_samples, sr, ch, bits = read_wav_mono(src_path)
        audition_sr = sr
        orig_stats = analyze(orig_samples, sr)
        orig_sha = sha256_file(src_path)

        proc_samples = process_hybrid_intercom(orig_samples, sr)
        proc_stats = analyze(proc_samples, sr)

        prep_path = PREP_DIR / dst_name
        write_wav_mono_16(prep_path, proc_samples, sr)
        proc_sha = sha256_file(prep_path)

        unity_path = UNITY_DIR / dst_name
        shutil.copy2(prep_path, unity_path)

        cue_start = cursor_samples / sr
        audition_samples.extend(proc_samples)
        cue_end = (cursor_samples + len(proc_samples)) / sr
        audition_samples.extend([0.0] * gap_samples)
        cursor_samples += len(proc_samples) + gap_samples

        audition_cues.append({
            "file": dst_name,
            "outcome": outcome,
            "variant": variant,
            "startSec": round(cue_start, 3),
            "endSec": round(cue_end, 3),
        })

        manifest["clips"].append({
            "sourceFile": src_name,
            "sourceSha256": orig_sha,
            "sourceFormat": f"{sr}Hz/{ch}ch/{bits}bit",
            "sourceStats": orig_stats,
            "derivativeFile": dst_name,
            "derivativeSha256": proc_sha,
            "unityPath": str(unity_path.relative_to(REPO_ROOT)),
            "outcome": outcome,
            "variant": variant,
            "processedStats": proc_stats,
            "semanticStatus": "PENDING_LISTENING_VERIFICATION",
        })
        print(f"{src_name:32s} -> {dst_name:32s} | {orig_stats['durSec']:.2f}s->{proc_stats['durSec']:.2f}s | peak {orig_stats['peakDbfs']:6.2f}->{proc_stats['peakDbfs']:6.2f} | aRMS {orig_stats['activeRmsDbfs']:6.2f}->{proc_stats['activeRmsDbfs']:6.2f} | clips={proc_stats['clips']}")

    audition_path = PREP_DIR / "crew_en_audition_all16.wav"
    write_wav_mono_16(audition_path, audition_samples, audition_sr)
    aud_stats = analyze(audition_samples, audition_sr)
    manifest["combinedAudition"] = {
        "file": str(audition_path.relative_to(REPO_ROOT)),
        "sha256": sha256_file(audition_path),
        "stats": aud_stats,
        "cues": audition_cues,
    }

    total_dur = sum(c["processedStats"]["durSec"] for c in manifest["clips"])
    manifest["totalProcessedDurationSec"] = round(total_dur, 3)
    manifest["estimatedMemoryPcm24kMiB"] = round((total_dur * 24000 * 2) / 1048576.0, 3)
    manifest["estimatedMemoryVorbis32kMiB"] = round((total_dur * 48000 / 8) / 1048576.0, 3)

    manifest_path = PREP_DIR / "crew_en_manifest.json"
    with open(manifest_path, "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2)

    print(f"\nDONE: 16 clips processed, total={total_dur:.2f}s, audition={audition_path} ({aud_stats['durSec']:.2f}s, peak={aud_stats['peakDbfs']} dBFS, clips={aud_stats['clips']})")
    print(f"Manifest: {manifest_path}")


if __name__ == "__main__":
    main()

