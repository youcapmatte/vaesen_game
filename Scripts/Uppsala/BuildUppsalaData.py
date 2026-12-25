"""Turns map data into what the VaesenBuildUppsala commandlet builds L_Uppsala from.

    python -I Scripts/Uppsala/BuildUppsalaData.py

Reads (fetch them first with FetchUppsalaData.py):
    VaesenGame/Data/Uppsala/raw/osm_uppsala.json     OpenStreetMap of today: streets, river, building outlines
    VaesenGame/Data/Uppsala/raw/terrain/*.png        terrain heights (Terrarium tiles)
    Scripts/Uppsala/uppsala_1880.json                what the town of the 1880s was: its extent, its buildings, its trades
    Scripts/Editor/CreateGyllencreutzGreybox.py      the guild's castle, for the same castle outside the town (castle_shape.py)

Writes to VaesenGame/Data/Uppsala/build/:
    height.r16       landscape heights, 2017 x 2017, 2 m apart
    ground.bgra      what the ground is (street, yard, field, park...), 4096 x 4096
    streets.json     the middles of the streets, for town_ways.py
    mesh_*.vmsh      the buildings, one mesh per 252 m square, and the water, bridges and door
    town.json        where every mesh, door, label, light, start and travel point goes
    preview.png      the town from above, to look at without the editor

Everything is in metres here, north and east of the origin; town.json and the meshes are in Unreal's centimetres with
X north and Y east. Only the standard library is used.
"""
import array
import hashlib
import json
import math
import random
import os
import struct
import sys
import zlib

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DATA = os.path.join(ROOT, "VaesenGame", "Data", "Uppsala")
RAW = os.path.join(DATA, "raw")
OUT = os.path.join(DATA, "build")
ERA = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "uppsala_1880.json"), encoding="utf-8"))

LAT0, LON0 = ERA["origin"]
SIZE = ERA["sizeMeters"]
HALF = SIZE / 2.0
M_LAT = 111412.0
M_LON = 111320.0 * math.cos(math.radians(LAT0))

GRID = 2017          # landscape vertices a side (32 components of 63 squares: the most the importer makes)
GRID_M = SIZE / (GRID - 1.0)     # metres between them
TEX = 4096           # ground texture pixels a side
TEX_S = TEX / SIZE   # pixels per metre
TILE = 252.0         # metres a side of a building mesh

WALL_T = 0.35
DOOR_W = 1.2
DOOR_H = 2.2
ROOM_H = 3.0

# Colours (r, g, b).
C_FIELD = (150, 152, 96)
C_MEADOW = (118, 142, 84)
C_STUBBLE = (166, 146, 90)
C_RYE = (108, 136, 72)          # sown in September, a hand high by now
C_PLOUGHED = (86, 68, 50)
C_FIELDS = (C_FIELD, C_STUBBLE, C_RYE, C_PLOUGHED)
C_FOREST = (100, 98, 64)
C_TOWN = (146, 132, 108)
C_PARK = (96, 128, 78)
C_CEMETERY = (92, 122, 76)
C_STREET = (112, 110, 106)
C_SQUARE = (128, 124, 116)
C_ROAD = (134, 112, 82)
C_RAIL = (58, 54, 52)
C_WATER = (52, 84, 110)

C_WALL = (176, 172, 162)
C_WALL_WOOD = (150, 122, 94)
C_WALL_ENTER = (196, 176, 138)
C_WALL_SHOP = (206, 170, 110)
C_WALL_LANDMARK = (214, 204, 172)
C_ROOF = (84, 78, 74)
C_ROOF_LANDMARK = (72, 96, 88)
C_FLOOR = (128, 104, 78)
C_INSIDE = (198, 190, 174)
C_BRIDGE = (150, 146, 138)
C_DOOR = (96, 62, 36)
C_CHIMNEY = (120, 84, 70)

# What makes the town look lived in. Smoke and birds are meshes that their materials move (see CreateUppsalaGreybox.py):
# nothing runs for them on a server, and they are seen from as far as the town is.
WIND = 70.0             # the way the smoke leans: the bearing the wind blows towards
SMOKING = 55            # of a hundred chimneys, how many smoke
SMOKE_HALF = 4.0        # metres: the widest a plume gets to either side (a corner's green says how much of it)
BIRD_LONG, BIRD_WIDE = 0.6, 0.9     # metres from a bird's middle to its beak and to a wing tip
FLOCK_RADIUS = 70.0     # metres: the circle a flock flies (the material's, too)
NOISE = 256             # pixels a side of the picture the smoke is made uneven with


def load_castle_shape():
    import importlib.util
    spec = importlib.util.spec_from_file_location("castle_shape", os.path.join(os.path.dirname(os.path.abspath(__file__)), "castle_shape.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.load()


def project(lat, lon):
    """(north, east) in metres from the origin."""
    return (lat - LAT0) * M_LAT, (lon - LON0) * M_LON


def stable(key):
    """A number that is always the same for the same key (Python's own hash changes between runs)."""
    return int(hashlib.md5(str(key).encode("utf-8")).hexdigest()[:8], 16)


# ---------------------------------------------------------------- PNG

def png_read(path):
    """8-bit grey, RGB or RGBA PNG, not interlaced -> (width, height, channels, rows of bytes)."""
    data = open(path, "rb").read()
    assert data[:8] == b"\x89PNG\r\n\x1a\n", path
    pos, idat, width, height, channels = 8, [], 0, 0, 0
    while pos < len(data):
        length, kind = struct.unpack(">I4s", data[pos:pos + 8])
        body = data[pos + 8:pos + 8 + length]
        pos += 12 + length
        if kind == b"IHDR":
            width, height, depth, colour, _, _, interlace = struct.unpack(">IIBBBBB", body)
            assert depth == 8 and interlace == 0 and colour in (0, 2, 6), (path, depth, colour, interlace)
            channels = {0: 1, 2: 3, 6: 4}[colour]
        elif kind == b"IDAT":
            idat.append(body)
    raw = zlib.decompress(b"".join(idat))
    stride = width * channels
    rows, prev = [], bytearray(stride)
    for y in range(height):
        start = y * (stride + 1)
        kind = raw[start]
        line = bytearray(raw[start + 1:start + 1 + stride])
        if kind == 1:
            for i in range(channels, stride):
                line[i] = (line[i] + line[i - channels]) & 255
        elif kind == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 255
        elif kind == 3:
            for i in range(stride):
                left = line[i - channels] if i >= channels else 0
                line[i] = (line[i] + ((left + prev[i]) >> 1)) & 255
        elif kind == 4:
            for i in range(stride):
                a = line[i - channels] if i >= channels else 0
                b = prev[i]
                c = prev[i - channels] if i >= channels else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                line[i] = (line[i] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
        rows.append(line)
        prev = line
    return width, height, channels, rows


def png_write(path, width, height, rgba):
    def chunk(kind, body):
        return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body) & 0xFFFFFFFF)
    stride = width * 4
    raw = bytearray()
    for y in range(height):
        raw.append(0)
        raw += rgba[y * stride:(y + 1) * stride]
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
                + chunk(b"IDAT", zlib.compress(bytes(raw), 6)) + chunk(b"IEND", b""))


# ---------------------------------------------------------------- plane geometry (points are (north, east))

def area2(poly):
    s = 0.0
    for i in range(len(poly)):
        a, b = poly[i], poly[(i + 1) % len(poly)]
        s += a[0] * b[1] - b[0] * a[1]
    return s


def centroid(poly):
    return sum(p[0] for p in poly) / len(poly), sum(p[1] for p in poly) / len(poly)


def inside(pt, poly):
    n, e = pt
    hit = False
    j = len(poly) - 1
    for i in range(len(poly)):
        a, b = poly[i], poly[j]
        if (a[0] > n) != (b[0] > n) and e < a[1] + (n - a[0]) * (b[1] - a[1]) / (b[0] - a[0]):
            hit = not hit
        j = i
    return hit


def clean(poly, tolerance=0.05):
    """Without the closing point, repeated points and points on a straight line."""
    pts = []
    for p in poly:
        if not pts or math.hypot(p[0] - pts[-1][0], p[1] - pts[-1][1]) > tolerance:
            pts.append(p)
    if len(pts) > 1 and math.hypot(pts[0][0] - pts[-1][0], pts[0][1] - pts[-1][1]) <= tolerance:
        pts.pop()
    changed = True
    while changed and len(pts) > 3:
        changed = False
        for i in range(len(pts)):
            a, b, c = pts[i - 1], pts[i], pts[(i + 1) % len(pts)]
            if abs((b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])) < 0.02:
                del pts[i]
                changed = True
                break
    return pts


def hull(points):
    pts = sorted(set(points))
    if len(pts) < 3:
        return pts
    def half(seq):
        out = []
        for p in seq:
            while len(out) >= 2 and (out[-1][0] - out[-2][0]) * (p[1] - out[-2][1]) - (out[-1][1] - out[-2][1]) * (p[0] - out[-2][0]) <= 0:
                out.pop()
            out.append(p)
        return out
    lower, upper = half(pts), half(reversed(pts))
    return lower[:-1] + upper[:-1]


class Rect:
    """A rectangle on the ground: centre, the direction of its long side, and half its length and width."""

    def __init__(self, centre, axis, half_length, half_width):
        self.c, self.a = centre, axis
        self.b = (-axis[1], axis[0])
        self.L, self.W = half_length, half_width

    def at(self, p, q):
        return self.c[0] + self.a[0] * p + self.b[0] * q, self.c[1] + self.a[1] * p + self.b[1] * q

    def corners(self, grow=0.0):
        L, W = self.L + grow, self.W + grow
        return [self.at(-L, -W), self.at(L, -W), self.at(L, W), self.at(-L, W)]

    @property
    def area(self):
        return 4 * self.L * self.W


def rect_of(at, size, bearing):
    b = math.radians(bearing)
    return Rect(project(*at), (math.cos(b), math.sin(b)), size[0] / 2.0, size[1] / 2.0)


def bounding_rect(poly):
    """The smallest rectangle round a polygon."""
    h = hull(poly)
    best = None
    for i in range(len(h)):
        a, b = h[i], h[(i + 1) % len(h)]
        d = math.hypot(b[0] - a[0], b[1] - a[1])
        if d < 1e-6:
            continue
        ax = ((b[0] - a[0]) / d, (b[1] - a[1]) / d)
        bx = (-ax[1], ax[0])
        ps = [p[0] * ax[0] + p[1] * ax[1] for p in h]
        qs = [p[0] * bx[0] + p[1] * bx[1] for p in h]
        p0, p1, q0, q1 = min(ps), max(ps), min(qs), max(qs)
        size = (p1 - p0) * (q1 - q0)
        if best is None or size < best[0]:
            best = (size, ax, bx, p0, p1, q0, q1)
    if best is None:
        return None
    _, ax, bx, p0, p1, q0, q1 = best
    pc, qc = (p0 + p1) / 2, (q0 + q1) / 2
    centre = (ax[0] * pc + bx[0] * qc, ax[1] * pc + bx[1] * qc)
    if (p1 - p0) >= (q1 - q0):
        return Rect(centre, ax, (p1 - p0) / 2, (q1 - q0) / 2)
    return Rect(centre, bx, (q1 - q0) / 2, (p1 - p0) / 2)


def triangulate(poly):
    """Ear clipping. Index triples into poly."""
    idx = list(range(len(poly)))
    if area2(poly) < 0:
        idx.reverse()
    tris = []
    while len(idx) > 3:
        m = len(idx)
        found = -1
        worst, worst_k = None, 0
        for k in range(m):
            a, b, c = poly[idx[k - 1]], poly[idx[k]], poly[idx[(k + 1) % m]]
            cr = (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])
            if worst is None or abs(cr) < worst:
                worst, worst_k = abs(cr), k
            if cr <= 1e-9:
                continue
            ok = True
            for j in idx:
                p = poly[j]
                if p is a or p is b or p is c:
                    continue
                d1 = (p[0] - a[0]) * (b[1] - a[1]) - (p[1] - a[1]) * (b[0] - a[0])
                d2 = (p[0] - b[0]) * (c[1] - b[1]) - (p[1] - b[1]) * (c[0] - b[0])
                d3 = (p[0] - c[0]) * (a[1] - c[1]) - (p[1] - c[1]) * (a[0] - c[0])
                if d1 <= 0 and d2 <= 0 and d3 <= 0:
                    ok = False
                    break
            if ok:
                found = k
                break
        if found < 0:
            del idx[worst_k]     # a knot ear clipping cannot undo: lose the flattest corner and go on
            continue
        tris.append((idx[found - 1], idx[found], idx[(found + 1) % m]))
        del idx[found]
    if len(idx) == 3:
        tris.append(tuple(idx))
    return tris


def scan(points, width, height, emit):
    """Calls emit(y, x0, x1) for every run of pixels whose centres lie inside the polygon (pixel centres at +0.5)."""
    ys = [p[1] for p in points]
    y0 = max(0, int(math.ceil(min(ys) - 0.5)))
    y1 = min(height - 1, int(math.floor(max(ys) - 0.5)))
    count = len(points)
    for y in range(y0, y1 + 1):
        yc = y + 0.5
        xs = []
        for i in range(count):
            ax, ay = points[i]
            bx, by = points[(i + 1) % count]
            if (ay <= yc < by) or (by <= yc < ay):
                xs.append(ax + (yc - ay) * (bx - ax) / (by - ay))
        xs.sort()
        for k in range(0, len(xs) - 1, 2):
            a = max(0, int(math.ceil(xs[k] - 0.5)))
            b = min(width, int(math.floor(xs[k + 1] - 0.5)) + 1)
            if b > a:
                emit(y, a, b)


def thick_line(points, width):
    """A line as polygons: a quad per stretch and an octagon at every point, so corners are filled."""
    polys = []
    r = width / 2.0
    for i in range(len(points) - 1):
        a, b = points[i], points[i + 1]
        d = math.hypot(b[0] - a[0], b[1] - a[1])
        if d < 1e-6:
            continue
        nx, ny = -(b[1] - a[1]) / d * r, (b[0] - a[0]) / d * r
        polys.append([(a[0] + nx, a[1] + ny), (b[0] + nx, b[1] + ny), (b[0] - nx, b[1] - ny), (a[0] - nx, a[1] - ny)])
    for p in points:
        polys.append([(p[0] + r * math.cos(t * math.pi / 4), p[1] + r * math.sin(t * math.pi / 4)) for t in range(8)])
    return polys


def worn_line(points, width, wear):
    """A road's outline as polygons, like thick_line, but trodden and driven by carts: its edges wander by up to `wear`
    metres, and so does its width. The same place always gets the same edge, so roads that meet fit together."""
    def edge(p, phase):
        return wear * (0.6 * math.sin(p[0] / 7.3 + 1.7 * math.sin(p[1] / 11.0) + phase) + 0.4 * math.sin(p[1] / 5.1 + p[0] / 9.7 + 2.0 * phase))
    line = every(points, 6.0)
    left, right = [], []
    for i, p in enumerate(line):
        a, b = line[max(0, i - 1)], line[min(len(line) - 1, i + 1)]
        d = math.hypot(b[0] - a[0], b[1] - a[1]) or 1.0
        n = (-(b[1] - a[1]) / d, (b[0] - a[0]) / d)
        r, q = width / 2.0 + edge(p, 0.0), width / 2.0 + edge(p, 2.4)
        left.append((p[0] + n[0] * r, p[1] + n[1] * r))
        right.append((p[0] - n[0] * q, p[1] - n[1] * q))
    polys = [[left[i], left[i + 1], right[i + 1], right[i]] for i in range(len(line) - 1)]
    r = width / 2.0 - wear * 0.5
    polys += [[(p[0] + r * math.cos(t * math.pi / 4), p[1] + r * math.sin(t * math.pi / 4)) for t in range(8)] for p in line]
    return polys


def every(points, step):
    """The same line with a point at least every `step` metres."""
    out = [points[0]]
    for a, b in zip(points, points[1:]):
        parts = max(1, int(math.ceil(math.hypot(b[0] - a[0], b[1] - a[1]) / step)))
        out += [(a[0] + (b[0] - a[0]) * i / parts, a[1] + (b[1] - a[1]) * i / parts) for i in range(1, parts + 1)]
    return out


# ---------------------------------------------------------------- OpenStreetMap

class Osm:
    def __init__(self, path):
        self.elements = json.load(open(path, encoding="utf-8"))["elements"]
        self.by_id = {e["type"][0] + str(e["id"]): e for e in self.elements}

    @staticmethod
    def line(element):
        return [project(p["lat"], p["lon"]) for p in element.get("geometry", [])]

    @staticmethod
    def rings(element):
        """Closed outlines of a way or of a multipolygon relation's outer members, joined end to end."""
        if element["type"] == "way":
            pts = Osm.line(element)
            return [pts] if len(pts) >= 4 and pts[0] == pts[-1] else []
        parts = [Osm.line(m) for m in element.get("members", []) if m.get("role") in ("outer", "") and m.get("geometry")]
        parts = [p for p in parts if len(p) >= 2]
        rings = []
        while parts:
            ring = parts.pop(0)
            grown = True
            while grown and ring[0] != ring[-1]:
                grown = False
                for i, other in enumerate(parts):
                    if other[0] == ring[-1]:
                        ring = ring + other[1:]
                    elif other[-1] == ring[-1]:
                        ring = ring + other[-2::-1]
                    elif other[-1] == ring[0]:
                        ring = other + ring[1:]
                    elif other[0] == ring[0]:
                        ring = other[::-1] + ring[1:]
                    else:
                        continue
                    del parts[i]
                    grown = True
                    break
            if len(ring) >= 4:
                rings.append(ring)
        return rings


# ---------------------------------------------------------------- terrain

ROOF_REACH = 4        # points of the terrain model (9.6 m apart): takes off what is narrower than some 80 m
FLOW = 1024           # pixels a side of the map of which way the water runs
BANK_M = 150.0        # how far from the river its banks reach
BANK_SLOPE = 0.06     # how steep they are at most
BANK_RISE = 2.0       # and how high above the water they may begin: the bridges must clear it

def smooth(t):
    t = min(max(t, 0.0), 1.0)
    return t * t * (3.0 - 2.0 * t)

class Terrain:
    """Heights in metres above the sea at the landscape's vertices; rows go north, columns east."""

    def __init__(self):
        self.rows = []

    def load(self, folder):
        names = [n for n in os.listdir(folder) if n.endswith(".png")]
        keys = sorted(tuple(int(v) for v in n[:-4].split("_")) for n in names)
        zoom = keys[0][0]
        xs, ys = sorted({k[1] for k in keys}), sorted({k[2] for k in keys})
        width, height = len(xs) * 256, len(ys) * 256
        mosaic = [array.array("f", bytes(4 * width)) for _ in range(height)]
        for z, x, y in keys:
            w, h, ch, rows = png_read(os.path.join(folder, f"{z}_{x}_{y}.png"))
            assert w == 256 and h == 256 and ch >= 3
            for r in range(256):
                line, target, off = rows[r], mosaic[(y - ys[0]) * 256 + r], (x - xs[0]) * 256
                for c in range(256):
                    target[off + c] = line[c * ch] * 256.0 + line[c * ch + 1] + line[c * ch + 2] / 256.0 - 32768.0
        # The source is a surface model about 30 m coarse, with houses and trees in it. Take the lowest ground within
        # ROOF_REACH points, then the highest of that: what is narrower than that goes (roofs), and hills get their tops
        # and their width back. Then smooth away the steps this leaves.
        def turned(grid):
            return [array.array("f", column) for column in zip(*grid)]
        def along(grid, pick, reach):
            return [array.array("f", (pick(row[max(0, c - reach):c + reach + 1]) for c in range(len(row)))) for row in grid]
        def mean(values):
            return sum(values) / len(values)
        for pick, reach in ((min, ROOF_REACH), (max, ROOF_REACH), (mean, 1), (mean, 1), (mean, 1)):
            mosaic = turned(along(turned(along(mosaic, pick, reach)), pick, reach))

        scale = (2 ** zoom) * 256.0
        col_i, col_f = [], []
        for ei in range(GRID):
            lon = LON0 + (-HALF + ei * GRID_M) / M_LON
            gx = (lon + 180.0) / 360.0 * scale - xs[0] * 256 - 0.5
            col_i.append(int(gx))
            col_f.append(gx - int(gx))
        assert 0 <= col_i[0] and col_i[-1] + 1 < width, "terrain tiles do not cover the map east to west"
        for ni in range(GRID):
            lat = LAT0 + (-HALF + ni * GRID_M) / M_LAT
            gy = (1.0 - math.asinh(math.tan(math.radians(lat))) / math.pi) / 2.0 * scale - ys[0] * 256 - 0.5
            y0 = int(gy)
            assert 0 <= y0 and y0 + 1 < height, "terrain tiles do not cover the map north to south"
            fy = gy - y0
            top, bottom = mosaic[y0], mosaic[y0 + 1]
            row = array.array("f", bytes(4 * GRID))
            for ei in range(GRID):
                x0, fx = col_i[ei], col_f[ei]
                row[ei] = (top[x0] * (1 - fx) + top[x0 + 1] * fx) * (1 - fy) + (bottom[x0] * (1 - fx) + bottom[x0 + 1] * fx) * fy
            self.rows.append(row)

    def at(self, n, e):
        x = min(max((e + HALF) / GRID_M, 0.0), GRID - 1.001)
        y = min(max((n + HALF) / GRID_M, 0.0), GRID - 1.001)
        x0, y0 = int(x), int(y)
        fx, fy = x - x0, y - y0
        a, b = self.rows[y0], self.rows[y0 + 1]
        return (a[x0] * (1 - fx) + a[x0 + 1] * fx) * (1 - fy) + (b[x0] * (1 - fx) + b[x0 + 1] * fx) * fy

    def over(self, points):
        hs = [self.at(n, e) for n, e in points]
        return min(hs), max(hs)

    def cells(self, poly, emit):
        """emit(row, col0, col1) for the vertices inside a polygon."""
        scan([((e + HALF) / GRID_M + 0.5, (n + HALF) / GRID_M + 0.5) for n, e in poly], GRID, GRID, emit)

    def write(self, path):
        out = array.array("H", bytes(2 * GRID * GRID))
        k = 0
        for ei in range(GRID):          # the landscape's rows run along Y (east), its columns along X (north)
            for ni in range(GRID):
                out[k] = min(65535, max(0, int(round(32768 + self.rows[ni][ei] * 128.0))))
                k += 1
        if sys.byteorder != "little":
            out.byteswap()
        with open(path, "wb") as f:
            out.tofile(f)


# ---------------------------------------------------------------- the ground texture

# What the ground is made of where it is painted in each colour: how much fieldstone, setts and earth, 0 to 1. What is
# left of 1 is grass. Where two meet, the material lets the higher grains and stones of either show through.
MADE_OF = {
    C_STREET: (1.0, 0.0, 0.0), C_SQUARE: (0.0, 1.0, 0.0), C_ROAD: (0.0, 0.0, 1.0), C_TOWN: (0.0, 0.0, 0.72), C_RAIL: (0.0, 0.0, 1.0),
    C_WATER: (0.0, 0.0, 1.0), C_FIELD: (0.0, 0.0, 0.15), C_FOREST: (0.0, 0.0, 0.45), C_CEMETERY: (0.0, 0.0, 0.05), C_PARK: (0.0, 0.0, 0.0),
    C_MEADOW: (0.0, 0.0, 0.0), C_STUBBLE: (0.0, 0.0, 0.4), C_RYE: (0.0, 0.0, 0.2), C_PLOUGHED: (0.0, 0.0, 1.0),
}


class Canvas:
    """The ground from above, north up: 4 bytes a pixel (r, g, b, 255)."""

    def __init__(self, colour):
        self.buf = bytearray(bytes(colour) + b"\xff") * (TEX * TEX)

    def fill(self, poly, colour):
        px = bytes(colour) + b"\xff"
        buf = self.buf
        def emit(y, a, b):
            buf[(y * TEX + a) * 4:(y * TEX + b) * 4] = px * (b - a)
        scan([((e + HALF) * TEX_S, (HALF - n) * TEX_S) for n, e in poly], TEX, TEX, emit)

    def line(self, points, width, colour):
        for poly in thick_line(points, width):
            self.fill(poly, colour)

    def road(self, points, width, colour):
        """A rail is a line; streets and roads have worn edges, dirt roads the most."""
        if colour == C_RAIL:
            self.line(points, width, colour)
            return
        for poly in worn_line(points, width, 1.3 if colour == C_ROAD else 0.6):
            self.fill(poly, colour)

    def write_engine(self, path):
        """As the landscape material reads it: U along X (north), V along Y (east), BGRA."""
        stride = TEX * 4
        with open(path, "wb") as f:
            for e in range(TEX):
                row = bytearray(stride)
                row[2::4] = self.buf[e * 4 + 0::stride][::-1]
                row[1::4] = self.buf[e * 4 + 1::stride][::-1]
                row[0::4] = self.buf[e * 4 + 2::stride][::-1]
                row[3::4] = b"\xff" * TEX
                f.write(row)

    def made_of(self):
        """The same map with what the ground is made of in place of its colours: fieldstone in red, setts in green, earth in blue."""
        inside = {struct.unpack("=I", bytes(colour) + b"\xff")[0]: struct.unpack("=I", bytes(round(255 * part) for part in parts) + b"\xff")[0]
                  for colour, parts in MADE_OF.items()}
        made = Canvas.__new__(Canvas)
        made.buf = bytearray(array.array("I", map(inside.__getitem__, memoryview(self.buf).cast("I"))).tobytes())
        return made

    def write_preview(self, path):
        half = TEX // 2
        out = bytearray(half * half * 4)
        for y in range(half):
            row = self.buf[(y * 2) * TEX * 4:(y * 2 + 1) * TEX * 4]
            for ch in range(4):
                out[y * half * 4 + ch:(y + 1) * half * 4:4] = row[ch::8]
        png_write(path, half, half, out)


# ---------------------------------------------------------------- meshes

class Mesh:
    """Triangles with a colour each, around an origin (north, east). Written in Unreal's units and winding."""

    def __init__(self, name, origin=(0.0, 0.0), collide=True):
        self.name, self.origin, self.collide, self.hidden = name, origin, collide, False
        self.look = None        # the name of one of the town's looks (smoke, birds, sway...): shown with that material instead of the grey-box one
        self.place = True       # False: only made into a mesh, for something else to use
        self.near = False       # True: what is inside houses, let go of from afar
        self.data = bytearray()
        self.count = 0

    def tri(self, p0, p1, p2, out, colour):
        """p are (north, east, up); out is roughly the way the face looks."""
        ux, uy, uz = p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2]
        vx, vy, vz = p2[0] - p0[0], p2[1] - p0[1], p2[2] - p0[2]
        nx, ny, nz = uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx
        length = math.sqrt(nx * nx + ny * ny + nz * nz)
        if length < 1e-9:
            return
        nx, ny, nz = nx / length, ny / length, nz / length
        if nx * out[0] + ny * out[1] + nz * out[2] > 0:
            p1, p2 = p2, p1          # Unreal's front face has (p2 - p0) x (p1 - p0) pointing out
        else:
            nx, ny, nz = -nx, -ny, -nz
        on, oe = self.origin
        for p in (p0, p1, p2):
            self.data += struct.pack("<6f4B", (p[0] - on) * 100.0, (p[1] - oe) * 100.0, p[2] * 100.0, nx, ny, nz,
                                     colour[0], colour[1], colour[2], 255)
        self.count += 3

    def raw(self, corners):
        """A triangle as it is given: three of ((north, east, up), (red, green, blue, alpha)). For the meshes whose
        corners carry numbers for their material rather than colours."""
        on, oe = self.origin
        for p, c in corners:
            self.data += struct.pack("<6f4B", (p[0] - on) * 100.0, (p[1] - oe) * 100.0, p[2] * 100.0, 0.0, 0.0, 1.0, *c)
        self.count += 3

    def quad(self, a, b, c, d, out, colour):
        self.tri(a, b, c, out, colour)
        self.tri(a, c, d, out, colour)

    def solid(self, bottom, top, side, top_colour=None, with_bottom=False):
        """A block between two rings of the same number of corners, each face looking away from the middle."""
        count = len(bottom)
        every = bottom + top
        mid = [sum(p[i] for p in every) / len(every) for i in range(3)]
        def away(*pts):
            c = [sum(p[i] for p in pts) / len(pts) for i in range(3)]
            return c[0] - mid[0], c[1] - mid[1], c[2] - mid[2]
        for i in range(count):
            j = (i + 1) % count
            self.quad(bottom[i], bottom[j], top[j], top[i], away(bottom[i], bottom[j], top[j], top[i]), side)
        for i in range(1, count - 1):
            self.tri(top[0], top[i], top[i + 1], (0, 0, 1), top_colour or side)
            if with_bottom:
                self.tri(bottom[0], bottom[i], bottom[i + 1], (0, 0, -1), side)

    def box(self, rect, p0, p1, q0, q1, z0, z1, side, top_colour=None, with_bottom=False):
        ring = [rect.at(p0, q0), rect.at(p1, q0), rect.at(p1, q1), rect.at(p0, q1)]
        self.solid([(n, e, z0) for n, e in ring], [(n, e, z1) for n, e in ring], side, top_colour, with_bottom)

    def gable(self, rect, z, rise, colour, wall, overhang=0.3):
        """A pitched roof on a rectangle, ridge along its long side."""
        L, W = rect.L + overhang, rect.W + overhang
        a, b, c, d = [(n, e, z) for n, e in (rect.at(-L, -W), rect.at(L, -W), rect.at(L, W), rect.at(-L, W))]
        r0, r1 = rect.at(-L, 0) + (z + rise,), rect.at(L, 0) + (z + rise,)
        self.quad(a, b, r1, r0, (-rect.b[0], -rect.b[1], 1), colour)
        self.quad(d, c, r1, r0, (rect.b[0], rect.b[1], 1), colour)
        self.tri(a, d, r0, (-rect.a[0], -rect.a[1], 0), wall)
        self.tri(b, c, r1, (rect.a[0], rect.a[1], 0), wall)
        self.quad(a, b, c, d, (0, 0, -1), colour)

    def pyramid(self, rect, z, rise, colour):
        ring = [(n, e, z) for n, e in rect.corners()]
        tip = (rect.c[0], rect.c[1], z + rise)
        for i in range(4):
            a, b = ring[i], ring[(i + 1) % 4]
            self.tri(a, b, tip, ((a[0] + b[0]) / 2 - rect.c[0], (a[1] + b[1]) / 2 - rect.c[1], 0.5), colour)

    def cone(self, ring, tip, colour):
        mid = [sum(p[i] for p in ring) / len(ring) for i in range(3)]
        for i in range(len(ring)):
            a, b = ring[i], ring[(i + 1) % len(ring)]
            self.tri(a, b, tip, tuple((a[k] + b[k] + tip[k]) / 3.0 - (mid[k] * 2 + tip[k]) / 3.0 for k in range(3)), colour)
        for i in range(1, len(ring) - 1):
            self.tri(ring[0], ring[i], ring[i + 1], tuple(mid[k] - tip[k] for k in range(3)), colour)

    def extrude(self, poly, z0, z1, side, top_colour, skip=None):
        """A block of any outline. skip: a wall left out, for one with a door in it."""
        sign = 1.0 if area2(poly) > 0 else -1.0
        for i in range(len(poly)):
            if i == skip:
                continue
            a, b = poly[i], poly[(i + 1) % len(poly)]
            out = ((b[1] - a[1]) * sign, -(b[0] - a[0]) * sign, 0)
            self.quad((a[0], a[1], z0), (b[0], b[1], z0), (b[0], b[1], z1), (a[0], a[1], z1), out, side)
        for i, j, k in triangulate(poly):
            self.tri((poly[i][0], poly[i][1], z1), (poly[j][0], poly[j][1], z1), (poly[k][0], poly[k][1], z1), (0, 0, 1), top_colour)

    def write(self, folder):
        with open(os.path.join(folder, f"mesh_{self.name}.vmsh"), "wb") as f:
            f.write(b"VMSH" + struct.pack("<i", self.count))
            f.write(self.data)


# ---------------------------------------------------------------- the town

class Town:
    def __init__(self):
        self.osm = Osm(os.path.join(RAW, "osm_uppsala.json"))
        self.terrain = Terrain()
        self.boundary = [project(*p) for p in ERA["townBoundary"]["polygon"]]
        self.park_boundary = [project(*p) for p in ERA["parkBoundary"]["polygon"]]
        self.centre = project(*ERA["townCentre"])
        self.tiles = {}
        self.extra_meshes = []
        self.smoke, self.birds = Mesh("smoke", collide=False), Mesh("birds", collide=False)
        self.smoke.look, self.birds.look = "smoke", "birds"
        self.doors, self.labels, self.lights = [], [], []
        self.stands = []          # where carriages are had (AVaesenCarriageStand)
        self.animals = []         # cats, dogs and hens (AVaesenAnimal)
        # For town_life.py: what was built where.
        self.walls = []           # (rectangle, foot, top, can be entered) of every house built as a rectangle
        self.outlines = []        # (outline, foot, top) of every other building
        self.peaks = []           # (middle, highest point, title) of every landmark
        self.fronts = []          # (door, the way out of it, floor, title, trade) of every house that can be entered
        self.looks = {}           # the materials the moving meshes are shown with, by name
        self.segments = {}        # 50 m cell -> road stretches, to find the street a door should face
        self.footprints = []      # (polygon, bounds) of every building kept
        self.footgrid = {}
        self.preview = []         # (polygon, colour)
        self.stats = {}
        # What each house is and what is in it (town_places.py).
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
        import town_places
        self.kinds = town_places.KINDS
        self.places = town_places.Places(self, sys.modules[__name__])

    def count(self, what, by=1):
        self.stats[what] = self.stats.get(what, 0) + by

    def in_map(self, pt, margin=0.0):
        return abs(pt[0]) < HALF - margin and abs(pt[1]) < HALF - margin

    def in_town(self, pt):
        return inside(pt, self.boundary)

    def in_outer(self, pt, key=None):
        """In the outer town (uppsala_1880.json, outerTown). With a key: whether the house of that key stands, for
        the houses thin out towards the fields."""
        outer = ERA["outerTown"]
        if self.in_town(pt) or not self.in_map(pt, outer["edgeMeters"]):
            return False
        far = math.hypot(pt[0] - self.centre[0], pt[1] - self.centre[1])
        if far >= outer["endMeters"]:
            return False
        if far <= outer["fullMeters"] or key is None:
            return True
        return stable(("outer", key)) % 1000 < 1000.0 * (outer["endMeters"] - far) / (outer["endMeters"] - outer["fullMeters"])

    def tile(self, pt):
        key = (int((pt[0] + HALF) // TILE), int((pt[1] + HALF) // TILE))
        if key not in self.tiles:
            origin = (-HALF + (key[0] + 0.5) * TILE, -HALF + (key[1] + 0.5) * TILE)
            self.tiles[key] = Mesh(f"town_{key[0]:02d}_{key[1]:02d}", origin)
        return self.tiles[key]

    @staticmethod
    def ue(n, e, z):
        return [round(n * 100.0, 1), round(e * 100.0, 1), round(z * 100.0, 1)]

    @staticmethod
    def bearing(direction):
        return math.degrees(math.atan2(direction[1], direction[0]))

    # ---- animals

    def animal(self, kind, at, key, tethered=False):
        self.animals.append({"kind": kind, "location": self.ue(at[0], at[1], self.terrain.at(*at) + 0.1), "tethered": tethered,
                             "yaw": stable(("yaw", kind, key)) % 360, "seed": stable((kind, key)) % 1000000 + 1})
        self.count(kind + "s")

    def build_animals(self):
        """Cats and dogs about the streets of the town, and a dog, a cat or two and hens on every farm. Each has a
        temperament of its own (AVaesenAnimal) and keeps near where it is put."""
        dice = random.Random(1881)
        ns, es = [p[0] for p in self.boundary], [p[1] for p in self.boundary]
        for kind, wanted in (("cat", 45), ("dog", 22)):
            placed = tries = 0
            while placed < wanted and tries < 4000:
                tries += 1
                pt = (dice.uniform(min(ns), max(ns)), dice.uniform(min(es), max(es)))
                if not self.in_town(pt) or not self.in_map(pt, 50):
                    continue
                road = self.nearest_road(pt, 80.0)
                if not road:
                    continue
                # By the side of the street, where the houses are.
                turn = dice.uniform(0.0, 2.0 * math.pi)
                spot = (road[1][0] + math.cos(turn) * 3.0, road[1][1] + math.sin(turn) * 3.0)
                if self.built_on(spot):
                    continue
                self.animal(kind, spot, placed)
                placed += 1
        for farm in ERA["farms"]:
            at = project(*farm["at"])
            if not self.in_map(at, 80) or self.in_town(at):
                continue
            yard = random.Random(stable(("yard", farm["title"])))
            def somewhere(reach):
                for _ in range(40):
                    spot = (at[0] + yard.uniform(-reach, reach), at[1] + yard.uniform(-reach, reach))
                    if not self.built_on(spot):
                        return spot
                return None
            for kind, many, reach in (("dog", 1, 18.0), ("cat", 1 + yard.randrange(2), 20.0), ("hen", 4 + yard.randrange(4), 9.0)):
                for index in range(many):
                    spot = somewhere(reach)
                    if spot:
                        self.animal(kind, spot, (farm["title"], index))

    # ---- carriages

    def stand(self, at, facing, name):
        """A carriage stand here: a carriage stands at it, and new ones are brought to the row of places ahead of it."""
        z = self.terrain.at(*at)
        self.stands.append({"location": self.ue(at[0], at[1], z + 0.05), "yaw": round(facing, 1), "name": name})
        self.label(at, z + 4.6, "Carriages", "Take one and drive", 60)
        self.count("carriage stands")

    def stand_near(self, at, name):
        """A stand on the street nearest this place, along it."""
        road = self.nearest_road(at, 150.0)
        if not road or self.built_on(road[1]):
            print(f"  no street for a carriage stand at {name}")
            return
        spot = road[1]
        # The way the street runs there: towards the next point of it a little further on.
        best = None
        for turn in range(0, 360, 15):
            way = (math.cos(math.radians(turn)), math.sin(math.radians(turn)))
            ahead = self.nearest_road((spot[0] + way[0] * 25.0, spot[1] + way[1] * 25.0), 30.0)
            if ahead and (best is None or ahead[0] < best[0]):
                best = (ahead[0], turn)
        self.stand(spot, float(best[1]) if best else 0.0, name)

    # ---- smoke and birds

    def chimney(self, mesh, at, z, key, tall=1.3):
        """A chimney through the roof at this point, its top that much over z. More than half of them smoke."""
        stack = Rect(at, (1.0, 0.0), 0.4, 0.4)
        mesh.box(stack, -0.4, 0.4, -0.4, 0.4, z - 1.5, z + tall, C_CHIMNEY)
        self.count("chimneys")
        seed = stable(("chimney", key))
        if seed % 100 < SMOKING:
            self.plume((at[0], at[1], z + tall), seed)

    def plume(self, top, seed, scale=1.0):
        """Smoke from this point: a ribbon that rises, widens and leans with the wind. It is flat, lying east and
        west; the material turns it to face whoever looks, moves the smoke up it and fades it out. A corner's red is
        its side of the ribbon, green its width, blue how far up the plume it is, alpha the plume's own number."""
        wind = (math.cos(math.radians(WIND)), math.sin(math.radians(WIND)))
        height = (14.0 + seed % 9) * scale
        own = (seed >> 8) % 256
        rings = []
        for i in range(8):
            t = i / 7.0
            drift = height * 0.55 * t ** 1.6
            half = min(SMOKE_HALF, (0.3 + 3.2 * t ** 0.8) * scale)
            rings.append((top[0] + wind[0] * drift, top[1] + wind[1] * drift, top[2] + height * t, half, int(round(t * 255))))
        def corner(ring, side):
            n, e, z, half, up = ring
            return (n, e + side * half, z), (255 if side > 0 else 0, int(round(half / SMOKE_HALF * 255)), up, own)
        for low, high in zip(rings, rings[1:]):
            a, b, c, d = corner(low, -1), corner(low, 1), corner(high, 1), corner(high, -1)
            self.smoke.raw((a, b, c))
            self.smoke.raw((a, c, d))
        self.count("smoking chimneys")

    def flock(self, at, z, key, birds=None):
        """Birds that circle this place at this height: jackdaws, as over Uppsala to this day. Each is two triangles
        lying flat with its beak to the north; the material flies the flock round and turns each bird the way it
        goes. A corner's red and green are where on the bird it is (along and across), blue the bird's own number,
        alpha the flock's."""
        dice = random.Random(stable(("flock", key)))
        own = dice.randrange(256)
        for _ in range(birds or dice.randint(16, 36)):
            n, e, up = at[0] + dice.gauss(0.0, 13.0), at[1] + dice.gauss(0.0, 13.0), z + dice.gauss(0.0, 4.0)
            bird = dice.randrange(256)
            def corner(along, across):
                return ((n + along * BIRD_LONG, e + across * BIRD_WIDE, up),
                        (int(round((along + 1) * 127.5)), int(round((across + 1) * 127.5)), bird, own))
            beak, tail = corner(1.0, 0.0), corner(-0.7, 0.0)
            self.birds.raw((beak, corner(-0.25, -1.0), tail))
            self.birds.raw((beak, tail, corner(-0.25, 1.0)))
            self.count("birds")
        self.count("flocks")

    def build_life(self):
        """Flocks over the town and the fields, beside those at the churches and the castle."""
        dice = random.Random(1880)
        for index in range(14):
            at = (dice.uniform(-HALF + 300, HALF - 300), dice.uniform(-HALF + 300, HALF - 300))
            self.flock(at, self.terrain.at(*at) + dice.uniform(35.0, 80.0), index)

    def write_noise(self, path):
        """The picture the smoke is made uneven with: soft blots that repeat at its edges."""
        dice = random.Random(7)
        total = [0.0] * (NOISE * NOISE)
        for cells, weight in ((4, 0.5), (8, 0.27), (16, 0.15), (32, 0.08)):
            lattice = [[dice.random() for _ in range(cells)] for _ in range(cells)]
            step = cells / NOISE
            for y in range(NOISE):
                fy = y * step
                y0, ty = int(fy) % cells, fy - int(fy)
                ty = ty * ty * (3.0 - 2.0 * ty)
                row0, row1 = lattice[y0], lattice[(y0 + 1) % cells]
                for x in range(NOISE):
                    fx = x * step
                    x0, tx = int(fx) % cells, fx - int(fx)
                    tx = tx * tx * (3.0 - 2.0 * tx)
                    x1 = (x0 + 1) % cells
                    low = row0[x0] + (row0[x1] - row0[x0]) * tx
                    high = row1[x0] + (row1[x1] - row1[x0]) * tx
                    total[y * NOISE + x] += (low + (high - low) * ty) * weight
        low, high = min(total), max(total)
        pixels = bytearray()
        for value in total:
            v = int(round(255 * (value - low) / (high - low)))
            pixels += bytes((v, v, v, 255))
        with open(path, "wb") as f:
            f.write(pixels)

    # ---- terrain and water

    def lower_to_ground(self):
        """Takes off what the terrain model reads too high (sourceError in uppsala_1880.json): most in built-up parts, least
        on open land, and more under trees."""
        error, step = ERA["sourceError"], 4         # worked out for every 4 x 4 vertices
        size = (GRID - 1) // step
        def cover(test):
            fine = [bytearray(GRID) for _ in range(GRID)]
            for el in self.osm.elements:
                if test(el.get("tags", {})):
                    for ring in Osm.rings(el):
                        def emit(y, a, b):
                            if b > a:
                                fine[y][a:b] = b"\1" * (b - a)
                        self.terrain.cells(ring, emit)
            return [[sum(sum(fine[y * step + i][x * step:x * step + step]) for i in range(step)) / (step * step) for x in range(size)] for y in range(size)]
        def spread(grid, metres):
            reach = max(1, int(round(metres / (step * GRID_M))))
            for _ in range(4):          # twice along each way
                out = []
                for row in grid:
                    total = [0.0]
                    for v in row:
                        total.append(total[-1] + v)
                    out.append([(total[min(size, x + reach + 1)] - total[max(0, x - reach)]) / (min(size, x + reach + 1) - max(0, x - reach)) for x in range(size)])
                grid = [list(column) for column in zip(*out)]
            return grid
        built = spread(cover(lambda tags: "building" in tags), 150.0)
        woods = spread(cover(lambda tags: tags.get("landuse") == "forest" or tags.get("natural") == "wood"), 20.0)
        off = [[error["open"] + (error["town"] - error["open"]) * smooth(b / error["townFrom"]) + error["woods"] * w
                for b, w in zip(*pair)] for pair in zip(built, woods)]
        for y, row in enumerate(self.terrain.rows):
            fy = min(max((y + 0.5) / step - 0.5, 0.0), size - 1.001)
            y0 = int(fy)
            fy -= y0
            line = [a + (b - a) * fy for a, b in zip(off[y0], off[y0 + 1])]
            for x in range(GRID):
                fx = min(max((x + 0.5) / step - 0.5, 0.0), size - 1.001)
                x0 = int(fx)
                row[x] -= line[x0] + (line[x0 + 1] - line[x0]) * (fx - x0)

    def build_terrain(self):
        self.terrain.load(os.path.join(RAW, "terrain"))
        lows = [min(r) for r in self.terrain.rows]
        highs = [max(r) for r in self.terrain.rows]
        print(f"terrain: {min(lows):.1f} to {max(highs):.1f} m above the sea")

        self.water = []
        keep_ponds = {f"r{i}" for i in ERA["keepPonds"]} | {f"w{i}" for i in ERA["keepPonds"]}
        for key, el in self.osm.by_id.items():
            tags = el.get("tags", {})
            if tags.get("natural") != "water":
                continue
            if tags.get("water") != "river" and key not in keep_ponds:
                continue
            for ring in Osm.rings(el):
                poly = clean(ring, 0.3)
                if len(poly) >= 3 and any(self.in_map(p) for p in poly):
                    self.water.append((poly, tags.get("water") == "river"))

        # Where the map data has a river only as a line (the Fyris below the Sävja's mouth, and the smaller rivers),
        # the line is given a river's width.
        drawn = [(poly, min(p[0] for p in poly), max(p[0] for p in poly), min(p[1] for p in poly), max(p[1] for p in poly)) for poly, is_river in self.water if is_river]
        def wet(pt):
            return any(n0 <= pt[0] <= n1 and e0 <= pt[1] <= e1 and inside(pt, poly) for poly, n0, n1, e0, e1 in drawn)
        widths = {"Fyrisån": 30.0, "Sävjaån": 10.0, "Hågaån": 5.0}
        for el in self.osm.elements:
            tags = el.get("tags", {})
            if el["type"] != "way" or tags.get("waterway") != "river" or tags.get("name") not in widths or tags.get("tunnel"):
                continue
            pts = Osm.line(el)
            for a, b in zip(pts, pts[1:]):
                if (self.in_map(a) or self.in_map(b)) and not (wet(a) and wet(b)):
                    for poly in thick_line([a, b], widths[tags["name"]]):
                        self.water.append((poly, True))
                        self.count("river drawn from its line, stretches")

        # The river falls at two weirs. Its levels are given (riverLevels): the terrain model is too coarse to see it.
        weirs = sorted((project(*w)[0] for w in ERA["weirs"]), reverse=True)
        rows = self.terrain.rows
        def reach(n):
            for i, w in enumerate(weirs):
                if n > w:
                    return i
            return len(weirs)
        levels = ERA["riverLevels"]["levels"]
        self.lower_to_ground()
        dry = levels[-1] + 0.9          # no ground lies lower than the banks of the lowest reach
        for row in rows:
            for x in range(GRID):
                if row[x] < dry:
                    row[x] = dry
        self.reach, self.levels = reach, levels

        mask = bytearray(GRID * GRID)
        river = bytearray(GRID * GRID)
        for poly, is_river in self.water:
            if is_river:
                def emit(y, a, b):
                    bed = levels[reach(-HALF + y * GRID_M)] - 1.6
                    row = rows[y]
                    for x in range(a, b):
                        row[x] = bed
                        mask[y * GRID + x] = 1
                        river[y * GRID + x] = 1
            else:
                level = self.terrain.over(poly)[0]
                def emit(y, a, b, level=level):
                    row = rows[y]
                    for x in range(a, b):
                        row[x] = level - 1.0
                        mask[y * GRID + x] = 1
            self.terrain.cells(poly, emit)
        # Banks: the terrain model does not know the river, so its ground stands too high beside it. Ease it down to the
        # water: no more than BANK_SLOPE up from the water's edge, fading out BANK_M away.
        far = bytearray(mask)           # steps from the river, 1 in it
        ring = [k for k in range(GRID * GRID) if mask[k] and river[k]]
        for step in range(1, int(BANK_M / GRID_M) + 1):
            wider = []
            for k in ring:
                y, x = divmod(k, GRID)
                for ny, nx in ((y - 1, x), (y + 1, x), (y, x - 1), (y, x + 1)):
                    if 0 <= ny < GRID and 0 <= nx < GRID and not far[ny * GRID + nx]:
                        far[ny * GRID + nx] = 1
                        wider.append(ny * GRID + nx)
                        top = levels[reach(-HALF + ny * GRID_M)] + BANK_RISE + BANK_SLOPE * step * GRID_M
                        # Fades out over the last half, so that it leaves no edge.
                        t = max(0.0, 2.0 * step * GRID_M / BANK_M - 1.0)
                        if rows[ny][nx] > top:
                            rows[ny][nx] = top + (rows[ny][nx] - top) * t * t * (3.0 - 2.0 * t)
            ring = wider
        # Quays: the ground beside the water stands clear of it.
        for y in range(3, GRID - 3):
            base = y * GRID
            if not any(mask[base:base + GRID]):
                continue
            quay = levels[reach(-HALF + y * GRID_M)] + 0.5
            for x in range(3, GRID - 3):
                if mask[base + x]:
                    for dy in range(-3, 4):
                        row = rows[y + dy]
                        other = (y + dy) * GRID
                        for dx in range(-3, 4):
                            if not mask[other + x + dx] and row[x + dx] < quay:
                                row[x + dx] = quay

        self.shape_shores(mask, river)

    def shape_shores(self, mask, river):
        """
        The ground at the water's edge, and the water. The landscape has a corner every two metres, which would make a shore
        of steps: so each corner near the edge is given the height that lets the slope cross the water right at the edge.
        """
        rows, levels, reach = self.terrain.rows, self.levels, self.reach
        ponds = self.ponds = [(poly, self.terrain.over(poly)[0] + 1.0 - 0.3) for poly, is_river in self.water if not is_river]
        boxes = [(poly, min(p[0] for p in poly), max(p[0] for p in poly), min(p[1] for p in poly), max(p[1] for p in poly)) for poly, _ in self.water]
        def wet(n, e):
            return any(n0 <= n <= n1 and e0 <= e <= e1 and inside((n, e), poly) for poly, n0, n1, e0, e1 in boxes)
        edge = {}               # vertex -> (metres to the edge, the pond's level or None for the river)
        around = 5.0
        for index, (poly, is_river) in enumerate(self.water):
            level = None if is_river else next(z for shape, z in ponds if shape is poly)
            for a, b in zip(poly, poly[1:] + poly[:1]):
                length = math.hypot(b[0] - a[0], b[1] - a[1])
                if length < 0.01:
                    continue
                along = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
                pieces = max(1, int(length / 2.5))
                for k in range(pieces):
                    at, wide = length * k / pieces, length / pieces
                    p = (a[0] + along[0] * at, a[1] + along[1] * at)
                    mid = (p[0] + along[0] * wide / 2, p[1] + along[1] * wide / 2)
                    # Where two pieces of the river meet there is no shore.
                    if not self.in_map(mid) or (wet(mid[0] - along[1] * 0.3, mid[1] + along[0] * 0.3) and wet(mid[0] + along[1] * 0.3, mid[1] - along[0] * 0.3)):
                        continue
                    for y in range(max(0, int((mid[0] - around + HALF) / GRID_M)), min(GRID, int((mid[0] + around + HALF) / GRID_M) + 2)):
                        n = -HALF + y * GRID_M - p[0]
                        for x in range(max(0, int((mid[1] - around + HALF) / GRID_M)), min(GRID, int((mid[1] + around + HALF) / GRID_M) + 2)):
                            e = -HALF + x * GRID_M - p[1]
                            t = min(max(n * along[0] + e * along[1], 0.0), wide)
                            far = math.hypot(n - along[0] * t, e - along[1] * t)
                            if far < edge.get(y * GRID + x, (around,))[0]:
                                edge[y * GRID + x] = (far, level)
        surface = {}            # vertex -> the level of the water that is there, or would be if it reached under the bank
        for k in range(GRID * GRID):
            if mask[k] and river[k]:
                surface[k] = levels[reach(-HALF + (k // GRID) * GRID_M)]
        for poly, level in ponds:
            def emit(y, a, b, level=level):
                for x in range(a, b):
                    surface.setdefault(y * GRID + x, level)
            self.terrain.cells(poly, emit)
        for k, (far, level) in edge.items():
            y, x = divmod(k, GRID)
            z = levels[reach(-HALF + y * GRID_M)] if level is None else level
            if mask[k]:
                rows[y][x] = max(rows[y][x], z + 0.06 - 0.75 * far)
            else:
                rows[y][x] = min(rows[y][x], z + 0.06 + 0.9 * far)
                if far < 2.4:
                    surface.setdefault(k, z)

        # The water lies flat, a strip a row, and falls at the weirs. Red in its corners: how much it is falling.
        mesh = Mesh("water", collide=False)
        mesh.look = "water"
        self.looks["water"] = {"type": "water", "flow": "flow.bgra", "size": FLOW}
        strips = {}
        for k in surface:
            y, x = divmod(k, GRID)
            for cy, cx in ((y, x), (y - 1, x), (y, x - 1), (y - 1, x - 1)):
                if 0 <= cy < GRID - 1 and 0 <= cx < GRID - 1:
                    z = surface[k]
                    cells = strips.setdefault(cy, {})
                    cells[cx] = max(cells.get(cx, z), z) if cx in cells else z
        still, falling = (0, 0, 0), (255, 0, 0)
        for y, cells in strips.items():
            n0, n1 = -HALF + y * GRID_M, -HALF + (y + 1) * GRID_M
            xs = sorted(cells)
            start = 0
            for i in range(1, len(xs) + 1):
                if i < len(xs) and xs[i] == xs[i - 1] + 1 and cells[xs[i]] == cells[xs[start]]:
                    continue
                z, e0, e1 = cells[xs[start]], -HALF + xs[start] * GRID_M, -HALF + (xs[i - 1] + 1) * GRID_M
                mesh.quad((n0 - 0.02, e0, z), (n1, e0, z), (n1, e1, z), (n0 - 0.02, e1, z), (0, 0, 1), still)
                start = i
            below = strips.get(y - 1, {})
            for x in xs:
                if x in below and below[x] < cells[x] - 0.5:
                    e0, e1 = -HALF + x * GRID_M, -HALF + (x + 1) * GRID_M
                    mesh.quad((n0, e0, cells[x]), (n0, e1, cells[x]), (n0 - 0.9, e1, below[x] - 0.1), (n0 - 0.9, e0, below[x] - 0.1), (-1, 0, 0.5), falling)
        self.extra_meshes.append(mesh)

    def write_flow(self, path):
        """Which way the water runs, for its material: red north, green east (half: still), blue the froth below the weirs."""
        near = {}
        step = SIZE / FLOW
        for el in self.osm.elements:        # the map data draws every river the way it runs
            tags = el.get("tags", {})
            if el["type"] != "way" or tags.get("waterway") != "river" or tags.get("tunnel"):
                continue
            pts = Osm.line(el)
            for a, b in zip(pts, pts[1:]):
                length = math.hypot(b[0] - a[0], b[1] - a[1])
                if length < 0.1:
                    continue
                along = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
                for ni in range(max(0, int((min(a[0], b[0]) - 50 + HALF) / step)), min(FLOW, int((max(a[0], b[0]) + 50 + HALF) / step) + 1)):
                    n = -HALF + (ni + 0.5) * step
                    for ei in range(max(0, int((min(a[1], b[1]) - 50 + HALF) / step)), min(FLOW, int((max(a[1], b[1]) + 50 + HALF) / step) + 1)):
                        e = -HALF + (ei + 0.5) * step
                        t = min(max((n - a[0]) * along[0] + (e - a[1]) * along[1], 0.0), length)
                        far = math.hypot(n - a[0] - along[0] * t, e - a[1] - along[1] * t)
                        if far < near.get((ei, ni), (50.0,))[0]:
                            near[(ei, ni)] = (far, along)
        out = bytearray(bytes((0, 128, 128, 255)) * (FLOW * FLOW))
        weirs = [project(*w) for w in ERA["weirs"]]
        for (ei, ni), (_, along) in near.items():
            n, e = -HALF + (ni + 0.5) * step, -HALF + (ei + 0.5) * step
            froth = 0.0
            for w in weirs:
                if abs(e - w[1]) < 60.0 and -34.0 < n - w[0] < 2.0:
                    froth = max(froth, 1.0 - max(0.0, w[0] - n) / 34.0)
            k = (ei * FLOW + ni) * 4
            out[k:k + 3] = bytes((round(255 * froth), round(127.5 + 127.5 * along[1]), round(127.5 + 127.5 * along[0])))
        with open(path, "wb") as f:
            f.write(out)

    # ---- ground, streets and bridges

    def add_segments(self, points):
        for i in range(len(points) - 1):
            a, b = points[i], points[i + 1]
            steps = max(1, int(math.hypot(b[0] - a[0], b[1] - a[1]) // 25))
            for s in range(steps + 1):
                t = s / steps
                key = (int((a[0] + (b[0] - a[0]) * t) // 50), int((a[1] + (b[1] - a[1]) * t) // 50))
                self.segments.setdefault(key, set()).add((a, b))

    def nearest_road(self, pt, reach=60.0):
        """(distance, point on the road) or None."""
        best = None
        cells = int(reach // 50) + 1
        cn, ce = int(pt[0] // 50), int(pt[1] // 50)
        seen = set()
        for dn in range(-cells, cells + 1):
            for de in range(-cells, cells + 1):
                for seg in self.segments.get((cn + dn, ce + de), ()):
                    if seg in seen:
                        continue
                    seen.add(seg)
                    a, b = seg
                    dx, dy = b[0] - a[0], b[1] - a[1]
                    length2 = dx * dx + dy * dy
                    t = 0.0 if length2 == 0 else min(1.0, max(0.0, ((pt[0] - a[0]) * dx + (pt[1] - a[1]) * dy) / length2))
                    q = (a[0] + dx * t, a[1] + dy * t)
                    d = math.hypot(pt[0] - q[0], pt[1] - q[1])
                    if d <= reach and (best is None or d < best[0]):
                        best = (d, q)
        return best

    def undo_motor_traffic(self):
        """Roundabouts become plain meetings of roads, and roads with a carriageway each way become one."""
        def geo(pt):
            return {"lat": LAT0 + pt[0] / M_LAT, "lon": LON0 + pt[1] / M_LON}
        def key(pt):
            return round(pt[0] * 10), round(pt[1] * 10)
        ways = [el for el in self.osm.elements if el["type"] == "way" and el.get("tags", {}).get("highway") and len(el.get("geometry", [])) > 1
                and not el["tags"].get("tunnel")]
        moved, gone = {}, set()             # points that go elsewhere; ways that go
        rounds = [el for el in ways if el["tags"].get("junction") in ("roundabout", "circular")]
        groups = []                         # a roundabout is often drawn in several pieces
        for el in rounds:
            pts = Osm.line(el)
            near = [g for g in groups if any(math.hypot(p[0] - q[0], p[1] - q[1]) < 1.0 for p in pts for q in g)]
            groups = [g for g in groups if g not in near] + [sum(near, []) + pts]
            gone.add(el["id"])
        for group in groups:
            middle = ((min(p[0] for p in group) + max(p[0] for p in group)) / 2, (min(p[1] for p in group) + max(p[1] for p in group)) / 2)
            for p in group:
                moved[key(p)] = middle
        self.count("roundabouts undone", len(groups))

        def nearest(pt, line):
            best = None
            for a, b in zip(line, line[1:]):
                dn, de = b[0] - a[0], b[1] - a[1]
                long2 = dn * dn + de * de
                t = 0.0 if long2 == 0 else min(1.0, max(0.0, ((pt[0] - a[0]) * dn + (pt[1] - a[1]) * de) / long2))
                q = (a[0] + dn * t, a[1] + de * t)
                d = math.hypot(pt[0] - q[0], pt[1] - q[1])
                if best is None or d < best[0]:
                    best = (d, q)
            return best
        kept = {}                           # the name of a road -> its carriageways that stay
        for el in sorted(ways, key=lambda w: -len(w["geometry"])):
            tags = el["tags"]
            if el["id"] in gone or tags.get("oneway") != "yes" or tags.get("bridge") or not tags.get("name"):
                continue
            pts = Osm.line(el)
            twins = kept.setdefault(tags["name"], [])
            found = [min((nearest(p, line) for line in twins), key=lambda f: f[0]) for p in every(pts, 10.0)] if twins else []
            if found and max(f[0] for f in found) < 22.0 and min(f[0] for f in found[len(found) // 3:len(found) * 2 // 3 + 1]) > 2.0:
                gone.add(el["id"])
                for p in pts:
                    moved.setdefault(key(p), min((nearest(p, line) for line in twins), key=lambda f: f[0])[1])
                self.count("second carriageways undone")
            else:
                twins.append(pts)
        for el in ways:
            if el["id"] in gone:
                del el["tags"]["highway"]
                continue
            pts = Osm.line(el)
            if any(key(p) in moved for p in pts):
                el["geometry"] = [geo(moved.get(key(p), p)) for p in pts]

    def bend_outer_town(self):
        """The outer town is today's suburbs, laid out with a ruler; around 1880 there were only tracks there. So the
        whole of it, roads and the houses along them, is bent together by one soft field of shifts (outerTown.bend in
        uppsala_1880.json): what met still meets, and a house still faces its road. The field is nothing in the town of
        1880, whose straight streets are those of 1643, nor near the river, the railway, the farms and the castles."""
        step, size = 20.0, int(SIZE / 20.0) + 1
        far = [[1e9] * size for _ in range(size)]
        def cell(v):
            return min(max(int(round((v + HALF) / step)), 0), size - 1)
        def hold(pt, reach):
            for n in range(cell(pt[0] - reach), cell(pt[0] + reach) + 1):
                for e in range(cell(pt[1] - reach), cell(pt[1] + reach) + 1):
                    far[n][e] = 0.0
        for n in range(size):
            for e in range(size):
                if self.in_town((-HALF + n * step, -HALF + e * step)):
                    far[n][e] = 0.0
        for poly, _ in self.water:
            for p in every(poly + poly[:1], step):
                if self.in_map(p):
                    hold(p, 20.0)
        marks = {b["osm"] for b in ERA["landmarks"]["buildings"]}
        for key, el in self.osm.by_id.items():
            tags = el.get("tags", {})
            if el["type"] == "way" and tags.get("railway") in ("rail", "narrow_gauge"):
                for p in every(Osm.line(el), step):
                    if self.in_map(p):
                        hold(p, 10.0)
            elif key in marks:
                for ring in Osm.rings(el):
                    hold(centroid(ring), 60.0)
        for at in [f["at"] for f in ERA["farms"]] + [b["at"] for b in ERA["placed"]["buildings"]]:
            hold(project(*at), 50.0)
        hold(project(*ERA["castleGyllencreutz"]["at"]), 120.0)
        # How far every place is from what is held, over and back again.
        for order in (range(size), range(size - 1, -1, -1)):
            back = -1 if order.step == 1 else 1
            for n in order:
                for e in order:
                    for dn, de, d in ((back, 0, 20.0), (0, back, 20.0), (back, back, 28.3), (back, -back, 28.3)):
                        if 0 <= n + dn < size and 0 <= e + de < size and far[n + dn][e + de] + d < far[n][e]:
                            far[n][e] = far[n + dn][e + de] + d
        bend = ERA["outerTown"]["bend"]
        wide, small, long, short = bend["wideMeters"], bend["smallMeters"], bend["wideLength"] / math.tau, bend["smallLength"] / math.tau
        def shift(pt):
            x, y = min(max((pt[0] + HALF) / step, 0.0), size - 1.001), min(max((pt[1] + HALF) / step, 0.0), size - 1.001)
            i, j = int(x), int(y)
            u, v = x - i, y - j
            d = (far[i][j] * (1 - v) + far[i][j + 1] * v) * (1 - u) + (far[i + 1][j] * (1 - v) + far[i + 1][j + 1] * v) * u
            w = smooth(d / 100.0)
            n, e = pt
            return (w * (wide * math.sin(e / long + 0.7 * math.sin(n / long / 1.7)) + small * math.sin(e / short + n / short / 2.3 + 1.1)),
                    w * (wide * math.sin(n / long + 0.7 * math.sin(e / long / 1.9) + 2.0) + small * math.sin(n / short - e / short / 2.1 + 0.4)))
        self.shift = shift
        def geo(pt):
            return {"lat": LAT0 + pt[0] / M_LAT, "lon": LON0 + pt[1] / M_LON}
        for key, el in self.osm.by_id.items():
            tags = el.get("tags", {})
            if tags.get("highway") and el.get("geometry"):
                if not tags.get("bridge"):
                    pts = Osm.line(el)
                    moved = [(p[0] + d[0], p[1] + d[1]) for p in every(pts, 12.0) for d in (shift(p),)]
                    if any(math.hypot(a[0] - b[0], a[1] - b[1]) > 0.01 for a, b in zip(moved, every(pts, 12.0))):
                        el["geometry"] = [geo(p) for p in moved]
            elif "building" in tags and key not in marks:
                rings = Osm.rings(el)
                if not rings:
                    continue
                c = centroid(max(rings, key=lambda r: abs(area2(r))))
                dn, de = shift(c)
                if math.hypot(dn, de) < 0.01:
                    continue
                # The house as a whole: moved, and turned as the field turns there.
                up, down, east, west = shift((c[0] + 8, c[1])), shift((c[0] - 8, c[1])), shift((c[0], c[1] + 8)), shift((c[0], c[1] - 8))
                turn = ((up[1] - down[1]) - (east[0] - west[0])) / 32.0
                cos, sin = math.cos(turn), math.sin(turn)
                def move(points):
                    out = []
                    for q in points:
                        n, e = project(q["lat"], q["lon"])
                        n, e = n - c[0], e - c[1]
                        out.append(geo((c[0] + dn + n * cos - e * sin, c[1] + de + n * sin + e * cos)))
                    return out
                if el.get("geometry"):
                    el["geometry"] = move(el["geometry"])
                for member in el.get("members", []):
                    if member.get("geometry"):
                        member["geometry"] = move(member["geometry"])

    def build_ground(self):
        canvas = self.canvas = Canvas(C_FIELD)
        osm = self.osm
        self.paint_fields()

        for el in osm.elements:
            tags = el.get("tags", {})
            colour = C_FOREST if tags.get("landuse") == "forest" or tags.get("natural") == "wood" else C_MEADOW if tags.get("landuse") == "meadow" else None
            if colour:
                for ring in Osm.rings(el):
                    canvas.fill(ring, colour)
        canvas.fill(self.boundary, C_TOWN)

        self.green = []       # parks and graveyards in town: nothing is built there
        for el in osm.elements:
            tags = el.get("tags", {})
            graves = tags.get("landuse") == "cemetery" or tags.get("amenity") == "grave_yard"
            if not graves and tags.get("leisure") not in ("park", "garden"):
                continue
            for ring in Osm.rings(el):
                if inside(centroid(ring), self.park_boundary):
                    canvas.fill(ring, C_CEMETERY if graves else C_PARK)
                    ns, es = [p[0] for p in ring], [p[1] for p in ring]
                    self.green.append((ring, min(ns), max(ns), min(es), max(es)))

        bridges = [(b, project(*b["at"])) for b in ERA["bridges"]]
        country = set(ERA["countryRoads"]["names"])
        town_kinds = {"primary", "secondary", "tertiary", "residential", "unclassified", "living_street", "pedestrian",
                      "primary_link", "secondary_link", "tertiary_link"}
        widths = {"primary": 10.0, "secondary": 10.0, "tertiary": 9.0}
        streets, roads, squares = [], [], []
        self.bridge_ways = {b["name"]: [] for b, _ in bridges}
        for el in osm.elements:
            tags = el.get("tags", {})
            kind = tags.get("highway")
            if el["type"] != "way" or not kind:
                continue
            if tags.get("tunnel") or tags.get("layer", "0").startswith("-"):
                continue
            pts = Osm.line(el)
            if len(pts) < 2 or not any(self.in_map(p) for p in pts):
                continue
            mid = pts[len(pts) // 2]
            if tags.get("bridge"):
                c = centroid(pts)
                near = [b for b, at in bridges if math.hypot(c[0] - at[0], c[1] - at[1]) < 40.0]
                if not near:
                    continue        # a bridge that was not there yet: the street ends at the water
                self.bridge_ways[near[0]["name"]].append(pts)
            if kind not in town_kinds:
                continue
            if tags.get("area") == "yes" and pts[0] == pts[-1]:
                if self.in_town(mid):
                    squares.append(pts)
                continue
            if self.in_town(mid) or self.in_town(pts[0]) or self.in_town(pts[-1]):
                streets.append((pts, widths.get(kind, 7.5)))
            elif tags.get("name") in country or self.in_outer(mid):
                roads.append((pts, 6.0))
        for pts in squares:
            canvas.fill(pts, C_SQUARE)
        for pts, width in roads:
            canvas.road(pts, width, C_ROAD)
            self.add_segments(pts)
        for pts, width in streets:
            canvas.road(pts, width, C_STREET)
            self.add_segments(pts)
        # Kept, to be drawn again over the yards of the outer town's houses.
        self.ways = [(pts, width, C_ROAD) for pts, width in roads] + [(pts, width, C_STREET) for pts, width in streets]
        self.count("streets", len(streets))
        self.count("country roads", len(roads))

        # Where roads meet, wheels cut the corners.
        arms = {}
        for pts, width, colour in self.ways:
            for i, p in enumerate(pts):
                key = (round(p[0] * 2), round(p[1] * 2))
                at, count, wide, kind = arms.get(key, (p, 0, 99.0, C_ROAD))
                arms[key] = (at, count + (1 if i in (0, len(pts) - 1) else 2), min(wide, width), C_STREET if colour == C_STREET else kind)
        self.corners = [(at, wide * 0.85, colour) for at, count, wide, colour in arms.values() if count >= 3]
        self.paint_corners()

        for el in osm.elements:
            tags = el.get("tags", {})
            if el["type"] == "way" and tags.get("railway") in ("rail", "narrow_gauge") and not tags.get("service") and not tags.get("tunnel"):
                canvas.line(Osm.line(el), 3.5, C_RAIL)
                self.ways.append((Osm.line(el), 3.5, C_RAIL))

    def paint_fields(self):
        """
        The plain as the land reforms left it: villages' land in blocks, each block in strips that run its own way, with an open
        ditch full of grass between them. At the end of October some is stubble, some ploughed, some green with rye, the rest ley.
        Here and there an islet of rock that no plough goes over, with a few trees (self.islets).
        """
        dice, every = random.Random(1757), 420.0            # the year of the first of the reforms
        def cut(poly, at, way):
            """What of a polygon lies ahead of a line."""
            out = []
            for a, b in zip(poly, poly[1:] + poly[:1]):
                da, db = ((p[0] - at[0]) * way[0] + (p[1] - at[1]) * way[1] for p in (a, b))
                if da >= 0:
                    out.append(a)
                if (da >= 0) != (db >= 0):
                    t = da / (da - db)
                    out.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))
            return out
        count = int(HALF // every) + 2
        sites = {(i, j): ((i + dice.uniform(-0.36, 0.36)) * every, (j + dice.uniform(-0.36, 0.36)) * every) for i in range(-count, count + 1) for j in range(-count, count + 1)}
        self.islets, ditches = [], []
        for (i, j), site in sites.items():
            block = [(site[0] + n, site[1] + e) for n, e in ((-900, -900), (900, -900), (900, 900), (-900, 900))]
            for di in range(-2, 3):
                for dj in range(-2, 3):
                    other = sites.get((i + di, j + dj))
                    if other and other != site and block:
                        block = cut(block, ((site[0] + other[0]) / 2, (site[1] + other[1]) / 2), (site[0] - other[0], site[1] - other[1]))
            if len(block) < 3:
                continue
            a = dice.uniform(0.0, math.pi)
            across = (-math.sin(a), math.cos(a))
            reach = [(p[0] - site[0]) * across[0] + (p[1] - site[1]) * across[1] for p in block]
            at, end, before = min(reach), max(reach), None
            while at < end:
                wide = dice.uniform(38.0, 95.0)
                if end - at - wide < 25.0:
                    wide = end - at
                near, far = ((site[0] + across[0] * d, site[1] + across[1] * d) for d in (at, at + wide))
                strip = cut(block, near, across)
                strip = cut(strip, far, (-across[0], -across[1])) if strip else strip
                at += wide
                if len(strip) < 3:
                    continue
                colour = dice.choice([c for c in (C_FIELD, C_FIELD, C_STUBBLE, C_STUBBLE, C_RYE, C_PLOUGHED) if c != before])
                before = colour
                self.canvas.fill(strip, colour)
                ditches.append(strip)
            if dice.random() < 0.6:
                n, e, r = site[0] + dice.uniform(-120, 120), site[1] + dice.uniform(-120, 120), dice.uniform(8.0, 19.0)
                ring = [(n + r * k * math.cos(t * math.pi / 7), e + r * k * 0.75 * math.sin(t * math.pi / 7)) for t in range(14) for k in (dice.uniform(0.75, 1.25),)]
                if self.in_map((n, e), 40) and not inside((n, e), self.boundary) and not self.in_outer((n, e)):
                    self.islets.append(ring)
        for strip in ditches:
            self.canvas.line(strip + strip[:1], 2.6, C_MEADOW)
        # Among the houses of the outer town nobody ploughs: there it is grass, to a wavering line outside them.
        reach = [1330.0 + 45.0 * math.sin(k * 0.55) + 35.0 * math.sin(k * 1.31 + 1.0) for k in range(80)]
        self.canvas.fill([(self.centre[0] + r * math.cos(k * math.pi / 40), self.centre[1] + r * math.sin(k * math.pi / 40)) for k, r in enumerate(reach)], C_FIELD)
        for ring in self.islets:
            self.canvas.fill(ring, C_FOREST)
        self.count("strips of field", sum(any(self.in_map(p) for p in strip) for strip in ditches))
        self.count("islets in the fields", len(self.islets))

    def build_beyond(self):
        """
        The plain goes on to wooded ridges some ten kilometres off: only to be seen, or the world would end in a dark band. The sky
        is dark to about half a degree above the level, so they stand higher than those round Uppsala do.
        """
        mesh, dice = Mesh("beyond", collide=False), random.Random(1643)
        def swell(n, e, long):
            return (math.sin(n / long + 1.1) + math.sin(e / (long * 0.83) + 0.4) + math.sin((n + e) / (long * 0.61) + 2.2)) / 3.0
        steps, side = (0.985, 1.004, 1.05, 1.12, 1.22, 1.36, 1.55, 1.8, 2.05, 2.3, 2.55, 2.8, 3.05, 3.3), 56
        around = []
        for (n0, e0), (n1, e1) in zip(((-1, -1), (1, -1), (1, 1), (-1, 1)), ((1, -1), (1, 1), (-1, 1), (-1, -1))):
            around += [(n0 + (n1 - n0) * k / side, e0 + (e1 - e0) * k / side) for k in range(side)]
        rings, wooded = [], []
        for number, step in enumerate(steps):
            ring, woods = [], []
            for n, e in around:
                # Round further out, so that the corners do not show against the sky.
                away = math.hypot(n, e)
                pull = 1.0 + (1.25 / away - 1.0) * smooth((step - 1.0) / 1.5)
                p = (n * step * pull * HALF, e * step * pull * HALF)
                edge = self.terrain.at(min(max(p[0], -HALF), HALF), min(max(p[1], -HALF), HALF))
                far = smooth((step - 1.0) / 2.2)
                z = edge * (1 - far) + (18.0 + 14.0 * swell(p[0], p[1], 1900.0) + 82.0 * smooth((step - 1.7) / 1.5) * (0.95 + 0.35 * swell(p[0], p[1], 1150.0)) + 26.0 * swell(p[0], p[1], 310.0) * smooth((step - 1.5) / 1.0)) * far - (2.5 if number == 0 else 0.6 if number == 1 else 0.0)
                ring.append((p[0], p[1], z))
                woods.append(number > 2 and (swell(p[0] + 700.0, p[1], 640.0) > 0.42 - 0.2 * (step - 1.0) or number >= len(steps) - 3))
            rings.append(ring)
            wooded.append(woods)
        many = len(around)
        for k in range(len(steps) - 1):
            for i in range(many):
                j = (i + 1) % many
                a, b, c, d = rings[k][i], rings[k][j], rings[k + 1][j], rings[k + 1][i]
                wood = wooded[k + 1][i]
                colour = tuple(int(c * dice.uniform(0.92, 1.05)) for c in ((112, 106, 74) if wood else dice.choice(C_FIELDS)))
                if wood:
                    # A wood stands up out of the plain, its tops uneven.
                    low = (a, b)
                    a, b, c, d = ((p[0], p[1], p[2] + 11.0 + 5.0 * swell(p[0] * 9.0, p[1] * 7.0, 500.0)) for p in (a, b, c, d))
                    inward = (-(a[0] + b[0]) / 2, -(a[1] + b[1]) / 2, 0.0)
                    mesh.tri(low[0], low[1], b, inward, colour)
                    mesh.tri(low[0], b, a, inward, colour)
                mesh.tri(a, b, c, (0, 0, 1), colour)
                mesh.tri(a, c, d, (0, 0, 1), colour)
        self.extra_meshes.append(mesh)

    def paint_corners(self):
        for at, r, colour in self.corners:
            self.canvas.fill([(at[0] + r * math.cos(t * math.pi / 6), at[1] + r * math.sin(t * math.pi / 6)) for t in range(12)], colour)

    def paint_water(self):
        for poly, _ in self.water:
            self.canvas.fill(poly, C_WATER)

    def build_bridges(self):
        mesh = Mesh("bridges")
        for bridge in ERA["bridges"]:
            ways = self.bridge_ways.get(bridge["name"]) or []
            if not ways:
                print(f"  no bridge found in the map data for {bridge['name']}")
                continue
            pts = max(ways, key=lambda w: math.hypot(w[-1][0] - w[0][0], w[-1][1] - w[0][1]))
            a, b = pts[0], pts[-1]
            d = math.hypot(b[0] - a[0], b[1] - a[1])
            ax = ((b[0] - a[0]) / d, (b[1] - a[1]) / d)
            a = (a[0] - ax[0] * 5.0, a[1] - ax[1] * 5.0)
            b = (b[0] + ax[0] * 5.0, b[1] + ax[1] * 5.0)
            za, zb = self.terrain.at(*a) + 0.12, self.terrain.at(*b) + 0.12
            half = bridge["width"] / 2.0
            side = (-ax[1], ax[0])
            def ring(at, z, q0, q1):
                return [(at[0] + side[0] * q0, at[1] + side[1] * q0, z), (at[0] + side[0] * q1, at[1] + side[1] * q1, z)]
            def span(q0, q1, low, high, colour):
                a0, a1 = ring(a, za + low, q0, q1)
                b0, b1 = ring(b, zb + low, q0, q1)
                c0, c1 = ring(a, za + high, q0, q1)
                d0, d1 = ring(b, zb + high, q0, q1)
                mesh.solid([a0, a1, b1, b0], [c0, c1, d1, d0], colour, with_bottom=True)
            span(-half, half, -0.9, 0.0, C_BRIDGE)
            span(-half - 0.3, -half, -0.9, 0.9, C_BRIDGE)
            span(half, half + 0.3, -0.9, 0.9, C_BRIDGE)
            mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
            self.canvas.line([a, b], bridge["width"], C_STREET)
            self.labels.append({"location": self.ue(mid[0], mid[1], (za + zb) / 2 + 3.5), "title": bridge["name"], "subtitle": "Bridge", "range": 8000})
            self.preview.append(([(a[0] + side[0] * half, a[1] + side[1] * half), (b[0] + side[0] * half, b[1] + side[1] * half),
                                  (b[0] - side[0] * half, b[1] - side[1] * half), (a[0] - side[0] * half, a[1] - side[1] * half)], (200, 196, 186)))
            self.count("bridges")
        self.extra_meshes.append(mesh)

    # ---- buildings

    def register(self, poly):
        ns, es = [p[0] for p in poly], [p[1] for p in poly]
        index = len(self.footprints)
        self.footprints.append((poly, min(ns), max(ns), min(es), max(es)))
        for n in range(int(min(ns) // 50), int(max(ns) // 50) + 1):
            for e in range(int(min(es) // 50), int(max(es) // 50) + 1):
                self.footgrid.setdefault((n, e), []).append(index)
        return index

    def built_on(self, pt, skip=-1):
        for index in self.footgrid.get((int(pt[0] // 50), int(pt[1] // 50)), ()):
            poly, n0, n1, e0, e1 = self.footprints[index]
            if index != skip and n0 <= pt[0] <= n1 and e0 <= pt[1] <= e1 and inside(pt, poly):
                return True
        return False

    def label(self, pt, z, title, subtitle, reach):
        self.labels.append({"location": self.ue(pt[0], pt[1], z), "title": title, "subtitle": subtitle, "range": int(reach * 100)})

    def off_the_road(self, poly, clear=4.0):
        """The outline moved so that all of it is `clear` metres from the middle of every road, or None where it cannot."""
        for _ in range(6):
            worst = None
            for p in every(poly + poly[:1], 3.0):
                road = self.nearest_road(p, clear + 4.0)
                if road and road[0] < clear and (worst is None or road[0] < worst[0]):
                    worst = (road[0], road[1])
            if not worst:
                return poly
            c = centroid(poly)
            away = (c[0] - worst[1][0], c[1] - worst[1][1])
            d = math.hypot(*away)
            if d < 0.5:
                return None
            by = clear - worst[0] + 0.5
            poly = [(p[0] + away[0] / d * by, p[1] + away[1] / d * by) for p in poly]
        return None

    def small_houses(self, candidates):
        """Small houses along the streets round the castle, wherever the map of today has bare ground: whoever steps out
        of the gate is to stand in a town (castleGyllencreutz.quarterMeters in uppsala_1880.json)."""
        at, reach = self.hub["at"], ERA["castleGyllencreutz"]["quarterMeters"]
        n0, n1, e0, e1 = self.castle_ground
        rails = [p for pts, _, colour in self.ways if colour == C_RAIL for p in every(pts, 5.0) if math.dist(p, at) < reach + 60.0]
        # Nor in front of the gate.
        front = [(n0 - 30.0, at[1] - 9.0), (n0, at[1] - 9.0), (n0, at[1] + 9.0), (n0 - 30.0, at[1] + 9.0)]
        taken = [poly for _, poly, c, _, _ in candidates if math.dist(c, at) < reach + 150.0] + [front]
        taken = [(poly, every(poly + poly[:1], 2.0)) for poly in taken]
        inner = [(n0 + 9.0, e0 + 3.0), (n1 - 3.0, e0 + 3.0), (n1 - 3.0, e1 - 3.0), (n0 + 9.0, e1 - 3.0)]
        out = []
        for pts, width, colour in self.ways:
            if colour == C_RAIL:
                continue
            for a, b in zip(pts, pts[1:]):
                long = math.dist(a, b)
                if long < 14.0:
                    continue
                along = ((b[0] - a[0]) / long, (b[1] - a[1]) / long)
                for side in (1.0, -1.0):
                    out_of = (-along[1] * side, along[0] * side)
                    done = 5.0
                    while done < long - 12.0:
                        seed = stable(("small house", round(a[0] + along[0] * done), round(a[1] + along[1] * done), side))
                        half, deep = 5.5 + seed % 5 * 0.8, 3.8 + (seed >> 4) % 3 * 0.5
                        off = width / 2.0 + 1.8 + deep
                        c = (a[0] + along[0] * (done + half) + out_of[0] * off, a[1] + along[1] * (done + half) + out_of[1] * off)
                        rect = Rect(c, along, half, deep)
                        poly = rect.corners()
                        edge = every(poly + poly[:1], 2.0)
                        wide = Rect(c, along, half + 0.4, deep + 0.4).corners()
                        free = (math.dist(c, at) < reach and self.in_town(c) and not any(inside(p, inner) for p in edge)
                                and not any(inside(p, ring) for ring, *_ in self.green for p in poly)
                                and not any(math.dist(p, q) < 14.0 for p in poly for q in rails)
                                and all((self.nearest_road(p, 8.0) or (9.0,))[0] > 4.0 for p in edge)
                                and not any(any(inside(p, wide) for p in other_edge) or any(inside(p, other) for p in edge) for other, other_edge in taken))
                        if not free:
                            done += 4.0
                            continue
                        taken.append((poly, edge))
                        out.append((f"small/{round(c[0])}/{round(c[1])}", poly, c, abs(area2(poly)) / 2.0, None))
                        done += 2.0 * half + (0.8 if seed >> 9 & 1 else 5.0)       # now and then a way in to the yard
        self.count("small houses round the castle", len(out))
        return out

    def apart(self, candidates):
        """Houses of the outer town that the bending pushed into a neighbour are moved clear of it, or left out."""
        grid, out = {}, []
        def cells(poly):
            for n in range(int(min(p[0] for p in poly) // 50), int(max(p[0] for p in poly) // 50) + 1):
                for e in range(int(min(p[1] for p in poly) // 50), int(max(p[1] for p in poly) // 50) + 1):
                    yield n, e
        def shrunk(poly):       # houses may stand wall to wall
            c = centroid(poly)
            return [(c[0] + (p[0] - c[0]) * 0.94, c[1] + (p[1] - c[1]) * 0.94) for p in poly]
        def hit(poly):
            small = every(shrunk(poly + poly[:1]), 2.0)
            for key in set(cells(poly)):
                for other, other_small in grid.get(key, ()):
                    if any(inside(p, other) for p in small) or any(inside(p, poly) for p in other_small):
                        return other
            return None
        # What does not move comes first, then the largest houses.
        for key, poly, c, size, mark in sorted(candidates, key=lambda h: (not (h[4] or self.in_town(h[2])), -h[3])):
            if not mark and not self.in_town(c):
                other = hit(poly)
                for _ in range(8):
                    if not other:
                        break
                    o = centroid(other)
                    away = (c[0] - o[0], c[1] - o[1])
                    d = math.hypot(*away) or 1.0
                    poly = self.off_the_road([(p[0] + away[0] / d * 1.5, p[1] + away[1] / d * 1.5) for p in poly])
                    if not poly:
                        break
                    c = centroid(poly)
                    other = hit(poly)
                if not poly or other or self.in_town(c):
                    self.count("houses left out of a neighbour")
                    continue
            entry = (poly, every(shrunk(poly + poly[:1]), 2.0))
            for cell in set(cells(poly)):
                grid.setdefault(cell, []).append(entry)
            out.append((key, poly, c, size, mark))
        return out

    def door_side(self, rect, index, reach=45.0):
        """Which wall the door goes in: the one that faces the nearest street and has nothing built in front of it.
        Returns (side, floor height, height of the ground outside) or None."""
        sample = [rect.at(p * rect.L, q * rect.W) for p in (-1, 0, 1) for q in (-1, 0, 1)]
        low, high = self.terrain.over(sample)
        floor = high + 0.08
        best = None
        for side, (tangent_half, depth, normal, along) in enumerate((
                (rect.L, rect.W, rect.b, rect.a), (rect.L, rect.W, (-rect.b[0], -rect.b[1]), rect.a),
                (rect.W, rect.L, rect.a, rect.b), (rect.W, rect.L, (-rect.a[0], -rect.a[1]), rect.b))):
            if tangent_half < DOOR_W / 2 + WALL_T + 0.4:
                continue
            door = (rect.c[0] + normal[0] * depth, rect.c[1] + normal[1] * depth)
            front = (door[0] + normal[0] * 1.5, door[1] + normal[1] * 1.5)
            further = (door[0] + normal[0] * 3.5, door[1] + normal[1] * 3.5)
            if not self.in_map(front, 20) or self.built_on(front, index) or self.built_on(further, index):
                continue
            ground = self.terrain.at(*front)
            if floor - ground > 0.85:
                continue
            road = self.nearest_road(door, reach)
            if not road:
                continue
            if best is None or road[0] < best[0]:
                best = (road[0], side, floor, ground)
        return best[1:] if best else None

    def shell(self, mesh, rect, height, door, wall_colour, roof_colour, title=None, locked=False, trade=None, chimney=True):
        """A house that can be walked into: walls with a doorway, a floor, a ceiling, a roof, a door and a light."""
        side, floor, ground = door
        L, W, t = rect.L, rect.W, WALL_T
        top, base = floor + height, floor - 2.2
        half_door = DOOR_W / 2
        # side 0: +b wall, 1: -b wall (along a); 2: +a wall, 3: -a wall (along b)
        def wall(which, r0, r1, z0, z1):
            if which == 0:
                mesh.box(rect, r0, r1, W - t, W, z0, z1, wall_colour, with_bottom=True)
            elif which == 1:
                mesh.box(rect, r0, r1, -W, -W + t, z0, z1, wall_colour, with_bottom=True)
            elif which == 2:
                mesh.box(rect, L - t, L, r0, r1, z0, z1, wall_colour, with_bottom=True)
            else:
                mesh.box(rect, -L, -L + t, r0, r1, z0, z1, wall_colour, with_bottom=True)
        for which in range(4):
            lo, hi = (-L, L) if which < 2 else (-W + t, W - t)
            if which != side:
                wall(which, lo, hi, base, top)
                continue
            wall(which, lo, -half_door, base, top)
            wall(which, half_door, hi, base, top)
            wall(which, -half_door, half_door, floor + DOOR_H, top)
            wall(which, -half_door, half_door, base, floor)
        mesh.box(rect, -L + t, L - t, -W + t, W - t, base, floor, C_FLOOR)
        mesh.box(rect, -L + t, L - t, -W + t, W - t, floor + ROOM_H, floor + ROOM_H + 0.2, C_INSIDE, with_bottom=True)
        rise = min(4.0, rect.W * 0.7)
        mesh.gable(rect, top, rise, roof_colour, wall_colour)
        if chimney:
            self.chimney(mesh, rect.at(L * (0.45 if stable(rect.c) % 2 else -0.45), 0.0), top + rise, rect.c)

        normal = (rect.b, (-rect.b[0], -rect.b[1]), rect.a, (-rect.a[0], -rect.a[1]))[side]
        along = rect.a if side < 2 else rect.b
        depth = W if side < 2 else L
        middle = (rect.c[0] + normal[0] * (depth - t / 2), rect.c[1] + normal[1] * (depth - t / 2))
        self.walls.append((rect, floor, top, True))
        self.fronts.append((middle, normal, floor, title or "", trade))
        self.hang_door(middle, along, normal, floor, title, locked)
        if floor - ground > 0.3:        # a step up to the door
            out = (rect.c[0] + normal[0] * (depth + 0.5), rect.c[1] + normal[1] * (depth + 0.5))
            step = Rect(out, along, 0.9, 0.5)
            mesh.box(step, -step.L, step.L, -step.W, step.W, base, floor - (floor - ground) / 2, C_BRIDGE)
        return middle, floor

    def hang_door(self, middle, along, normal, floor, title, locked):
        """A door in the middle of a doorway, opening inwards."""
        hinge = (middle[0] - along[0] * DOOR_W / 2, middle[1] - along[1] * DOOR_W / 2)
        turned = (-along[1], along[0])          # the door's direction after a quarter turn of positive yaw
        swing = 1 if turned[0] * -normal[0] + turned[1] * -normal[1] > 0 else -1
        self.doors.append({"location": self.ue(hinge[0], hinge[1], floor), "yaw": round(self.bearing(along), 2), "swing": swing,
                           "locked": bool(locked), "name": title or ""})
        self.count("doors")
        if locked:
            self.count("locked doors")

    def block(self, mesh, rect, height, wall_colour, roof_colour, roof=True, chimney=True):
        low, high = self.terrain.over(rect.corners())
        top = (low + high) / 2 + height
        mesh.box(rect, -rect.L, rect.L, -rect.W, rect.W, low - 1.0, top, wall_colour, roof_colour)
        rise = min(4.5, rect.W * 0.7) if roof else 0.0
        self.walls.append((rect, (low + high) / 2, top, False))
        if roof:
            mesh.gable(rect, top, rise, roof_colour, wall_colour)
        if chimney:
            # One on a house, one towards each end of a long one.
            for p in ((-0.5, 0.5) if rect.L > 14.0 else (0.45 if stable(rect.c) % 2 else -0.45,)):
                self.chimney(mesh, rect.at(rect.L * p, 0.0), top + rise, (rect.c, p))
        return top

    def build_buildings(self):
        skip_kinds = {"roof", "garage", "garages", "carport", "kiosk", "parking", "service", "container", "greenhouse",
                      "bicycle_parking", "construction", "no", "ruins", "bunker", "transformer_tower", "static_caravan"}
        landmarks = {b["osm"]: b for b in ERA["landmarks"]["buildings"]}
        candidates = []
        for key, el in self.osm.by_id.items():
            tags = el.get("tags", {})
            if "building" not in tags:
                continue
            rings = Osm.rings(el)
            if not rings:
                continue
            poly = clean(max(rings, key=lambda r: abs(area2(r))))
            if len(poly) < 3:
                continue
            c = centroid(poly)
            if not self.in_map(c, 15):
                continue
            mark = landmarks.get(key)
            if not mark:
                if tags["building"] in skip_kinds or tags.get("location") == "underground":
                    continue
                if not self.in_town(c):
                    # The outer town: houses of a house's size, fewer and fewer towards the fields.
                    if not 30.0 <= abs(area2(poly)) / 2.0 <= ERA["outerTown"]["largestHouse"] or not self.in_outer(c, key):
                        continue
                if not self.in_town(c):
                    poly = self.off_the_road(poly)
                    if not poly:
                        self.count("houses left out of the road")
                        continue
                    c = centroid(poly)
                n0, n1, e0, e1 = self.castle_ground
                box = [(n0, e0), (n1, e0), (n1, e1), (n0, e1)]
                if any(n0 <= p[0] <= n1 and e0 <= p[1] <= e1 for p in every(poly + poly[:1], 3.0)) or any(inside(p, poly) for p in box):
                    self.count("houses left out of the castle's grounds")
                    continue
                if any(n0 <= c[0] <= n1 and e0 <= c[1] <= e1 and inside(c, ring) for ring, n0, n1, e0, e1 in self.green):
                    self.count("houses left out of parks")
                    continue
            candidates.append((key, poly, c, abs(area2(poly)) / 2.0, mark))
        candidates = self.apart(candidates)
        candidates += self.small_houses(candidates)
        missing = set(landmarks) - {c[0] for c in candidates}
        for key in sorted(missing):
            print(f"  landmark not in the map data: {key} {landmarks[key]['title']}")

        houses = []
        for key, poly, c, size, mark in candidates:
            index = self.register(poly)
            houses.append((key, poly, c, size, mark, index))
            if not mark and not self.in_town(c):
                # A yard of trodden earth round each house of the outer town.
                rect = bounding_rect(poly)
                if rect:
                    self.canvas.fill(rect.corners(6.0), C_TOWN)
                self.count("houses of the outer town")
        for pts, width, colour in self.ways:
            self.canvas.road(pts, width, colour)
        self.paint_corners()

        # Houses that could be walked into: plain rectangles of a house's size with a free wall towards a street.
        open_houses = {}
        for key, poly, c, size, mark, index in houses:
            if mark or not 40.0 <= size <= 650.0:
                continue
            rect = bounding_rect(poly)
            if not rect or rect.area > size * 1.3 or rect.W < 2.6:
                continue
            door = self.door_side(rect, index)
            if door:
                open_houses[key] = (rect, door)

        # The trades take the nearest such house each that is large enough for them.
        trades = {}
        for trade in ERA["establishments"]["list"]:
            at = project(*trade["near"])
            free = [(math.hypot(r.c[0] - at[0], r.c[1] - at[1]), k) for k, (r, _) in open_houses.items()
                    if k not in trades and r.area >= self.kinds[trade["kind"]].get("least", 60.0)]
            if not free or min(free)[0] > 400.0:
                print(f"  no house found for {trade['title']}")
                continue
            trades[min(free)[1]] = trade
        self.count("trades and public houses", len(trades))

        for key, poly, c, size, mark, index in houses:
            mesh = self.tile(c)
            seed = stable(key)
            far = math.hypot(c[0] - self.centre[0], c[1] - self.centre[1])
            if size < 50:
                storeys = 1
            elif far < 500:
                storeys = 3 if seed % 100 < 30 else 2 if seed % 100 < 85 else 1
            else:
                storeys = 2 if seed % 100 < 40 else 1
            height = storeys * 3.0 + 0.5
            if mark:
                self.landmark(mesh, poly, c, mark, index, key)
                self.preview.append((poly, (176, 40, 40)))
                self.count("landmarks")
                continue
            trade = trades.get(key)
            old = self.in_town(c)
            chosen = key in open_houses and (trade or old or (seed >> 8) % 100 < 7)
            if chosen:
                rect, door = open_houses[key]
                locked = trade.get("locked", False) if trade else (seed >> 16) % 100 < 35
                middle, floor = self.shell(mesh, rect, height, door, C_WALL_SHOP if trade else C_WALL_ENTER, C_ROOF,
                                           trade["title"] if trade else "", locked, trade)
                normal = self.fronts[-1][1]
                if trade:
                    self.label(middle, floor + 3.4, trade["title"], trade["subtitle"], 70)
                    self.places.house(rect, door, middle, normal, trade["kind"], trade["title"], trade["subtitle"], key, key, locked)
                else:
                    self.places.house(rect, door, middle, normal, self.places.home_kind(c, rect.area, key), "", "", key, key, locked, given=False)
                self.preview.append((rect.corners(), (214, 140, 40) if trade else (150, 96, 44)))
                self.count("houses that can be entered")
                continue
            rect = bounding_rect(poly)
            if rect and rect.area <= size * 1.25 and size < 900:
                self.block(mesh, rect, height, C_WALL if size >= 50 and (old or seed % 5 == 0) else C_WALL_WOOD, C_ROOF, chimney=size >= 50)     # the small ones are sheds
                self.preview.append((rect.corners(), (70, 66, 62)))
            else:
                low, high = self.terrain.over(poly)
                mesh.extrude(poly, low - 1.0, high + height, C_WALL, C_ROOF)
                self.outlines.append((poly, high, high + height))
                if inside(c, poly):
                    self.chimney(mesh, c, high + height, key)
                self.preview.append((poly, (70, 66, 62)))
            self.count("houses")

    def landmark(self, mesh, poly, c, mark, index, key):
        low, high = self.terrain.over(poly)
        top = high + mark["height"]
        if self.places.landmark(mesh, poly, index, mark, top, key, C_WALL_LANDMARK, C_ROOF_LANDMARK):
            self.count("landmarks that can be entered")
        else:
            mesh.extrude(poly, low - 1.0, top, C_WALL_LANDMARK, C_ROOF_LANDMARK)
        rect = bounding_rect(poly)
        style = mark.get("style")
        peak = top
        if style in ("cathedral", "church") and rect:
            # The west end has the tower(s); the long side runs east and west.
            west = -1.0 if (rect.a[1] > 0) else 1.0
            nave = Rect(rect.c, rect.a, rect.L * 0.96, rect.W * (0.45 if style == "cathedral" else 0.8))
            mesh.gable(nave, top, mark["height"] * 0.35, C_ROOF_LANDMARK, C_WALL_LANDMARK, 0.0)
            if style == "cathedral":
                for q in (-1, 1):
                    tower = Rect(rect.at(west * (rect.L - 6.5), q * (rect.W * 0.42)), rect.a, 6.0, 6.0)
                    mesh.box(tower, -6, 6, -6, 6, top - 1, top + 34, C_WALL_LANDMARK, C_ROOF_LANDMARK)
                    mesh.pyramid(tower, top + 34, 32, C_ROOF_LANDMARK)
                peak = top + 66
                self.flock(rect.c, peak - 6.0, mark["title"], 40)
            else:
                tower = Rect(rect.at(west * (rect.L - 3.5), 0), rect.a, 3.5, 3.5)
                mesh.box(tower, -3.5, 3.5, -3.5, 3.5, top - 1, top + 10, C_WALL_LANDMARK, C_ROOF_LANDMARK)
                mesh.pyramid(tower, top + 10, 9, C_ROOF_LANDMARK)
                peak = top + 19
                self.flock(rect.c, peak + 6.0, mark["title"])
        elif style == "cupola" and rect:
            drum = Rect(rect.c, rect.a, 4.5, 4.5)
            mesh.box(drum, -4.5, 4.5, -4.5, 4.5, top - 0.5, top + 5, C_WALL_LANDMARK, C_ROOF_LANDMARK)
            mesh.pyramid(drum, top + 5, 5, C_ROOF_LANDMARK)
            peak = top + 10
        self.label(c, peak + 4.0, mark["title"], mark["subtitle"], mark.get("range", 200))
        self.outlines.append((poly, high, top))
        self.peaks.append((c, peak, mark["title"]))
        if "Centralstation" in mark["title"]:
            self.stand_near(c, mark["title"])

    def build_placed(self):
        for item in ERA["placed"]["buildings"]:
            rect = rect_of(item["at"], item["size"], item["bearing"])
            if not self.in_map(rect.c, 30):
                print(f"  outside the map: {item.get('title') or item.get('attach')}")
                continue
            mesh = self.tile(rect.c)
            index = self.register(rect.corners())
            door = self.door_side(rect, index, 600.0) if item.get("enter") else None
            if door:
                middle, floor = self.shell(mesh, rect, item["height"], door, C_WALL_ENTER, C_ROOF, item.get("title", ""))
                top = floor + item["height"]
                self.places.house(rect, door, middle, self.fronts[-1][1], item["kind"], item["title"], item["subtitle"], "placed", item["title"], False)
            else:
                top = self.block(mesh, rect, item["height"], C_WALL_LANDMARK, C_ROOF_LANDMARK)
            if item.get("label"):
                self.label(rect.c, top + 7.0, item["title"], item["subtitle"], item.get("range", 200))
            self.preview.append((rect.corners(), (176, 40, 40)))
            self.count("placed buildings")

    def build_farms(self):
        for farm in ERA["farms"]:
            at = project(*farm["at"])
            if not self.in_map(at, 80) or self.in_town(at):
                print(f"  farm outside the countryside of the map: {farm['title']}")
                continue
            seed = stable(farm["title"])
            turn = math.radians(seed % 180)
            axis = (math.cos(turn), math.sin(turn))
            side = (-axis[1], axis[0])
            road = self.nearest_road(at, 600.0)
            if road:        # a track from the farm to the road
                dn, de = road[1][0] - at[0], road[1][1] - at[1]
                sway = (0.09 if seed % 2 else -0.09, 0.05 if seed % 3 else -0.05)       # to one side, and back and forth
                track = []
                for i in range(17):
                    t = i / 16.0
                    off = sway[0] * math.sin(math.pi * t) + sway[1] * math.sin(math.tau * t)
                    track.append((at[0] + dn * t - de * off, at[1] + de * t + dn * off))
                self.canvas.road(track, 3.5, C_ROAD)
                self.add_segments(track)
            mesh = self.tile(at)
            yard = [(at[0] + axis[0] * p + side[0] * q, at[1] + axis[1] * p + side[1] * q) for p, q in ((-30, -24), (30, -24), (30, 24), (-30, 24))]
            self.canvas.fill(yard, C_TOWN)
            house = Rect((at[0] + side[0] * 14, at[1] + side[1] * 14), axis, 8.0, 4.5)
            barn = Rect((at[0] - side[0] * 14, at[1] - side[1] * 14), axis, 13.0, 5.5)
            shed = Rect((at[0] + axis[0] * 22, at[1] + axis[1] * 22), side, 5.0, 3.0)
            for rect in (house, barn, shed):
                self.register(rect.corners())
            door = self.door_side(house, len(self.footprints) - 3)
            if door:
                locked = (seed >> 8) % 100 < 30
                middle, floor = self.shell(mesh, house, 4.0, door, C_WALL_ENTER, C_ROOF, farm["title"], locked)
                self.places.house(house, door, middle, self.fronts[-1][1], "farmhouse", farm["title"], "Farmhouse", "farm", farm["title"], locked)
                self.preview.append((house.corners(), (150, 96, 44)))
            else:
                self.block(mesh, house, 4.0, C_WALL_WOOD, C_ROOF)
                self.preview.append((house.corners(), (70, 66, 62)))
            door = self.door_side(barn, len(self.footprints) - 2)
            if door:
                middle, floor = self.shell(mesh, barn, 5.0, door, C_WALL_WOOD, C_ROOF, "", chimney=False)
                self.places.house(barn, door, middle, self.fronts[-1][1], "farm_barn", farm["title"] + ", ladugården", "Barn and cowshed", "farm", farm["title"] + " barn", False)
            else:
                self.block(mesh, barn, 5.0, C_WALL_WOOD, C_ROOF, chimney=False)
            self.block(mesh, shed, 3.0, C_WALL_WOOD, C_ROOF, chimney=False)
            self.preview.append((barn.corners(), (70, 66, 62)))
            self.preview.append((shed.corners(), (70, 66, 62)))
            self.label(at, self.terrain.at(*at) + 9.0, farm["title"], "Farm", 250)
            self.count("farms")

    def end_roads_at(self, box):
        """Takes away the parts of all streets and roads that are inside a box (n0, n1, e0, e1)."""
        n0, n1, e0, e1 = box
        def outside(points):
            """The pieces of a line that are outside the box."""
            pieces, piece = [], []
            for a, b in zip(points, points[1:]):
                lo, hi = 0.0, 1.0
                for p, d, low, high in ((a[0], b[0] - a[0], n0, n1), (a[1], b[1] - a[1], e0, e1)):
                    if abs(d) < 1e-9:
                        if not low < p < high:
                            hi = -1.0
                    else:
                        t = sorted(((low - p) / d, (high - p) / d))
                        lo, hi = max(lo, t[0]), min(hi, t[1])
                piece = piece or [a]
                if lo >= hi:
                    piece.append(b)
                    continue
                def at(t):
                    return a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t
                if lo > 0.0:
                    piece.append(at(lo))
                if len(piece) > 1:
                    pieces.append(piece)
                piece = [at(hi), b] if hi < 1.0 else []
            if len(piece) > 1:
                pieces.append(piece)
            return pieces
        self.ways = [(part, width, colour) for pts, width, colour in self.ways for part in ([pts] if colour == C_RAIL else outside(pts))]
        gone = {seg for segs in self.segments.values() for seg in segs if outside(list(seg)) != [list(seg)]}
        for segs in self.segments.values():
            segs -= gone
        for seg in gone:
            for part in outside(list(seg)):
                self.add_segments(part)
        self.corners = [c for c in self.corners if not (n0 < c[0][0] < n1 and e0 < c[0][1] < e1)]

    def build_castle(self):
        """The ground Castle Gyllencreutz stands on, its smoke and its birds, and the road out of its gate. The castle
        itself is the level L_Gyllencreutz, which CreateUppsalaGreybox.py puts here; castle_shape.py tells its shape."""
        site = ERA["castleGyllencreutz"]
        at = project(*site["at"])
        # On a point of the landscape's grid, so that the opening in the hill fits the castle's slab.
        at = (round(at[0] / GRID_M) * GRID_M, round(at[1] / GRID_M) * GRID_M)
        shape = load_castle_shape()
        if site["gateBearing"] % 360 != 180:
            raise RuntimeError("The castle's gate must face south (gateBearing 180): L_Gyllencreutz is put into the town unturned")
        turn = math.radians(site["gateBearing"] + 180.0)       # the castle's own gate faces south
        cos, sin = math.cos(turn), math.sin(turn)
        def world(x, y):
            return at[0] + x * cos - y * sin, at[1] + x * sin + y * cos
        south, west, north, east = shape.fence
        level = self.terrain.at(*world(south - 6.0, 0.0))

        # The ground: level inside the fence with the hill in the middle, easing into the land around.
        reach = max(-south, north, -west, east) + 60.0
        rows = self.terrain.rows
        for ni in range(max(0, int((at[0] - reach + HALF) / GRID_M)), min(GRID, int((at[0] + reach + HALF) / GRID_M) + 2)):
            n = -HALF + ni * GRID_M - at[0]
            row = rows[ni]
            for ei in range(max(0, int((at[1] - reach + HALF) / GRID_M)), min(GRID, int((at[1] + reach + HALF) / GRID_M) + 2)):
                e = -HALF + ei * GRID_M - at[1]
                x, y = n * cos + e * sin, -n * sin + e * cos
                out = math.hypot(max(south - 3.0 - x, 0.0, x - north - 3.0), max(west - 3.0 - y, 0.0, y - east - 3.0))
                if out >= 45.0:
                    continue
                target = level + (shape.ground(x, y) - shape.base if out <= 0.0 else 0.0)
                t = out / 45.0
                weight = 1.0 - t * t * (3.0 - 2.0 * t)
                row[ei] = row[ei] * (1.0 - weight) + target * weight

        # Smoke from the castle's chimneys and birds round its roofs.
        stacks, roof = {}, level
        for block in shape.blocks:
            px, py, pz = block.point(0.0, 0.0, 0.5)
            roof = max(roof, level + pz)
            if block.folder == "Castle/Chimneys":
                spot = (round(px, 1), round(py, 1))
                stacks[spot] = max(stacks.get(spot, -1e9), pz)
        for index, ((px, py), pz) in enumerate(sorted(stacks.items())):
            if index % 3 != 2:      # two in three of them
                self.plume(world(px, py) + (level + pz,), stable(("castle chimney", index)), 1.3)
        self.flock(at, roof + 8.0, "Castle Gyllencreutz", 44)
        self.peaks.append((at, roof, "Castle Gyllencreutz"))
        self.count("castle blocks", len(shape.blocks))

        # The top of the hill is left open: the castle has a slab there, and the dungeon under it.
        g = shape.globals
        self.hub = {"at": at, "level": level, "base": shape.base,
                    "arrival": g["ARRIVAL"], "pit": (g["XA"], g["XB"], g["YH"], g["HILL"] - 0.08, -0.6)}

        fence = [world(south, west), world(north, west), world(north, east), world(south, east)]
        # The castle has a small open place in the town: the streets end at a lane round its fence, and no house stands
        # on it. South of the gate there is room for the carriages.
        self.castle_ground = (at[0] + south - 27.0, at[0] + north + 13.0, at[1] + west - 13.0, at[1] + east + 13.0)
        n0, n1, e0, e1 = lane = (at[0] + south - 15.0, at[0] + north + 8.0, at[1] + west - 8.0, at[1] + east + 8.0)
        self.end_roads_at(lane)
        road = self.nearest_road(world(south - 20.0, 0.0), 1200.0)
        g0, g1, h0, h1 = self.castle_ground
        self.canvas.fill([(g0, h0), (g1, h0), (g1, h1), (g0, h1)], C_TOWN)
        ring = [(n0, e0), (n1, e0), (n1, e1), (n0, e1), (n0, e0)]
        self.ways.append((ring, 5.0, C_STREET))
        self.add_segments(ring)
        self.castle_yard = self.register(fence)
        self.canvas.fill(fence, C_PARK)
        self.preview.append((fence, (120, 60, 140)))
        gate = world(south, 0.0)
        self.label(gate, level + 11.0, site["title"], site["subtitle"], 500)
        # The castle's carriages: outside the fence east of the gate, in a row along it.
        self.stand(world(south - 6.0, 11.0), self.bearing((-sin, cos)), site["title"])
        outside = world(south - 20.0, 0.0)
        way = [world(south + 14.0, 0.0), outside] + ([road[1]] if road else [])
        self.ways.append((way, 5.0, C_ROAD))
        self.add_segments(way[1:])

    def streets_run(self):
        """Which way most of the paved streets run, in degrees from north, 0 to 90 (the grid's other streets cross it): the rows of stones follow it."""
        x = y = 0.0
        for pts, _, colour in self.ways:
            if colour == C_STREET:
                for a, b in zip(pts, pts[1:]):
                    turn = 4.0 * math.atan2(b[1] - a[1], b[0] - a[0])
                    x, y = x + math.dist(a, b) * math.cos(turn), y + math.dist(a, b) * math.sin(turn)
        return round(math.degrees(math.atan2(y, x)) / 4.0 % 90.0, 1)

    def build_areas(self):
        for area in ERA["areas"]:
            at = project(*area["at"])
            if self.in_map(at):
                self.label(at, self.terrain.at(*at) + 6.0, area["title"], area["subtitle"], area["range"])
                if area["title"] == "Stora torget":
                    self.stand_near(at, area["title"])

    # ---- output

    def write(self):
        os.makedirs(OUT, exist_ok=True)
        for name in os.listdir(OUT):
            if name.startswith("mesh_"):
                os.remove(os.path.join(OUT, name))
        self.canvas.write_engine(os.path.join(OUT, "ground.bgra"))
        self.canvas.made_of().write_engine(os.path.join(OUT, "ground_made_of.bgra"))
        self.write_noise(os.path.join(OUT, "smoke_noise.bgra"))
        self.write_flow(os.path.join(OUT, "flow.bgra"))

        door = Mesh("door")
        door.solid([(0, -0.03, 0.02), (DOOR_W - 0.04, -0.03, 0.02), (DOOR_W - 0.04, 0.03, 0.02), (0, 0.03, 0.02)],
                   [(0, -0.03, DOOR_H - 0.02), (DOOR_W - 0.04, -0.03, DOOR_H - 0.02), (DOOR_W - 0.04, 0.03, DOOR_H - 0.02), (0, 0.03, DOOR_H - 0.02)],
                   C_DOOR, with_bottom=True)
        meshes = []
        for mesh in list(self.tiles.values()) + self.extra_meshes + list(self.places.squares.values()) + [self.smoke, self.birds, door]:
            if mesh.count == 0:
                continue
            mesh.write(OUT)
            meshes.append({"name": mesh.name, "file": f"mesh_{mesh.name}.vmsh", "collide": mesh.collide, "place": mesh.name != "door" and mesh.place, "hidden": mesh.hidden, "look": mesh.look, "near": mesh.near,
                           "location": self.ue(mesh.origin[0], mesh.origin[1], 0.0), "triangles": mesh.count // 3})
        # The heights, with the top of the castle's hill opened.
        at, level = self.hub["at"], self.hub["level"]
        xa, xb, yh, rim, deep = self.hub["pit"]
        for ni in range(int((at[0] + xa + HALF) / GRID_M), int((at[0] + xb + HALF) / GRID_M) + 1):
            x = -HALF + ni * GRID_M - at[0]
            for ei in range(int((at[1] - yh + HALF) / GRID_M), int((at[1] + yh + HALF) / GRID_M) + 1):
                y = -HALF + ei * GRID_M - at[1]
                self.terrain.rows[ni][ei] = level + (deep if xa < x < xb and -yh < y < yh else rim)
        self.terrain.write(os.path.join(OUT, "height.r16"))
        # Where the middle of L_Gyllencreutz, with its road at height 0, goes in this map.
        hub = {"level": "/Game/Vaesen/Maps/L_Gyllencreutz", "location": self.ue(at[0], at[1], level - self.hub["base"])}
        hub["arrival"] = [a + b * 100.0 for a, b in zip(hub["location"], self.hub["arrival"])]

        town = {
            "hub": hub,
            "sizeCm": SIZE * 100, "height": {"file": "height.r16", "size": GRID, "spacingCm": GRID_M * 100},
            "ground": {"file": "ground.bgra", "size": TEX, "madeOf": "ground_made_of.bgra", "plants": {"a": "plants_a.bgra", "b": "plants_b.bgra"}, "streetsRun": self.streets_run()},
            "noise": {"file": "smoke_noise.bgra", "size": NOISE}, "looks": self.looks,
            "lamps": self.lamps, "sounds": self.sounds, "movers": self.movers, "spinners": self.spinners, "flames": self.flames,
            "meshes": meshes, "doorMesh": "door", "doors": self.doors, "labels": self.labels, "lights": self.lights,
            "trees": self.trees, "plants": self.plants, "carriageStands": self.stands, "animals": self.animals,
        }
        with open(os.path.join(OUT, "town.json"), "w", encoding="utf-8") as f:
            json.dump(town, f, ensure_ascii=False, separators=(",", ":"))

        self.places.write(OUT, DATA, os.path.join(ROOT, "Docs", "Uppsala-Places.md"))
        # The middles of the streets, for the ways people walk (town_ways.py): metres north and east, and how wide.
        with open(os.path.join(OUT, "streets.json"), "w", encoding="utf-8") as f:
            json.dump([{"width": width, "line": [[round(n, 2), round(e, 2)] for n, e in pts]} for pts, width, colour in self.ways if colour != C_RAIL], f, separators=(",", ":"))

        for poly, colour in self.preview:
            self.canvas.fill(poly, colour)
        for label in self.labels:
            n, e = label["location"][0] / 100.0, label["location"][1] / 100.0
            r = 5.0 if label["range"] >= 20000 else 3.0
            self.canvas.fill([(n - r, e - r), (n + r, e - r), (n + r, e + r), (n - r, e + r)], (250, 240, 60))
        self.canvas.write_preview(os.path.join(OUT, "preview.png"))

        triangles = sum(m["triangles"] for m in meshes)
        print(f"wrote {len(meshes)} meshes ({triangles} triangles), {len(self.doors)} doors, {len(self.labels)} labels, "
              f"{len(self.lights)} lights to {OUT}")
        for what in sorted(self.stats):
            print(f"  {what}: {self.stats[what]}")


def main():
    os.makedirs(OUT, exist_ok=True)
    town = Town()
    town.build_terrain()
    town.undo_motor_traffic()
    town.bend_outer_town()
    town.build_ground()
    town.build_castle()
    town.build_buildings()
    town.build_placed()
    town.build_farms()
    town.build_areas()
    town.build_life()
    town.build_animals()
    town.paint_water()
    town.build_beyond()
    town.build_bridges()
    # Everything else that makes the town look lived in (town_life.py).
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import town_life
    town_life.build(town, sys.modules[__name__])
    town.write()
    # The stand-in sounds, the first time (MakeSounds.py makes them all anew).
    import MakeSounds
    MakeSounds.main(only_missing=True)


if __name__ == "__main__":
    main()
