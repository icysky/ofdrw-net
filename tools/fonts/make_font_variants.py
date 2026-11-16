"""生成字体子集测试矩阵，用于排查「数科等阅读器对子集字体渲染异常」。

用法：
    python tools/fonts/make_font_variants.py --font <字体文件> --out <输出目录> [--text-file <文件>]

说明：
    - 只生成字体变体，不改库代码；
    - 不把任何方案设为默认；
    - 输出 manifest.json 记录每个变体的来源、参数、体积与 SHA256。
"""

from __future__ import annotations

import argparse
import hashlib
import json
import subprocess
import sys
from dataclasses import asdict, dataclass
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables._g_l_y_f import Glyph

DEFAULT_TEXT = "0123456789ABCDEFX 123ABC中文456DEF 一二三四五六七八九十"

# 所有子集共用的保守参数（对齐现有 InvoiceDemo 的意图，但更完整）。
BASE_ARGS = [
    "--layout-features=*",
    "--glyph-names",
    "--symbol-cmap",
    "--legacy-cmap",
    "--notdef-glyph",
    "--notdef-outline",
    "--recommended-glyphs",
    "--drop-tables+=DSIG",
    "--name-IDs=*",
    "--name-legacy",
    "--name-languages=*",
]

VARIANTS: dict[str, list[str]] = {
    "current": [],
    "retain-gids": ["--retain-gids"],
    "retain-gids-no-hinting": ["--retain-gids", "--no-hinting"],
    "retain-gids-no-hinting-keep-tables": [
        "--retain-gids",
        "--no-hinting",
        "--drop-tables=DSIG,EBDT,EBLC,LTSH,PCLT",
    ],
    "retain-gids-no-hinting-no-layout": [
        "--retain-gids",
        "--no-hinting",
        "--layout-features=",
    ],
}


@dataclass
class ManifestEntry:
    variant: str
    source: str
    file: str
    size_bytes: int
    sha256: str
    args: list[str]
    text: str


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def run_subset(src: Path, dst: Path, text_file: Path, args: list[str]) -> None:
    cmd = [
        sys.executable,
        "-m",
        "fontTools.subset",
        str(src),
        f"--text-file={text_file}",
        f"--output-file={dst}",
        *args,
    ]
    result = subprocess.run(cmd, capture_output=True, text=True)
    if result.returncode != 0:
        raise RuntimeError(result.stderr.strip() or "fontTools.subset failed")


def manual_subset(src: Path, dst: Path, text_file: Path) -> None:
    """保留原字体全部表结构，仅清空未用字形轮廓；不改动 cmap/hmtx/post/name/GSUB/GPOS。"""
    text = text_file.read_text(encoding="utf-8")

    # 先在克隆体上做一次 retain-gids 子集，用来得到「实际使用到的字形」。
    probe = TTFont(src)
    options = subset.Options()
    options.retain_gids = True
    options.layout_features = ["*"]
    options.layout_scripts = ["*"]
    options.glyph_names = True
    options.symbol_cmap = True
    options.legacy_cmap = True
    options.notdef_glyph = True
    options.notdef_outline = True
    options.recommended_glyphs = True
    options.hinting = True
    options.drop_tables = ["EBLC", "EBDT", "LTSH", "PCLT", "DSIG"]
    options.name_IDs = list(range(0, 256))
    options.name_legacy = True
    options.name_languages = [0x0409]

    subsetter = subset.Subsetter(options)
    subsetter.populate(text=text)
    subsetter.subset(probe)

    used_indices = set()
    glyph_order = probe.getGlyphOrder()
    for index, name in enumerate(glyph_order):
        glyph = probe["glyf"][name]
        if getattr(glyph, "numberOfContours", 0) != 0:
            used_indices.add(index)
    probe.close()

    # 在原始字体上清空未用字形；其余表保持原样。
    # retain_gids 保证 probe 与原字体的 glyph id 一一对应，因此按索引映射。
    original = TTFont(src)
    original_glyph_order = original.getGlyphOrder()
    glyf = original["glyf"]
    for index, name in enumerate(original_glyph_order):
        if index in used_indices:
            continue
        glyf[name] = Glyph()
        glyf[name].numberOfContours = 0

    original.save(dst)
    original.close()


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--font", required=True, help="源字体文件")
    parser.add_argument("--out", required=True, help="输出目录")
    parser.add_argument("--text-file", help="覆盖字符集；默认使用内置混排样本")
    args = parser.parse_args()

    src = Path(args.font).resolve()
    if not src.is_file():
        raise FileNotFoundError(src)

    out_dir = Path(args.out).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)

    text_file = Path(args.text_file).resolve() if args.text_file else out_dir / "charset.txt"
    if not args.text_file:
        text_file.write_text(DEFAULT_TEXT, encoding="utf-8")

    stem = src.stem
    entries: list[ManifestEntry] = []

    full = out_dir / f"{stem}.full.ttf"
    full.write_bytes(src.read_bytes())
    entries.append(
        ManifestEntry(
            variant="full",
            source=str(src),
            file=full.name,
            size_bytes=full.stat().st_size,
            sha256=sha256(full),
            args=[],
            text=text_file.read_text(encoding="utf-8"),
        )
    )

    for variant, extra in VARIANTS.items():
        dst = out_dir / f"{stem}.{variant}.ttf"
        run_subset(src, dst, text_file, BASE_ARGS + extra)
        entries.append(
            ManifestEntry(
                variant=variant,
                source=str(src),
                file=dst.name,
                size_bytes=dst.stat().st_size,
                sha256=sha256(dst),
                args=extra,
                text=text_file.read_text(encoding="utf-8"),
            )
        )

    manual = out_dir / f"{stem}.manual-gids.ttf"
    manual_subset(src, manual, text_file)
    entries.append(
        ManifestEntry(
            variant="manual-gids",
            source=str(src),
            file=manual.name,
            size_bytes=manual.stat().st_size,
            sha256=sha256(manual),
            args=["retain_gids + restore cmap/hmtx/post/name/GSUB/GPOS"],
            text=text_file.read_text(encoding="utf-8"),
        )
    )

    manifest_path = out_dir / "manifest.json"
    manifest_path.write_text(
        json.dumps([asdict(e) for e in entries], ensure_ascii=False, indent=2),
        encoding="utf-8",
    )

    print(f"输出目录: {out_dir}")
    for entry in entries:
        print(f"  {entry.file:<44} {entry.size_bytes / 1024:8.1f} KB  {entry.variant}")
    print(f"manifest: {manifest_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
