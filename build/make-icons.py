#!/usr/bin/env python3
"""Draws the app icon (the brand mark: an end mill plunged into a pocket, beige on an orange rounded square) without
any image library and writes build/icons/TinkerCNC.ico (Windows), TinkerCNC.icns (macOS), TinkerCNC.png and the web
favicon. The shapes are those of build/icons/TinkerCNC.svg and of the sidebar's mark (BrandMark.razor): change all
three together.
Run again after changing the colours or the shape: python3 build/make-icons.py"""
import math, os, struct, zlib

ORANGE = (0xF5, 0x50, 0x1B)  # Winter Orange
BEIGE = (0xE6, 0xD5, 0xB7)   # Tatami Beige
CORNER = 10 / 34             # the mark: 34 px square, 10 px radius
GLYPH = 24 / 34              # the 24-unit glyph is drawn 24 px wide inside it
SAMPLES = 4                  # per axis, for anti-aliasing

# The glyph in its 24-unit box.
SHANK = (8.5, 1.8, 15.5, 7, 1.2)  # x0, y0, x1, y1, corner radius
FLUTES = [                        # their corners; the last one is cut flat, the end of the tool
    [(8.9, 10.78), (15.1, 8.48), (15.1, 9.92), (8.9, 12.22)],
    [(8.9, 14.68), (15.1, 12.38), (15.1, 13.82), (8.9, 16.12)],
    [(8.9, 18.58), (15.1, 16.28), (15.1, 19.2), (8.9, 19.2)],
]
FLUTE_EDGE = 0.4                  # a flute is this much larger all around, which rounds its corners
POCKET = [(3, 16), (5.8, 16), (5.8, 22), (18.2, 22), (18.2, 16), (21, 16)]  # the stock with the pocket, as a line
POCKET_LINE = 1.8                 # the width of that line

# Distances are negative inside a shape.

def to_segment(x, y, a, b):
    (ax, ay), (bx, by) = a, b
    dx, dy = bx - ax, by - ay
    along = min(max(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy), 0), 1)
    return math.hypot(x - ax - along * dx, y - ay - along * dy)

def to_rounded_box(x, y, x0, y0, x1, y1, radius):
    qx = abs(x - (x0 + x1) / 2) - ((x1 - x0) / 2 - radius)
    qy = abs(y - (y0 + y1) / 2) - ((y1 - y0) / 2 - radius)
    return math.hypot(max(qx, 0), max(qy, 0)) + min(max(qx, qy), 0) - radius

def to_polygon(x, y, corners):
    """For a polygon without dents."""
    edges = list(zip(corners, corners[1:] + corners[:1]))
    distance = min(to_segment(x, y, a, b) for a, b in edges)
    sides = [(bx - ax) * (y - ay) - (by - ay) * (x - ax) for (ax, ay), (bx, by) in edges]
    inside = all(side >= 0 for side in sides) or all(side <= 0 for side in sides)
    return -distance if inside else distance

def to_glyph(x, y):
    return min(
        to_rounded_box(x, y, *SHANK),
        min(to_polygon(x, y, flute) for flute in FLUTES) - FLUTE_EDGE,
        min(to_segment(x, y, a, b) for a, b in zip(POCKET, POCKET[1:])) - POCKET_LINE / 2)

def distances(x, y, size):
    """How far a point of the picture is from the edge of the square and from the edge of the glyph, in pixels."""
    scale = GLYPH * size / 24
    offset = (size - GLYPH * size) / 2
    return to_rounded_box(x, y, 0, 0, size, size, CORNER * size), to_glyph((x - offset) / scale, (y - offset) / scale) * scale

def cover(px, py, size):
    """The share of a pixel that the square covers, and the share that the glyph covers. Only a pixel near an edge is
    sampled; every other one is all in or all out."""
    square, glyph = distances(px + .5, py + .5, size)
    if min(abs(square), abs(glyph)) > 1:
        return float(square < 0), float(square < 0 and glyph < 0)
    step = 1 / SAMPLES
    found = [distances(px + (sx + .5) * step, py + (sy + .5) * step, size) for sy in range(SAMPLES) for sx in range(SAMPLES)]
    return sum(s < 0 for s, _ in found) / len(found), sum(s < 0 and g < 0 for s, g in found) / len(found)

def render(size):
    rows = []
    for py in range(size):
        row = bytearray([0])  # PNG filter: none
        for px in range(size):
            square, glyph = cover(px, py, size)
            beige = glyph / square if square else 0
            row += bytes([round(o + (b - o) * beige) for o, b in zip(ORANGE, BEIGE)] + [round(255 * square)])
        rows.append(bytes(row))
    return png(size, b"".join(rows))

def png(size, raw):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    header = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")

def ico(images):
    head = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries, data = b"", b""
    for size, image in images:
        dim = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(image), offset + len(data))
        data += image
    return head + entries + data

def icns(images):
    body = b"".join(kind + struct.pack(">I", 8 + len(image)) + image for kind, image in images)
    return b"icns" + struct.pack(">I", 8 + len(body)) + body

if __name__ == "__main__":
    here = os.path.dirname(os.path.abspath(__file__))
    out = os.path.join(here, "icons")
    os.makedirs(out, exist_ok=True)
    sizes = {s: render(s) for s in (16, 32, 48, 64, 128, 256, 512, 1024)}
    with open(os.path.join(out, "TinkerCNC.ico"), "wb") as f:
        f.write(ico([(s, sizes[s]) for s in (16, 32, 48, 256)]))
    with open(os.path.join(out, "TinkerCNC.icns"), "wb") as f:
        f.write(icns([(b"ic07", sizes[128]), (b"ic08", sizes[256]), (b"ic09", sizes[512]), (b"ic10", sizes[1024])]))
    with open(os.path.join(out, "TinkerCNC.png"), "wb") as f:
        f.write(sizes[256])
    with open(os.path.join(here, "..", "src", "TinkerCNC.Web", "wwwroot", "favicon.png"), "wb") as f:
        f.write(sizes[64])
    print("icons written to", out)
