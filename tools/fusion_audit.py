"""Inventory source overlap for the three candidate runtimes.

Usage: python tools/fusion_audit.py PATH_TO_LARP_AMD PATH_TO_BOGDY
Run from the fusion-core root. This is a source inventory, not a claim of
behavioral equivalence; Bogdy crate names are normalized only for matching.
"""

from __future__ import annotations

import hashlib
import json
import sys
from pathlib import Path


def source_files(root: Path, bogdy: bool = False) -> dict[str, str]:
    result = {}
    for base in ("apps", "crates"):
        directory = root / base
        if not directory.exists():
            continue
        for path in directory.rglob("*.rs"):
            relative = path.relative_to(root).as_posix()
            if bogdy:
                relative = relative.replace("bogdy", "larp")
            result[relative] = hashlib.sha256(path.read_bytes()).hexdigest()
    return result


def compare(base: dict[str, str], other: dict[str, str]) -> dict[str, object]:
    shared = base.keys() & other.keys()
    return {
        "same_path_same_bytes": sorted(p for p in shared if base[p] == other[p]),
        "same_path_changed_bytes": sorted(p for p in shared if base[p] != other[p]),
        "only_in_candidate": sorted(other.keys() - base.keys()),
        "only_in_base": sorted(base.keys() - other.keys()),
    }


def main() -> None:
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    base = source_files(Path(__file__).resolve().parents[1])
    candidates = {
        "larp-amd": source_files(Path(sys.argv[1])),
        "victory-bogdy-engine-v1": source_files(Path(sys.argv[2]), bogdy=True),
    }
    report = {name: compare(base, files) for name, files in candidates.items()}
    print(json.dumps(report, indent=2, ensure_ascii=False))
    for name, entry in report.items():
        print(name, *(f"{key}={len(value)}" for key, value in entry.items()), file=sys.stderr)


if __name__ == "__main__":
    main()
