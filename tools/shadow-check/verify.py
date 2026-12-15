"""Run in a Windows x64 Native Tools shell with cl.exe and dxc.exe on PATH. No game files needed."""
from pathlib import Path
import os
import struct
import subprocess
import tempfile


def reference(tile):
    # Reconstruct from a scalar pixel grid, independently of the GPU's wave layout.
    phase, mode, seed = tile & 1, (tile >> 1) & 7, tile >> 4
    bias = seed / 8
    samples = {}
    for y in range(8):
        for x in range(8):
            if (x + y) % 2 != phase:
                continue
            lit = (17 * x + 11 * y + seed) % 5 < 2
            if mode in (0, 1, 4):
                lit = mode == 1 or (mode == 4 and y == 7)
            usable = mode < 6
            if mode in (2, 5) and x >= 4 or mode == 3 and (x == 7 or y == 7):
                usable = False
            samples[x, y] = (lit, usable)
    for y in range(8):
        for x in range(8):
            lane = y * 4 + x // 2
            direct = (x, y) in samples
            lit = samples[x if direct else x ^ 1, y][0]
            value = 1.0 if lit else bias
            if not direct:
                neighbours = [(x-1, y), (x+1, y), (x, y-1), (x, y+1)]
                valid = [samples[p][0] for p in neighbours if p in samples and samples[p][1]]
                if valid:
                    value = min(1.0, sum(valid) / len(valid) + bias)
            yield ((lane + 1) << 16) | (int(direct) << 8) | round(value * 240)


def compare(path):
    actual = struct.unpack("<4096I", path.read_bytes())
    expected = [v for tile in range(64) for v in reference(tile)]
    for i, (a, b) in enumerate(zip(actual, expected)):
        if a != b:
            raise AssertionError(f"tile {i//64}, x {i%8}, y {i//8%8}, got {a:#x}, expected {b:#x}")
    print("All 4096 pixels matched (64 tiles, two phases, eight inputs, four bias levels).")


if __name__ == "__main__":
    src = Path(__file__).resolve().parent
    with tempfile.TemporaryDirectory() as work:
        temp = Path(work)
        subprocess.run(["cl", "/nologo", "/EHsc", "/std:c++17", "/O2", src/"runner.cpp"], cwd=temp, check=True)
        subprocess.run([os.environ.get("DXC") or "dxc", "-T", "cs_6_6", "-E", "probe", "-HV", "2021",
                        "-O3", "-Fo", "probe.dxil", src/"probe.hlsl"], cwd=temp, check=True)
        subprocess.run([temp/"runner.exe", "probe.dxil", "out.bin"], cwd=temp, check=True)
        compare(temp/"out.bin")
