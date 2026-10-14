"""Ensure generated SDB skill inventory can be read row by row without column drift."""

import csv
import unittest
from pathlib import Path


STATIC_TSV = Path(__file__).resolve().parents[2] / "research" / "audit" / "static_audit.tsv"


@unittest.skipUnless(STATIC_TSV.is_file(), "generated SDB audit unavailable")
class BattleframeAuditExportTests(unittest.TestCase):
    def test_every_static_skill_row_has_all_columns(self):
        with STATIC_TSV.open(encoding="utf-8", newline="") as stream:
            rows = list(csv.reader(stream, delimiter="\t"))
        self.assertGreater(len(rows), 200)
        malformed = [number for number, row in enumerate(rows[1:], 2) if len(row) != len(rows[0])]
        self.assertEqual([], malformed, f"TSV columns drift at rows {malformed[:10]}")
