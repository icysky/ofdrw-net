"""计算指定字符在给定字号下的 advance 与字面墨迹（用于分析视觉间距）。

用法：python tools/fonts/glyph_spacing.py <字体> [字号mm] [字符...]
"""
import sys

from fontTools.pens.boundsPen import BoundsPen
from fontTools.ttLib import TTFont

path = sys.argv[1]
size = float(sys.argv[2]) if len(sys.argv) > 2 else 4.0
chars = sys.argv[3] if len(sys.argv) > 3 else "091M1AX4"

font = TTFont(path)
upem = font["head"].unitsPerEm
cmap = font.getBestCmap()
glyphset = font.getGlyphSet()
hmtx = font["hmtx"]

print(f"{path}")
print(f"upem={upem}  字号={size}mm  1 单位={size / upem:.5f}mm")
print(f"{'字':<3}{'advance':>9}{'墨宽':>8}{'左空':>8}{'右空':>8}{'间隙(对0)':>11}")

prev_right_gap = None
for ch in chars:
    if ord(ch) not in cmap:
        print(f"{ch!r} 缺字")
        continue

    glyph = cmap[ord(ch)]
    advance = hmtx[glyph][0] * size / upem

    pen = BoundsPen(glyphset)
    glyphset[glyph].draw(pen)
    xmin = pen.bounds[0] * size / upem
    xmax = pen.bounds[2] * size / upem

    # 与前一字符的视觉间隙 = advance(前) - 前字右空 - 本字左空
    gap = "-" if prev_right_gap is None else f"{prev_right_gap + xmin:.3f}"
    print(f"{ch:<3}{advance:9.3f}{xmax - xmin:8.3f}{xmin:8.3f}{advance - xmax:8.3f}{gap:>11}")
    prev_right_gap = advance - xmax
