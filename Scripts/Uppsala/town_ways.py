"""Works out how people walk in a quarter of Uppsala: along its streets, in at its doors and up to every spot in its rooms.

    python -I Scripts/Uppsala/town_ways.py        after BuildUppsalaData.py; a minute or two

What is in the way is read from the meshes the game itself collides with (build/mesh_*.vmsh), so a wall, a fence, a tree or
a table that is moved there is gone round here once this is run again. The quarter is in residents_1880.json.

Writes VaesenGame/Content/Vaesen/Data/Uppsala/ways.json, which the game server reads (UVaesenResidentSubsystem):
    nodes   [x, y, z] in L_Uppsala, centimetres, on the ground
    links   [node, node, room]: a straight walk between two nodes that nothing stands in; room is how far to either side of
            it is free (cm, at most 300), so that people need not all walk in one line. 0 indoors.
    places  id: {"outside": node, "door": [x, y, z], "locked": bool}
    spots   "place/spot": [node, yaw, use, thing]; "street/<place>-1" and -2 are beside its door, "street/lamp-7" at a street lamp
    square  nodes on the open square, where people stand about
    edge    nodes where the quarter's streets go on into the rest of the town: who comes or goes there is out of sight
"""
import array
import concurrent.futures
import heapq
import json
import math
import os
import struct
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
DATA = os.path.join(ROOT, "VaesenGame", "Data", "Uppsala")
BUILD = os.path.join(DATA, "build")
OUT = os.path.join(ROOT, "VaesenGame", "Content", "Vaesen", "Data", "Uppsala")

STEP, HEAD = 0.36, 1.9          # what a foot steps over, and how high up something is in the way
STREET_CELL, STREET_BODY = 0.25, 0.55
ROOM_CELL, ROOM_BODY = 0.1, 0.36
MARGIN = 90.0                   # so much of the town round the quarter is walked in too
ROOT2 = math.sqrt(2.0)
AROUND = ((1, 0, 1.0), (-1, 0, 1.0), (0, 1, 1.0), (0, -1, 1.0), (1, 1, ROOT2), (1, -1, ROOT2), (-1, 1, ROOT2), (-1, -1, ROOT2))


def load(*path):
    with open(os.path.join(*path), encoding="utf-8") as f:
        return json.load(f)


class Ground:
    def __init__(self, town):
        self.size, self.pitch, self.half = town["height"]["size"], town["height"]["spacingCm"] / 100.0, town["sizeCm"] / 200.0
        self.h = array.array("H")
        with open(os.path.join(BUILD, town["height"]["file"]), "rb") as f:
            self.h.frombytes(f.read())
        if sys.byteorder != "little":
            self.h.byteswap()

    def at(self, x, y):
        u, v = (x + self.half) / self.pitch, (y + self.half) / self.pitch
        i, j = min(max(int(u), 0), self.size - 2), min(max(int(v), 0), self.size - 2)
        fu, fv = u - i, v - j
        k = j * self.size + i
        a = self.h[k] * (1 - fu) + self.h[k + 1] * fu
        b = self.h[k + self.size] * (1 - fu) + self.h[k + self.size + 1] * fu
        return (a * (1 - fv) + b * fv - 32768.0) / 128.0


def triangles(town, wanted, box):
    """The corners, in metres, of every triangle of some meshes that touches a box (x0, x1, y0, y1)."""
    x0, x1, y0, y1 = box
    for mesh in town["meshes"]:
        if not wanted(mesh):
            continue
        ox, oy = mesh["location"][0] / 100.0, mesh["location"][1] / 100.0
        # The squares of the town are 252 m a side, and a house belongs to the one its middle is in.
        if mesh["name"][-1].isdigit() and (ox < x0 - 260.0 or ox > x1 + 260.0 or oy < y0 - 260.0 or oy > y1 + 260.0):
            continue
        with open(os.path.join(BUILD, mesh["file"]), "rb") as f:
            data = f.read()
        count = struct.unpack_from("<i", data, 4)[0]
        corners = [(c[0] / 100.0 + ox, c[1] / 100.0 + oy, c[2] / 100.0) for c in struct.iter_unpack("<3f16x", memoryview(data)[8:8 + count * 28])]
        for i in range(0, count, 3):
            a, b, c = corners[i], corners[i + 1], corners[i + 2]
            if max(a[0], b[0], c[0]) < x0 or min(a[0], b[0], c[0]) > x1 or max(a[1], b[1], c[1]) < y0 or min(a[1], b[1], c[1]) > y1:
                continue
            yield a, b, c


class Grid:
    """The floor from above, in cells: 0 free, 1 too near something for a body, 2 something."""

    def __init__(self, x0, y0, x1, y1, cell):
        self.x0, self.y0, self.cell = x0, y0, cell
        self.w, self.d = int((x1 - x0) / cell) + 1, int((y1 - y0) / cell) + 1
        self.c = bytearray(self.w * self.d)

    def key(self, x, y):
        i, j = int((x - self.x0) / self.cell), int((y - self.y0) / self.cell)
        return j * self.w + i if 0 <= i < self.w and 0 <= j < self.d else -1

    def middle(self, k):
        return self.x0 + (k % self.w + 0.5) * self.cell, self.y0 + (k // self.w + 0.5) * self.cell

    def slices(self, tri, low, high, solid):
        """Marks where a triangle is in the way: cut level at heights from low(x, y) to high."""
        zs = [p[2] for p in tri]
        x, y = sum(p[0] for p in tri) / 3.0, sum(p[1] for p in tri) / 3.0
        zmin, zmax = min(zs), max(zs)
        # The ground may slope under a long wall: a little more is cut than is needed, and each cell is asked.
        floors = [low(p[0], p[1]) for p in tri] + [low(x, y)]
        z0, z1 = max(zmin, min(floors) + STEP), min(zmax, max(floors) + HEAD)
        if z0 > z1:
            return
        pitch = 0.2
        n = math.floor(z0 / pitch)
        levels = [n * pitch + 0.1003 + i * pitch for i in range(int((z1 - z0) / pitch) + 2)]
        # A level thing, thinner than the slices are apart (a table top, a rail).
        if zmax - zmin < pitch:
            self.fill(tri, lambda a, b: low(a, b) + STEP < zmin < low(a, b) + HEAD, solid)
        for z in levels:
            if not zmin <= z <= zmax:
                continue
            ends = []
            for p, q in ((tri[0], tri[1]), (tri[1], tri[2]), (tri[2], tri[0])):
                if (p[2] - z) * (q[2] - z) <= 0 and p[2] != q[2]:
                    t = (z - p[2]) / (q[2] - p[2])
                    ends.append((p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t))
            if len(ends) < 2:
                continue
            a = ends[0]
            b = max(ends[1:], key=lambda e: math.dist(a, e))
            steps = int(math.dist(a, b) / (self.cell * 0.5)) + 1
            for s in range(steps + 1):
                px, py = a[0] + (b[0] - a[0]) * s / steps, a[1] + (b[1] - a[1]) * s / steps
                k = self.key(px, py)
                if k >= 0 and self.c[k] != 2 and STEP < z - low(px, py) < HEAD:
                    self.c[k] = 2
                    solid.append(k)

    def fill(self, tri, where, solid):
        x0, x1 = min(p[0] for p in tri), max(p[0] for p in tri)
        y0, y1 = min(p[1] for p in tri), max(p[1] for p in tri)
        (ax, ay), (bx, by), (cx, cy) = (p[:2] for p in tri)
        area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)
        if abs(area) < 1e-9:
            return
        i0, i1 = max(0, int((x0 - self.x0) / self.cell)), min(self.w - 1, int((x1 - self.x0) / self.cell))
        for j in range(max(0, int((y0 - self.y0) / self.cell)), min(self.d - 1, int((y1 - self.y0) / self.cell)) + 1):
            for i in range(i0, i1 + 1):
                k = j * self.w + i
                x, y = self.x0 + (i + 0.5) * self.cell, self.y0 + (j + 0.5) * self.cell
                u = ((x - ax) * (cy - ay) - (y - ay) * (cx - ax)) / area
                v = ((bx - ax) * (y - ay) - (by - ay) * (x - ax)) / area
                if u >= 0 and v >= 0 and u + v <= 1 and self.c[k] != 2 and where(x, y):
                    self.c[k] = 2
                    solid.append(k)

    def grow(self, solid, body):
        """Room for a body round everything that stands there."""
        r = int(body / self.cell + 0.5)
        disc = [(i, j) for i in range(-r, r + 1) for j in range(-r, r + 1) if math.hypot(i, j) * self.cell <= body]
        for k in solid:
            ki, kj = k % self.w, k // self.w
            for i, j in disc:
                if 0 <= ki + i < self.w and 0 <= kj + j < self.d:
                    m = (kj + j) * self.w + ki + i
                    if not self.c[m]:
                        self.c[m] = 1

    def free(self, x, y):
        k = self.key(x, y)
        return k >= 0 and not self.c[k]

    def clear(self, a, b):
        n = int(math.dist(a, b) / (self.cell * 0.5)) + 1
        return all(self.free(a[0] + (b[0] - a[0]) * i / n, a[1] + (b[1] - a[1]) * i / n) for i in range(n + 1))

    def nearest(self, x, y, reach, among=None):
        """The free cell nearest to a point, or -1."""
        best, r = (reach, -1), int(reach / self.cell) + 1
        i0, j0 = int((x - self.x0) / self.cell), int((y - self.y0) / self.cell)
        for j in range(max(0, j0 - r), min(self.d, j0 + r + 1)):
            for i in range(max(0, i0 - r), min(self.w, i0 + r + 1)):
                k = j * self.w + i
                if not self.c[k] and (among is None or k in among):
                    best = min(best, (math.dist(self.middle(k), (x, y)), k))
        return best[1]

    def flood(self, start, most=1e9, goals=None, enough=1, among=None):
        """How far it is on foot to every cell from one, and by which cell it is reached; stops when enough goals are.
        among: the only cells to go by."""
        far, by, heap, met = {start: 0.0}, {}, [(0.0, start)], []
        done = set()
        while heap:
            d, k = heapq.heappop(heap)
            if k in done:
                continue
            done.add(k)
            if goals is not None and k in goals:
                met.append(k)
                if len(met) >= enough:
                    break
            i, j = k % self.w, k // self.w
            for di, dj, cost in AROUND:
                if not (0 <= i + di < self.w and 0 <= j + dj < self.d):
                    continue
                m = k + dj * self.w + di
                if self.c[m] or m in done or (among is not None and m not in among) or (di and dj and (self.c[k + di] or self.c[k + dj * self.w])):
                    continue
                e = d + cost * self.cell
                if e <= most and e < far.get(m, 1e18):
                    far[m], by[m] = e, k
                    heapq.heappush(heap, (e, m))
        return far, by, met

    def line(self, by, end):
        """The way to a cell a flood reached, pulled tight: points, both ends with it."""
        cells = [end]
        while cells[-1] in by:
            cells.append(by[cells[-1]])
        points = [self.middle(k) for k in reversed(cells)]
        out, i = [points[0]], 0
        while i < len(points) - 1:
            lo, hi, n = i + 1, len(points) - 1, 1
            # The furthest point one can go straight to: further and further, then between the last that was and was not.
            good = i + 1
            while good + n <= hi and self.clear(points[i], points[good + n]):
                good += n
                n *= 2
            while n > 1:
                n //= 2
                if good + n <= hi and self.clear(points[i], points[good + n]):
                    good += n
            i = max(lo, good)
            out.append(points[i])
        return out


class Ways:
    def __init__(self):
        self.nodes, self.links, self.known, self.near = [], {}, {}, []

    def node(self, x, y, z):
        key = (round(x * 10), round(y * 10), round(z * 2))
        if key not in self.known:
            self.known[key] = len(self.nodes)
            self.nodes.append((x, y, z))
            self.near.append({})
        return self.known[key]

    def link(self, a, b, room=0.0):
        if a != b:
            self.links[min(a, b), max(a, b)] = room
            self.near[a][b] = self.near[b][a] = math.dist(self.nodes[a][:2], self.nodes[b][:2])

    def chain(self, points, z, first=None, last=None, room=lambda a, b: 0.0):
        ids = [self.node(x, y, z(x, y)) for x, y in points]
        ids[0] = ids[0] if first is None else first
        ids[-1] = ids[-1] if last is None else last
        for a, b in zip(ids, ids[1:]):
            self.link(a, b, room(self.nodes[a], self.nodes[b]))
        return ids

    def reached(self, start):
        far, heap = {start: 0.0}, [(0.0, start)]
        while heap:
            d, a = heapq.heappop(heap)
            if d > far[a]:
                continue
            for b, length in self.near[a].items():
                if d + length < far.get(b, 1e18):
                    far[b] = d + length
                    heapq.heappush(heap, (d + length, b))
        return far


def build_streets(town, ground, places, middle, radius, ways):
    """The grid out of doors, and the streets as ways."""
    x0, x1, y0, y1 = middle[0] - radius, middle[0] + radius, middle[1] - radius, middle[1] + radius
    grid, solid = Grid(x0, y0, x1, y1, STREET_CELL), []
    # A bridge is ground too, over the river.
    deck = {}
    for tri in triangles(town, lambda m: m["name"] == "bridges", (x0, x1, y0, y1)):
        (ax, ay, az), (bx, by, bz), (cx, cy, cz) = tri
        u, v = (bx - ax, by - ay, bz - az), (cx - ax, cy - ay, cz - az)
        n = (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])
        if abs(n[2]) < 0.8 * math.hypot(*n):
            continue
        cover = []
        grid.fill(tri, lambda x, y: True, cover)
        for k in cover:
            grid.c[k] = 0
            x, y = grid.middle(k)
            z = az - ((x - ax) * n[0] + (y - ay) * n[1]) / n[2]
            if z > ground.at(x, y) - 0.3:
                deck.setdefault(k, []).append(z)
    # Its underside and its top are 0.9 m apart; where there are 1.8 m, it is the rail along its side.
    top = {}
    for k, some in deck.items():
        if max(some) - min(some) > 1.3:
            grid.c[k] = 2
            solid.append(k)
        else:
            top[k] = max(some)
    def floor(x, y):
        k = grid.key(x, y)
        return top.get(k) if k in top else ground.at(x, y)
    for tri in triangles(town, lambda m: m["name"] == "water", (x0, x1, y0, y1)):
        grid.fill(tri, lambda x, y, z=sum(p[2] for p in tri) / 3.0: grid.key(x, y) not in top and ground.at(x, y) < z - 0.05, solid)
    count = 0
    for tri in triangles(town, lambda m: m["collide"] and m["place"] and not m["name"].startswith("rooms_"), (x0, x1, y0, y1)):
        grid.slices(tri, floor, None, solid)
        count += 1
    # Nobody cuts through a house on the level of the street.
    for place in places:
        turn = math.radians(place["yaw"] + 90.0)
        a, b = (math.cos(turn), math.sin(turn)), (-math.sin(turn), math.cos(turn))
        for r in place["rooms"]:
            cx, cy, w, d = r["at"][0] / 100.0, r["at"][1] / 100.0, r["sizeCm"][0] / 200.0 + 0.1, r["sizeCm"][1] / 200.0 + 0.1
            ring = [(cx + a[0] * s * w + b[0] * t * d, cy + a[1] * s * w + b[1] * t * d, 0.0) for s, t in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            for tri in ((ring[0], ring[1], ring[2]), (ring[0], ring[2], ring[3])):
                grid.fill(tri, lambda x, y: True, solid)
    for stand in town["carriageStands"]:        # what waits there, and its horses
        x, y = stand["location"][0] / 100.0, stand["location"][1] / 100.0
        for i in range(-16, 17):
            for j in range(-16, 17):
                k = grid.key(x + i * 0.25, y + j * 0.25)
                if k >= 0 and math.hypot(i, j) <= 14 and grid.c[k] != 2:
                    grid.c[k] = 2
                    solid.append(k)
    grid.grow(solid, STREET_BODY)
    print(f"  streets: {count} triangles looked at, {len(solid)} cells taken of {len(grid.c)}, {len(top)} of them bridge")

    def room(a, b):
        """How far to either side of a walk is free."""
        length = math.dist(a[:2], b[:2])
        if length < 0.01:
            return 0.0
        nx, ny = -(b[1] - a[1]) / length, (b[0] - a[0]) / length
        wide = 0.0
        while wide < 3.0:
            wide += 0.25
            if not all(grid.clear((a[0] + nx * w, a[1] + ny * w), (b[0] + nx * w, b[1] + ny * w)) for w in (wide, -wide)):
                return wide - 0.25
        return wide

    on_street = set()
    for street in load(BUILD, "streets.json"):
        last = None
        for (ax, ay), (bx, by) in zip(street["line"], street["line"][1:]):
            n = max(1, math.ceil(math.dist((ax, ay), (bx, by)) / 12.0))
            for i in range(n + 1):
                x, y = ax + (bx - ax) * i / n, ay + (by - ay) * i / n
                if math.dist((x, y), middle) > radius - 2.0:
                    last = None
                    continue
                if not grid.free(x, y):
                    k = grid.nearest(x, y, 4.0)
                    if k < 0:
                        continue            # built over since: gone round from the last to the next
                    x, y = grid.middle(k)
                here = ways.node(x, y, floor(x, y))
                x, y = ways.nodes[here][:2]
                if last is not None and last != here:
                    p, q = ways.nodes[last][:2], (x, y)
                    if grid.clear(p, q):
                        ways.link(last, here, room(p, q))
                    elif grid.free(*p) and grid.free(*q):
                        end = grid.key(x, y)
                        _, by_, met = grid.flood(grid.key(*p), math.dist(p, q) * 2.5 + 6.0, {end})
                        if met:
                            ways.chain(grid.line(by_, end), floor, last, here, room)
                on_street.add(here)
                last = here
    return grid, floor, room, on_street


def build_place(town, ground, place, ways, spots):
    """The rooms of one place, from the step outside its door to every spot in them."""
    corners = []
    turn = math.radians(place["yaw"] + 90.0)
    a, b = (math.cos(turn), math.sin(turn)), (-math.sin(turn), math.cos(turn))
    outside, door = [v / 100.0 for v in place["outside"]], [v / 100.0 for v in place["door"]]
    for r in place["rooms"]:
        x, y, w, d = r["at"][0] / 100.0, r["at"][1] / 100.0, r["sizeCm"][0] / 200.0, r["sizeCm"][1] / 200.0
        corners += [(x + a[0] * s * w + b[0] * t * d, y + a[1] * s * w + b[1] * t * d) for s, t in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    around = corners + [outside, door]
    box = min(p[0] for p in around) - 1.5, max(p[0] for p in around) + 1.5, min(p[1] for p in around) - 1.5, max(p[1] for p in around) + 1.5
    grid, solid, up = Grid(box[0], box[2], box[1], box[3], ROOM_CELL), [], door[2]
    for tri in triangles(town, lambda m: m["collide"] and m["place"], box):
        grid.slices(tri, lambda x, y: up, None, solid)
    grid.grow(solid, ROOM_BODY)

    def z(x, y):
        # Out of the door the steps go down to the ground.
        t = ((x - door[0]) * (outside[0] - door[0]) + (y - door[1]) * (outside[1] - door[1])) / max(0.01, math.dist(door[:2], outside[:2]) ** 2)
        return up + (outside[2] - up) * min(1.0, max(0.0, t)) if t > 0.05 else up

    wrong = []
    start = grid.key(outside[0], outside[1])
    if start < 0 or grid.c[start]:
        start = grid.nearest(outside[0], outside[1], 0.6)
    if start < 0:
        return None, [f"{place['id']}: one cannot stand outside its door"]
    out_node = ways.node(outside[0], outside[1], outside[2])
    # Each room by the doorway it is entered through; its first point is just inside that.
    rooms = {r["id"]: r for r in place["rooms"]}
    gates = {place["rooms"][0]["id"]: (start, out_node)}
    # Which room a cell is in, so that a way from spot to spot stays in it.
    inside = {}
    for r in place["rooms"]:
        x, y, w, d = r["at"][0] / 100.0, r["at"][1] / 100.0, r["sizeCm"][0] / 200.0 + 0.05, r["sizeCm"][1] / 200.0 + 0.05
        inside[r["id"]] = (x, y, w, d)
    def cells(r, more):
        """The free cells of a room, and of so much round it: its doorways."""
        x, y, w, d = inside[r]
        w, d, found = w + more, d + more, set()
        reach = int(math.hypot(w, d) / ROOM_CELL) + 1
        i0, j0 = int((x - grid.x0) / ROOM_CELL), int((y - grid.y0) / ROOM_CELL)
        for j in range(max(0, j0 - reach), min(grid.d, j0 + reach + 1)):
            for i in range(max(0, i0 - reach), min(grid.w, i0 + reach + 1)):
                k = j * grid.w + i
                if not grid.c[k]:
                    px, py = grid.x0 + (i + 0.5) * ROOM_CELL - x, grid.y0 + (j + 0.5) * ROOM_CELL - y
                    if abs(px * a[0] + py * a[1]) <= w and abs(px * b[0] + py * b[1]) <= d:
                        found.add(k)
        return found

    for r in place["rooms"]:
        if r.get("from"):
            k = grid.nearest(r["doorway"][0] / 100.0, r["doorway"][1] / 100.0, 0.5)
            if k < 0:
                wrong.append(f"{place['id']}: one cannot get through the doorway to {r['id']}")
                continue
            gates[r["id"]] = (k, ways.node(*grid.middle(k), up))
    for r in place["rooms"]:
        if r["id"] not in gates:
            continue
        ends = [gates[r["id"]]] + [gates[c["id"]] for c in place["rooms"] if c.get("from") == r["id"] and c["id"] in gates]
        here = []
        # The first room with the steps outside its door.
        floor, among = cells(r["id"], 0.0), cells(r["id"], 0.5 if r.get("from") else 5.0)
        among.update(k for k, _ in ends)
        _, by, _ = grid.flood(ends[0][0], 90.0, among=among)
        for s in r["spots"]:
            best = None
            x, y = s["at"][0] / 100.0, s["at"][1] / 100.0
            reach = 1.4
            n = int(reach / ROOM_CELL)
            for i in range(-n, n + 1):
                for j in range(-n, n + 1):
                    k = grid.key(x + i * ROOM_CELL, y + j * ROOM_CELL)
                    if k >= 0 and k in by and k in floor:
                        d = math.dist(grid.middle(k), (x, y))
                        if d <= reach and (best is None or d < best[0]):
                            best = (d, k)
            if best is None:
                wrong.append(f"{place['id']}: one cannot get to {s['id']}")
                continue
            node = ways.node(*grid.middle(best[1]), up)
            spots[f"{place['id']}/{s['id']}"] = [node, s["yaw"], s["use"], s["thing"]]
            here.append((best[1], node))
        if not r.get("from"):
            # Where a customer stands: open floor in the room behind the door, before whoever works there.
            serves = next((s for s in r["spots"] if s["use"] == "work"), None)
            to = [v / 100.0 for v in (serves["at"] if serves else r["at"])[:2]]
            mid = r["at"][0] / 100.0, r["at"][1] / 100.0
            taken = [grid.middle(k) for k, _ in here] + [grid.middle(ends[0][0])]
            for n in range(1, 4):
                free = [k for k in floor if k in by and all(math.dist(grid.middle(k), t) > 0.95 for t in taken)]
                if not free:
                    break
                k = min(free, key=lambda k: abs(math.dist(grid.middle(k), to) - 1.7) + 0.4 * math.dist(grid.middle(k), mid))
                x, y = grid.middle(k)
                node = ways.node(x, y, up)
                spots[f"{place['id']}/visit-{n}"] = [node, round(math.degrees(math.atan2(to[1] - y, to[0] - x)) % 360.0, 1), "visit", ""]
                here.append((k, node))
                taken.append((x, y))
        # From each doorway to everything in the room, and between spots that are near each other.
        every = ends + here
        for i, (k, node) in enumerate(ends + here):
            if i < len(ends):
                aims = every[i + 1:]
            else:
                aims = sorted(here[i - len(ends) + 1:], key=lambda o: math.dist(grid.middle(o[0]), grid.middle(k)))[:6]
            aims = [aim for aim in aims if aim[1] != node]
            if not aims:
                continue
            goals = {aim[0] for aim in aims}
            _, by, _ = grid.flood(k, 90.0, goals, len(goals), among)
            for goal, to in aims:
                if goal in by:
                    ways.chain(grid.line(by, goal), z, node, to)
                elif i == 0:
                    wrong.append(f"{place['id']}: no way through {r['id']}")
    return out_node, wrong


def place_alone(place):
    """One place in a process of its own: its nodes, links and spots."""
    town = load(BUILD, "town.json")
    ways, spots = Ways(), {}
    out, wrong = build_place(town, None, place, ways, spots)
    return place["id"], out, wrong, ways.nodes, ways.links, spots


def main():
    began = time.time()
    book = load(HERE, "residents_1880.json")
    town, register = load(BUILD, "town.json"), load(DATA, "places.json")["places"]
    ground = Ground(town)
    label = next(l for l in town["labels"] if l["title"] == book["quarter"]["round"])
    middle, radius = (label["location"][0] / 100.0, label["location"][1] / 100.0), book["quarter"]["metres"]
    near = [p for p in register if math.dist((p["door"][0] / 100.0, p["door"][1] / 100.0), middle) < radius + 160.0]
    mine = [p for p in near if math.dist((p["door"][0] / 100.0, p["door"][1] / 100.0), middle) < radius or p["id"] in book["quarter"]["also"]]
    ways, spots, places, wrong = Ways(), {}, {}, []
    grid, floor, room, on_street = build_streets(town, ground, near, middle, radius + MARGIN, ways)
    # The streets that hang together, by the largest of them.
    left, best = set(on_street), set()
    while left:
        found = set(ways.reached(next(iter(left))))
        left -= found
        best = max(best, found, key=len)
    main_street = {n for n in on_street if n in best}
    by_cell = {}
    for n in main_street:
        k = grid.key(*ways.nodes[n][:2])
        if not grid.c[k]:
            by_cell.setdefault(k, n)
    print(f"  {len(main_street)} of {len(on_street)} points on streets hang together")

    def onto_street(point, node, enough):
        """Joins a point to the streets by the shortest ways there are."""
        k = grid.key(*point)
        if grid.c[k]:
            k = grid.nearest(*point, 1.6)
        if k < 0:
            return False
        _, by, met = grid.flood(k, 150.0, by_cell, enough)
        for goal in met:
            ways.chain(grid.line(by, goal), floor, node, by_cell[goal], room)
        return bool(met)

    print(f"  {time.time() - began:.0f} s")
    with concurrent.futures.ProcessPoolExecutor(max(1, min(8, (os.cpu_count() or 2) // 2))) as pool:
        built = {b[0]: b[1:] for b in pool.map(place_alone, mine)}
    print(f"  {time.time() - began:.0f} s, the rooms are done")
    for place in mine:
        out, bad, nodes, links, its = built[place["id"]]
        wrong += bad
        if out is None:
            continue
        new = [ways.node(*n) for n in nodes]
        for (a, b), w in links.items():
            ways.link(new[a], new[b], w)
        spots.update((name, [new[s[0]], *s[1:]]) for name, s in its.items())
        out = new[out]
        if onto_street([v / 100.0 for v in place["outside"][:2]], out, 3):
            places[place["id"]] = {"outside": out, "door": place["door"], "locked": place["locked"]}
        else:
            wrong.append(f"{place['id']}: no way from its door to a street")
    print(f"  {time.time() - began:.0f} s, the doors are on the streets")
    # Where one stands about on the square: open ground, some way from each other.
    square = []
    r = book["quarter"]["squareMetres"]
    for i in range(-r, r + 1, 6):
        for j in range(-r, r + 1, 6):
            x, y = middle[0] + i + 1.3 * ((i * 7 + j * 3) % 3 - 1), middle[1] + j + 1.3 * ((i + j * 5) % 3 - 1)
            if math.hypot(i, j) <= r and grid.free(x, y) and all(grid.free(x + u, y + v) for u, v in ((1.5, 0), (-1.5, 0), (0, 1.5), (0, -1.5))):
                node = ways.node(x, y, floor(x, y))
                if onto_street((x, y), node, 2):
                    square.append(node)
    # Where one stands in the street: beside every door, out of the way of who goes in, and at the lamps.
    street = {}
    joined = [(ways.nodes[a][:2], ways.nodes[b][:2]) for a, b in ways.links if math.dist(ways.nodes[a][:2], middle) < radius + 60.0]

    def from_walks(p):
        """How far a point is from where people walk."""
        best = 9.0
        for a, b in joined:
            if min(a[0], b[0]) - 3 < p[0] < max(a[0], b[0]) + 3 and min(a[1], b[1]) - 3 < p[1] < max(a[1], b[1]) + 3:
                u, v = b[0] - a[0], b[1] - a[1]
                t = min(1.0, max(0.0, ((p[0] - a[0]) * u + (p[1] - a[1]) * v) / max(1e-6, u * u + v * v)))
                best = min(best, math.dist(p, (a[0] + u * t, a[1] + v * t)))
        return best

    def stand(name, near, least, most, yaw, away):
        """The free ground nearest to a point that is out of everybody's way."""
        n, some = int(most / 0.5) + 1, []
        for i in range(-n, n + 1):
            for j in range(-n, n + 1):
                p = near[0] + i * 0.5, near[1] + j * 0.5
                if least <= math.dist(p, near) <= most and grid.free(*p) and all(math.dist(p, ways.nodes[s[0]][:2]) > 1.6 for s in street.values()):
                    some.append((math.dist(p, near), p))
        for _, p in sorted(some):
            if from_walks(p) >= away:
                node = ways.node(*p, floor(*p))
                if onto_street(p, node, 2):
                    street[name] = [node, round(yaw(p) % 360.0, 1), "stand", "lamp" if "/lamp-" in name else "door"]
                    return
    toward = lambda a, b: math.degrees(math.atan2(b[1] - a[1], b[0] - a[0]))
    for place in mine:
        if place["id"] in places:
            out, door = [v / 100.0 for v in place["outside"][:2]], [v / 100.0 for v in place["door"][:2]]
            for n in (1, 2):
                stand(f"street/{place['id']}-{n}", out, 1.4, 6.0, lambda p: toward(door, out), 0.9)
    for n, lamp in enumerate(town["lamps"]):
        at = lamp[0] / 100.0, lamp[1] / 100.0
        if math.dist(at, middle) < radius:
            stand(f"street/lamp-{n}", at, 0.0, 3.0, lambda p: toward(p, at), 0.0)
    spots.update(street)
    print(f"  {len(street)} places to stand in the street")
    # Only what can be walked to from the square is kept.
    reached = ways.reached(next(iter(main_street)))
    for name in [n for n, p in places.items() if p["outside"] not in reached]:
        wrong.append(f"{name}: cut off")
        del places[name]
    spots = {name: s for name, s in spots.items() if (name.split("/")[0] in places or name.startswith("street/")) and s[0] in reached}
    square = [n for n in square if n in reached]
    # Where the streets go on: the furthest points of them, some way from each other.
    edge = []
    for n in sorted(main_street, key=lambda n: -math.dist(ways.nodes[n][:2], middle)):
        x, y = ways.nodes[n][:2]
        if n in reached and max(abs(x - middle[0]), abs(y - middle[1])) > radius + MARGIN - 25.0 and all(math.dist((x, y), ways.nodes[o][:2]) > 60.0 for o in edge):
            edge.append(n)
    # Streets that lead nowhere anybody lives are kept too: someone may be sent there.
    keep = sorted(reached)
    new = {old: i for i, old in enumerate(keep)}
    ue = lambda p: [round(p[0] * 100), round(p[1] * 100), round(p[2] * 100)]
    os.makedirs(OUT, exist_ok=True)
    rows = lambda some: ",\n".join(json.dumps(r, separators=(",", ":")) for r in some)
    links = [[new[a], new[b], round(w * 100)] for (a, b), w in sorted(ways.links.items()) if a in new and b in new]
    named = lambda some: ",\n".join(f"{json.dumps(k)}:{json.dumps(v, separators=(',', ':'))}" for k, v in some)
    with open(os.path.join(OUT, "ways.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write('{"note":"Made by Scripts/Uppsala/town_ways.py. L_Uppsala, centimetres.",\n"nodes":[\n' + rows(ue(ways.nodes[n]) for n in keep))
        f.write('\n],\n"links":[\n' + rows(links) + '\n],\n"places":{\n')
        f.write(named((k, {**p, "outside": new[p["outside"]]}) for k, p in places.items()))
        f.write('\n},\n"spots":{\n' + named((k, [new[s[0]], *s[1:]]) for k, s in spots.items()))
        f.write('\n},\n"square":' + json.dumps([new[n] for n in square]) + ',\n"edge":' + json.dumps([new[n] for n in edge]) + "}\n")
    print(f"{len(places)} of {len(mine)} places, {len(spots)} spots, {len(square)} places to stand on the square, {len(edge)} ways out, {len(keep)} nodes, {len(links)} links")
    for line in wrong:
        print("  LEFT OUT", line)


if __name__ == "__main__":
    main()
