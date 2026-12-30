#!/usr/bin/env python3
"""tools/make-icon.py の読み戻しテスト。

合成した RGBA 画像から make-icon.py（CLI 経由）で ICO を生成し、
生成した ICO を読み戻して検証する。確認する内容は次のとおり。

- ICO ヘッダーとディレクトリ（7 フレーム、サイズ順、オフセットの連続性）
- BMP フレーム（16 / 32 / 48 px）の DIB ヘッダー、画素データ長、AND マスク、
  サンプル画素が期待値（LANCZOS 縮小）と一致すること
- PNG フレーム（24 / 64 / 128 / 256 px）の署名、IHDR の寸法と CRC、
  デコード後のサンプル画素が期待値と一致すること
- Pillow の ICO 読み込みでも 7 サイズが読めること（独立した読み手による確認）
- 壊れた ICO（末尾切り詰め・フレーム数改ざん）を同じ読み戻しが拒否すること

使い方:
    python3 tools/test-make-icon.py

終了コード: 検証がすべて通れば 0、1 件でも失敗すれば 1。
Pillow が必要（生成側の make-icon.py も Pillow を使う）。
"""
import struct
import subprocess
import sys
import tempfile
import zlib
from io import BytesIO
from pathlib import Path

from PIL import Image

# Windows ランナーでは標準出力の符号化が cp1252 になることがあり、
# 日本語を含む print で UnicodeEncodeError になる。
# 標準出力と標準エラー（トレースバックの出力先）を UTF-8 へ再設定する。
# reconfigure が使えない環境でもスクリプトが壊れないよう try/except で囲む。
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8")
    except (AttributeError, ValueError):
        pass

REPO_ROOT = Path(__file__).resolve().parent.parent
MAKE_ICON = REPO_ROOT / "tools" / "make-icon.py"
SIZES = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
BMP_SIZES = {(16, 16), (32, 32), (48, 48)}
PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"

FAILURES: list[str] = []


def check(condition: bool, message: str) -> None:
    if condition:
        print(f"  ok: {message}")
    else:
        print(f"  FAIL: {message}")
        FAILURES.append(message)


def sample_points(size: tuple[int, int]) -> list[tuple[int, int]]:
    width, height = size
    return [(0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1),
            (width // 2, height // 2)]


def make_source_image() -> Image.Image:
    """検証用の 256x256 RGBA 画像。隅ごとに色が異なり、一部が透明。"""
    image = Image.new("RGBA", (256, 256))
    pixels = image.load()
    if pixels is None:
        raise AssertionError("生成画像の画素バッファが取得できない")
    for y in range(256):
        for x in range(256):
            r, g, b, a = x, y, (x + y) // 2, 255
            if x < 32 and y < 32:
                r, g, b, a = 255, 0, 0, 255  # 左上は赤
            elif x >= 224 and y < 32:
                r, g, b, a = 0, 255, 0, 128  # 右上は半透明の緑
            elif x < 32 and y >= 224:
                r, g, b, a = 0, 0, 255, 0  # 左下は完全透明の青
            elif x >= 224 and y >= 224:
                r, g, b, a = 255, 255, 0, 255  # 右下は黄
            pixels[x, y] = (r, g, b, a)
    return image


def parse_directory(data: bytes) -> list[dict]:
    """ICO ヘッダーとディレクトリを読み、検証する。フレームの一覧を返す。"""
    if len(data) < 6:
        raise AssertionError("ICO が短すぎる（ヘッダー 6 バイトに満たない）")
    reserved, kind, count = struct.unpack_from("<HHH", data, 0)
    if reserved != 0:
        raise AssertionError(f"予約フィールドが 0 でない: {reserved}")
    if kind != 1:
        raise AssertionError(f"種別が ICO (1) でない: {kind}")
    if count != len(SIZES):
        raise AssertionError(f"フレーム数が {len(SIZES)} でない: {count}")
    if len(data) < 6 + 16 * count:
        raise AssertionError("ICO が短すぎる（ディレクトリに満たない）")

    entries = []
    offset = 6 + 16 * count
    for index, size in enumerate(SIZES):
        width, height, colors, reserved2, planes, bit_count, blob_size, blob_offset = \
            struct.unpack_from("<BBBBHHII", data, 6 + 16 * index)
        if (width, height) != (size[0] % 256, size[1] % 256):
            raise AssertionError(f"{size} の寸法バイトが {width}x{height} になっている")
        if colors != 0:
            raise AssertionError(f"{size} の色数バイトが 0 でない: {colors}")
        if reserved2 != 0:
            raise AssertionError(f"{size} の予約バイトが 0 でない: {reserved2}")
        if size in BMP_SIZES:
            if (planes, bit_count) != (1, 32):
                raise AssertionError(f"{size} は BMP 形式のはずが planes={planes} bit_count={bit_count}")
        else:
            if (planes, bit_count) != (0, 0):
                raise AssertionError(f"{size} は PNG 形式のはずが planes={planes} bit_count={bit_count}")
        if blob_offset != offset:
            raise AssertionError(f"{size} のオフセットが {blob_offset}（期待 {offset}）")
        if blob_size <= 0:
            raise AssertionError(f"{size} のデータ長が 0")
        if blob_offset + blob_size > len(data):
            raise AssertionError(f"{size} のデータがファイル末尾を超える")
        entries.append({"size": size, "blob": data[blob_offset:blob_offset + blob_size]})
        offset += blob_size
    if offset != len(data):
        raise AssertionError(f"末尾に余分な {len(data) - offset} バイトがある")
    return entries


def check_bmp_frame(blob: bytes, size: tuple[int, int], expected: Image.Image) -> None:
    """BMP（DIB）フレームのヘッダー・画素・マスクを検証する。"""
    width, height = size
    header_size, dib_width, dib_height, planes, bit_count, compression, image_size, _, _, _, _ = \
        struct.unpack_from("<IiiHHIIiiII", blob, 0)
    check(header_size == 40, f"{size} BMP: ヘッダー長が 40")
    check(dib_width == width, f"{size} BMP: 幅が {width}")
    check(dib_height == height * 2, f"{size} BMP: 高さが {height * 2}（実高さの 2 倍）")
    check((planes, bit_count, compression) == (1, 32, 0),
          f"{size} BMP: planes=1 bit_count=32 compression=0")
    check(image_size == width * height * 4, f"{size} BMP: 画像データ長が {width * height * 4}")
    mask_row_bytes = (width + 31) // 32 * 4
    check(len(blob) == 40 + width * height * 4 + mask_row_bytes * height,
          f"{size} BMP: 全体長がヘッダー + 画素 + AND マスクと一致する")
    mask = blob[40 + width * height * 4:]
    check(len(mask) == mask_row_bytes * height and set(mask) == {0},
          f"{size} BMP: AND マスクが全ビット 0（不透明）")
    pixels = expected.load()
    if pixels is None:
        raise AssertionError("期待画像の画素バッファが取得できない")
    for x, y in sample_points(size):
        # 画素は下→上順に BGRA で並ぶ。
        base = 40 + ((height - 1 - y) * width + x) * 4
        b, g, r, a = blob[base:base + 4]
        check((r, g, b, a) == pixels[x, y],
              f"{size} BMP: 画素 ({x}, {y}) が期待値と一致する")


def check_png_frame(blob: bytes, size: tuple[int, int], expected: Image.Image) -> None:
    """PNG フレームの署名・IHDR・デコード後画素を検証する。"""
    width, height = size
    check(blob[:8] == PNG_SIGNATURE, f"{size} PNG: 署名が PNG である")
    length, chunk_type = struct.unpack_from(">I4s", blob, 8)
    check(chunk_type == b"IHDR" and length == 13, f"{size} PNG: 先頭チャンクが IHDR（13 バイト）")
    ihdr_width, ihdr_height, bit_depth, color_type, comp, filt, interlace = \
        struct.unpack_from(">IIBBBBB", blob, 16)
    check((ihdr_width, ihdr_height) == (width, height),
          f"{size} PNG: IHDR の寸法が {width}x{height}")
    check((bit_depth, color_type, comp, filt, interlace) == (8, 6, 0, 0, 0),
          f"{size} PNG: IHDR が 8bit RGBA・無圧縮・無フィルタ・非インターレース")
    crc_stored, = struct.unpack_from(">I", blob, 29)
    check(zlib.crc32(blob[12:29]) & 0xFFFFFFFF == crc_stored,
          f"{size} PNG: IHDR の CRC が一致する")
    check(blob[-8:-4] == b"IEND" and struct.unpack_from(">I", blob, len(blob) - 12)[0] == 0,
          f"{size} PNG: 末尾チャンクが IEND である")
    with Image.open(BytesIO(blob)) as decoded:
        decoded.load()
        check(decoded.size == size and decoded.mode == "RGBA",
              f"{size} PNG: デコード結果が {size} の RGBA")
        pixels = expected.load()
        if pixels is None:
            raise AssertionError("期待画像の画素バッファが取得できない")
        for x, y in sample_points(size):
            check(decoded.getpixel((x, y)) == pixels[x, y],
                  f"{size} PNG: 画素 ({x}, {y}) が期待値と一致する")


def check_pillow_reads_ico(ico_path: Path, expected: dict[tuple[int, int], Image.Image]) -> None:
    """Pillow の ICO 読み込みでも 7 サイズが読めることを確認する。"""
    with Image.open(ico_path) as icon:
        icon.load()
        check(set(icon.info.get("sizes", [])) == set(SIZES),
              "Pillow: ICO から 7 サイズが読める")
        for size in SIZES:
            icon.size = size
            icon.load()
            check(icon.size == size, f"Pillow: {size} フレームを選択できる")
            pixels = expected[size].load()
            if pixels is None:
                raise AssertionError("期待画像の画素バッファが取得できない")
            center = (size[0] // 2, size[1] // 2)
            check(icon.getpixel(center) == pixels[center],
                  f"Pillow: {size} フレームの中央画素が期待値と一致する")


def check_corrupt_is_rejected(data: bytes) -> None:
    """壊れた ICO を同じ読み戻しが拒否することを確認する。"""
    truncated = data[:-10]
    try:
        parse_directory(truncated)
    except AssertionError:
        check(True, "破損検出: 末尾を切り詰めた ICO を拒否する")
    else:
        check(False, "破損検出: 末尾を切り詰めた ICO を拒否する")
    tampered = bytearray(data)
    struct.pack_into("<H", tampered, 4, 8)  # フレーム数を 7 から 8 へ改ざん
    try:
        parse_directory(bytes(tampered))
    except AssertionError:
        check(True, "破損検出: フレーム数を改ざんした ICO を拒否する")
    else:
        check(False, "破損検出: フレーム数を改ざんした ICO を拒否する")


def main() -> int:
    source = make_source_image()
    expected = {size: source.resize(size, Image.LANCZOS) for size in SIZES}

    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        png_path = tmp_path / "source.png"
        ico_path = tmp_path / "output.ico"
        source.save(png_path)

        print("make-icon.py で ICO を生成する")
        result = subprocess.run(
            [sys.executable, str(MAKE_ICON), str(png_path), str(ico_path)],
            capture_output=True, text=True)
        check(result.returncode == 0,
              f"make-icon.py が終了コード 0 で終わる（{result.stderr.strip()}）")
        if result.returncode != 0:
            print("生成に失敗したため読み戻しを中止する")
            return 1
        check(ico_path.exists() and ico_path.stat().st_size > 0, "ICO ファイルが生成される")

        print("生成した ICO を読み戻す")
        data = ico_path.read_bytes()
        try:
            entries = parse_directory(data)
        except AssertionError as exc:
            check(False, f"ICO ヘッダーとディレクトリが正しい（{exc}）")
            return 1
        check(True, "ICO ヘッダーとディレクトリが正しい")

        for entry in entries:
            size = entry["size"]
            if size in BMP_SIZES:
                check_bmp_frame(entry["blob"], size, expected[size])
            else:
                check_png_frame(entry["blob"], size, expected[size])

        check_pillow_reads_ico(ico_path, expected)
        check_corrupt_is_rejected(data)

    if FAILURES:
        print(f"\n{len(FAILURES)} 件の失敗:")
        for failure in FAILURES:
            print(f"  - {failure}")
        return 1
    print("\n読み戻しテストがすべて通った")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
