"""What is where in Uppsala: gives every house that can be entered a use, rooms and furniture, and keeps the register.

BuildUppsalaData.py calls it for each house as it is built. What kinds of places there are, and what is in them, is in
places_1880.json; what the furniture looks like until there are models is in furniture.py.

Writes:
    VaesenGame/Data/Uppsala/places.json     the register: every place with its kind, address, door, rooms, and the spots
                                            where somebody works, sits or sleeps. In git: what is to live or happen in
                                            the town looks here for where.
    VaesenGame/Data/Uppsala/build/things.json   each piece of furniture and where it stands, for models to take over
    Docs/Uppsala-Places.md                  the same register for people: the trades with their streets, and the counts

Inside a house everything is reckoned from the middle of the front wall's inner face: x along the wall, y into the house,
both in metres.
"""
import collections
import json
import math
import os
import random

import furniture

HERE = os.path.dirname(os.path.abspath(__file__))
BOOK = json.load(open(os.path.join(HERE, "places_1880.json"), encoding="utf-8"))
KINDS, ROOMS, HOMES = BOOK["kinds"], BOOK["rooms"], BOOK["homes"]

GATE_W, GATE_H = 1.0, 2.1       # an opening between two rooms
WALL = 0.12                     # a wall between two rooms
SQUARE = 126.0                  # metres a side of a mesh of rooms: those far off are not drawn
LIVED_IN = {"kitchen", "chamber", "single_chamber", "maids_room", "apprentices", "parlour", "study"}
C_ROOM, C_PANE = (204, 196, 178), (196, 208, 208)


def slug(text):
    text = text.lower()
    for a, b in (("å", "a"), ("ä", "a"), ("ö", "o"), ("é", "e"), ("ü", "u"), ("&", "och")):
        text = text.replace(a, b)
    return "-".join("".join(c if c.isascii() and c.isalnum() else " " for c in text).split())


class Frame:
    """The inside of a house: from the middle of its front wall, along the wall and inwards."""

    def __init__(self, B, origin, along, inward, floor):
        self.B, self.o, self.a, self.i, self.floor = B, origin, along, inward, floor
        self.rect = B.Rect(origin, along, 1.0, 1.0)
        self.s = 1.0 if self.rect.b[0] * inward[0] + self.rect.b[1] * inward[1] > 0 else -1.0

    def world(self, x, y):
        return self.o[0] + self.a[0] * x + self.i[0] * y, self.o[1] + self.a[1] * x + self.i[1] * y

    def yaw(self, dx, dy):
        return round(self.B.Town.bearing((self.a[0] * dx + self.i[0] * dy, self.a[1] * dx + self.i[1] * dy)) % 360.0, 1)

    def ue(self, x, y, z=0.0):
        return [int(round(v)) for v in self.B.Town.ue(*self.world(x, y), self.floor + z)]

    def box(self, mesh, x0, x1, y0, y1, z0, z1, colour, with_bottom=False):
        q0, q1 = sorted((self.s * y0, self.s * y1))
        mesh.box(self.rect, x0, x1, q0, q1, self.floor + z0, self.floor + z1, colour, with_bottom=with_bottom)


# ---------------------------------------------------------------- rooms

class Room:
    def __init__(self, x0, x1, y0, y1, kind=None, home=None):
        self.x0, self.x1, self.y0, self.y1, self.kind, self.home = x0, x1, y0, y1, kind, home
        self.parent, self.gates = None, []      # gates: (x, y, width, "x" or "y" the wall runs along, the other room)

    def middle(self):
        return (self.x0 + self.x1) / 2, (self.y0 + self.y1) / 2

    @property
    def area(self):
        return (self.x1 - self.x0) * (self.y1 - self.y0)


def cut(lo, hi, pitch, least=2.3):
    """A stretch in parts of about this length, none shorter than the least unless the whole is."""
    n = max(1, round((hi - lo) / pitch))
    while n > 1 and (hi - lo) / n < least:
        n -= 1
    return [(lo + (hi - lo) * i / n, lo + (hi - lo) * (i + 1) / n) for i in range(n)]


def shared(a, b):
    """The wall two rooms share: (x0, y0, x1, y1, along) or None."""
    lo, hi = max(a.y0, b.y0), min(a.y1, b.y1)
    if hi - lo > 0.05:
        for x, other in ((a.x1, b.x0), (a.x0, b.x1)):
            if abs(x - other) < 0.01:
                return x, lo, x, hi, "y"
    lo, hi = max(a.x0, b.x0), min(a.x1, b.x1)
    if hi - lo > 0.05:
        for y, other in ((a.y1, b.y0), (a.y0, b.y1)):
            if abs(y - other) < 0.01:
                return lo, y, hi, y, "x"
    return None


def join(a, b, wide=None):
    """An opening from room a to room b, in the middle of the wall they share."""
    wall = shared(a, b)
    x, y = (wall[0] + wall[2]) / 2, (wall[1] + wall[3]) / 2
    width = wide or GATE_W
    a.gates.append((x, y, width, wall[4], b))
    b.gates.append((x, y, width, wall[4], a))
    b.parent = a


def open_up(rooms):
    """Has every room reached from the first, by the fewest rooms and the widest shared walls."""
    found, order = {id(rooms[0])}, [rooms[0]]
    for room in order:
        near = []
        for other in rooms:
            wall = shared(room, other) if id(other) not in found else None
            if wall:
                near.append((math.hypot(wall[2] - wall[0], wall[3] - wall[1]), other))
        for length, other in sorted(near, key=lambda n: -n[0]):
            if length >= GATE_W + 0.4:
                found.add(id(other))
                order.append(other)
                join(room, other)
    return order


def plan_shop(kind, F, D, dx):
    """The front room behind the door, and the others beside and behind it."""
    half, (want_w, want_d) = F / 2, kind.get("main", (5, 4.5))
    pitch = min(8.0, max(4.4, math.sqrt(F * D / 14.0)))
    w = min(F, want_w)
    x0, x1 = dx - w / 2, dx + w / 2
    if x0 - -half < 2.6:
        x0 = -half
    if half - x1 < 2.6:
        x1 = half
    if x0 <= -half:
        x1 = max(x1, min(half, x0 + w)) if half - (x0 + w) >= 2.6 else half
    if x1 >= half:
        x0 = min(x0, max(-half, x1 - w)) if (x1 - w) + half >= 2.6 else -half
    d = min(D, want_d)
    alone = x0 <= -half and x1 >= half
    if D - d < 2.6:
        d = D
        if alone and D >= 5.6 and len(kind["rooms"]) > 1:
            d = D - 2.6
    rooms = [Room(x0, x1, 0.0, d)]
    for lo, hi in ((-half, x0), (x1, half)):
        if hi - lo > 0.05:
            for xa, xb in cut(lo, hi, pitch):
                for ya, yb in cut(0.0, d, max(pitch, 5.0)):
                    rooms.append(Room(xa, xb, ya, yb))
    if D - d > 0.05:
        for ya, yb in cut(d, D, pitch):
            for xa, xb in cut(-half, half, pitch):
                rooms.append(Room(xa, xb, ya, yb))
    order = open_up(rooms)
    names = list(kind["rooms"])
    more = kind.get("more")
    # What needs most room gets the largest of the rooms nearest the front one.
    order[0].kind = names.pop(0)
    left = order[1:]
    if names and left:
        near = [r for r in left if r.parent is order[0]]
        best = max(near or left, key=lambda r: r.area)
        best.kind = names.pop(0)
        left.remove(best)
    while names and left:
        left.pop(0).kind = names.pop(0)
    if more:
        for i, room in enumerate(left):
            room.kind = more[i % len(more)]
    for room in order:
        if room.kind and (kind["group"] == "homes" or room.kind in LIVED_IN):
            room.home = "home"
    # A house larger than its master needs has tenants: a kitchen and the room beside it, or one room for everything.
    if not more:
        if left and "store" not in kind["rooms"]:
            left.pop(0).kind = "store"
        tenants = 0
        for room in left:
            if room.kind:
                continue
            tenants += 1
            room.home = f"tenant-{tenants}"
            beside = next((g[4] for g in room.gates if g[4].kind is None), None)
            room.kind = "kitchen" if beside else "one_room"
            if beside:
                beside.kind, beside.home = "chamber", room.home
    return order


def plan_hall(kind, F, D, dx):
    """A passage with rooms on both sides of it (or one), each home a few of them in a row. None if it does not fit."""
    half, pitch, wide = F / 2, kind.get("pitch", 4.2), 1.8
    bands, passages = [], []
    if F >= D and D >= 8.4:         # a passage through the middle of the house, reached by a lobby
        y0, y1 = D / 2 - wide / 2, D / 2 + wide / 2
        passages = [Room(dx - wide / 2, dx + wide / 2, 0.0, y0), Room(-half, half, y0, y1)]
        bands = [("x", dx + wide / 2, half, 0.0, y0), ("x", -half, half, y1, D), ("x", -half, dx - wide / 2, 0.0, y0)]
    elif F >= D and D >= 4.4:       # along the front
        passages = [Room(-half, half, 0.0, 1.5)]
        bands = [("x", -half, half, 1.5, D)]
    elif F >= 6.2:                  # from the door to the back
        passages = [Room(dx - wide / 2, dx + wide / 2, 0.0, D)]
        bands = [("y", dx + wide / 2, half, 0.0, D), ("y", -half, dx - wide / 2, 0.0, D)]
    if not passages:
        return None
    for p in passages:
        p.kind = "passage"
    if len(passages) == 2:
        join(passages[0], passages[1], wide)
    out, homes = list(passages), 0
    for axis, x0, x1, y0, y1 in bands:
        if x1 - x0 < 2.0 or y1 - y0 < 2.0:
            continue
        cells = [Room(a, b, y0, y1) for a, b in cut(x0, x1, pitch)] if axis == "x" else [Room(x0, x1, a, b) for a, b in cut(y0, y1, pitch)]
        while cells:
            names = kind["first"] if homes == 0 and kind.get("first") else kind["strip"]
            home, cells = cells[:len(names)], cells[len(names):]
            if len(cells) == 1 and len(names) > 1:      # not a home of a single bedroom: the last one has it too
                home, cells = home + cells, []
            homes += 1
            for i, room in enumerate(home):
                room.kind = names[i] if i < len(names) else "chamber"
                if len(home) == 1 and room.kind == "kitchen":
                    room.kind = "one_room"
                room.home = f"home-{homes}"
                if i == 0:
                    join(passages[-1], room)
                else:
                    join(home[i - 1], room)
            out += home
    return out if homes else None


def plan(kind, F, D, dx):
    if kind["plan"] == "hall":
        rooms = plan_hall(kind, F, D, dx)
        if rooms:
            return rooms
        names = list(kind.get("first") or []) + list(kind["strip"])
        kind = dict(kind, rooms=names, main=(5, 4.5), more=["chamber"] if kind["group"] == "homes" else list(kind["strip"]))
    return plan_shop(kind, F, D, dx)


# ---------------------------------------------------------------- what stands in a room

SIDES = ("front", "back", "left", "right")      # the walls at y0, y1, x0 and x1
OPPOSITE = {"front": "back", "back": "front", "left": "right", "right": "left"}


def hits(a, b, gap=0.0):
    return a[0] < b[1] + gap and b[0] < a[1] + gap and a[2] < b[3] + gap and b[2] < a[3] + gap


class Furnish:
    """Puts a room's things along its walls and on its floor, so that one can still walk through it."""

    def __init__(self, room, entrance, seed, tight=False):
        self.room, self.dice = room, random.Random(seed)
        m = WALL / 2 + 0.02
        self.x0, self.x1, self.y0, self.y1 = room.x0 + m, room.x1 - m, room.y0 + m, room.y1 - m
        self.solid, self.clear, self.things = [], [], []
        self.targets = []
        gates = [(x, y, w, along) for x, y, w, along, _ in room.gates]
        if entrance is not None:
            gates.insert(0, (entrance, room.y0, 1.2, "x"))
            self.entry = "front"
        else:
            x, y, w, along = gates[0]
            self.entry = ("left" if abs(x - room.x0) < 0.01 else "right") if along == "y" else ("front" if abs(y - room.y0) < 0.01 else "back")
        for x, y, w, along in gates:
            reach, side = (0.6, w / 2) if tight else (1.0, w / 2 + 0.15)
            if along == "x":
                inward = 1.0 if abs(y - room.y0) < 0.01 else -1.0
                self.clear.append((x - side, x + side, *sorted((y, y + inward * reach))))
                self.targets.append((x, y + inward * 0.5))
            else:
                inward = 1.0 if abs(x - room.x0) < 0.01 else -1.0
                self.clear.append((*sorted((x, x + inward * reach)), y - side, y + side))
                self.targets.append((x + inward * 0.5, y))

    def reach(self, side):
        """(how long this wall is, how far it is to the one opposite)"""
        w, d = self.x1 - self.x0, self.y1 - self.y0
        return (w, d) if side in ("front", "back") else (d, w)

    def spot(self, side, at, out):
        """A point: at along the wall from its middle, out from it."""
        mx, my = (self.x0 + self.x1) / 2, (self.y0 + self.y1) / 2
        return {"front": (mx + at, self.y0 + out), "back": (mx - at, self.y1 - out), "left": (self.x0 + out, my - at), "right": (self.x1 - out, my + at)}[side]

    def span(self, side, a0, a1, o0, o1):
        (xa, ya), (xb, yb) = self.spot(side, a0, o0), self.spot(side, a1, o1)
        return min(xa, xb), max(xa, xb), min(ya, yb), max(ya, yb)

    def fits(self, box, front=None, gap=0.02):
        if box[0] < self.x0 - 0.001 or box[1] > self.x1 + 0.001 or box[2] < self.y0 - 0.001 or box[3] > self.y1 + 0.001:
            return False
        if any(hits(box, s, gap) for s in self.solid) or any(hits(box, c) for c in self.clear):
            return False
        return front is None or not any(hits(front, s) for s in self.solid)

    def put(self, name, side, at, out, movable, scale=1.0, front=None):
        w, d, _ = furniture.SHAPES[name]
        self.solid.append(self.span(side, at - w * scale / 2, at + w * scale / 2, out, out + d))
        if front:
            self.clear.append(front)
        self.things.append((name, side, at, out, scale, movable, len(self.solid) - 1, front))

    def wall(self, name):
        w, d, _ = furniture.SHAPES[name]
        sides = list(SIDES)
        self.dice.shuffle(sides)
        for side in sides:
            long, deep = self.reach(side)
            if long < w or deep < d + 0.7:
                continue
            steps = int((long - w) / 0.25)
            order = [i * 0.25 for i in range(steps + 1)] + [long - w]
            if self.dice.random() < 0.5:
                order.reverse()
            for off in order:
                at = -long / 2 + w / 2 + off
                front = self.span(side, at - w / 2 + 0.05, at + w / 2 - 0.05, d, d + 0.6)
                if self.fits(self.span(side, at - w / 2, at + w / 2, 0.0, d), front):
                    self.put(name, side, at, 0.0, False, front=front)
                    return True
        return False

    def front(self, name):
        """Across the room, between the door and whoever serves."""
        w, d, _ = furniture.SHAPES[name]
        long, deep = self.reach(self.entry)
        if deep < 3.2 or long < 2.6:
            return self.wall(name)
        out = min(deep * 0.55, deep - d - 1.4)
        for wide in (min(w, long - 1.05), 2.2, 1.5):
            for at in ((0.0,) if long - wide > 2.2 else ()) + ((long - wide) / 2, -(long - wide) / 2):
                if wide <= long - 1.05 and out > 1.0 and self.fits(self.span(self.entry, at - wide / 2, at + wide / 2, out, out + d)):
                    front = self.span(self.entry, at - wide / 2, at + wide / 2, out + d, out + d + 0.9)
                    self.put(name, self.entry, at, out, True, wide / w, front)
                    return True
        return False

    def back(self, name):
        w, d, _ = furniture.SHAPES[name]
        side = OPPOSITE[self.entry]
        long, deep = self.reach(side)
        if long < w or deep < d + 1.5:
            return False
        for i in range(int((long - w) / 0.5) + 1):
            for at in (i * 0.25, -i * 0.25):
                if abs(at) + w / 2 <= long / 2 + 0.001 and self.fits(self.span(side, at - w / 2, at + w / 2, 0.0, d)):
                    self.put(name, side, at, 0.0, False)
                    return True
        return False

    def rows(self, name, most):
        """Row on row towards the wall opposite the door, with a way between them."""
        w, d, _ = furniture.SHAPES[name]
        side = OPPOSITE[self.entry]
        long, deep = self.reach(side)
        first = 1.0 + max([self.depth_from(side, s) for s, t in zip(self.solid, self.things) if t[1] == side] + [0.4])
        across, at = [], 0.6 + w / 2
        while at + w / 2 <= long / 2 - 0.5:
            across += [at, -at]
            at += w + (0.05 if name == "pew" else 0.5)
        if not across:
            across = [0.0] if long >= w + 1.4 else []
        put, out = 0, first
        while out + d <= deep - 1.3 and put < most:
            for at in across:
                if put < most and self.fits(self.span(side, at - w / 2, at + w / 2, out, out + d)):
                    self.put(name, side, at, out, True)
                    put += 1
            out += d + (0.12 if name == "pew" else 0.35)
        return put > 0

    def depth_from(self, side, box):
        return {"front": box[3] - self.y0, "back": self.y1 - box[2], "left": box[1] - self.x0, "right": self.x1 - box[0]}[side]

    def mid(self, name):
        w, d, _ = furniture.SHAPES[name]
        cx, cy = (self.x0 + self.x1) / 2, (self.y0 + self.y1) / 2
        side = "front" if (self.x1 - self.x0 >= self.y1 - self.y0) == (w >= d) else "left"
        long, deep = self.reach(side)
        spots = []
        for i in range(int(max(0.0, long - w) / 0.5) + 1):
            for j in range(int(max(0.0, deep - d) / 0.5) + 1):
                at, out = -(long - w) / 2 + i * 0.5, j * 0.5
                p = self.spot(side, at, out + d / 2)
                spots.append((round(math.hypot(p[0] - cx, p[1] - cy), 2), i, j, at, out))
        for _, _, _, at, out in sorted(spots):
            if self.fits(self.span(side, at - w / 2, at + w / 2, out, out + d), gap=0.75):
                self.put(name, side, at, out, True)
                return True
        return False

    def walkable(self):
        """The squares one can stand on, from the way in; and whether every way out is among them."""
        step, r = 0.25, 0.27
        nx, ny = max(1, int((self.x1 - self.x0 - 2 * r) / step) + 1), max(1, int((self.y1 - self.y0 - 2 * r) / step) + 1)
        free = [[True] * ny for _ in range(nx)]
        ox, oy = self.x0 + r, self.y0 + r
        for x0, x1, y0, y1 in self.solid:
            for i in range(max(0, math.ceil((x0 - r - ox) / step)), min(nx - 1, math.floor((x1 + r - ox) / step)) + 1):
                for j in range(max(0, math.ceil((y0 - r - oy) / step)), min(ny - 1, math.floor((y1 + r - oy) / step)) + 1):
                    free[i][j] = False
        def cell(p):
            return min(nx - 1, max(0, round((p[0] - ox) / step))), min(ny - 1, max(0, round((p[1] - oy) / step)))
        start = cell(self.targets[0])
        if not free[start[0]][start[1]]:
            return set(), False, cell
        seen, todo = {start}, [start]
        while todo:
            i, j = todo.pop()
            for a, b in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
                if 0 <= a < nx and 0 <= b < ny and free[a][b] and (a, b) not in seen:
                    seen.add((a, b))
                    todo.append((a, b))
        return seen, all(cell(t) in seen for t in self.targets), cell

    def fill(self, wanted):
        for want in wanted:
            name, _, how = want.partition("/")
            how, _, many = how.partition("*")
            many = int(many or 1)
            if how == "rows":
                self.rows(name, many)
                continue
            for _ in range(many):
                if not getattr(self, how)(name):
                    break
        # What stands in the way goes, the last put first and what is on the floor before what is by a wall.
        while True:
            seen, ok, cell = self.walkable()
            if ok or not self.things:
                break
            index = max(range(len(self.things)), key=lambda i: (self.things[i][5], i))
            del self.things[index], self.solid[index]
        self.seen, self.cell = seen, cell
        return ok

    def uses(self):
        """Where somebody does something: (what, at which thing, x, y, the way they face as a direction)."""
        out = []
        for name, side, at, off, scale, _, _, _ in self.things:
            use = furniture.USE.get(name)
            if not use:
                continue
            w, d, _ = furniture.SHAPES[name]
            seats = [(at, off, 0)]
            if use[1] == "behind":
                seats = [(at, off + d + 0.4, -1)]
            elif use[1] is None:
                seats = [(at, off + d + 0.35, 1)]
            elif name == "table_set":
                seats = [(at + a, off + o, f) for a in (-0.32, 0.32) for o, f in ((0.25, -1), (1.65, 1))]
            elif name == "reading_table":
                seats = [(at + a, off + o, f) for a in (-0.6, 0.0, 0.6) for o, f in ((0.22, -1), (1.68, 1))]
            elif name == "long_table":
                seats = [(at - 1.6 + 0.8 * a, off + o, f) for a in range(5) for o, f in ((0.3, -1), (1.9, 1))]
            elif name in ("pew", "bench", "school_desk", "sofa", "settle"):
                n = {"pew": 4, "school_desk": 2}.get(name, 2)
                seats = [(at - w / 2 + w * (i + 0.5) / n, off + use[1], use[2]) for i in range(n)]
            else:
                seats = [(at, off + use[1], use[2])]
            for a, o, facing in seats:
                x, y = self.spot(side, a, o)
                # To be got at from the floor: from a step away.
                i, j = self.cell((x, y))
                near = 5 if use[0] != "work" or use[1] not in (None, "behind") else 1
                if not any((i + di, j + dj) in self.seen for di in range(-near, near + 1) for dj in range(-near, near + 1)):
                    continue
                fx, fy = {"front": (0, -1), "back": (0, 1), "left": (-1, 0), "right": (1, 0)}[side]       # towards the wall
                out.append((use[0], name, x, y, (fx * facing, fy * facing) if facing else (fx, fy)))
        return out


# ---------------------------------------------------------------- the register

class Places:
    def __init__(self, town, B):
        self.T, self.B = town, B
        self.places, self.things, self.squares, self.ids = [], [], {}, set()
        self.openings = []          # doors in the walls of landmarks: no window goes there
        self.streets = {}
        for el in town.osm.by_id.values():
            name = el.get("tags", {}).get("name")
            if el["type"] == "way" and name and "highway" in el["tags"] and el.get("geometry") and name not in B.ERA["laterStreets"]["names"]:
                self.streets.setdefault(name, []).append(town.osm.line(el))
        self.near_areas = [(B.project(*a["at"]), a["title"]) for a in B.ERA["areas"] + B.ERA["quarters"]["list"] + B.ERA["farms"]]

    def mesh(self, pt):
        B, half = self.B, self.B.HALF
        key = int((pt[0] + half) // SQUARE), int((pt[1] + half) // SQUARE)
        if key not in self.squares:
            self.squares[key] = B.Mesh(f"rooms_{key[0]:02d}_{key[1]:02d}", (-half + (key[0] + 0.5) * SQUARE, -half + (key[1] + 0.5) * SQUARE))
            self.squares[key].near = True
        return self.squares[key]

    def street(self, pt):
        """The street of today's map a door is on, how far along it, and on which side. Outside the town of the 1880s
        those are suburbs: there it has none."""
        if not self.T.in_town(pt):
            return None, pt[0], 0
        best = None
        for name, lines in self.streets.items():
            for line in lines:
                if min(p[0] for p in line) > pt[0] + 90.0 or max(p[0] for p in line) < pt[0] - 90.0:
                    continue
                for a, b in zip(line, line[1:]):
                    dx, dy = b[0] - a[0], b[1] - a[1]
                    length2 = dx * dx + dy * dy
                    if not length2:
                        continue
                    t = min(1.0, max(0.0, ((pt[0] - a[0]) * dx + (pt[1] - a[1]) * dy) / length2))
                    d = math.hypot(a[0] + dx * t - pt[0], a[1] + dy * t - pt[1])
                    if best is None or d < best[0]:
                        best = (d, name, (dx, dy))
        if best is None or best[0] > 90.0:
            return None, 0.0, 0
        _, name, (dx, dy) = best
        if abs(dx) > abs(dy):       # numbered from the south, or from the west
            dx, dy = (dx, dy) if dx > 0 else (-dx, -dy)
        else:
            dx, dy = (dx, dy) if dy > 0 else (-dx, -dy)
        length = math.hypot(dx, dy)
        line = min(self.streets[name], key=lambda l: min(math.dist(p, pt) for p in l))
        middle = min(line, key=lambda p: math.dist(p, pt))
        side = 1 if (pt[0] - middle[0]) * -dy + (pt[1] - middle[1]) * dx > 0 else 0
        return name, (pt[0] * dx + pt[1] * dy) / length, side

    def home_kind(self, at, size, key):
        """What a house that is no trade's is: by the part of the town and its size (places_1880.json, homes)."""
        B, T = self.B, self.T
        north, east = at[0] - T.centre[0], at[1] - T.centre[1]
        if not T.in_town(at):
            part = "outer"
        elif east < -150.0 and north < 330.0:       # Fjärdingen, west of the river
            part = "learned"
        elif math.hypot(north, east) < 330.0:
            part = "centre"
        else:
            part = "working"
        for most, share in HOMES[part]:
            if size <= most:
                break
        pick = B.stable(("home", key)) % sum(share.values())
        for kind, weight in share.items():
            pick -= weight
            if pick < 0:
                return kind

    def add(self, kind_id, title, english, frame, F, D, dx, high, source, key, locked, front_door, out_of, given=True):
        """Lays a house out, furnishes it and puts it in the register. frame: its inside; F, D: how wide and deep that is;
        dx: where along the front the door is; high: how high its rooms are."""
        B, kind = self.B, KINDS[kind_id]
        rooms = plan(kind, F, D, dx)
        mesh = self.mesh(frame.world(0.0, D / 2))
        self.walls(mesh, frame, rooms, F, D, high)
        # A lamp for every so many metres of the house. Its light goes through the walls between rooms, not the outer ones.
        apart, up = (14.0, min(high - 0.4, 5.5)) if high > 4.0 else (7.5, high - 0.4)
        for xa, xb in cut(-F / 2, F / 2, apart):
            for ya, yb in cut(0.0, D, apart):
                self.T.lights.append({"location": frame.ue((xa + xb) / 2, (ya + yb) / 2, up), "radius": int(apart * 150), "intensity": int(9000 * (up / 2.6) ** 2)})
        used, seats, record = collections.Counter(), collections.Counter(), []
        def furnished(index, first=()):
            """The room with its things in it, arranged anew until what it is for (the first of its things) has a place."""
            wanted, best = list(first) + ROOMS[rooms[index].kind]["props"], None
            chief = wanted[0].partition("/")[0] if wanted else None
            for n in range(12):
                fill = Furnish(rooms[index], dx if index == 0 else None, B.stable((key, index, n) if n else (key, index)), tight=n >= 6)
                if not fill.fill(wanted):
                    raise RuntimeError(f"{title}: one cannot walk through its {rooms[index].kind}")
                there = any(t[0] == chief for t in fill.things) if chief not in furniture.USE else any(use[1] == chief for use in fill.uses())
                if there or not wanted:
                    return fill
                best = best or fill
            return best
        fills = [furnished(index) for index in range(len(rooms))]
        # Everybody's home has a bed, if it leaves room for little else.
        for home in dict.fromkeys(room.home for room in rooms if room.home):
            its = [i for i, room in enumerate(rooms) if room.home == home]
            def sleeps():
                return any(use[1] in furniture.SLEEPS and use[1] != "settle" for i in its for use in fills[i].uses())
            for i in reversed(its):
                if not sleeps() and rooms[i].kind not in ("passage", "entrance"):
                    fills[i] = furnished(i, ("bed/wall",))
        # A narrow room with a door in every wall may have no place for a bed: then it is not a bedroom.
        for i, room in enumerate(rooms):
            chief = ROOMS[room.kind]["props"][0].partition("/")[0] if ROOMS[room.kind]["props"] else None
            if chief in furniture.SLEEPS and not any(use[1] in furniture.SLEEPS for use in fills[i].uses()):
                room.kind = "store"
                fills[i] = furnished(i)
        for index, room in enumerate(rooms):
            used[room.kind] += 1
            room.id = room.kind.replace("_", "-") + (f"-{used[room.kind]}" if used[room.kind] > 1 else "")
        for index, (room, fill) in enumerate(zip(rooms, fills)):
            spots, count = [], collections.Counter()
            for name, side, at, out, scale, _, _, _ in fill.things:
                self.thing(mesh, frame, fill, name, side, at, out, scale)
                x, y = fill.spot(side, at, out)
                fx, fy = {"front": (0, 1), "back": (0, -1), "left": (1, 0), "right": (-1, 0)}[side]
                self.things.append([name, *frame.ue(x, y), frame.yaw(fx, fy)])
            for use, name, x, y, face in fill.uses():
                count[name] += 1
                spots.append({"id": f"{room.id}-{name.replace('_', '-')}-{count[name]}", "use": use, "thing": name, "at": frame.ue(x, y), "yaw": frame.yaw(*face)})
                seats[use] += 1
                if name in furniture.SLEEPS and count[name] % (2 if name == "settle" else 1) == 0:
                    spots[-1]["sleeps"] = furniture.SLEEPS[name]
            entry = {"id": room.id, "kind": room.kind, "tag": ROOMS[room.kind]["tag"], "name": ROOMS[room.kind]["name"], "at": frame.ue(*room.middle()),
                     "sizeCm": [round((room.x1 - room.x0) * 100), round((room.y1 - room.y0) * 100)]}
            if room.home:
                entry["home"] = room.home
            if room.parent:
                gate = next(g for g in room.gates if g[4] is room.parent)
                entry["from"], entry["doorway"] = room.parent.id, frame.ue(gate[0], gate[1])
            entry["spots"] = spots
            record.append(entry)
        homes = collections.OrderedDict()
        for entry in record:
            if entry.get("home"):
                home = homes.setdefault(entry["home"], {"id": entry["home"], "rooms": [], "sleeps": 0})
                home["rooms"].append(entry["id"])
                home["sleeps"] += sum(s.get("sleeps", 0) for s in entry["spots"])
        # A study or a kitchen where nobody sleeps is nobody's home.
        for home in [h for h in homes.values() if not h["sleeps"] and kind["group"] != "homes"]:
            del homes[home["id"]]
            for entry in record:
                if entry.get("home") == home["id"]:
                    del entry["home"]
        street, along, side = self.street(front_door)
        place = {"id": None, "kind": kind_id, "name": title, "english": english or kind["en"], "group": kind["group"], "tag": kind["tag"], "ownerRole": kind["owner"],
                 "street": street, "near": min(self.near_areas, key=lambda a: math.dist(a[0], front_door))[1], "inTown": self.T.in_town(front_door), "locked": bool(locked), "hours": kind["hours"], "posts": kind["posts"],
                 "door": frame.ue(dx, 0.0), "outside": [int(round(v)) for v in B.Town.ue(*out_of, self.T.terrain.at(*out_of))], "yaw": frame.yaw(0, -1),
                 "source": source, "homes": list(homes.values()), "rooms": record}
        if kind.get("rank"):
            place["rank"] = kind["rank"]
        place["_order"], place["_given"] = (street or "", side, along), given
        self.places.append(place)
        self.T.count("rooms", len(record))
        self.T.count("places registered")

    def walls(self, mesh, frame, rooms, F, D, high):
        """The walls between the rooms, each with its opening, and light panes where the outer walls have windows."""
        gates = {}
        for room in rooms:
            for x, y, w, along, other in room.gates:
                gates[frozenset((id(room), id(other)))] = (x, y, w, along)
        for i, a in enumerate(rooms):
            for b in rooms[i + 1:]:
                wall = shared(a, b)
                if not wall:
                    continue
                x0, y0, x1, y1, along = wall
                gate = gates.get(frozenset((id(a), id(b))))
                lo, hi = (x0, x1) if along == "x" else (y0, y1)
                def part(p, q, z0, z1):
                    if q - p < 0.02:
                        return
                    if along == "x":
                        frame.box(mesh, p, q, y0 - WALL / 2, y0 + WALL / 2, z0, z1, C_ROOM, True)
                    else:
                        frame.box(mesh, x0 - WALL / 2, x0 + WALL / 2, p, q, z0, z1, C_ROOM, True)
                if not gate:
                    part(lo - WALL / 2, hi + WALL / 2, 0.0, high)
                    continue
                at = gate[0] if along == "x" else gate[1]
                if gate[2] >= hi - lo - 0.05:       # the lobby into the passage: no wall
                    continue
                part(lo - WALL / 2, at - gate[2] / 2, 0.0, high)
                part(at + gate[2] / 2, hi + WALL / 2, 0.0, high)
                part(at - gate[2] / 2, at + gate[2] / 2, GATE_H, high)
        for room in rooms:
            for on, lo, hi, at, along in ((abs(room.y1 - D) < 0.01, room.x0, room.x1, D - 0.02, "x"), (abs(room.x0 + F / 2) < 0.01, room.y0, room.y1, -F / 2, "y"), (abs(room.x1 - F / 2) < 0.01, room.y0, room.y1, F / 2 - 0.02, "y")):
                if not on or hi - lo < 1.6:
                    continue
                for a, b in cut(lo, hi, 2.6):
                    m = (a + b) / 2
                    if along == "x":
                        frame.box(mesh, m - 0.45, m + 0.45, at, at + 0.02, 1.0, 2.3, C_PANE)
                    else:
                        frame.box(mesh, at, at + 0.02, m - 0.45, m + 0.45, 1.0, 2.3, C_PANE)

    def thing(self, mesh, frame, fill, name, side, at, out, scale):
        for a0, a1, o0, o1, z0, z1, colour in furniture.SHAPES[name][2]:
            frame.box(mesh, *fill.span(side, at + a0 * scale, at + a1 * scale, out + o0, out + o1), z0, z1, colour, with_bottom=z0 > 1.5)

    def house(self, rect, door, middle, normal, kind_id, title, english, source, key, locked, high=None, given=True):
        """A house built by Town.shell."""
        B, side, floor = self.B, door[0], door[1]
        along = rect.a if side < 2 else rect.b
        half, deep = (rect.L, rect.W) if side < 2 else (rect.W, rect.L)
        inward = (-normal[0], -normal[1])
        origin = (middle[0] + inward[0] * B.WALL_T / 2, middle[1] + inward[1] * B.WALL_T / 2)
        frame = Frame(B, origin, along, inward, floor)
        out_of = (middle[0] + normal[0] * 1.5, middle[1] + normal[1] * 1.5)
        self.add(kind_id, title, english, frame, 2 * half - 2 * B.WALL_T, 2 * deep - 2 * B.WALL_T, 0.0, high or B.ROOM_H, source, key, locked, middle, out_of, given)

    # ---- landmarks: rooms inside a building of any outline

    def carve(self, poly, index, kind, west):
        """The largest room that can be put behind a door in one of a building's walls: (score, edge, how far along it,
        Frame at the outer wall, how deep the way in is, x0, x1, depth, floor, ground) or None."""
        B, T = self.B, self.T
        sign = 1.0 if B.area2(poly) > 0 else -1.0
        most = (18.0, 62.0) if west else (44.0, 30.0)
        best = None
        edges = sorted(range(len(poly)), key=lambda i: -math.dist(poly[i], poly[(i + 1) % len(poly)]))[:14]
        for i in edges:
            a, b = poly[i], poly[(i + 1) % len(poly)]
            length = math.dist(a, b)
            if length < 2.4:
                continue
            along = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
            normal = (along[1] * sign, -along[0] * sign)
            inward = (-normal[0], -normal[1])
            for share in (0.5, 0.25, 0.75) if length > 14.0 else (0.5,):
                s = length * share
                door = (a[0] + along[0] * s, a[1] + along[1] * s)
                front, further = [(door[0] + normal[0] * d, door[1] + normal[1] * d) for d in (1.5, 5.0)]
                if not T.in_map(front, 20) or T.built_on(front, index) or T.built_on(further, index):
                    continue
                ground = T.terrain.at(*front)
                def at(x, y):
                    return door[0] + along[0] * x + inward[0] * y, door[1] + along[1] * x + inward[1] * y
                def free(x0, x1, y0, y1):
                    m = 0.45
                    ring = [at(x0 - m, y0 - m), at(x1 + m, y0 - m), at(x1 + m, y1 + m), at(x0 - m, y1 + m)]
                    return all(B.inside(p, poly) for p in B.every(ring + ring[:1], 1.5))
                for y0 in (0.5, 1.5, 3.0, 5.0):
                    if not free(-1.5, 1.5, y0, y0 + 3.0) or not free(-0.5, 0.5, 0.5, y0 + 1.0):
                        continue
                    x0, x1, y1, grows = -1.5, 1.5, y0 + 3.0, True
                    for step in (2.0, 0.5):
                        grows = True
                        while grows:
                            grows = False
                            if y1 - y0 + step <= most[1] and free(x0, x1, y0, y1 + step):
                                y1, grows = y1 + step, True
                            if x1 - x0 + step <= most[0] and free(x0 - step, x1, y0, y1):
                                x0, grows = x0 - step, True
                            if x1 - x0 + step <= most[0] and free(x0, x1 + step, y0, y1):
                                x1, grows = x1 + step, True
                    low, high = T.terrain.over([at(x0 + (x1 - x0) * p / 6.0, y0 + (y1 - y0) * q / 6.0) for p in range(7) for q in range(7)] + [door])
                    floor = high + 0.08
                    rise = floor - ground
                    if rise < -0.1 or rise > 2.6:
                        break
                    road = T.nearest_road(door, 60.0)
                    score = min(700.0, (x1 - x0) * (y1 - y0)) * (1.0 if road and road[0] < 25.0 else 0.7 if road else 0.4) * (1.0 - rise * 0.15)
                    if west:
                        score *= 1.0 + 3.0 * max(0.0, -normal[1])
                    if best is None or score > best[0]:
                        best = (score, i, s, door, along, normal, y0, x0, x1, y1 - y0, floor, ground)
                    break
        return best

    def landmark(self, mesh, poly, index, mark, top, key, wall_colour, roof_colour):
        """A landmark's walls with a door in one of them and rooms behind it. False if there is no room for any."""
        B, T, kind = self.B, self.T, KINDS[mark["kind"]]
        found = self.carve(poly, index, kind, mark["kind"] == "church")
        if not found:
            print(f"  no way into {mark['title']}")
            return False
        _, edge, s, door, along, normal, way, x0, x1, deep, floor, ground = found
        inward, half, foot = (-normal[0], -normal[1]), B.DOOR_W / 2, T.terrain.over(poly)[0] - 1.0
        mesh.extrude(poly, foot, top, wall_colour, roof_colour, skip=edge)
        a, b = poly[edge], poly[(edge + 1) % len(poly)]
        length = math.dist(a, b)
        def wall(p, q, z0, z1):
            u, v = (a[0] + along[0] * p, a[1] + along[1] * p), (a[0] + along[0] * q, a[1] + along[1] * q)
            mesh.quad((*u, z0), (*v, z0), (*v, z1), (*u, z1), (*normal, 0), wall_colour)
        wall(0.0, s - half, foot, top)
        wall(s + half, length, foot, top)
        wall(s - half, s + half, floor + B.DOOR_H, top)
        wall(s - half, s + half, foot, floor)
        # The way in, through the thickness of the wall, and the rooms' own floor, ceiling and walls.
        high = min(kind.get("high", 3.0), top - floor - 0.6)
        out = Frame(B, door, along, inward, floor)
        out.box(mesh, -half, half, 0.0, way, -0.2, 0.0, B.C_FLOOR)
        out.box(mesh, -half, half, 0.02, way, B.DOOR_H, B.DOOR_H + 0.1, B.C_INSIDE, True)
        for p in (-half - 0.08, half):
            out.box(mesh, p, p + 0.08, 0.02, way, 0.0, B.DOOR_H, B.C_INSIDE)
        F, mid = x1 - x0, (x0 + x1) / 2
        inside = Frame(B, out.world(mid, way), along, inward, floor)
        inside.box(mesh, -F / 2, F / 2, 0.0, deep, -0.2, 0.0, B.C_FLOOR)
        inside.box(mesh, -F / 2, F / 2, 0.0, deep, high, high + 0.2, B.C_INSIDE, True)
        for p, q, u, v in ((-F / 2 - 0.1, F / 2 + 0.1, deep, deep + 0.1), (-F / 2 - 0.1, -F / 2, 0.0, deep), (F / 2, F / 2 + 0.1, 0.0, deep), (-F / 2 - 0.1, -mid - half, -0.1, 0.0), (-mid + half, F / 2 + 0.1, -0.1, 0.0)):
            inside.box(mesh, p, q, u, v, 0.0, high, B.C_INSIDE)
        inside.box(mesh, -mid - half, -mid + half, -0.1, 0.0, B.DOOR_H, high, B.C_INSIDE, True)
        # Steps up to it.
        rise = floor - ground
        steps = max(0, math.ceil((rise - 0.12) / 0.17))
        if steps:
            out.box(mesh, -1.1, 1.1, -0.9, 0.0, -rise - 1.0, 0.0, B.C_BRIDGE)
        for i in range(1, steps):
            out.box(mesh, -1.1, 1.1, -0.9 - 0.32 * i, -0.9 - 0.32 * (i - 1), -rise - 1.0, -rise * i / steps, B.C_BRIDGE)
        T.hang_door(door, along, normal, floor, mark["title"], mark.get("locked", False))
        self.openings.append((door[0] + normal[0] * 0.04, door[1] + normal[1] * 0.04))
        clear = 1.5 if not steps else 1.4 + 0.32 * steps
        self.add(mark["kind"], mark["title"], mark["subtitle"], inside, F, deep, -mid, high, key, key, mark.get("locked", False), door, (door[0] + normal[0] * clear, door[1] + normal[1] * clear))
        return True

    # ---- output

    def finish(self):
        """Names the homes by their street and a number, and gives every place its id."""
        homes = collections.defaultdict(list)
        for place in self.places:
            if not place["_given"]:
                homes[place["_order"][:2] if place["street"] else (place["near"], place["inTown"])].append(place)
        for (where, side), some in homes.items():
            for i, place in enumerate(sorted(some, key=lambda p: p["_order"][2])):
                place["name"] = f"{where} {2 * i + 1 + side}" if place["street"] else f"{'Huset' if side else 'Stugan'} vid {where} {i + 1}"
        for place in self.places:
            name = base = slug(place["name"])
            n = 2
            while name in self.ids:
                name, n = f"{base}-{n}", n + 1
            self.ids.add(name)
            place["id"] = name
            del place["_order"], place["_given"]
        self.places.sort(key=lambda p: (p["group"] == "homes", p["group"], p["kind"], p["id"]))

    def write(self, out, data, docs):
        self.finish()
        with open(os.path.join(data, "places.json"), "w", encoding="utf-8", newline="\n") as f:
            f.write('{"note": "Made by Scripts/Uppsala/town_places.py: change places_1880.json and uppsala_1880.json, not this. Positions in L_Uppsala, centimetres.",\n"places": [\n')
            f.write(",\n".join(json.dumps(p, ensure_ascii=False, separators=(",", ":")) for p in self.places))
            f.write("\n]}\n")
        with open(os.path.join(out, "things.json"), "w", encoding="utf-8") as f:
            json.dump(self.things, f, separators=(",", ":"))
        self.write_doc(docs)

    def write_doc(self, path):
        by = collections.defaultdict(list)
        for p in self.places:
            by[p["kind"]].append(p)
        sleeps = lambda some: sum(h["sleeps"] for p in some for h in p["homes"])
        homes = [p for p in self.places if p["group"] == "homes"]
        lines = ["# The places of Uppsala", "",
                 "Made by `Scripts/Uppsala/town_places.py` each time the town is built: change `places_1880.json` (the kinds) and `uppsala_1880.json` (the trades and landmarks), not this page. The register itself is `VaesenGame/Data/Uppsala/places.json`.", "",
                 f"{len(self.places)} places that can be entered, with {sum(len(p['rooms']) for p in self.places)} rooms: {len(self.places) - len(homes)} of a trade, an office or the like, and {len(homes)} houses that are homes only. "
                 f"{sum(len(p['homes']) for p in self.places)} households have a home of their own in them, with beds for {sleeps(self.places)} people. {sum(sum(p['posts'].values()) for p in self.places)} posts to fill.", "",
                 "Streets are those of today's map; house numbers and most names are invented.", "", "## Trades, offices and institutions", "",
                 "| Kind | Name | What | Street | Near | Rooms | Works there |", "|---|---|---|---|---|---|---|"]
        for p in self.places:
            if p["group"] == "homes":
                continue
            posts = ", ".join(f"{n} {r}" if n > 1 else r for r, n in p["posts"].items())
            lines.append(f"| {KINDS[p['kind']]['en']} | {p['name']}{' (locked)' if p['locked'] else ''} | {p['english']} | {p['street'] or ''} | {p['near']} | {len(p['rooms'])} | {posts} |")
        lines += ["", "## Homes", "", "| Kind | Houses | Households | Beds for | Of them locked |", "|---|---|---|---|---|"]
        for kind, some in sorted(by.items(), key=lambda k: -len(k[1])):
            if KINDS[kind]["group"] == "homes":
                lines.append(f"| {KINDS[kind]['en']} | {len(some)} | {sum(len(p['homes']) for p in some)} | {sleeps(some)} | {sum(p['locked'] for p in some)} |")
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(lines) + "\n")
