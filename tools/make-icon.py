#!/usr/bin/env python3
"""アイコン画像から多サイズ .ico を生成して Assets/OtoShelf.ico へ配置する。

使い方:
    python3 tools/make-icon.py <入力画像のパス> [出力 .ico のパス]

入力は PNG（正方形、256px以上を推奨）または .ico を受け付ける。
出力を省略した場合はリポジトリ直下の Assets/OtoShelf.ico へ書き出す。
生成されるサイズ: 16, 24, 32, 48, 64, 128, 256 px。

形式: 16 / 32 / 48 px は非圧縮 BMP（DIB）形式、それ以外は PNG 形式で格納する。
Pillow の ICO 書き出しは全フレームを PNG 圧縮にするが、Windows のタスクバー等で
PNG 圧縮フレームだけの ICO が汎用アイコンになる場合があるため、小さいサイズは
BMP にして確実に読めるようにする。そのため ICO はこのスクリプトで手書きする。

アイコンを差し替える場合は、自分の PNG を入力にこのスクリプトを実行するか、
多サイズ .ico を Assets/OtoShelf.ico へ直接上書きすればよい（コード変更は不要）。
"""
import struct
import sys
from io import BytesIO
from pathlib import Path

from PIL import Image

SIZES = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
# 非圧縮 BMP（DIB）形式で格納するサイズ。小さいサイズだけ BMP にする。
BMP_SIZES = {(16, 16), (32, 32), (48, 48)}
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


def encode_png(image: Image.Image) -> bytes:
    buffer = BytesIO()
    image.save(buffer, format="PNG")
    return buffer.getvalue()


def encode_dib(image: Image.Image) -> bytes:
    """RGBA 画像を非圧縮 DIB（BITMAPINFOHEADER + BGRA 下→上 + AND マスク）にする。"""
    width, height = image.size
    rgba = image.convert("RGBA")
    header = struct.pack(
        "<IiiHHIIiiII",
        40, width, height * 2, 1, 32, 0,
        width * height * 4, 0, 0, 0, 0)
    pixels = bytearray()
    for y in range(height - 1, -1, -1):
        for x in range(width):
            r, g, b, a = rgba.getpixel((x, y))
            pixels += bytes((b, g, r, a))
    # AND マスクは全ビット 0（不透明）。行は 4 バイト境界へ寄せる。
    mask_row_bytes = (width + 31) // 32 * 4
    mask = bytes(mask_row_bytes * height)
    return header + bytes(pixels) + mask


def write_ico(frames: dict[tuple[int, int], "Image.Image | bytes"], target: Path) -> None:
    """多サイズ .ico を書き出す。frames はサイズ→画像（RGBA）または PNG バイト列。
    16 / 32 / 48 px は BMP（DIB）形式、それ以外は PNG 形式で格納する。"""
    entries = []
    blobs = []
    offset = 6 + 16 * len(SIZES)
    for size in SIZES:
        frame = frames[size]
        if size in BMP_SIZES:
            if isinstance(frame, bytes):
                raise ValueError(f"{size} は BMP 形式のため画像が必要です")
            blob = encode_dib(frame)
            planes, bit_count = 1, 32
        else:
            blob = frame if isinstance(frame, bytes) else encode_png(frame)
            planes, bit_count = 0, 0
        width, height = size
        entries.append((width % 256, height % 256, 0, 0, planes, bit_count, len(blob), offset))
        blobs.append(blob)
        offset += len(blob)
    out = bytearray()
    out += struct.pack("<HHH", 0, 1, len(SIZES))
    for entry in entries:
        out += struct.pack("<BBBBHHII", *entry)
    for blob in blobs:
        out += blob
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(bytes(out))


def main() -> int:
    if len(sys.argv) not in (2, 3):
        print(__doc__)
        return 1
    source = Path(sys.argv[1])
    target = Path(sys.argv[2]) if len(sys.argv) == 3 else DEFAULT_TARGET

    image = load_square(source)
    frames: dict[tuple[int, int], Image.Image] = {}
    for size in SIZES:
        frames[size] = image if image.size == size else image.resize(size, Image.LANCZOS)
    write_ico(frames, target)
    print(f"wrote {target} ({target.stat().st_size} bytes) from {source.name}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
