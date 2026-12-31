"""Mirror のアイコンを標準ライブラリだけで描画し、Windows 用の複数解像度 ICO にまとめる。"""
from pathlib import Path
from struct import pack
import sys
import zlib


def rounded(x, y, left, top, right, bottom, radius):
    dx = max(left + radius - x, x - right + radius, 0)
    dy = max(top + radius - y, y - bottom + radius, 0)
    return dx * dx + dy * dy <= radius * radius


def pixel(x, y):
    if not rounded(x, y, 1, 1, 63, 63, 15):
        return None
    # 背面のディスプレイと手前の端末を負の空間で分ける。
    blue = (int(7 + y * .94), int(172 - y * 1.65 - x * .38), int(233 - x * .32))
    white = (250, 254, 255)
    cyan = (105, 255, 246)
    if rounded(x, y, 5, 19, 31, 58, 7):
        if rounded(x, y, 8, 22, 28, 55, 5):
            if not rounded(x, y, 12, 26, 24, 51, 2) or rounded(x, y, 15, 46, 21, 49, 1.5):
                return cyan
        return blue
    if rounded(x, y, 14, 11, 56, 42, 6) and not rounded(x, y, 18, 15, 52, 38, 2):
        return white
    if rounded(x, y, 35, 46, 48, 50, 2) or (38 <= x < 43 and 42 <= y <= 47):
        return white
    return blue


def chunk(tag, payload):
    return pack(">I", len(payload)) + tag + payload + pack(">I", zlib.crc32(tag + payload))


def png(size):
    samples = 4 if size <= 64 else 2
    step = 64 / (size * samples)
    data = bytearray()
    for row in range(size):
        data.append(0)
        for col in range(size):
            colors = [c for j in range(samples) for i in range(samples)
                      if (c := pixel((col * samples + i + .5) * step, (row * samples + j + .5) * step))]
            data.extend([sum(v) // len(colors) for v in zip(*colors)] if colors else [0, 0, 0])
            data.append(round(255 * len(colors) / samples ** 2))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(data, 9)) + chunk(b"IEND", b""))


if __name__ == "__main__":
    directory = Path(sys.argv[1])
    directory.mkdir(parents=True, exist_ok=True)
    images = {size: png(size) for size in (16, 20, 24, 32, 40, 48, 64, 128, 256)}
    header = pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    for size, image in images.items():
        header += pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(image), offset)
        offset += len(image)
    (directory / "Mirror.ico").write_bytes(header + b"".join(images.values()))
    (directory / "Mirror.png").write_bytes(images[64])
