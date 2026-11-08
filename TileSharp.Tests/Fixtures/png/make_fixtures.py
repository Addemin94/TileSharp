"""Writes the PNG decoder fixtures: one picture in many encodings, each paired with a plain RGBA reference.
Run from this folder: python3 make_fixtures.py"""
import struct, zlib
from PIL import Image

W, H = 13, 9

def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xffffffff)

def interlaced_rgba(img, path):
    """Adam7, filter 0: PIL can't write interlaced PNGs."""
    px = img.load()
    raw = bytearray()
    for x0, y0, dx, dy in [(0,0,8,8),(4,0,8,8),(0,4,4,8),(2,0,4,4),(0,2,2,4),(1,0,2,2),(0,1,1,2)]:
        xs = range(x0, W, dx)
        if not len(xs):
            continue
        for y in range(y0, H, dy):
            raw.append(0)
            for x in xs:
                raw.extend(px[x, y])
    data = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 6, 0, 0, 1)) \
        + chunk(b"IDAT", zlib.compress(bytes(raw))) + chunk(b"IEND", b"")
    open(path, "wb").write(data)

# a picture with a few colours, some transparent pixels
rgba = Image.new("RGBA", (W, H))
colours = [(255, 0, 0, 255), (0, 128, 255, 255), (20, 200, 60, 255), (0, 0, 0, 0), (250, 240, 30, 255), (90, 40, 120, 255)]
for y in range(H):
    for x in range(W):
        rgba.putpixel((x, y), colours[(x * 3 + y * 5 + x * y) % len(colours)])
rgba.save("ref_rgba.png")
interlaced_rgba(rgba, "interlaced_rgba.png")
rgba.convert("RGB").quantize(colors=6).save("palette4.png", bits=4)            # 4-bit palette
Image.open("palette4.png").convert("RGBA").save("ref_palette4.png")

# grayscale ramps: 1-bit and 16-bit, with their 8-bit references
gray = Image.new("L", (W, H))
for y in range(H):
    for x in range(W):
        gray.putpixel((x, y), 255 if (x + y) % 3 == 0 else 0)
gray.save("ref_gray1.png")
gray.convert("1").save("gray1.png")
gray16 = Image.new("I;16", (W, H))
for y in range(H):
    for x in range(W):
        gray16.putpixel((x, y), ((x * 19 + y * 7) % 256) * 257)
gray16.save("gray16.png")
ref16 = Image.new("L", (W, H))
ref16.putdata([v // 257 for v in gray16.get_flattened_data()])
ref16.save("ref_gray16.png")

# RGB with a transparent key colour (tRNS)
rgb = rgba.convert("RGB")
rgb.save("rgb_trns.png", transparency=(0, 128, 255))
ref = rgb.convert("RGBA")
ref.putdata([(r, g, b, 0) if (r, g, b) == (0, 128, 255) else (r, g, b, a) for r, g, b, a in ref.get_flattened_data()])
ref.save("ref_rgb_trns.png")
