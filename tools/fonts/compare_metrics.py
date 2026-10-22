"""对比字体关键度量表：unitsPerEm / hhea / OS2 / 表清单。

用法：python tools/fonts/compare_metrics.py <字体1> <字体2> ...
"""
import sys

from fontTools.ttLib import TTFont

KEYS = ("head", "hhea", "OS/2", "BASE", "vhea", "vmtx", "GDEF", "post", "name")


def show(path: str) -> None:
    font = TTFont(path, lazy=True)
    tables = sorted(font.reader.tables.keys())

    head = font["head"]
    hhea = font["hhea"]
    os2 = font["OS/2"] if "OS/2" in font else None

    print(path)
    print(f"  unitsPerEm = {head.unitsPerEm}  glyphs = {font['maxp'].numGlyphs}")
    print(f"  hhea: ascent={hhea.ascent} descent={hhea.descent} lineGap={hhea.lineGap}")
    if os2:
        print(f"  OS/2: typoAsc={os2.sTypoAscender} typoDesc={os2.sTypoDescender} "
              f"typoGap={os2.sTypoLineGap} winAsc={os2.usWinAscent} winDesc={os2.usWinDescent}")
    print(f"  关键表: {', '.join(k for k in KEYS if k in tables) or '无'}")
    print(f"  表数量: {len(tables)}")


for p in sys.argv[1:]:
    show(p)
