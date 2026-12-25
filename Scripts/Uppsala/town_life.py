"""What makes the town look lived in, beyond its houses: trees, street lamps, windows that light up, flags, washing and
shop signs in the wind, boats, waterfowl, bats, moths, mist, rain, a mill wheel, a train and a steamboat, more animals,
and the places sounds come from.

Called by BuildUppsalaData.py when the town itself stands: build(town, builder) with the Town and that module. Nearly
all of it is meshes that a material moves (CreateUppsalaGreybox.py makes the materials from town.json's "looks"), told
the time of day and the weather through a material parameter collection by AVaesenTownAmbience. None of it runs on a
server, apart from the animals.

A corner of these meshes carries numbers in its colour, as the look it is shown with needs them:
    sway      red, green, blue: its colour; alpha: how much it moves in the wind (0 where it is fastened)
    bob       red, green, blue: its colour; alpha: its own number (boats rock out of step)
    windows   alpha: how late the window stays lit (0: never lit)
    flock     see Town.flock in BuildUppsalaData.py
"""
import math
import os
import random
import struct

import town_plants
from town_plants import there

WIND = None     # set from the builder


class Life:
    def __init__(self, town, builder):
        self.T, self.B = town, builder
        self.tiles = {}
        self.single = {}
        self.dice = random.Random(1882)
        T = town
        T.looks = getattr(T, "looks", {})
        T.lamps, T.sounds, T.movers, T.spinners, T.flames = [], [], [], [], []
        self.water = []
        for poly, is_river in T.water:
            ns, es = [p[0] for p in poly], [p[1] for p in poly]
            self.water.append((poly, is_river, min(ns), max(ns), min(es), max(es)))

    # ---- helpers

    def mesh(self, name, look, collide=False):
        """One mesh for the whole map."""
        if name not in self.single:
            made = self.B.Mesh(name, (0.0, 0.0), collide)
            made.look = look
            self.single[name] = made
        return self.single[name]

    def tile(self, prefix, look, pt):
        """One mesh per 252 m square, as the houses have."""
        B = self.B
        key = (prefix, int((pt[0] + B.HALF) // B.TILE), int((pt[1] + B.HALF) // B.TILE))
        if key not in self.tiles:
            origin = (-B.HALF + (key[1] + 0.5) * B.TILE, -B.HALF + (key[2] + 0.5) * B.TILE)
            made = B.Mesh(f"{prefix}_{key[1]:02d}_{key[2]:02d}", origin, False)
            made.look = look
            self.tiles[key] = made
        return self.tiles[key]

    @staticmethod
    def tri(mesh, corners, out):
        """A triangle with a colour (and alpha) at each corner, lit as facing out."""
        (p0, c0), (p1, c1), (p2, c2) = corners
        ux, uy, uz = p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2]
        vx, vy, vz = p2[0] - p0[0], p2[1] - p0[1], p2[2] - p0[2]
        nx, ny, nz = uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx
        length = math.sqrt(nx * nx + ny * ny + nz * nz)
        if length < 1e-9:
            return
        nx, ny, nz = nx / length, ny / length, nz / length
        if nx * out[0] + ny * out[1] + nz * out[2] > 0:
            p1, c1, p2, c2 = p2, c2, p1, c1
        else:
            nx, ny, nz = -nx, -ny, -nz
        on, oe = mesh.origin
        for p, c in ((p0, c0), (p1, c1), (p2, c2)):
            mesh.data += struct.pack("<6f4B", (p[0] - on) * 100.0, (p[1] - oe) * 100.0, p[2] * 100.0, nx, ny, nz, *c)
        mesh.count += 3

    def quad(self, mesh, a, b, c, d, out):
        self.tri(mesh, (a, b, c), out)
        self.tri(mesh, (a, c, d), out)

    def on_water(self, pt, grow=0.0):
        for poly, _, n0, n1, e0, e1 in self.water:
            if n0 - grow <= pt[0] <= n1 + grow and e0 - grow <= pt[1] <= e1 + grow and self.B.inside(pt, poly):
                return True
        return False

    def ground(self, pt):
        """The colour the ground is painted in there."""
        B = self.B
        x, y = int((pt[1] + B.HALF) * B.TEX_S), int((B.HALF - pt[0]) * B.TEX_S)
        if not (0 <= x < B.TEX and 0 <= y < B.TEX):
            return None
        i = (y * B.TEX + x) * 4
        return tuple(self.T.canvas.buf[i:i + 3])

    def free(self, pt, streets=False):
        """Open ground: not a house, not water, and (unless asked) not a street."""
        if not self.T.in_map(pt, 10) or self.T.built_on(pt) or self.on_water(pt):
            return False
        return streets or self.ground(pt) not in (self.B.C_STREET, self.B.C_SQUARE, self.B.C_ROAD, self.B.C_RAIL, self.B.C_WATER)

    def post(self, pt, z, tall, thick=0.07, colour=(52, 50, 48)):
        rect = self.B.Rect(pt, (1.0, 0.0), thick, thick)
        self.T.tile(pt).box(rect, -thick, thick, -thick, thick, z - 0.3, z + tall, colour)

    # ---- trees

    def tree(self, pt, spruce):
        T, B, dice = self.T, self.B, self.dice
        z = T.terrain.at(*pt)
        crowns = self.tile("crowns", "sway", pt)
        if spruce:
            tall, wide, bole = dice.uniform(9.0, 15.0), dice.uniform(1.8, 2.6), 1.6
            shade = dice.uniform(0.8, 1.1)
            colour = tuple(int(c * shade) for c in (40, 72, 48))
        else:
            tall, wide, bole = dice.uniform(7.0, 12.0), dice.uniform(2.6, 4.4), dice.uniform(2.2, 3.4)
            # October: most leaves still green, many turned.
            colour = dice.choice(((74, 106, 52), (92, 118, 54), (150, 138, 52), (168, 120, 44), (120, 128, 56), (84, 100, 48)))
        turn = dice.uniform(0.0, math.pi)
        T.count("trees")
        models = self.models["conifer" if spruce else "broadleaf"]
        if models:
            # Any model whose own height is about right. The post stays inside its trunk, which may lean: it is what players walk into.
            tall *= 1.5 if spruce else 1.7
            near = [model for model in models if 0.72 < tall / model[1] < 1.3] or [min(models, key=lambda model: abs(model[1] - tall))]
            path, height = near[B.stable(("tree", round(pt[0], 1), round(pt[1], 1))) % len(near)]
            self.post(pt, z, 1.5, 0.07, (74, 58, 44))
            T.trees.setdefault(path, []).append(T.ue(pt[0], pt[1], z) + [round(math.degrees(turn) * 2.0, 1), round(tall / height, 3)])
            return
        self.post(pt, z, bole + 1.0, 0.16 if spruce else 0.22, (74, 58, 44))
        ring = [(pt[0] + math.cos(turn + i * math.pi / 3) * wide, pt[1] + math.sin(turn + i * math.pi / 3) * wide) for i in range(6)]
        low = z + bole
        waist = low + (0.0 if spruce else (tall - bole) * 0.4)
        top = (pt[0], pt[1], z + tall)
        dark = tuple(int(c * 0.72) for c in colour)
        for i in range(6):
            a, b = ring[i], ring[(i + 1) % 6]
            out = ((a[0] + b[0]) / 2 - pt[0], (a[1] + b[1]) / 2 - pt[1], 0.6)
            self.tri(crowns, (((a[0], a[1], waist), colour + (90,)), ((b[0], b[1], waist), colour + (90,)), (top, colour + (255,))), out)
            under = (pt[0], pt[1], low - (0.0 if spruce else 0.3))
            self.tri(crowns, (((a[0], a[1], waist), dark + (90,)), ((b[0], b[1], waist), dark + (90,)), (under, dark + (0,))), (out[0], out[1], -0.8))

    def build_trees(self):
        T, B, dice = self.T, self.B, self.dice
        # Models that are on this computer; a kind without any stays a grey-box shape.
        content = os.path.join(B.ROOT, "VaesenGame", "Content")
        self.models = {kind: [(model["mesh"], model["meters"]) for model in there(content, B.ERA["trees"][kind])] for kind in ("broadleaf", "conifer")}
        T.trees, self.stems = {}, {}
        woods = []
        for el in T.osm.elements:
            tags = el.get("tags", {})
            if tags.get("landuse") == "forest" or tags.get("natural") == "wood":
                woods += [ring for ring in B.Osm.rings(el)]
        def scatter(ring, each, spruce_share, in_town):
            ns, es = [p[0] for p in ring], [p[1] for p in ring]
            for _ in range(int(abs(B.area2(ring)) / 2.0 / each)):
                pt = (dice.uniform(min(ns), max(ns)), dice.uniform(min(es), max(es)))
                if B.inside(pt, ring) and self.free(pt):
                    self.tree(pt, dice.random() < spruce_share)
        for ring in woods:
            self.wood(ring, 105.0)
        for ring in T.islets:
            self.wood(ring, 70.0)
        for ring, *_ in T.green:
            scatter(ring, 260.0, 0.08, True)
        # In the yards of the town, and along its edge.
        ns, es = [p[0] for p in T.park_boundary], [p[1] for p in T.park_boundary]
        placed = 0
        for _ in range(6000):
            if placed >= 700:
                break
            pt = (dice.uniform(min(ns), max(ns)), dice.uniform(min(es), max(es)))
            if B.inside(pt, T.park_boundary) and self.free(pt) and not T.built_on((pt[0] + 3, pt[1])) and not T.built_on((pt[0] - 3, pt[1])) \
                    and not T.built_on((pt[0], pt[1] + 3)) and not T.built_on((pt[0], pt[1] - 3)):
                self.tree(pt, False)
                placed += 1
        self.trees_by_the_river()

    def wood(self, ring, each):
        """
        A wood of pine and spruce, with birch and aspen where there is light: at its edge and in spots of their own. The trees
        keep a few metres from each other, but for the glades. each: square metres a tree.
        """
        T, B, dice = self.T, self.B, self.dice
        ns, es = [p[0] for p in ring], [p[1] for p in ring]
        low, high = (max(min(ns), -B.HALF), max(min(es), -B.HALF)), (min(max(ns), B.HALF), min(max(es), B.HALF))
        if low[0] >= high[0] or low[1] >= high[1]:
            return
        for _ in range(int((high[0] - low[0]) * (high[1] - low[1]) / each * 1.7)):
            pt = (dice.uniform(low[0], high[0]), dice.uniform(low[1], high[1]))
            glade = math.sin(pt[0] * 0.031 + 0.7) + math.sin(pt[1] * 0.027 + 1.9) + 0.6 * math.sin((pt[0] + pt[1]) * 0.071)
            if glade > 1.35 or not B.inside(pt, ring) or not self.free(pt):
                continue
            cell = (int(pt[0] // 5), int(pt[1] // 5))
            if any(math.dist(pt, other) < 4.6 for i in (-1, 0, 1) for j in (-1, 0, 1) for other in self.stems.get((cell[0] + i, cell[1] + j), ())):
                continue
            self.stems.setdefault(cell, []).append(pt)
            edge = any(not B.inside((pt[0] + 11.0 * math.cos(k * math.pi / 3), pt[1] + 11.0 * math.sin(k * math.pi / 3)), ring) for k in range(6))
            self.tree(pt, dice.random() < (0.45 if edge or glade > 0.9 else 0.86))

    def trees_by_the_river(self):
        """A loose row on the river's open banks, in twos and threes with gaps for the light. Dice of its own, so that the rest of the town stays as it was."""
        T, B, dice, kept = self.T, self.B, random.Random(1877), self.dice
        self.dice = dice
        for poly, is_river, *_ in self.water:
            if not is_river:
                continue
            ahead = 0.0
            for i in range(len(poly)):
                a, b = poly[i], poly[(i + 1) % len(poly)]
                length = math.hypot(b[0] - a[0], b[1] - a[1])
                if length < 0.5:
                    continue
                along = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
                out = (-along[1], along[0])
                if B.inside(((a[0] + b[0]) / 2 + out[0] * 0.4, (a[1] + b[1]) / 2 + out[1] * 0.4), poly):
                    out = (-out[0], -out[1])
                while ahead < length:
                    far = dice.uniform(3.0, 11.0)
                    pt = (a[0] + along[0] * ahead + out[0] * far, a[1] + along[1] * ahead + out[1] * far)
                    ahead += dice.choice((4.0, 5.5, 7.0, 16.0, 26.0))
                    if all(self.free((pt[0] + dn, pt[1] + de)) for dn, de in ((0, 0), (2.5, 0), (-2.5, 0), (0, 2.5), (0, -2.5))) \
                            and not any(T.built_on((pt[0] + 6.0 * math.cos(k * math.pi / 4), pt[1] + 6.0 * math.sin(k * math.pi / 4))) for k in range(8)):
                        self.tree(pt, False)
                ahead -= length
        self.dice = kept

    # ---- street lamps

    def build_lamps(self):
        T, B = self.T, self.B
        glass = self.mesh("lampglass", "glow")
        moths = self.mesh("moths", "moths")
        seen = set()
        warm = (255, 196, 120, 255)
        for segments in T.segments.values():
            for seg in segments:
                if seg in seen:
                    continue
                seen.add(seg)
                a, b = seg
                length = math.hypot(b[0] - a[0], b[1] - a[1])
                if length < 12.0 or not T.in_town(((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)):
                    continue
                ax = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
                side = (-ax[1], ax[0])
                seed = B.stable(("lamp", round(a[0]), round(a[1]), round(b[0]), round(b[1])))
                at = 8.0 + seed % 30
                flip = 1 if seed % 2 else -1
                while at < length - 4.0:
                    pt = (a[0] + ax[0] * at + side[0] * 4.6 * flip, a[1] + ax[1] * at + side[1] * 4.6 * flip)
                    at += 62.0
                    flip = -flip
                    if not self.free(pt, streets=True) or not T.in_town(pt):
                        continue
                    z = T.terrain.at(*pt)
                    self.post(pt, z, 3.3)
                    head = B.Rect(pt, (1.0, 0.0), 0.17, 0.17)
                    ring = [(n, e) for n, e in head.corners()]
                    for i in range(4):
                        p, q = ring[i], ring[(i + 1) % 4]
                        self.quad(glass, ((p[0], p[1], z + 3.3), warm), ((q[0], q[1], z + 3.3), warm), ((q[0], q[1], z + 3.75), warm), ((p[0], p[1], z + 3.75), warm),
                                  ((p[0] + q[0]) / 2 - pt[0], (p[1] + q[1]) / 2 - pt[1], 0))
                    cap = B.Rect(pt, (1.0, 0.0), 0.22, 0.22)
                    T.tile(pt).box(cap, -0.22, 0.22, -0.22, 0.22, z + 3.75, z + 3.85, (52, 50, 48))
                    T.lamps.append(T.ue(pt[0], pt[1], z + 3.5))
                    if seed % 3 == 0:
                        self.flock(moths, (pt[0], pt[1]), z + 3.55, ("moths", len(T.lamps)), 3, 0.0, 0.0, "moths")
                    T.count("street lamps")

    # ---- windows

    def window_row(self, a, b, out, base, top, key, skip_middle):
        """Windows along a wall from a to b, a row to every storey."""
        length = math.hypot(b[0] - a[0], b[1] - a[1])
        if length < 3.2:
            return
        ax = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
        mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
        mesh = self.tile("windows", "windows", mid)
        count = max(1, int((length - 1.2) // 2.6))
        gap = length / count
        storeys = max(1, int((top - base) // 3.0))
        dice = random.Random(self.B.stable(("windows", key, round(a[0], 1), round(a[1], 1))))
        for storey in range(min(storeys, 5)):
            low = base + 1.0 + storey * 3.0
            for i in range(count):
                at = gap * (i + 0.5)
                if storey == 0 and skip_middle and abs(at - length / 2) < 1.4:
                    continue
                # A quarter are never lit; the rest go dark one by one through the evening.
                late = 0 if dice.random() < 0.25 else dice.randint(40, 255)
                c = (26, 30, 36, late)
                if storey == 0 and any(math.hypot(a[0] + ax[0] * at - o[0], a[1] + ax[1] * at - o[1]) < 1.4 for o in self.T.places.openings):
                    continue        # a landmark's door
                p = (a[0] + ax[0] * (at - 0.45) + out[0] * 0.04, a[1] + ax[1] * (at - 0.45) + out[1] * 0.04)
                q = (a[0] + ax[0] * (at + 0.45) + out[0] * 0.04, a[1] + ax[1] * (at + 0.45) + out[1] * 0.04)
                self.quad(mesh, ((p[0], p[1], low), c), ((q[0], q[1], low), c), ((q[0], q[1], low + 1.35), c), ((p[0], p[1], low + 1.35), c), (out[0], out[1], 0))
                self.T.count("windows")

    def build_windows(self):
        T, B = self.T, self.B
        for rect, base, top, enter in T.walls:
            L, W = rect.L, rect.W
            sides = ((rect.at(-L, W), rect.at(L, W), rect.b), (rect.at(-L, -W), rect.at(L, -W), (-rect.b[0], -rect.b[1])),
                     (rect.at(L, -W), rect.at(L, W), rect.a), (rect.at(-L, -W), rect.at(-L, W), (-rect.a[0], -rect.a[1])))
            for a, b, out in sides:
                self.window_row(a, b, out, base, top, rect.c, enter)
        for poly, base, top in T.outlines:
            sign = 1.0 if B.area2(poly) > 0 else -1.0
            for i in range(len(poly)):
                a, b = poly[i], poly[(i + 1) % len(poly)]
                length = math.hypot(b[0] - a[0], b[1] - a[1])
                if length >= 4.0:
                    self.window_row(a, b, ((b[1] - a[1]) * sign / length, -(b[0] - a[0]) * sign / length), base, top, i, False)

    # ---- cloth in the wind

    def cloth(self, origin, along, width, drop, colours, hang, columns=4, loose=255):
        """A sheet from origin along a direction and downwards. hang: fastened along its top (washing, a sign); else
        along its first edge (a flag). colours(i, j) gives each square's colour."""
        mesh = self.tile("cloth", "sway", (origin[0], origin[1]))
        rows = 2
        def corner(i, j):
            p = (origin[0] + along[0] * width * i / columns, origin[1] + along[1] * width * i / columns, origin[2] - drop * j / rows)
            weight = int(loose * (j / rows if hang else i / columns))
            return p, weight
        out = (-along[1], along[0], 0.0)
        for i in range(columns):
            for j in range(rows):
                c = colours(i, j)
                (pa, wa), (pb, wb), (pc, wc), (pd, wd) = corner(i, j), corner(i + 1, j), corner(i + 1, j + 1), corner(i, j + 1)
                self.quad(mesh, (pa, c + (wa,)), (pb, c + (wb,)), (pc, c + (wc,)), (pd, c + (wd,)), out)

    def build_cloth(self):
        T, B, dice = self.T, self.B, self.dice
        # Flags over the buildings that flew one.
        for c, peak, title in T.peaks:
            if not any(word in title for word in ("slott", "Centralstation", "Rådhus", "Universitetshuset", "Gyllencreutz")):
                continue
            self.post(c, peak - 1.0, 9.0, 0.06, (200, 196, 186))
            # The union's flag was blue with a yellow cross (and the union mark, left out here).
            self.cloth((c[0], c[1], peak + 8.0), (math.cos(math.radians(B.WIND)), math.sin(math.radians(B.WIND))), 3.2, 2.0,
                       lambda i, j: (232, 196, 40) if i == 1 else (36, 84, 150), hang=False, columns=5)
            T.count("flags")
        # Washing in the yards.
        ns, es = [p[0] for p in T.boundary], [p[1] for p in T.boundary]
        placed = 0
        for _ in range(5000):
            if placed >= 110:
                break
            pt = (dice.uniform(min(ns), max(ns)), dice.uniform(min(es), max(es)))
            turn = dice.uniform(0.0, math.pi)
            along = (math.cos(turn), math.sin(turn))
            end = (pt[0] + along[0] * 4.5, pt[1] + along[1] * 4.5)
            if not (T.in_town(pt) and self.free(pt) and self.free(end)):
                continue
            z = max(T.terrain.at(*pt), T.terrain.at(*end))
            self.post(pt, T.terrain.at(*pt), 2.1, 0.05, (110, 90, 70))
            self.post(end, T.terrain.at(*end), 2.1, 0.05, (110, 90, 70))
            at = 0.3
            while at < 3.8:
                wide = dice.uniform(0.5, 1.1)
                shade = dice.choice(((226, 224, 214), (204, 206, 210), (190, 178, 160), (150, 160, 178), (214, 200, 190)))
                self.cloth((pt[0] + along[0] * at, pt[1] + along[1] * at, z + 2.0), along, wide, dice.uniform(0.7, 1.2), lambda i, j, s=shade: s, hang=True, columns=2)
                at += wide + 0.15
            placed += 1
            T.count("washing lines")
        # A sign hanging out over the door of every trade.
        for middle, normal, floor, title, trade in T.fronts:
            if not trade:
                continue
            at = (middle[0] + normal[0] * 0.25, middle[1] + normal[1] * 0.25)
            arm = B.Rect((at[0] + normal[0] * 0.45, at[1] + normal[1] * 0.45), normal, 0.5, 0.03)
            T.tile(at).box(arm, -0.5, 0.5, -0.03, 0.03, floor + 3.05, floor + 3.11, (40, 38, 36))
            shade = random.Random(B.stable(("sign", title))).choice(((96, 40, 36), (36, 60, 44), (40, 48, 84), (120, 96, 40), (60, 44, 32)))
            self.cloth((at[0] + normal[0] * 0.1, at[1] + normal[1] * 0.1, floor + 3.0), normal, 0.8, 0.6, lambda i, j, s=shade: s, hang=True, columns=2, loose=110)
            T.count("shop signs")

    # ---- flocks of small things

    def flock(self, mesh, at, z, key, count, spread, tall, look):
        """Small flat things that the look's material flies round where they are put (see Town.flock)."""
        look = self.T.looks[look]
        long, wide = look["longCm"] / 100.0, look["wideCm"] / 100.0
        dice = random.Random(self.B.stable(("flock", key)))
        own = dice.randrange(256)
        for _ in range(count):
            n, e, up = at[0] + dice.gauss(0.0, spread), at[1] + dice.gauss(0.0, spread), z + dice.gauss(0.0, tall)
            one = dice.randrange(256)
            def corner(along, across):
                return ((n + along * long, e + across * wide, up), (int(round((along + 1) * 127.5)), int(round((across + 1) * 127.5)), one, own))
            beak, tail = corner(1.0, 0.0), corner(-0.7, 0.0)
            mesh.raw((beak, corner(-0.25, -1.0), tail))
            mesh.raw((beak, tail, corner(-0.25, 1.0)))

    def define_flocks(self):
        looks = self.T.looks
        def flock(name, long, wide, radius, turns, flap_hz, flap, bob, colour, glow=0.0, gate=None, roost=False):
            looks[name] = {"type": "flock", "longCm": long * 100, "wideCm": wide * 100, "radiusCm": radius * 100, "turns": turns,
                           "flapHz": flap_hz, "flapCm": flap * 100, "bobCm": bob * 100, "colour": colour, "glow": glow, "gate": gate, "roost": roost}
        B = self.B
        flock("birds", B.BIRD_LONG, B.BIRD_WIDE, B.FLOCK_RADIUS, 0.02, 3.0, B.BIRD_WIDE * 0.5, 2.5, (0.012, 0.012, 0.014), roost=True)
        flock("ducks", 0.22, 0.11, 2.5, 0.012, 0.0, 0.0, 0.03, (0.10, 0.07, 0.04))
        flock("swans", 0.5, 0.22, 4.0, 0.007, 0.0, 0.0, 0.03, (0.85, 0.85, 0.82))
        flock("bats", 0.1, 0.2, 22.0, 0.07, 9.0, 0.12, 3.0, (0.01, 0.01, 0.01), gate="Night")
        flock("moths", 0.02, 0.035, 0.4, 0.55, 14.0, 0.02, 0.15, (0.8, 0.75, 0.6), glow=0.6, gate="Night")
        # Lights that have no business being there, some nights.
        flock("wisps", 0.09, 0.09, 6.0, 0.012, 0.0, 0.0, 0.8, (0.5, 0.9, 0.8), glow=14.0, gate="Uncanny")

    # ---- the river

    def banks(self, everywhere=False):
        """Points along the river's banks in and near the town (or all over the map): (bank point, the way into the
        water, the way along the bank, water level)."""
        T, B = self.T, self.B
        found = []
        for poly, is_river, *_ in self.water:
            if not is_river:
                continue
            for i in range(len(poly) - 1):
                a, b = poly[i], poly[i + 1]
                length = math.hypot(b[0] - a[0], b[1] - a[1])
                if length < 6.0:
                    continue
                mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
                if not everywhere and not B.inside(mid, T.park_boundary):
                    continue
                side = (-(b[1] - a[1]) / length, (b[0] - a[0]) / length)
                if not B.inside((mid[0] + side[0] * 2.0, mid[1] + side[1] * 2.0), poly):
                    side = (-side[0], -side[1])
                    if not B.inside((mid[0] + side[0] * 2.0, mid[1] + side[1] * 2.0), poly):
                        continue
                found.append((mid, side, ((b[0] - a[0]) / length, (b[1] - a[1]) / length), T.levels[T.reach(mid[0])]))
        return found

    def build_river(self):
        T, B, dice = self.T, self.B, self.dice
        banks = self.banks()
        dice.shuffle(banks)
        boats, ducks, swans = self.mesh("boats", "bob"), self.mesh("ducks", "ducks"), self.mesh("swans", "swans")
        taken = []
        def clear(pt, room):
            if any(math.hypot(pt[0] - q[0], pt[1] - q[1]) < room for q in taken):
                return False
            taken.append(pt)
            return True
        # Rowing boats moored along the banks.
        for mid, side, along, level in banks:
            if T.stats.get("boats", 0) >= 55:
                break
            at = (mid[0] + side[0] * 1.3, mid[1] + side[1] * 1.3)
            if not self.on_water((at[0] + side[0] * 1.0, at[1] + side[1] * 1.0)) or not clear(at, 22.0):
                continue
            own = dice.randrange(256)
            wood = dice.choice(((120, 92, 62), (96, 76, 54), (150, 128, 96), (70, 86, 74)))
            hull = B.Rect(at, along, 1.7, 0.6)
            inner = B.Rect(at, along, 1.5, 0.45)
            for rect, z0, z1, colour in ((hull, level - 0.15, level + 0.3, wood), (inner, level + 0.3, level + 0.34, tuple(int(c * 0.6) for c in wood))):
                ring = rect.corners()
                top = [((n, e, z1), colour + (own,)) for n, e in ring]
                low = [((n, e, z0), colour + (own,)) for n, e in ring]
                for i in range(4):
                    j = (i + 1) % 4
                    self.quad(boats, low[i], low[j], top[j], top[i], ((ring[i][0] + ring[j][0]) / 2 - at[0], (ring[i][1] + ring[j][1]) / 2 - at[1], 0))
                self.quad(boats, top[0], top[1], top[2], top[3], (0, 0, 1))
            T.count("boats")
        # Ducks in small parties, and swans in pairs.
        taken = []
        for mid, side, along, level in banks:
            at = (mid[0] + side[0] * dice.uniform(5.0, 9.0), mid[1] + side[1] * dice.uniform(5.0, 9.0))
            if not self.on_water(at) or not clear(at, 45.0):
                continue
            if T.stats.get("duck parties", 0) < 26:
                self.flock(ducks, at, level + 0.06, ("ducks", at), dice.randint(3, 7), 1.6, 0.0, "ducks")
                T.count("duck parties")
            elif T.stats.get("swan pairs", 0) < 7:
                self.flock(swans, at, level + 0.1, ("swans", at), 2, 1.5, 0.0, "swans")
                T.count("swan pairs")
        for area in B.ERA["areas"]:
            if "swan" in area["subtitle"].lower():
                at = B.project(*area["at"])
                for poly, is_river, *_ in self.water:
                    if not is_river and B.inside(at, poly):
                        self.flock(swans, at, T.terrain.over(poly)[0] + 0.8, ("swans", "pond"), 4, 3.0, 0.0, "swans")

        # Mist lying on the river, of a morning.
        mist = self.mesh("mist", "mist")
        for poly, is_river, *_ in self.water:
            if not is_river:
                continue
            for lift, grey in ((0.7, 214), (1.6, 226)):
                zs = [T.levels[T.reach(p[0])] + lift for p in poly]
                c = (grey, grey, grey + 6, 255)
                for i, j, k in B.triangulate(poly):
                    self.tri(mist, (((poly[i][0], poly[i][1], zs[i]), c), ((poly[j][0], poly[j][1], zs[j]), c), ((poly[k][0], poly[k][1], zs[k]), c)), (0, 0, 1))

        # The mill's wheel at the upper weir, and the sound of the water at both.
        wheel = B.Mesh("millwheel", (0.0, 0.0), False)
        wheel.place = False
        wood = (104, 82, 58)
        for i in range(8):
            turn = i * math.pi / 4
            c, s = math.cos(turn), math.sin(turn)
            # A paddle out from the hub (the wheel turns about its east-west line: north and up are its plane).
            inner, outer = 0.5, 2.6
            ring_low = [(c * inner - s * 0.06, -0.8, s * inner + c * 0.06), (c * outer - s * 0.06, -0.8, s * outer + c * 0.06),
                        (c * outer + s * 0.06, -0.8, s * outer - c * 0.06), (c * inner + s * 0.06, -0.8, s * inner - c * 0.06)]
            ring_top = [(p[0], 0.8, p[2]) for p in ring_low]
            wheel.solid(ring_low, ring_top, wood, with_bottom=True)
            nxt = turn + math.pi / 4
            rim = [(c * 2.45, -0.9, s * 2.45), (math.cos(nxt) * 2.45, -0.9, math.sin(nxt) * 2.45), (math.cos(nxt) * 2.7, -0.9, math.sin(nxt) * 2.7), (c * 2.7, -0.9, s * 2.7)]
            for y in (-0.9, 0.8):
                low = [(p[0], y, p[2]) for p in rim]
                wheel.solid(low, [(p[0], y + 0.1, p[2]) for p in rim], wood, with_bottom=True)
        self.single["millwheel"] = wheel
        weirs = [B.project(*w) for w in B.ERA["weirs"]]
        for index, at in enumerate(weirs):
            level = T.levels[min(index + 1, len(T.levels) - 1)]
            self.sound("river", at, level + 1.0, mode="loop", radius=140.0, volume=0.8)
        # Beside the water, not in the middle of it: the bank nearest the upper weir.
        near = min(banks, key=lambda b: math.hypot(b[0][0] - weirs[0][0], b[0][1] - weirs[0][1]), default=None)
        if near:
            mid, side, along, level = near
            at = (mid[0] + side[0] * 0.9, mid[1] + side[1] * 0.9)
            T.spinners.append({"mesh": "millwheel", "location": T.ue(at[0], at[1], level + 1.2), "yaw": round(T.bearing(along), 1), "rate": 14.0})
        # And where the Näck would sit, by the lower weir.
        self.sound("fiddle", weirs[-1], T.levels[-1] + 1.0, mode="loop", radius=90.0, volume=0.5, uncanny=True)

    # ---- sounds

    def sound(self, name, at, z, mode, radius, volume=1.0, hours=None, between=None, uncanny=False):
        self.T.sounds.append({"sound": name, "location": self.T.ue(at[0], at[1], z), "mode": mode, "radiusCm": radius * 100.0, "volume": volume,
                              "hours": hours or [], "between": between or [0, 24], "uncanny": uncanny})

    def build_sounds(self):
        T, B = self.T, self.B
        for c, peak, title in T.peaks:
            if "domkyrka" in title:
                # The cathedral strikes the hours over the whole town.
                self.sound("bell_cathedral", c, peak - 20.0, mode="strike", radius=1800.0)
                self.sound("organ", c, peak - 60.0, mode="loop", radius=70.0, volume=0.6, between=[10, 11])
                bats = self.mesh("bats", "bats")
                self.flock(bats, c, peak - 25.0, ("bats", title), 26, 9.0, 4.0, "bats")
            elif "kyrka" in title:
                self.sound("bell_church", c, peak - 4.0, mode="strike", radius=500.0, volume=0.7)
                self.sound("organ", c, peak - 16.0, mode="loop", radius=50.0, volume=0.6, between=[18, 19])
                self.flock(self.mesh("bats", "bats"), c, peak - 5.0, ("bats", title), 12, 6.0, 3.0, "bats")
            elif "slott" in title:
                # The Gunilla bell by the castle: rung at six in the morning and nine at night.
                self.sound("bell_gunilla", c, peak, mode="ring", radius=1400.0, hours=[6, 21])
        for middle, normal, floor, title, trade in T.fronts:
            if not trade:
                continue
            kind = trade.get("subtitle", "").lower()
            inside = (middle[0] - normal[0] * 2.5, middle[1] - normal[1] * 2.5)
            if "smith" in kind or "farrier" in kind:
                self.sound("hammer", inside, floor + 1.2, mode="now_and_then", radius=70.0, between=[7, 18])
                self.sound("fire", inside, floor + 1.0, mode="loop", radius=14.0, volume=0.7)
                T.flames.append({"location": T.ue(inside[0], inside[1], floor + 1.0), "forge": True})
            elif any(word in kind for word in ("inn", "tavern", "hotel", "beer")):
                # Voices and a fiddle from inside, of an evening: a recording, when there is one.
                self.sound("tavern", inside, floor + 1.5, mode="loop", radius=32.0, volume=0.7, between=[17, 24])
                T.flames.append({"location": T.ue(middle[0] + normal[0] * 0.8, middle[1] + normal[1] * 0.8, floor + 2.3), "forge": False})

    # ---- the train and the steamboat

    def chain(self, lines, start):
        """The lines joined end to end into the longest way through this point."""
        nearest = min(range(len(lines)), key=lambda i: min(math.hypot(p[0] - start[0], p[1] - start[1]) for p in lines[i]))
        path = list(lines[nearest])
        left = [line for i, line in enumerate(lines) if i != nearest]
        for _ in range(2):
            grown = True
            while grown:
                grown = False
                end, before = path[-1], path[-2]
                best = None
                for i, line in enumerate(left):
                    for way in (line, line[::-1]):
                        if math.hypot(way[0][0] - end[0], way[0][1] - end[1]) < 1.0 and len(way) > 1:
                            # Straight on, where the line forks.
                            a = (end[0] - before[0], end[1] - before[1])
                            b = (way[1][0] - end[0], way[1][1] - end[1])
                            bend = (a[0] * b[0] + a[1] * b[1]) / (math.hypot(*a) * math.hypot(*b) + 1e-9)
                            if bend > 0.7 and (best is None or bend > best[0]):
                                best = (bend, i, way)
                if best:
                    path += best[2][1:]
                    del left[best[1]]
                    grown = True
            path.reverse()
        return path

    def along(self, path, step, height):
        """The path as points a step apart, on the ground (or at a height), within the map."""
        T = self.T
        out = []
        for a, b in zip(path, path[1:]):
            length = math.hypot(b[0] - a[0], b[1] - a[1])
            for s in range(max(1, int(length // step))):
                t = s / max(1, int(length // step))
                pt = (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)
                if T.in_map(pt, 2):
                    out.append((pt[0], pt[1], height if height is not None else T.terrain.at(*pt) + 0.35))
        return out

    @staticmethod
    def distance_to(points, at):
        """How far along the points the one nearest a place is."""
        best, gone, where = None, 0.0, 0.0
        for i, p in enumerate(points):
            if i:
                gone += math.dist(points[i - 1], p)
            d = math.hypot(p[0] - at[0], p[1] - at[1])
            if best is None or d < best:
                best, where = d, gone
        return where

    def build_movers(self):
        T, B = self.T, self.B
        station = next((c for c, _, title in T.peaks if "Centralstation" in title), None)
        rails = [B.Osm.line(el) for el in T.osm.elements
                 if el["type"] == "way" and el.get("tags", {}).get("railway") == "rail" and not el["tags"].get("service") and not el["tags"].get("tunnel")]
        rails = [line for line in rails if len(line) >= 2]
        if station and rails:
            points = self.along(self.chain(rails, station), 15.0, None)
            if len(points) > 20:
                T.movers.append({"kind": "train", "path": [T.ue(*p) for p in points], "stopAtCm": self.distance_to(points, station) * 100.0,
                                 "speedCms": 1500.0, "stopSeconds": 60.0, "periodSeconds": 660.0, "returns": False, "sound": "whistle"})
                T.count("railway line, m", int(sum(math.dist(a, b) for a, b in zip(points, points[1:]))))
        harbour = next((B.project(*a["at"]) for a in B.ERA["areas"] if "harbour" in a["subtitle"].lower()), None)
        rivers = [B.Osm.line(el) for el in T.osm.elements if el["type"] == "way" and el.get("tags", {}).get("waterway") == "river"]
        rivers = [line for line in rivers if len(line) >= 2]
        if harbour and rivers:
            points = self.along(self.chain(rivers, harbour), 12.0, T.levels[-1] + 0.05)
            # From the south edge of the map up to the harbour, and no further: the weir is above it.
            if points and points[0][0] > points[-1][0]:
                points.reverse()
            reach = self.distance_to(points, harbour)
            kept, gone = [points[0]], 0.0
            for a, b in zip(points, points[1:]):
                gone += math.dist(a, b)
                if gone > reach:
                    break
                kept.append(b)
            if len(kept) > 10 and all(self.on_water((p[0], p[1])) for p in kept[::6]):
                T.movers.append({"kind": "steamboat", "path": [T.ue(*p) for p in kept], "stopAtCm": (reach - 20.0) * 100.0,
                                 "speedCms": 420.0, "stopSeconds": 180.0, "periodSeconds": 1500.0, "returns": True, "sound": "whistle"})
            else:
                print("  no clear water for the steamboat")

    # ---- more animals

    def build_animals(self):
        T, B, dice = self.T, self.B, self.dice
        # Pigeons on the squares.
        for area in B.ERA["areas"]:
            if "torg" not in area["title"].lower():
                continue
            at = B.project(*area["at"])
            for index in range(10):
                spot = (at[0] + dice.uniform(-14, 14), at[1] + dice.uniform(-14, 14))
                if self.free(spot, streets=True):
                    T.animal("pigeon", spot, (area["title"], index))
        # Rats along the quays.
        banks = self.banks()
        dice.shuffle(banks)
        for index, (mid, side, along, level) in enumerate(banks[:18]):
            spot = (mid[0] - side[0] * 2.5, mid[1] - side[1] * 2.5)
            if self.free(spot, streets=True):
                T.animal("rat", spot, index)
        # A horse or two tied up outside the inns.
        for middle, normal, floor, title, trade in T.fronts:
            kind = trade.get("subtitle", "").lower() if trade else ""
            if any(word in kind for word in ("inn", "tavern", "hotel")):
                side = (-normal[1], normal[0])
                for index in range(1 + B.stable(("tied", title)) % 2):
                    spot = (middle[0] + normal[0] * 3.2 + side[0] * (2.4 + index * 1.8), middle[1] + normal[1] * 3.2 + side[1] * (2.4 + index * 1.8))
                    if self.free(spot, streets=True):
                        T.animal("horse", spot, (title, index), tethered=True)
        # Cattle, sheep and horses out on the meadows and the stubble.
        herds = 0
        for _ in range(4000):
            if herds >= 14:
                break
            at = (dice.uniform(-B.HALF + 150, B.HALF - 150), dice.uniform(-B.HALF + 150, B.HALF - 150))
            if T.in_town(at) or self.ground(at) not in (B.C_MEADOW, B.C_FIELD, B.C_STUBBLE) or not self.free(at):
                continue
            kind = ("cow", "sheep", "cow", "sheep", "horse")[herds % 5]
            for index in range(dice.randint(4, 8)):
                spot = (at[0] + dice.uniform(-22, 22), at[1] + dice.uniform(-22, 22))
                if self.free(spot) and self.ground(spot) in (B.C_MEADOW, B.C_FIELD, B.C_STUBBLE):
                    T.animal(kind, spot, (herds, index))
            herds += 1

    # ---- lights that should not be there

    def build_uncanny(self):
        T, B, dice = self.T, self.B, self.dice
        wisps = self.mesh("wisps", "wisps")
        placed = 0
        # Over the wet meadows by the river, outside the town.
        banks = self.banks(everywhere=True)
        dice.shuffle(banks)
        for mid, side, along, level in banks:
            if placed >= 9:
                break
            at = (mid[0] - side[0] * dice.uniform(25, 70), mid[1] - side[1] * dice.uniform(25, 70))
            if T.in_town(at) or not self.free(at):
                continue
            self.flock(wisps, at, T.terrain.at(*at) + 1.1, ("wisps", placed), dice.randint(1, 3), 5.0, 0.3, "wisps")
            placed += 1
        # And one among the graves.
        for area in B.ERA["areas"]:
            if "cemetery" in area["subtitle"].lower():
                at = B.project(*area["at"])
                self.flock(wisps, at, T.terrain.at(*at) + 1.2, ("wisps", area["title"]), 1, 0.0, 0.0, "wisps")
        T.count("will-o'-the-wisps", placed)

    # ---- rain and snow

    def build_weather(self):
        """Sheets round whoever looks, that the ambience keeps on the camera: the materials run rain or snow down them."""
        for name in ("rain", "snow"):
            mesh = self.B.Mesh(name, (0.0, 0.0), False)
            mesh.look, mesh.place = name, False
            for radius in (2.5, 5.0, 9.0, 14.0):
                steps = 14
                ring = [(math.cos(i * 2 * math.pi / steps) * radius, math.sin(i * 2 * math.pi / steps) * radius) for i in range(steps)]
                for i in range(steps):
                    a, b = ring[i], ring[(i + 1) % steps]
                    c = (255, 255, 255, 255)
                    self.quad(mesh, ((a[0], a[1], -6.0), c), ((b[0], b[1], -6.0), c), ((b[0], b[1], 11.0), c), ((a[0], a[1], 11.0), c), (-a[0], -a[1], 0))
            self.single[name] = mesh

    # ---- all of it

    def build(self):
        T, B = self.T, self.B
        T.looks["smoke"] = {"type": "smoke", "noise": "noise", "halfCm": B.SMOKE_HALF * 100, "wind": B.WIND}
        for name in ("sway", "bob", "windows", "glow", "mist", "rain", "snow"):
            T.looks[name] = {"type": name, "wind": B.WIND}
        self.define_flocks()
        self.build_trees()
        self.build_lamps()
        self.build_windows()
        self.build_cloth()
        self.build_river()
        self.build_sounds()
        self.build_movers()
        self.build_animals()
        self.build_uncanny()
        self.build_weather()
        town_plants.grow(T, B, self)
        T.extra_meshes += list(self.tiles.values()) + list(self.single.values())


def build(town, builder):
    Life(town, builder).build()
