"""字体覆盖检查：打印字族名、字符数，以及一组关键字符是否缺失。

用法：
    python tools/fonts/inspect_font.py <字体文件> [更多字体...]
"""
import sys

from fontTools.ttLib import TTFont

# 发票/公文常见但容易被字库遗漏的字符
PROBE = "￥¥€$㎡㎥№℃℉①②③⑴，。、《》【】（）【】、；：！？“”‘’—…‰％‰𠮷龘犇鑫淼焱垚"

for path in sys.argv[1:]:
    try:
        font = TTFont(path, fontNumber=0, lazy=True)
    except Exception as exc:  # noqa: BLE001
        print(f"{path}\n  [失败] {exc}")
        continue

    cmap = font.getBestCmap()
    name = font["name"]
    missing = [ch for ch in PROBE if ord(ch) not in cmap]

    print(path)
    print(f"  family = {name.getDebugName(1)!r}")
    print(f"  full   = {name.getDebugName(4)!r}")
    print(f"  glyphs = {len(cmap)}")
    print(f"  缺失({len(missing)}) = {''.join(missing) if missing else '无'}")
