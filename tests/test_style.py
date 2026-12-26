import re
import unittest
from pathlib import Path

from adaletvpn.style import load_css, _CSS


class StyleTests(unittest.TestCase):
    def test_system_font_is_inherited_and_focus_ring_remains(self):
        css = Path(_CSS).read_text()
        self.assertNotRegex(css, r"(?m)^\s*font-family\s*:")
        self.assertNotIn("AdaletVPN Text", css)
        self.assertIsNone(re.search(r"(?m)^\s*\*\s*\{", css))
        self.assertIn("button.connection-action:focus-visible", css)
        for token in ("@error_color", "@success_color", "@theme_selected_bg_color"):
            self.assertIn(token, css)
        self.assertTrue(load_css())
