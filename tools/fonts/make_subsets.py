"""预生成字体子集（GB2312 / GBK / BMP-CJK 三档），用于生产环境免装 fontTools。

用法：
    python tools/fonts/make_subsets.py [--out 输出目录]

档位说明：
    gb2312  : 6763 汉字 + 682 符号（GB2312-80 全集）
    gbk     : 21003 汉字 + 883 符号（GBK 全集，含龘/犇/垚等 GB2312 外字符）
    cjk     : BMP 内全部 CJK（U+4E00-9FFF + U+3400-4DBF）与常用符号，
              不含 U+20000 以上的扩展 B 区（如 𠮷）
"""
import argparse
import subprocess
import sys
from pathlib import Path

FONT_DIR = Path(r"E:\NewProjects\大庆\backend\fonts")

# 符号区段：ASCII、Latin-1（含 ¥）、通用标点与箭头、类字母（℃ №）、带圈数字（①⑴）、
# CJK 标点、CJK 兼容（㎡）、全角（￥）；再叠加 CJK 基本区与扩展 A
SYMBOL_RANGES = (
    "U+0020-007E,U+00A0-00FF,U+2000-22FF,U+2460-24FF,"
    "U+3000-303F,U+3200-33FF,U+FF00-FFEF"
)
CJK_RANGES = SYMBOL_RANGES + ",U+3400-4DBF,U+4E00-9FFF"
CJK_EXT_RANGES = CJK_RANGES + ",U+20000-2A6DF"


def codec_chars(codec: str) -> str:
    """枚举某编码可表示的全部字符（逐字节组合试探）。"""
    chars = []
    for hi in range(0x81, 0xFF):
        for lo in range(0x40, 0xFF):
            try:
                chars.append(bytes([hi, lo]).decode(codec))
            except Exception:  # noqa: BLE001
                continue
    # 单字节 ASCII 段
    chars.extend(chr(c) for c in range(0x20, 0x7F))
    # 编码表不含的符号区，需显式补入（¥ ㎡ ℃ ① 等）
    for lo, hi in ((0xA0, 0x100), (0x2000, 0x22FF), (0x2460, 0x24FF),
                   (0x3000, 0x303F), (0x3200, 0x33FF), (0xFF00, 0xFFEF)):
        chars.extend(chr(c) for c in range(lo, hi))
    chars.append("\u20ac")  # €
    return "".join(dict.fromkeys(chars))


def subset(src: Path, dst: Path, *, text_file: Path | None, unicodes: str | None) -> None:
    cmd = [
        sys.executable, "-m", "fontTools.subset", str(src),
        f"--output-file={dst}",
        "--layout-features=*",
        "--glyph-names",
        "--symbol-cmap",
        "--legacy-cmap",
        "--notdef-glyph",
        "--recommended-glyphs",
        "--drop-tables+=DSIG",
    ]
    if text_file is not None:
        cmd.append(f"--text-file={text_file}")
    if unicodes is not None:
        cmd.append(f"--unicodes={unicodes}")

    subprocess.run(cmd, check=True, capture_output=True)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=str(Path(__file__).parent.parent.parent / "ofdrwNet" / "src" / "Ofd.Font" / "Assets" / "Noto"))
    args = ap.parse_args()

    out_dir = Path(args.out)
    out_dir.mkdir(parents=True, exist_ok=True)

    tmp = out_dir / "_charset"
    tmp.mkdir(exist_ok=True)

    tiers = {
        "gb2312": ("text", codec_chars("gb2312"), "GB2312 全集（6763 汉字）"),
        "gbk": ("text", codec_chars("gbk"), "GBK 全集（21003 汉字，含常见生僻字）"),
        "cjk": ("range", CJK_RANGES, "BMP 全部 CJK（不含扩展 B 区 𠮷 等）"),
        "cjk-ext": ("range", CJK_EXT_RANGES, "BMP 全部 CJK + 扩展 B 区（含 𠮷 等）"),
    }

    fonts = {
        "medium": FONT_DIR / "NotoSansSC-Medium.ttf",
        "bold": FONT_DIR / "NotoSansSC-Bold.ttf",
    }

    print(f"输出目录: {out_dir}")
    for tier, (kind, payload, desc) in tiers.items():
        text_file = None
        unicodes = None
        if kind == "text":
            text_file = tmp / f"{tier}.txt"
            text_file.write_text(payload, encoding="utf-8")
            chars = len(set(payload))
        else:
            unicodes = payload
            chars = -1

        for weight, src in fonts.items():
            dst = out_dir / f"NotoSansSC-{weight}-{tier}.ttf"
            subset(src, dst, text_file=text_file, unicodes=unicodes)
            size_kb = dst.stat().st_size / 1024
            extra = f"{chars} 字符" if chars > 0 else "按 Unicode 区段"
            print(f"  {dst.name:<34} {size_kb:8.1f} KB   {desc}（{extra}）")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
