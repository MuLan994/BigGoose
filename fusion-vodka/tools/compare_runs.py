"""Compare two local logs for a controlled replay. Python 3.10+, standard library.

Run from the checkout, e.g. python fusion-vodka/tools/compare_runs.py a.log b.log
--scene driving --markers 1 2. The scene is the operator's declaration of
the same route and settings. Marker numbers are one-based, independently
in each log. Use BIGGOOSE_FRAME_TRACE=1 for exact base-frame distributions.
Output contains no paths, timestamps, original log lines or hardware names.
"""
from __future__ import annotations

import argparse
from datetime import timedelta
import json
from pathlib import Path
import re
import sys

# Reuse the repository's encodings, timestamp checks and distribution math.
# Only the pure metric function is used. Do not inspect the analyst's PC.
TOOLS = Path(__file__).resolve().parents[2] / "tools"
sys.path[:0] = [str(TOOLS / "frame-report"), str(TOOLS / "measure")]
import frame_report
from analyze import compute_metrics

ENTRY = re.compile(
    r"^(?:(\d{4}-\d\d-\d\dT\S{8,23})\s+)?(?:(?:INFO|WARN)\s+)?"
    r"(larp_gpu::(?:samples|host|dlssfg|xefg|pipeline::(?:make|blobs))|"
    r"larp_hle::modules::gameinput): (.+)$"
)
TRACE = re.compile(
    r"Biggoose timing v1 batch=(\d{1,12}) part=(\d{1,4})/(\d{1,4}) startup=([01]) "
    r"us=\[([0-9]{1,10}(?:, *[0-9]{1,10}){0,119})\]$"
)
WINDOW = re.compile(r"times between presents over (\d{1,6}) frames: .*?total interval (\d{1,13}) us$")
LOW = re.compile(r"frame lows: samples=(\d{3,5}) span_us=(\d{1,8}) low1_mfps=(\d{1,10}) low01_mfps=(\d{1,10})$")
EXPORTED_LOW = re.compile(
    r"(?:Latest base-frame window|最新基础帧窗口) \| (\d{1,2}\.\d{3}) s \| samples=(\d{3,5}) "
    r"\| 1% Low=(\d{1,7}\.\d{2}) FPS \| 0\.1% Low=(\d{1,7}\.\d{2}) FPS$"
)
WAITS = ("gpu_wait_ms", "thin_wait_ms", "pso_wait_ms", "present_ms", "reflex_ms",
         "prep_ms", "pre_prep_ms", "frame_wait_ms", "dlssfg_ms")
COUNTERS = ("loaded_with_blob", "made_without", "no_entry", "damaged", "refused",
            "write_failed", "shader_hits", "shader_misses")
BACKENDS = {"mvfg": "MVFG", "fsr": "FSR", "goosefg": "GooseFG"}


def fields(line, keys, decimal=False):
    """Only accept unique, numeric values from a fixed list of field names."""
    regex = r"(?:^|\s)([a-z_0-9]+)=(\d{1,14}" + (r"(?:\.\d{1,6})?" if decimal else "") + r")(?=\s|$)"
    out = dict.fromkeys(keys)
    seen = set()
    for name, value in re.findall(regex, line):
        if name in out:
            out[name] = None if name in seen else (float if decimal else int)(value)
            seen.add(name)
    return out


def cache_state(c):
    """Name only observed PSO reuse, not the driver-internal shader cache."""
    hit, miss = c["loaded_with_blob"], c["made_without"]
    if None in (hit, miss) or not hit + miss:
        return None
    if hit and miss:
        return "mixed"
    if any(c[k] != 0 for k in ("damaged", "refused", "write_failed")):
        return None
    if hit and c["no_entry"] == 0:
        return "warm"
    if miss and c["no_entry"] == miss:
        return "cold"
    return None


def shader_state(c):
    """Report translation hits separately from loaded driver binaries."""
    hits, misses = c["shader_hits"], c["shader_misses"]
    if None in (hits, misses) or hits + misses == 0:
        return None
    if hits and misses:
        return "mixed"
    return "warm" if hits else "cold"


def real_frames(us, windows):
    keys = ("source", "frames", "seconds", "base_fps", "low1_fps", "p95_ms",
            "p99_ms", "worst_ms", "over50", "over100", "over50_per_min")
    result = dict.fromkeys(keys)
    if us:
        ms = [n / 1000 for n in us]
        metrics = compute_metrics({}, ms)
        frames, total = len(us), sum(us)
        tail = (frames + 99) // 100
        low = round(1e6 * tail / sum(sorted(us)[-tail:]), 2) if frames >= 100 else None
        over50 = sum(n > 50_000 for n in us)
        result.update(source="timing_v1", frames=frames, seconds=total / 1e6,
                      base_fps=metrics["fps"], low1_fps=low, p95_ms=metrics["p95_ms"],
                      p99_ms=metrics["p99_ms"], worst_ms=metrics["max_ms"],
                      over50=over50, over100=sum(n > 100_000 for n in us),
                      over50_per_min=round(60e6 * over50 / total, 2))
    elif windows:
        # No global percentiles or 1% low can be recovered by averaging windows.
        frames, total = map(sum, zip(*windows))
        result.update(source="interval_totals", frames=frames, seconds=total / 1e6,
                      base_fps=round(1e6 * frames / total, 2))
    return result


def scan(lines, markers=None):
    """Return aggregate evidence for one process, never echoed log content."""
    begin, end = markers or (0, None)
    seen = errors = startup_batches = 0
    start = stop = drained = None
    cache = dict.fromkeys(COUNTERS)
    gate = latest = snapshot = active = None
    fg, multipliers = set(), set()
    batches, windows, pacer, hitches = {}, [], [], []
    exported_hitches = None

    def fits(stamp, micros):
        # A line emitted after the first marker may still describe earlier frames.
        return not begin or (stamp is not None and start is not None and
                             stamp - start >= timedelta(microseconds=micros))

    def lows(frames, seconds, one, tenth, stamp):
        nonlocal latest
        if 100 <= frames <= 16384 and 0 < seconds <= 60 and one >= tenth > 0 and fits(stamp, seconds * 1e6):
            latest = dict(frames=frames, seconds=seconds, low1_fps=one, low01_fps=tenth)

    def backend(name, count=None):
        fg.add(name)
        if count:
            multipliers.add(count)

    for raw in lines:
        if len(raw) > 8192:
            continue
        line = re.sub(r"\x1b\[[0-9;]*m", "", raw.strip())
        entry = ENTRY.fullmatch(line)
        if not entry:
            if not begin:
                if m := EXPORTED_LOW.fullmatch(line):
                    lows(int(m[2]), float(m[1]), float(m[3]), float(m[4]), None)
                elif line.startswith(("Startup driver cache and shader translations | ", "启动时驱动缓存与着色器翻译 | ")):
                    cache = fields(line, COUNTERS)
                elif m := re.fullmatch(r"(?:Hitch reports |卡顿记录 )(\d{1,8}) \| (?:longest interval |最长间隔 )(\d{1,8}(?:\.\d{1,3})?) ms", line):
                    exported_hitches = (int(m[1]), float(m[2]))
            continue
        stamp, source, text = entry.groups()
        try:
            stamp = frame_report.timestamp(stamp) if stamp else None
        except ValueError:
            continue
        if source.startswith("larp_gpu::pipeline::"):
            if text.startswith("pipelines: startup cache reuse "):
                cache = fields(text, COUNTERS)
            elif text.startswith("pipelines: startup summary "):
                gate = fields(text, ["gate_ms"])["gate_ms"]
                drained = stamp
            elif text.startswith("pipelines: startup queue drained"):
                drained = stamp
            continue
        if source.endswith("::gameinput") and text == "Biggoose: user marker":
            seen += 1
            if seen == begin:
                start = stamp
                if active:
                    backend(*active)
            if seen == end:
                stop = stamp
                break
            continue
        if source.endswith(("::dlssfg", "::xefg")):
            if m := re.match(r"(GooseFG|MVFG|FSR) frame generation: on, (\d) generated ", text):
                active = (m[1], int(m[2]) + 1)
            elif text.startswith("frame generation: off;"):
                active = ("Off", 1)
            elif text.startswith("DLSS frame generation: running"):
                active = ("DLSS", None)
            elif text.startswith("XeSS frame generation: its swap chain presents"):
                active = ("XeSS", fields(text, ["multiplier"])["multiplier"])
            else:
                continue
            if seen >= begin:
                backend(*active)
            continue
        if seen < begin or (begin and (stamp is None or start is None or stamp < start)):
            continue
        if source.endswith("::gameinput") and text.startswith("Biggoose: frame snapshot v1 "):
            if m := re.search(r" fg=(Off|FSR|DLSS|MVFG|GooseFG|XeSS) fg_mult=([1-9]) ", text):
                backend(m[1], int(m[2]))
            if not begin:
                snapshot = fields(text, ["frames", "span_ms", "p99_ms", "worst_ms", "over50", "over100"], True)
        if source == "larp_gpu::samples":
            if text.startswith("Biggoose timing v1 "):
                m = TRACE.fullmatch(text)
                if not m:
                    errors += 1
                    continue
                batch, part, parts, startup = map(int, m.groups()[:4])
                us = [int(s) for s in m[5].split(",")]
                current = batches.setdefault(batch, (parts, startup, stamp, {}))
                if (not 1 <= part <= parts or current[:2] != (parts, startup) or part in current[3]
                        or min(us) <= 0 or max(us) > 4_294_967_295):
                    errors += 1
                else:
                    current[3][part] = us
            if text.startswith("Biggoose pacing v1 "):
                p = fields(text, ["startup", "ms", "calls", "discarded", *BACKENDS])
                if p["startup"] == 0 and p["ms"] and fits(stamp, p["ms"] * 1000):
                    pacer.append(p)
                    for k, name in BACKENDS.items():
                        if p[k]:
                            backend(name, 2 if name in ("FSR", "GooseFG") else None)
        if source != "larp_gpu::host":
            continue
        if m := LOW.fullmatch(text):
            lows(int(m[1]), int(m[2]) / 1e6, int(m[3]) / 1000, int(m[4]) / 1000, stamp)
        elif m := WINDOW.fullmatch(text):
            n, us = map(int, m.groups())
            if (n and us and fits(stamp, us) and
                    (begin or (drained and stamp and stamp - drained >= timedelta(microseconds=us)))):
                windows.append((n, us))
        elif text.startswith("hitch: frame interval exceeded threshold "):
            row = fields(text, ["dt_ms", *WAITS], True)
            if row["dt_ms"] and fits(stamp, row["dt_ms"] * 1000):
                hitches.append(row)

    intervals = []
    previous = None
    for batch, (parts, boot, stamp, chunks) in sorted(batches.items()):
        if boot:
            startup_batches += 1
            continue
        if len(chunks) != parts or (previous is not None and batch != previous + 1):
            errors += 1
            continue
        previous = batch
        values = [v for i in range(1, parts + 1) for v in chunks[i]]
        if fits(stamp, sum(values)):
            intervals.extend(values)
    if begin and (start is None or stop is None or stop <= start):
        raise ValueError("missing timed markers")

    def total(key):
        return sum(p[key] for p in pacer) if pacer and all(p[key] is not None for p in pacer) else None

    calls, ms = total("calls"), total("ms")
    pacing = {k: total(k) for k in ("ms", "calls", "discarded", *BACKENDS)}
    # Calls cover only the layer pacer. They are not physical scanouts or
    # the total output rate for DLSS, XeSS or non-interpolated runs.
    pacing["present_calls_per_s"] = round(1000 * calls / ms, 2) if calls and ms else None
    worst = max(hitches, key=lambda r: r["dt_ms"], default=None)
    reports = (len(hitches), worst["dt_ms"]) if worst else exported_hitches or (None, None)
    return dict(
        real=real_frames([] if errors else intervals, [] if batches or errors else windows),
        latest_rolling_low=latest, last_marker=snapshot,
        driver_pso_cache=cache_state(cache), shader_translations=shader_state(cache),
        startup_counters=cache, gate_ms=gate,
        fg=next(iter(fg)) if len(fg) == 1 else ("mixed" if fg else None),
        fg_mult=next(iter(multipliers)) if len(multipliers) == len(fg) == 1 else None,
        pacing=pacing, observed_display_fps=None,
        hitch_reports=reports[0], worst_reported_hitch_ms=reports[1], worst_hitch_fields=worst,
        skipped_startup_batches=startup_batches, incomplete_batches=errors,
    )


def compare(a, b, scene=None):
    blocked = []
    if not scene:
        blocked.append("scene_not_declared")
    for key in ("driver_pso_cache", "fg", "fg_mult"):
        if a[key] in (None, "mixed") or a[key] != b[key]:
            blocked.append(key + "_unknown_or_different")
    if a["shader_translations"] != b["shader_translations"] or a["shader_translations"] == "mixed":
        blocked.append("shader_translation_reuse_differs_or_mixed")
    left, right = a["real"], b["real"]
    if not left["source"] or left["source"] != right["source"]:
        blocked.append("incompatible_or_missing_frame_data")
    delta = {}
    for key in ("base_fps", "low1_fps", "p95_ms", "p99_ms", "worst_ms", "over50_per_min"):
        x, y = left[key], right[key]
        delta[key] = round(y - x, 3) if not blocked and x is not None and y is not None else None
    return dict(scene=scene, baseline=a, candidate=b, not_comparable=blocked, candidate_minus_baseline=delta)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path, nargs="?")
    parser.add_argument("--scene", choices=("driving", "walking", "idle", "other"))
    parser.add_argument("--markers", type=int, nargs=2, metavar=("FROM", "TO"))
    args = parser.parse_args()
    if args.markers and not (0 < args.markers[0] < args.markers[1]):
        parser.error("expected increasing positive marker indices")

    def read(path):
        with path.open(encoding=frame_report.log_encoding(path), errors="replace") as src:
            return scan(src, args.markers)

    try:
        result = read(args.baseline)
        if args.candidate:
            result = compare(result, read(args.candidate), args.scene)
        else:
            result = dict(scene=args.scene, run=result)
    except (OSError, ValueError, OverflowError):
        parser.error("unreadable input or incomplete marker range")
    print(json.dumps(result, indent=2, allow_nan=False))


if __name__ == "__main__":
    main()
