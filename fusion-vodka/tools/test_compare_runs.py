"""Run with python -B -m unittest discover -s fusion-vodka/tools."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import compare_runs as cmp


def entry(t, source, text):
    return f"2026-11-01T00:00:{t:02}Z INFO larp_gpu::{source}: {text}"


def batch(n, us, part="1/1", startup=0, t=15):
    return entry(t, "samples", f"Biggoose timing v1 batch={n} part={part} startup={startup} us={us}")


def marker(t):
    return f"2026-11-01T00:00:{t:02}Z INFO larp_hle::modules::gameinput: Biggoose: user marker"


WARM = entry(1, "pipeline::blobs", "pipelines: startup cache reuse checkpoint=\"startup\" "
             "loaded_with_blob=50 made_without=0 no_entry=0 damaged=0 refused=0 write_failed=0 "
             "shader_hits=100 shader_misses=0")
FG = entry(2, "dlssfg", "GooseFG frame generation: on, 1 generated to each frame of the title (2x) generated_each=1")
HITCH = entry(14, "host", "hitch: frame interval exceeded threshold dt_ms=231.1 gpu_wait_ms=106.4 thin_wait_ms=190.7")


class CompareRuns(unittest.TestCase):
    def test_raw_scope_tail_and_independent_pacer(self):
        run = cmp.scan([WARM, FG, batch(1, [999999], startup=1),
                        batch(2, [20000] * 120, part="1/2"),
                        batch(2, [50000, 120000], part="2/2"),
                        entry(15, "samples", "Biggoose pacing v1 ms=5000 startup=0 mvfg=0 fsr=0 calls=333 discarded=6 goosefg=111")])
        self.assertEqual(run["real"]["frames"], 122)
        self.assertEqual(run["real"]["base_fps"], round(122 / 2.57, 2))
        self.assertEqual(run["real"]["low1_fps"], round(2000 / 170, 2))
        self.assertEqual(run["real"]["over50"], 1)
        self.assertEqual(run["skipped_startup_batches"], 1)
        self.assertEqual((run["fg"], run["fg_mult"]), ("GooseFG", 2))
        self.assertEqual(run["pacing"]["present_calls_per_s"], 66.6)
        self.assertEqual(run["pacing"]["discarded"], 6)
        self.assertIsNone(run["observed_display_fps"])

    def test_hitches_are_events_not_a_frame_distribution(self):
        run = cmp.scan([HITCH, "INFO game: " + HITCH, "INFO game: Biggoose timing v1 batch=1 part=1/1 startup=0 us=[20000]"])
        self.assertEqual(run["hitch_reports"], 1)
        self.assertEqual(run["worst_hitch_fields"]["thin_wait_ms"], 190.7)
        self.assertIsNone(run["worst_hitch_fields"]["pso_wait_ms"])
        self.assertTrue(all(v is None for v in run["real"].values()))
        self.assertIsNone(run["fg"])

    def test_timing_gaps_are_not_silently_averaged(self):
        valid = batch(1, [20000] * 100)
        for bad in [batch(2, [80000], part="1/2"), batch(3, [80000]), valid, batch(2, [0])]:
            run = cmp.scan([valid, bad])
            self.assertGreater(run["incomplete_batches"], 0)
            self.assertIsNone(run["real"]["base_fps"])
        self.assertIsNone(cmp.scan([batch(1, [20000] * 99)])["real"]["low1_fps"])

    def test_only_complete_windows_between_declared_route_markers(self):
        run = cmp.scan([WARM, FG, marker(10), batch(1, [60000] * 100, t=11), HITCH,
                        batch(2, [20000] * 100, t=15), marker(16), batch(3, [90000] * 100, t=28)], (1, 2))
        self.assertEqual(run["real"]["base_fps"], 50.0)
        self.assertEqual(run["real"]["frames"], 100)
        self.assertEqual(run["driver_pso_cache"], "warm")
        self.assertEqual(run["shader_translations"], "warm")
        self.assertEqual(run["fg"], "GooseFG")
        with self.assertRaises(ValueError):
            cmp.scan([marker(10), HITCH], (1, 2))
        with self.assertRaises(ValueError):
            cmp.scan([marker(10), HITCH, marker(9)], (1, 2))

    def test_native_windows_are_weighted_rolling_lows_are_not_combined(self):
        window = "times between presents over {} frames: median 20, longest 52; total interval {} us"
        low = "frame lows: samples=2500 span_us=59999321 low1_mfps={} low01_mfps=13456"
        run = cmp.scan([entry(3, "pipeline::make", "pipelines: startup summary gate_ms=2040"),
                        entry(4, "host", window.format(20, 3000000)),
                        entry(8, "host", window.format(100, 4000000)),
                        entry(9, "host", low.format(30122)),
                        entry(11, "host", window.format(200, 2000000)),
                        entry(12, "host", low.format(20123))])
        self.assertEqual(run["real"]["base_fps"], 50)
        self.assertEqual(run["latest_rolling_low"]["low1_fps"], 20.123)
        self.assertIsNone(run["real"]["low1_fps"])
        self.assertIsNone(run["real"]["p99_ms"])

    def test_same_scene_requires_matched_cache_fg_and_samples(self):
        a = cmp.scan([WARM, FG, batch(1, [20000] * 100)])
        b = cmp.scan([WARM, FG, batch(1, [25000] * 100)])
        self.assertEqual(cmp.compare(a, b, "driving")["candidate_minus_baseline"]["base_fps"], -10)
        self.assertTrue(cmp.compare(a, b)["not_comparable"])
        cold = WARM.replace("blob=50 made_without=0 no_entry=0", "blob=0 made_without=50 no_entry=50")
        self.assertEqual(cmp.scan([cold])["driver_pso_cache"], "cold")
        for other in [cmp.scan([cold, FG]), dict(b, fg="FSR"), dict(b, fg_mult=None),
                      dict(b, driver_pso_cache=None), dict(b, shader_translations="cold")]:
            self.assertIsNone(cmp.compare(a, other, "driving")["candidate_minus_baseline"]["base_fps"])

    def test_exported_player_summary_is_not_traced_frames(self):
        run = cmp.scan(["最新基础帧窗口 | 59.999 s | samples=2000 | 1% Low=21.12 FPS | 0.1% Low=12.00 FPS",
                        "卡顿记录 14 | 最长间隔 248.6 ms"])
        self.assertEqual(run["latest_rolling_low"]["low1_fps"], 21.12)
        self.assertEqual(run["worst_reported_hitch_ms"], 248.6)
        self.assertIsNone(run["real"]["base_fps"])

    def test_cli_utf16_does_not_emit_user_fields_or_paths(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as tmp:
            source = Path(tmp) / "PRIVATE_USER.log"
            source.write_text(WARM + r" name=PRIVATE_USER token=secret C:\Users\PRIVATE_USER" + "\n" + HITCH, encoding="utf-16")
            out = subprocess.check_output([sys.executable, "-B", cmp.__file__, source], text=True)
            self.assertEqual(json.loads(out)["run"]["hitch_reports"], 1)
            for private in ("PRIVATE_USER", "secret", "2026-11", "Users", str(source)):
                self.assertNotIn(private, out)


if __name__ == "__main__":
    unittest.main()
