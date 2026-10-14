"""Screenshots must show a rendered world before zone smoke can pass."""

import sys
import tempfile
import unittest
from pathlib import Path

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools"))
from physical_e2e.render_probe import probe_render


class RenderProbeTests(unittest.TestCase):
    def test_black_loading_screen_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "black.png"
            Image.new("RGB", (640, 400), (0, 0, 0)).save(path)
            self.assertEqual("FAIL", probe_render(path)["status"])

    def test_world_colours_pass(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "world.png"
            Image.new("RGB", (640, 400), (80, 140, 60)).save(path)
            self.assertEqual("PASS", probe_render(path)["status"])


if __name__ == "__main__":
    unittest.main()
