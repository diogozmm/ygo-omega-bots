import struct
import tempfile
import unittest
import zlib
from pathlib import Path

from duel_stats import collect


def sample(*messages):
    elements = b"".join(b"\x05" + str(i).encode() + b"\0" + struct.pack("<IB", len(m), 0) + m
                        for i, m in enumerate(messages))

    def document(body):
        return struct.pack("<I", len(body) + 5) + body + b"\0"

    data = document(b"\x04GameMessages\0" + document(elements))
    return zlib.compress(data)[2:-4]


class DuelStatsTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        (self.root / "PowerPatron").mkdir()
        self.log = self.root / "PowerPatron/duel-example.log"
        self.log.write_text("# Power Patron decision log - 2026-11-15 23:59:59\n"
                            "23:59:59.001 T1  Main1   [TURN] Own turn (went first)\n"
                            "00:00:01.010 T1  Main1   [PLAY] Terminus\n")
        self.path = self.root / "26_11_16-00_00_02.bytes"
        self.path.write_bytes(sample(b"\x28\x01", b"\x46" + struct.pack("<IB", 25661743, 1), b"\x05\x01\x01"))

    def row(self):
        return collect(self.root, self.root)[0]

    def test_turn_order_midnight_and_public_activation(self):
        row = self.row()
        self.assertEqual(row["result"], "win")
        self.assertEqual(row["activations"], [(1, "bot", 25661743)])
        self.assertEqual(row["decisions"]["PLAY"], 1)
        self.log.write_text(self.log.read_text().replace("went first", "went second"))
        self.assertEqual(self.row()["result"], "loss")

    def test_incomplete_or_malformed(self):
        self.path.write_bytes(sample(b"\x28\x01", b"\x05\x01\x01", b"\x28\x00"))
        self.assertEqual(self.row()["result"], "unknown")
        self.path.write_bytes(b"broken")
        self.assertEqual(self.row()["result"], "unknown")

    def test_two_possible_replays(self):
        (self.root / "26_11_16-00_00_03.bytes").write_bytes(self.path.read_bytes())
        self.assertEqual(self.row()["result"], "unknown")

    def test_delayed_replay_requires_own_actions(self):
        self.path.rename(self.root / "26_11_16-00_03_05.bytes")
        self.assertEqual(self.row()["result"], "unknown")

    def test_draw(self):
        self.path.write_bytes(sample(b"\x28\x00", b"\x05\x02\x00"))
        self.assertEqual(self.row()["result"], "draw")


class LocalReplays(unittest.TestCase):
    def test_decisions_from_omega(self):
        folder = Path("/Applications/YGO Omega/YGO Omega.app/Contents/Files/Replays/Client")
        rows = {r.get("replay"): r for r in collect(Path.home() / "Library/Logs", folder)}
        cases = {
            "26_11_14-22_36_06.bytes": ("PowerPatron", [97556336, 17473466, 74631897]),
            "26_11_15-12_11_58.bytes": ("Elfnote", [36270527, 94145021, 37279096]),
            "26_11_15-11_07_22.bytes": ("PowerPatron", [25661743, 14558127, 62368221, 37279096, 37279096, 97556336, 10045474]),
            "26_11_15-12_19_22.bytes": ("Elfnote", [25661743, 97556336]),
            "26_11_18-10_51_08.bytes": ("Angelechy", [35726888, 54171327, 17782288]),
            "26_11_26-23_10_22.bytes": ("Blitzclique", [37654623, 37654623, 14558127, 64049762]),
            "26_12_17-23_13_22.bytes": ("DarkMagicianGirls", [16474916, 77675029]),
        }
        for name, (deck, expected) in cases.items():
            with self.subTest(deck=deck):
                if not (folder / name).exists():
                    self.skipTest("Original Omega replay not installed")
                self.assertEqual(rows[name]["deck"], deck)
                ids = [card for _, _, card in rows[name]["activations"]]
                self.assertTrue(any(ids[i:i + len(expected)] == expected for i in range(len(ids))))


if __name__ == "__main__":
    unittest.main()
