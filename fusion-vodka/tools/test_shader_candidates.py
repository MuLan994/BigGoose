"""Small PSO graphs and malformed history. Never use a player's cache in CI."""
from collections import Counter
import struct
import tempfile
import unittest
from pathlib import Path
import shader_candidates as sc


def record(*stages):
    body = bytes([len(stages)]) + b''.join(struct.pack('<BQ', *s) for s in stages) + b'\0'
    return struct.pack('<I', len(body)) + body


class Selector(unittest.TestCase):
    def test_complete_pso_outweighs_unrelated_unfinished_pairs(self):
        ids = [f'{x:016x}' for x in range(813)]
        stats = [Counter() for _ in range(8)]
        for stage in (0, 1, 5, 7):
            stats[stage][ids[stage]] = 7
        stats[0].update(ids[10:329])
        single, left, right = ids[340:343]
        graph = Counter({frozenset((single, ids[0])): 2, frozenset((left, right)): 5})
        seed = sc.select(stats)
        self.assertEqual(sc.expand(stats, graph, len(seed)+1), sorted(seed+[single]))
        self.assertEqual(sc.expand(stats, graph, len(seed)+2), sorted(seed+[single, left]))
        self.assertEqual(sc.expand(stats, graph, len(seed)+3), sorted(seed+[single, left, right]))
        with self.assertRaises(ValueError):
            sc.expand(stats, graph, 3)

    def test_history_has_occurrences_not_draw_counts(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)/'history'
            a = record((0, 23), (1, 24))
            b = record((1, 24), (0, 23))
            path.write_bytes(b'VICPSOS1' + a + b)
            graph = Counter()
            stats = sc.inspect_history(path, graph)
            self.assertEqual(list(graph.values()), [2])
            self.assertEqual(stats[0]['0000000000000017'], 2)
            for body in (b'', b'VICPSOS1'+a[:-1], b'VICPSOS1'+b'\0',
                         b'VICPSOS1'+record((8, 4)), b'VICPSOS1'+struct.pack('<I', 2**31)):
                path.write_bytes(body)
                with self.assertRaises(ValueError):
                    sc.inspect_history(path)

if __name__ == '__main__':
    unittest.main()
