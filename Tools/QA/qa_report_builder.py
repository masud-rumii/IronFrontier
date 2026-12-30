#!/usr/bin/env python3
"""IronFrontier Autonomous QA Runner helper (stdlib only, portable).

Generates:
  - Sorted full app-bundle SHA-256 manifest (+ separate symlinks list)
  - Provenance metadata (git branch/commit/dirty diff SHA-256/untracked hashes, package-lock, Unity, OS/HW)
  - Strict NUnit XML, runtime JSON, cross-peer multiplayer, PNG, and WAV verification
  - Machine-readable QA_REPORT.json (matching Master Blueprint v1.0 schema, template=false)
  - REQUIREMENTS_TRACEABILITY.csv, media_index.json, and SUMMARY.md
"""
import argparse
import csv
import datetime as dt
import glob
import hashlib
import json
import math
import os
import platform
import plistlib
import re
import statistics
import struct
import subprocess
import sys
import wave
import xml.etree.ElementTree as ET


def sha256_file(path: str) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def run_cmd(cmd, cwd=None):
    try:
        r = subprocess.run(cmd, cwd=cwd, capture_output=True, text=True, timeout=30)
        return r.returncode, r.stdout.strip(), r.stderr.strip()
    except Exception as exc:
        return 1, "", str(exc)


def generate_bundle_manifest(app_path: str, out_manifest: str):
    if not app_path or not os.path.isdir(app_path):
        return None, None, 0, []
    entries = []
    symlinks = []
    for root, dirs, files in os.walk(app_path):
        dirs.sort()
        for name in sorted(dirs):
            full = os.path.join(root, name)
            if os.path.islink(full):
                rel = os.path.relpath(full, app_path)
                symlinks.append({"path": rel, "target": os.readlink(full)})
        for name in sorted(files):
            full = os.path.join(root, name)
            rel = os.path.relpath(full, app_path)
            if os.path.islink(full):
                symlinks.append({"path": rel, "target": os.readlink(full)})
            elif os.path.isfile(full):
                entries.append((rel, sha256_file(full)))
    entries.sort(key=lambda x: x[0])
    symlinks.sort(key=lambda x: x["path"])
    with open(out_manifest, "w", encoding="utf-8") as f:
        for rel, digest in entries:
            f.write(f"{digest}  {rel}\n")
    manifest_hash = sha256_file(out_manifest)
    return out_manifest, manifest_hash, len(entries), symlinks


def collect_provenance(repo_root: str, app_path: str, launcher_path: str):
    _, branch, _ = run_cmd(["git", "branch", "--show-current"], cwd=repo_root)
    _, commit, _ = run_cmd(["git", "rev-parse", "HEAD"], cwd=repo_root)
    _, status_out, _ = run_cmd(["git", "status", "-s"], cwd=repo_root)
    _, diff_bytes_rc, _ = 0, None, None
    diff_hash = None
    try:
        r = subprocess.run(["git", "diff", "HEAD"], cwd=repo_root, capture_output=True, timeout=30)
        if r.returncode == 0 and r.stdout:
            diff_hash = hashlib.sha256(r.stdout).hexdigest()
        else:
            diff_hash = hashlib.sha256(b"").hexdigest()
    except Exception:
        diff_hash = None

    untracked_hashes = {}
    for line in status_out.splitlines():
        if line.startswith("?? "):
            rel = line[3:].strip()
            p = os.path.join(repo_root, rel)
            if os.path.isfile(p) and os.path.getsize(p) < 20 * 1024 * 1024:
                untracked_hashes[rel] = sha256_file(p)

    unity_ver = None
    pv = os.path.join(repo_root, "Game", "ProjectSettings", "ProjectVersion.txt")
    if os.path.isfile(pv):
        for line in open(pv, encoding="utf-8"):
            if line.startswith("m_EditorVersion:"):
                unity_ver = line.split(":", 1)[1].strip()
                break

    lock_path = os.path.join(repo_root, "Game", "Packages", "packages-lock.json")
    lock_hash = sha256_file(lock_path) if os.path.isfile(lock_path) else None

    hw = platform.machine()
    _, model_out, _ = run_cmd(["sysctl", "-n", "hw.model"])
    if model_out:
        hw = f"{model_out} ({hw})"

    os_ver = f"{platform.system()} {platform.mac_ver()[0] or platform.release()}"
    exe_hash = None
    exe_p = os.path.join(app_path, "Contents", "MacOS", "IronFrontier") if app_path else ""
    if os.path.isfile(exe_p):
        exe_hash = sha256_file(exe_p)

    launcher_hash = sha256_file(launcher_path) if launcher_path and os.path.isfile(launcher_path) else None

    app_version = None
    plist = os.path.join(app_path, "Contents", "Info.plist") if app_path else ""
    if os.path.isfile(plist):
        try:
            with open(plist, "rb") as pf:
                pl = plistlib.load(pf)
            app_version = pl.get("CFBundleShortVersionString")
        except Exception:
            app_version = None

    return {
        "branch": branch or None,
        "git_commit": commit or None,
        "dirty": bool(status_out.strip()),
        "dirty_diff_sha256": diff_hash,
        "untracked_file_count": len([l for l in status_out.splitlines() if l.startswith("?? ")]),
        "untracked_sample_sha256": dict(list(sorted(untracked_hashes.items()))[:25]),
        "unity_version": unity_ver,
        "package_lock_sha256": lock_hash,
        "hardware": hw,
        "host_os": os_ver,
        "app_version": app_version,
        "executable_sha256": exe_hash,
        "launcher_sha256": launcher_hash,
    }


def parse_nunit_xml(path: str):
    if not path or not os.path.isfile(path) or os.path.getsize(path) == 0:
        return {"status": "FAIL", "reason": f"Missing or empty XML: {path}"}
    try:
        root = ET.parse(path).getroot()
    except Exception as exc:
        return {"status": "FAIL", "reason": f"Malformed XML {path}: {exc}"}
    try:
        total = int(root.attrib["total"])
        passed = int(root.attrib["passed"])
        failed = int(root.attrib["failed"])
        skipped = int(root.attrib["skipped"])
        inconclusive = int(root.attrib.get("inconclusive", "0"))
        dur = float(root.attrib.get("duration", "0"))
        result = root.attrib.get("result", "")
    except Exception as exc:
        return {"status": "FAIL", "reason": f"Incomplete XML attributes in {path}: {exc}"}
    ok = (total > 0 and failed == 0 and skipped == 0 and inconclusive == 0 and passed == total and result.startswith("Passed"))
    return {
        "status": "PASS" if ok else "FAIL",
        "path": path,
        "total": total,
        "passed": passed,
        "failed": failed,
        "skipped": skipped,
        "inconclusive": inconclusive,
        "duration_s": dur,
        "result": result,
    }


def validate_runtime_json(path: str, required_keys):
    if not path or not os.path.isfile(path) or os.path.getsize(path) == 0:
        return False, f"Missing or empty JSON: {path}", None
    try:
        data = json.load(open(path, encoding="utf-8"))
    except Exception as exc:
        return False, f"Malformed JSON: {exc}", None
    if not isinstance(data, dict):
        return False, "Root JSON value is not an object", None
    missing = [k for k in required_keys if k not in data]
    if missing:
        return False, f"Missing required keys: {missing}", data
    for k, v in data.items():
        if isinstance(v, float) and (math.isnan(v) or math.isinf(v)):
            return False, f"Non-finite float in key '{k}'", data
    return True, "OK", data


def inspect_png(path: str):
    if not os.path.isfile(path):
        return {"path": path, "valid": False, "reason": "missing"}
    size = os.path.getsize(path)
    if size < 24:
        return {"path": path, "valid": False, "size_bytes": size, "reason": "too_small"}
    with open(path, "rb") as f:
        hdr = f.read(24)
    if hdr[:8] != b"\x89PNG\r\n\x1a\n" or hdr[12:16] != b"IHDR":
        return {"path": path, "valid": False, "size_bytes": size, "reason": "bad_png_signature"}
    w, h = struct.unpack(">II", hdr[16:24])
    return {
        "path": path,
        "valid": w > 0 and h > 0,
        "width": w,
        "height": h,
        "size_bytes": size,
        "sha256": sha256_file(path),
    }


def inspect_wav(path: str):
    if not os.path.isfile(path):
        return {"path": path, "valid": False, "reason": "missing"}
    info = {"path": path, "size_bytes": os.path.getsize(path), "sha256": sha256_file(path)}
    try:
        with wave.open(path, "rb") as wf:
            ch = wf.getnchannels()
            sw = wf.getsampwidth()
            fr = wf.getframerate()
            nf = wf.getnframes()
            raw = wf.readframes(nf)
        clipped = 0
        peak = 0
        if sw == 2 and nf > 0:
            samples = struct.unpack(f"<{nf * ch}h", raw)
            for s in samples:
                a = abs(s)
                if a > peak:
                    peak = a
                if a >= 32767:
                    clipped += 1
        peak_dbfs = round(20.0 * math.log10(peak / 32768.0), 2) if peak > 0 else -96.0
        info.update({
            "valid": True,
            "channels": ch,
            "sample_rate_hz": fr,
            "duration_s": round(nf / float(fr), 3) if fr else 0.0,
            "peak_dbfs": peak_dbfs,
            "clipped_samples": clipped,
        })
    except Exception as exc:
        info.update({"valid": False, "reason": str(exc)})
    return info


def scan_player_log(path: str):
    if not path or not os.path.isfile(path):
        return {"status": "FAIL", "reason": f"Missing log: {path}", "error_lines": []}
    text = open(path, encoding="utf-8", errors="replace").read()
    bad = []
    for ln in text.splitlines():
        if re.search(r"(NullReferenceException|MissingReferenceException|UnassignedReferenceException|AssertionException|Shader error|ERROR:|error CS\d+)", ln):
            bad.append(ln.strip()[:240])
        elif re.search(r"\bException\b", ln) and "GetOrCreateSystemsAndLogException" not in ln and "LogException(" not in ln:
            bad.append(ln.strip()[:240])
    return {
        "status": "PASS" if len(bad) == 0 else "FAIL",
        "path": path,
        "error_count": len(bad),
        "error_lines": bad[:10],
        "has_combat_test_load": "loading scene 'CombatTest'" in text,
        "has_1080p_window": "1920x1080" in text,
        "has_mixer_warning": "AudioMixer" in text and "warning" in text.lower(),
    }


def write_outputs(args):
    out_dir = args.out_dir
    os.makedirs(out_dir, exist_ok=True)
    prov = collect_provenance(args.repo_root, args.app_path, args.launcher_path or "")
    manifest_path, manifest_sha, manifest_count, symlinks = generate_bundle_manifest(
        args.app_path, os.path.join(out_dir, "bundle_manifest.sha256")
    )

    # Load suite step results recorded by run.sh (JSON lines)
    suites = []
    scenarios = []
    defects = []
    blockers = []
    artifacts = []
    if manifest_path:
        artifacts.append({"kind": "bundle_manifest", "path": os.path.relpath(manifest_path, out_dir), "sha256": manifest_sha, "file_count": manifest_count, "symlink_count": len(symlinks)})

    steps_file = os.path.join(out_dir, "steps.jsonl")
    if os.path.isfile(steps_file):
        for line in open(steps_file, encoding="utf-8"):
            line = line.strip()
            if not line:
                continue
            item = json.loads(line)
            if item.get("kind") == "suite":
                suites.append({k: v for k, v in item.items() if k != "kind"})
            elif item.get("kind") == "scenario":
                scenarios.append({k: v for k, v in item.items() if k != "kind"})
            elif item.get("kind") == "defect":
                defects.append({k: v for k, v in item.items() if k != "kind"})
            elif item.get("kind") == "blocker":
                blockers.append({k: v for k, v in item.items() if k != "kind"})
            elif item.get("kind") == "artifact":
                artifacts.append({k: v for k, v in item.items() if k != "kind"})

    # Media index
    media = {"screenshots": [], "audio_clips": [], "video_capture": {"status": "BLOCKED", "reason": "ffmpeg/ffprobe/sox not installed; automated native video/audio recording unavailable"}, "audio_listening": {"status": "PENDING", "reason": "Subjective listening requires human owner / fluent reviewer"}}
    if args.shots_dir and os.path.isdir(args.shots_dir):
        for p in sorted(glob.glob(os.path.join(args.shots_dir, "*.png"))):
            media["screenshots"].append(inspect_png(p))
    if args.audio_dir and os.path.isdir(args.audio_dir):
        for p in sorted(glob.glob(os.path.join(args.audio_dir, "*.wav"))):
            media["audio_clips"].append(inspect_wav(p))
    media_path = os.path.join(out_dir, "media_index.json")
    with open(media_path, "w", encoding="utf-8") as f:
        json.dump(media, f, indent=2)
    artifacts.append({"kind": "media_index", "path": "media_index.json", "sha256": sha256_file(media_path)})

    # Metrics summary
    perf_summary = {"comparability_notes": "Controlled standalone benchmarks (separate from visual capture runs); 1080p.", "runs": []}
    if args.perf_dir and os.path.isdir(args.perf_dir):
        combat_fps, abrams_cloned_fps, abrams_mpb_fps = [], [], []
        for p in sorted(glob.glob(os.path.join(args.perf_dir, "*.json"))):
            d = json.load(open(p, encoding="utf-8"))
            perf_summary["runs"].append({"file": os.path.basename(p), "sha256": sha256_file(p), "summary": d})
            if "averageFps" in d and "vehicleCount" in d:
                combat_fps.append(d["averageFps"])
            if "rows" in d:
                for row in d["rows"]:
                    if row.get("vehicleCount") == 10 and row.get("strategy") == "ClonedMaterial":
                        abrams_cloned_fps.append(row["averageFps"])
                    if row.get("vehicleCount") == 10 and row.get("strategy") == "MaterialPropertyBlock":
                        abrams_mpb_fps.append(row["averageFps"])
        if combat_fps:
            perf_summary["combat_10v_median_fps"] = round(statistics.median(combat_fps), 2)
        if abrams_cloned_fps:
            perf_summary["abrams_10v_cloned_median_fps"] = round(statistics.median(abrams_cloned_fps), 2)
        if abrams_mpb_fps:
            perf_summary["abrams_10v_mpb_median_fps"] = round(statistics.median(abrams_mpb_fps), 2)

    # Gate roll-up (never claim G09/G10 passed!)
    def s_status(sid):
        for s in suites:
            if s["id"] == sid:
                return s["status"]
        return "PENDING"

    any_fail = any(s["status"] == "FAIL" for s in suites) or any(sc["status"] == "FAIL" for sc in scenarios)
    any_blocked = any(s["status"] == "BLOCKED" for s in suites) or any(sc["status"] == "BLOCKED" for sc in scenarios)
    all_pass = suites and all(s["status"] in ("PASS", "NOT_APPLICABLE") for s in suites) and all(sc["status"] in ("PASS", "NOT_APPLICABLE") for sc in scenarios)

    overall = "FAIL" if any_fail else ("PASS" if all_pass else ("BLOCKED" if any_blocked else "PENDING"))

    gates = [
        {"id": "G01", "status": "PASS" if os.path.isfile(os.path.join(args.repo_root, "docs", "REQUIREMENTS_CROSSWALK.csv")) else "PENDING", "evidence": ["docs/REQUIREMENTS_CROSSWALK.csv"], "reason": "Living crosswalk present; milestone-specific review required for G09", "approval_ref": None},
        {"id": "G02", "status": s_status("smoke") if s_status("smoke") in ("PASS", "FAIL") else "PENDING", "evidence": [s["id"] for s in suites if s["id"] == "smoke"], "reason": None, "approval_ref": None},
        {"id": "G03", "status": s_status("gameplay") if s_status("gameplay") in ("PASS", "FAIL") else s_status("smoke"), "evidence": ["no-arg launch + native scenario logs"], "reason": None, "approval_ref": None},
        {"id": "G04", "status": "PASS" if media["screenshots"] and all(x.get("valid") for x in media["screenshots"]) else "PENDING", "evidence": ["media_index.json"], "reason": "PNG validity verified; live video capture BLOCKED (no ffmpeg)", "approval_ref": None},
        {"id": "G05", "status": "PENDING", "evidence": ["media_index.json"], "reason": "Audio WAV metadata/clipping verified; subjective listening & AV onset capture require human review / missing tools", "approval_ref": None},
        {"id": "G06", "status": s_status("multiplayer"), "evidence": ["multiplayer scenario JSONs"], "reason": "Localhost 3P only (not LAN/WAN)", "approval_ref": None},
        {"id": "G07", "status": s_status("performance"), "evidence": ["performance run JSONs"], "reason": None, "approval_ref": None},
        {"id": "G08", "status": "PASS" if os.path.isfile(os.path.join(args.repo_root, "templates", "ASSET_REGISTER.csv")) else "PENDING", "evidence": ["templates/ASSET_REGISTER.csv"], "reason": "License provenance tracked; owner acceptance separate", "approval_ref": None},
        {"id": "G09", "status": "PENDING", "evidence": [], "reason": "External independent architect review gate", "approval_ref": None},
        {"id": "G10", "status": "PENDING", "evidence": [], "reason": "External product owner experiential acceptance gate", "approval_ref": None},
    ]

    report = {
        "template": False,
        "schema_version": "1.0",
        "blueprint_version": "1.0",
        "run_id": args.run_id,
        "milestone": args.milestone,
        "candidate": {
            "version": prov["app_version"],
            "git_commit": prov["git_commit"],
            "dirty": prov["dirty"],
            "dirty_diff_sha256": prov["dirty_diff_sha256"],
            "branch": prov["branch"],
            "path": args.app_path,
            "executable_sha256": prov["executable_sha256"],
            "build_manifest_sha256": manifest_sha,
            "build_manifest_file_count": manifest_count,
            "symlink_count": len(symlinks),
            "launcher_sha256": prov["launcher_sha256"],
        },
        "environment": {
            "utc_started": dt.datetime.now(dt.timezone.utc).isoformat(),
            "host_os": prov["host_os"],
            "hardware": prov["hardware"],
            "unity_version": prov["unity_version"],
            "package_lock_sha256": prov["package_lock_sha256"],
            "scene": args.scene,
            "preset": args.preset,
            "seed": args.seed,
            "resolution": "1920x1080 (bench/noarg) / 960x540 (3P net)",
            "quality_preset": args.preset,
            "render_scale": None,
            "frame_cap": "60/30 interactive; uncapped bench",
            "vsync": 0,
        },
        "provenance": prov,
        "suites": suites,
        "scenarios": scenarios,
        "requirements": [],
        "metrics": perf_summary,
        "gates": gates,
        "defects": defects,
        "capability_blockers": blockers,
        "artifacts": artifacts,
        "owner_acceptance": {"status": "PENDING", "build_id": args.run_id, "reviewer": None, "date": None, "notes": None},
        "release_state": "IN_PROGRESS",
        "overall_status": overall,
    }

    report_path = os.path.join(out_dir, "QA_REPORT.json")
    with open(report_path, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)

    # Copy/update REQUIREMENTS_TRACEABILITY.csv from crosswalk template
    trace_path = os.path.join(out_dir, "REQUIREMENTS_TRACEABILITY.csv")
    cw = os.path.join(args.repo_root, "docs", "REQUIREMENTS_CROSSWALK.csv")
    with open(trace_path, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["requirement_id", "parent_core_id", "milestone", "expected_behavior", "applicability", "implementation_ref", "test_ids", "automated_status", "native_status", "visual_audio_status", "gate_ids", "evidence_paths", "reviewer", "final_status", "blocker_or_waiver", "approval_ref"])
        if os.path.isfile(cw):
            with open(cw, encoding="utf-8") as cf:
                for row in csv.DictReader(cf):
                    w.writerow([row["anchor_id"], row["core_id"], args.milestone, row["requirement_summary"], "mapped", row["evidence_ref"], row["reg_ids"], overall if row["core_id"] in ("CORE-12", "CORE-13", "CORE-14") else "PENDING", s_status("smoke"), "PENDING", "G01-G10", "QA_REPORT.json", "", row["status"].upper(), row["notes"], ""])

    # Human-readable summary
    sum_path = os.path.join(out_dir, "SUMMARY.md")
    with open(sum_path, "w", encoding="utf-8") as f:
        f.write(f"# QA Run Summary — `{args.run_id}`\n\n")
        f.write(f"- **Milestone:** `{args.milestone}` | **Candidate version:** `{prov['app_version']}`\n")
        f.write(f"- **Overall engineering status:** **`{overall}`** | **Release state:** `IN_PROGRESS` (G09/G10 `PENDING`)\n")
        f.write(f"- **Git:** `{prov['branch']}` @ `{prov['git_commit']}` (`dirty={prov['dirty']}`)\n")
        f.write(f"- **Bundle manifest:** `{manifest_count}` files, SHA-256 `{manifest_sha}`\n")
        f.write(f"- **Executable SHA-256:** `{prov['executable_sha256']}`\n\n")
        f.write("## Suites\n| Suite | Status | Exit Code | Notes |\n|---|---|---|---|\n")
        for s in suites:
            f.write(f"| `{s['id']}` | **{s['status']}** | `{s.get('exit_code')}` | {s.get('notes','')} |\n")
        if scenarios:
            f.write("\n## Scenarios\n| Scenario | Status | Notes |\n|---|---|---|\n")
            for sc in scenarios:
                f.write(f"| `{sc['id']}` | **{sc['status']}** | {sc.get('notes','')} |\n")
        if blockers:
            f.write("\n## Capability Blockers\n")
            for b in blockers:
                f.write(f"- **{b.get('id')}** ({b.get('status')}): {b.get('reason')}\n")
        f.write("\n> Engineering PASS does not imply subjective audio/visual acceptance, independent architect review (G09), or owner acceptance (G10).\n")

    print(f"QA_REPORT={report_path}")
    print(f"OVERALL={overall}")
    if overall == "FAIL":
        sys.exit(1)
    if overall == "BLOCKED":
        sys.exit(2)


def main():
    p = argparse.ArgumentParser()
    sub = p.add_subparsers(dest="cmd", required=True)

    pm = sub.add_parser("manifest")
    pm.add_argument("--app-path", required=True)
    pm.add_argument("--out", required=True)

    px = sub.add_parser("check-xml")
    px.add_argument("--xml", required=True)

    pl = sub.add_parser("check-log")
    pl.add_argument("--log", required=True)
    pl.add_argument("--require-combat-test", action="store_true")
    pl.add_argument("--require-1080p", action="store_true")

    pj = sub.add_parser("validate-json")
    pj.add_argument("--json", required=True)
    pj.add_argument("--keys", default="scenario,role,connectedPlayers,errorCount,averageFps,localPlayerHp")

    pw = sub.add_parser("check-media")
    pw.add_argument("--shots-dir", default="")
    pw.add_argument("--audio-dir", default="")

    pr = sub.add_parser("build-report")
    pr.add_argument("--repo-root", required=True)
    pr.add_argument("--out-dir", required=True)
    pr.add_argument("--run-id", required=True)
    pr.add_argument("--milestone", default="IF-013")
    pr.add_argument("--app-path", default="")
    pr.add_argument("--launcher-path", default="")
    pr.add_argument("--scene", default="CombatTest")
    pr.add_argument("--preset", default="default")
    pr.add_argument("--seed", default="0")
    pr.add_argument("--shots-dir", default="")
    pr.add_argument("--audio-dir", default="")
    pr.add_argument("--perf-dir", default="")

    args = p.parse_args()
    if args.cmd == "manifest":
        path, h, cnt, syms = generate_bundle_manifest(args.app_path, args.out)
        if not path:
            print("FAIL: invalid app path", file=sys.stderr)
            sys.exit(1)
        print(json.dumps({"manifest": path, "sha256": h, "file_count": cnt, "symlinks": syms}))
    elif args.cmd == "check-xml":
        res = parse_nunit_xml(args.xml)
        print(json.dumps(res))
        sys.exit(0 if res["status"] == "PASS" else 1)
    elif args.cmd == "check-log":
        res = scan_player_log(args.log)
        if args.require_combat_test and not res.get("has_combat_test_load"):
            res["status"] = "FAIL"
            res["reason"] = "Expected CombatTest default scene load not found"
        if args.require_1080p and not res.get("has_1080p_window"):
            res["status"] = "FAIL"
            res["reason"] = "Expected 1920x1080 window log not found"
        print(json.dumps(res))
        sys.exit(0 if res["status"] == "PASS" else 1)
    elif args.cmd == "validate-json":
        keys = [k.strip() for k in args.keys.split(",") if k.strip()]
        ok, msg, data = validate_runtime_json(args.json, keys)
        print(json.dumps({"status": "PASS" if ok else "FAIL", "reason": msg}))
        sys.exit(0 if ok else 1)
    elif args.cmd == "check-media":
        out = {"screenshots": [], "audio_clips": []}
        ok = True
        if args.shots_dir and os.path.isdir(args.shots_dir):
            for fp in sorted(glob.glob(os.path.join(args.shots_dir, "*.png"))):
                r = inspect_png(fp)
                out["screenshots"].append(r)
                if not r.get("valid"):
                    ok = False
        if args.audio_dir and os.path.isdir(args.audio_dir):
            for fp in sorted(glob.glob(os.path.join(args.audio_dir, "*.wav"))):
                r = inspect_wav(fp)
                out["audio_clips"].append(r)
                if not r.get("valid") or r.get("clipped_samples", 0) > 0:
                    ok = False
        print(json.dumps(out, indent=2))
        sys.exit(0 if ok else 1)
    elif args.cmd == "build-report":
        write_outputs(args)


if __name__ == "__main__":
    main()
