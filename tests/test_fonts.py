import unittest

import gi

gi.require_version("Pango", "1.0")
gi.require_version("PangoCairo", "1.0")
from gi.repository import Pango, PangoCairo


class FontTests(unittest.TestCase):
    def test_system_sans_fonts_cover_turkish_and_digits(self):
        context = PangoCairo.FontMap.get_default().create_context()
        text = "AdaletVPN ab123456 ÇçĞğİıÖöŞşÜü 17.03.2027 — Bağlı değil"
        for family in ("Sans", "Noto Sans", "Cantarell", "DejaVu Sans"):
            for size in (10, 12, 16):
                with self.subTest(family=family, size=size):
                    layout = Pango.Layout.new(context)
                    layout.set_font_description(Pango.FontDescription.from_string(
                        f"{family} {size}"))
                    layout.set_text(text, -1)
                    self.assertEqual(layout.get_unknown_glyphs_count(), 0)
                    width, height = layout.get_pixel_size()
                    self.assertGreater(width, 0)
                    self.assertGreater(height, 0)
