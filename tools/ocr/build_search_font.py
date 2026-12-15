"""Build Inkboard's own zero-ink font for selectable OCR text. Development only.

Run with Python 3 and fontTools. No font files or outlines from the computer
are used. Each character has a distinct glyph ID and a square advance so
that the PDF text matrix can place it exactly on its recognized quadrilateral.
"""
from pathlib import Path
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen

target = Path(__file__).resolve().parents[2] / "src/InkboardPdfStudio/Models/Ocr"
vocabulary = (target/"characters.keys").read_text(encoding="utf-8")
codes = set(map(ord, vocabulary))
for start, end in [(32, 0x052f), (0x1e00, 0x26ff), (0x2e80, 0x9fff),
                   (0xf900, 0xfaff), (0xfe10, 0xfe6f), (0xff01, 0xffef)]:
    codes.update(range(start, end+1))
codes = sorted(c for c in codes if c >= 32 and not 0xd800 <= c <= 0xdfff)
cmap = {c: f"g{c:X}" for c in codes}
order = [".notdef", *cmap.values()]
fb = FontBuilder(1000, isTTF=True)
fb.font.recalcTimestamp = False
fb.font["head"].created = fb.font["head"].modified = 3818534400
fb.setupGlyphOrder(order)
fb.setupCharacterMap(cmap)
pen = TTGlyphPen(None)
pen.moveTo((0, -200))
pen.lineTo((0, 800))
pen.lineTo((1000, 800))
pen.lineTo((1000, -200))
pen.closePath()
# Empty glyphs are skipped by some search engines (including PDFium).
# The two-point closed contour spans the full advance and ascender/descender
# but has zero enclosed area. Export also explicitly uses PDF text mode 3.
notdef = pen.glyph()
pen.moveTo((0, -200))
pen.lineTo((1000, 800))
pen.closePath()
search = pen.glyph()
fb.setupGlyf({".notdef": notdef, **{name: search for name in cmap.values()}})
fb.setupHorizontalMetrics({g: (1000, 0) for g in order})
fb.setupHorizontalHeader(ascent=800, descent=-200, lineGap=0)
fb.setupNameTable({"familyName": "Inkboard Search", "styleName": "Regular",
                   "fullName": "Inkboard Search Regular", "psName": "InkboardSearch-Regular",
                   "uniqueFontIdentifier": "Inkboard Search 1.1", "version": "Version 1.1"})
fb.setupOS2(sTypoAscender=800, sTypoDescender=-200, sTypoLineGap=0,
            usWinAscent=800, usWinDescent=200, fsType=0)
fb.setupPost(keepGlyphNames=False)
fb.setupMaxp()
fb.save(target/"InkboardSearch.ttf")
