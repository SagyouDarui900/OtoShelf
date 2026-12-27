#!/usr/bin/env python3
"""アイコン画像から多サイズ .ico を生成して Assets/OtoShelf.ico へ配置する。

使い方:
    python3 tools/make-icon.py <入力画像のパス> [出力 .ico のパス]

入力は PNG（正方形、256px以上を推奨）または .ico を受け付ける。
出力を省略した場合はリポジトリ直下の Assets/OtoShelf.ico へ書き出す。
生成されるサイズ: 16, 24, 32, 48, 64, 128, 256 px。

アイコンを差し替える場合は、自分の PNG を入力にこのスクリプトを実行するか、
多サイズ .ico を Assets/OtoShelf.ico へ直接上書きすればよい（コード変更は不要）。
"""
import sys
from pathlib import Path

from PIL import Image

SIZES = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
DEFAULT_TARGET = Path(__file__).resolve().parent.parent / "Assets" / "OtoShelf.ico"


def load_square(source: Path) -> Image.Image:
    image = Image.open(source)
    if image.format == "ICO":
        # .ico 入力は最大サイズを取り出してから作り直す。
        largest = max(image.info.get("sizes", [(256, 256)]), default=(256, 256))
        image.size = largest
    image = image.convert("RGBA")
    width, height = image.size
    side = min(width, height)
    left = (width - side) // 2
    top = (height - side) // 2
    image = image.crop((left, top, left + side, top + side))
    if image.size != (256, 256):
        image = image.resize((256, 256), Image.LANCZOS)
    return image


def main() -> int:
    if len(sys.argv) not in (2, 3):
        print(__doc__)
        return 1
    source = Path(sys.argv[1])
    target = Path(sys.argv[2]) if len(sys.argv) == 3 else DEFAULT_TARGET

    image = load_square(source)
    target.parent.mkdir(parents=True, exist_ok=True)
    image.save(target, format="ICO", sizes=SIZES)
    print(f"wrote {target} ({target.stat().st_size} bytes) from {source.name}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
