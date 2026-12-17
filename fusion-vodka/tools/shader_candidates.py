"""Select offline manifest candidates by reference frequency, never by player identity.

Only emits opaque shader IDs. A frequency here counts pipeline descriptions,
not gameplay draws or frames. Run against a closed, local history file.
"""
from collections import Counter
from pathlib import Path
import argparse
import heapq
import struct

def inspect_history(path, pipelines=None):
    by_stage = [Counter() for _ in range(8)]
    with path.open('rb') as stream:
        if stream.read(8) != b'VICPSOS1':
            raise ValueError('unsupported pipeline history')
        while raw := stream.read(4):
            if len(raw) != 4:
                raise ValueError('truncated record length')
            size, = struct.unpack('<I', raw)
            if not 2 <= size <= 16*1024*1024:
                raise ValueError('unsupported record size')
            data = stream.read(size)
            if len(data) != size or data[0]*9 + 2 > size:
                raise ValueError('truncated record')
            keys = set()
            for i in range(data[0]):
                stage, key = struct.unpack_from('<BQ', data, 1 + 9*i)
                if stage >= len(by_stage):
                    raise ValueError('unknown shader stage')
                by_stage[stage][f'{key:016x}'] += 1
                keys.add(f'{key:016x}')
            if pipelines is not None and keys:
                pipelines[frozenset(keys)] += 1
    return by_stage

def select(stats):
    ids = set()
    for stage, count in [(0, 320), (1, 416), (5, 96), (7, 192)]:
        hot = sorted(stats[stage], key=lambda k: (-stats[stage][k], k))
        if not hot:
            raise ValueError(f'no shaders for required stage {stage}')
        ids.update(hot[:count])
    return sorted(ids)


def expand(stats, pipelines, budget):
    """Retain the original stage floors, then reward completing whole PSOs.

    A candidate earns one vote per record and a bonus for the last missing
    stage. Only update neighboring scores when a pair becomes a singleton.
    """
    picked = set(select(stats))
    if budget < len(picked):
        raise ValueError('budget smaller than stage floors')
    missing, links, score = [], {}, Counter()
    for keys, weight in pipelines.items():
        gap = set(keys - picked)
        idx = len(missing)
        missing.append((gap, weight))
        for key in gap:
            links.setdefault(key, []).append(idx)
            score[key] += weight * (4 if len(gap) == 1 else 1)
    queue = [(-weight, key) for key, weight in score.items()]
    heapq.heapify(queue)
    while queue and len(picked) < budget:
        cost, key = heapq.heappop(queue)
        if key in picked or score[key] != -cost:
            continue
        picked.add(key)
        for idx in links[key]:
            gap, weight = missing[idx]
            gap.remove(key)
            if len(gap) == 1:
                other = next(iter(gap))
                score[other] += 3 * weight
                heapq.heappush(queue, (-score[other], other))
    return sorted(picked)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('history', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--budget', type=int, default=1024)
    args = parser.parse_args()
    pipelines = Counter()
    stats = inspect_history(args.history, pipelines)
    floors = select(stats)
    selected = floors if args.budget == 1024 else expand(stats, pipelines, args.budget)
    counts = sum(stats, Counter())
    covered = sum(counts[k] for k in selected)
    with args.output.open('x', encoding='ascii', newline='\n') as output:
        output.writelines(k + '\n' for k in selected)
    print(f'{len(selected)} shaders, {covered}/{sum(counts.values())} recorded stage references')
    for name, keys in [('baseline', set(floors)), ('candidate', set(selected))]:
        complete = sum(n for record, n in pipelines.items() if record <= keys)
        print(f'{name}: {complete}/{sum(pipelines.values())} fully selected pipeline descriptions')
