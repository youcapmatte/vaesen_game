"""What grows in Uppsala besides its trees.

Two maps of the whole of it (plants_a.bgra, plants_b.bgra) say how thickly each kind of growth stands, 0 to 1:

    a   red: long grass and late flowers (meadows)          b   red: weeds along walls and roads
        green: short grass and clover (parks, graves, yards)     green: a field in October: stubble, ley, young rye
        blue: the wood's floor (ferns, heather, berry bushes)    blue: fallen leaves, under trees that have leaves

The ground's material hands them to the engine, which grows the plants round whoever looks (CreateUppsalaGreybox.py:
GROWS). Bushes and reeds stand each in a place of their own, in town.json's "plants", as the trees do.

Called by town_life.py when the trees stand.
"""
import math
import os
import random


def there(content, models):
    """Those of the models that are on this computer; the spare ones only if none of the others is."""
    found = [model for model in models if os.path.exists(os.path.join(content, model["mesh"].replace("/Game/", "", 1) + ".uasset"))]
    return [model for model in found if not model.get("spare")] or found


def grown(mask, wide, by):
    """A mask (a byte a pixel, 0 or 255) made wider by so many pixels every way."""
    size = len(mask)
    big = int.from_bytes(mask, "little")
    for _ in range(by):
        big |= (big << 8) | (big >> 8)
        big |= (big << (8 * wide)) | (big >> (8 * wide))
    return (big & ((1 << (8 * size)) - 1)).to_bytes(size, "little")


def both(a, b):
    return (int.from_bytes(a, "little") & int.from_bytes(b, "little")).to_bytes(len(a), "little")


def without(a, b):
    big = int.from_bytes(a, "little")
    return (big & ~int.from_bytes(b, "little")).to_bytes(len(a), "little")


def either(a, b):
    return (int.from_bytes(a, "little") | int.from_bytes(b, "little")).to_bytes(len(a), "little")


class Plants:
    def __init__(self, town, builder, life):
        self.T, self.B, self.life = town, builder, life
        self.dice = random.Random(1741)         # the year Linnaeus came back to Uppsala
        town.plants = {}
        content = os.path.join(builder.ROOT, "VaesenGame", "Content")
        self.models = {kind: there(content, models) for kind, models in builder.ERA["plants"].items() if kind != "note"}

    def put(self, kind, pt, z, low, high):
        """One of a kind, between so many metres high."""
        if not self.models[kind]:
            return
        model = self.dice.choice(self.models[kind])
        size = self.dice.uniform(low, high) / model["meters"]
        self.T.plants.setdefault(model["mesh"], []).append(self.T.ue(pt[0], pt[1], z) + [round(self.dice.uniform(0.0, 360.0), 1), round(size, 3)])
        self.T.count(kind)

    # ---- the maps

    def write_maps(self, folder):
        T, B = self.T, self.B
        size = B.TEX
        kinds = [B.C_MEADOW, B.C_PARK, B.C_CEMETERY, B.C_TOWN, B.C_FOREST, B.C_FIELD, B.C_STUBBLE, B.C_RYE, B.C_PLOUGHED, B.C_STREET, B.C_SQUARE, B.C_ROAD, B.C_RAIL, B.C_WATER]
        number = {int.from_bytes(bytes(colour) + b"\xff", "little"): i for i, colour in enumerate(kinds)}
        ground = bytes(map(number.__getitem__, memoryview(T.canvas.buf).cast("I")))
        def where(*colours, value=255):
            table = bytearray(256)
            for colour in colours:
                table[kinds.index(colour)] = value
            return ground.translate(bytes(table))

        # Nothing grows in a house, in the water, or where people and carts go.
        def shapes(polys):
            mask = bytearray(size * size)
            for poly in polys:
                def emit(y, a, b):
                    mask[y * size + a:y * size + b] = b"\xff" * (b - a)
                B.scan([((e + B.HALF) * B.TEX_S, (B.HALF - n) * B.TEX_S) for n, e in poly], size, size, emit)
            return bytes(mask)
        castle = T.footprints[T.castle_yard][0]
        houses = shapes(poly for i, (poly, *_) in enumerate(T.footprints) if i != T.castle_yard)
        # The castle is a level of its own on top of its hill, with floors at the height of the ground.
        at = T.hub["at"]
        xa, xb, yh = T.hub["pit"][:3]
        houses = either(houses, shapes([[(at[0] + x, at[1] + y) for x, y in ((xa - 2, -yh - 2), (xb + 2, -yh - 2), (xb + 2, yh + 2), (xa - 2, yh + 2))]]))
        water = where(B.C_WATER)
        trodden = where(B.C_STREET, B.C_SQUARE, B.C_ROAD, B.C_RAIL)
        # The landscape has a corner every two metres: what is to stay clean needs that much room round it.
        bare = either(either(grown(houses, size, 2), grown(water, size, 1)), grown(trodden, size, 1))

        lawn = either(either(where(B.C_PARK), where(B.C_CEMETERY, value=235)), where(B.C_TOWN, value=80))
        walls = without(grown(houses, size, 4), bare)
        waysides = without(grown(where(B.C_ROAD), size, 3), bare)
        # Nobody mows or ploughs down to the river: the last dozen metres are long grass, whatever lies behind.
        # They stand to the water's edge and a step into it, or the slope above the water would be bare.
        kept = either(grown(houses, size, 2), grown(trodden, size, 1))
        land = grown(without(b"\xff" * len(water), water), size, 1)
        banks = without(without(grown(water, size, 10), without(water, land)), kept)
        shade = shapes([[(n + 5.0 * math.cos(k * math.pi / 4), e + 5.0 * math.sin(k * math.pi / 4)) for k in range(8)] for n, e in self.leafy()])
        leaves = without(either(shade, where(B.C_FOREST, value=70)), either(grown(houses, size, 2), grown(water, size, 1)))
        maps = {"a": (either(without(where(B.C_MEADOW), bare), banks), without(without(lawn, bare), banks), without(where(B.C_FOREST), bare)),
                "b": (either(both(walls, b"\xb0" * len(walls)), waysides), without(without(where(B.C_FIELD, B.C_STUBBLE, B.C_RYE), bare), banks), leaves)}
        for name, parts in maps.items():
            made = B.Canvas.__new__(B.Canvas)
            made.buf = bytearray(b"\xff") * (size * size * 4)
            for channel, part in enumerate(parts):
                made.buf[channel::4] = part
            made.write_engine(os.path.join(folder, f"plants_{name}.bgra"))

    def leafy(self):
        """Where the trees stand that drop their leaves, metres north and east."""
        names = {model["mesh"] for model in self.B.ERA["trees"]["broadleaf"]}
        return [(x / 100.0, y / 100.0) for path, places in self.T.trees.items() if path in names for x, y, *_ in places]

    # ---- those with a place of their own

    def bushes(self):
        """Lilacs and currants in the yards, against a wall or a fence; brambles at the edge of the woods."""
        T, B, dice, life = self.T, self.B, self.dice, self.life
        def clump(pt, count, wide, low, high):
            for _ in range(count):
                a, r = dice.uniform(0.0, 2.0 * math.pi), wide * math.sqrt(dice.random())
                at = (pt[0] + r * math.cos(a), pt[1] + r * math.sin(a))
                if life.free(at) and not any(T.built_on((at[0] + dn, at[1] + de)) for dn, de in ((0.9, 0), (-0.9, 0), (0, 0.9), (0, -0.9))) \
                        and life.free((at[0] + 0.8, at[1])) and life.free((at[0] - 0.8, at[1])):
                    self.put("bush", at, T.terrain.at(*at) - 0.1, low, high)
        for rect, foot, top, enter in T.walls:
            if dice.random() > 0.55:
                continue
            side, end = dice.choice((-1, 1)), dice.uniform(-0.8, 0.8)
            clump(rect.at(rect.L * end, side * (rect.W + 1.9)), dice.randint(1, 4), 1.4, 0.9, 1.9)
        for ring, n0, n1, e0, e1 in T.green:
            for _ in range(int(abs(B.area2(ring)) / 2.0 / 700.0)):
                pt = (dice.uniform(n0, n1), dice.uniform(e0, e1))
                if B.inside(pt, ring):
                    clump(pt, dice.randint(3, 8), 2.6, 1.0, 2.1)
        # Young spruces under the old ones, in thickets.
        for _ in range(110000):
            pt = (dice.uniform(-B.HALF, B.HALF) * 0.98, dice.uniform(-B.HALF, B.HALF) * 0.98)
            if life.ground(pt) == B.C_FOREST and math.sin(pt[0] * 0.057) + math.sin(pt[1] * 0.049 + 1.0) + 0.8 * math.sin((pt[0] - pt[1]) * 0.13) > -0.1 and life.free(pt):
                self.put("young", pt, T.terrain.at(*pt) - 0.1, 1.2, 5.0)
        # The edge of the wood: forest here, something else a few metres on.
        for _ in range(60000):
            pt = (dice.uniform(-B.HALF, B.HALF) * 0.98, dice.uniform(-B.HALF, B.HALF) * 0.98)
            if life.ground(pt) == B.C_FOREST:
                a = dice.uniform(0.0, 2.0 * math.pi)
                if life.ground((pt[0] + 7.0 * math.cos(a), pt[1] + 7.0 * math.sin(a))) not in (B.C_FOREST, None):
                    clump(pt, dice.randint(1, 4), 2.0, 0.8, 1.7)

    def quay(self, p):
        """Whether houses stand close to this piece of the water's edge, so that it is kept clear."""
        return any(self.T.built_on((p[0] + 14.0 * math.cos(k * math.pi / 4), p[1] + 14.0 * math.sin(k * math.pi / 4))) for k in range(8))

    def banks(self):
        """Scrub on the river's banks, in thickets with gaps to the water between: willow and maple, now and then young poplars."""
        T, B, dice, life = self.T, self.B, self.dice, self.life
        for poly, is_river, *_ in life.water:
            if not is_river:
                continue
            for i in range(len(poly)):
                a, b = poly[i], poly[(i + 1) % len(poly)]
                length = math.hypot(b[0] - a[0], b[1] - a[1])
                if length < 0.5:
                    continue
                along = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
                out = (-along[1], along[0])
                if B.inside(((a[0] + b[0]) / 2 + out[0] * 0.4, (a[1] + b[1]) / 2 + out[1] * 0.4), poly):
                    out = (-out[0], -out[1])
                at = dice.uniform(0.0, 0.8)
                while at < length:
                    p = (a[0] + along[0] * at, a[1] + along[1] * at)
                    at += dice.uniform(0.5, 1.1)
                    thicket = math.sin(p[0] * 0.093 + 0.4) + math.sin(p[1] * 0.081 + 2.0) + 0.7 * math.sin((p[0] - p[1]) * 0.23)
                    if thicket < (1.6 if self.quay(p) else 0.3):
                        continue
                    far = dice.uniform(0.3, 1.2 + 2.2 * min(thicket, 2.0))
                    pt = (p[0] + out[0] * far, p[1] + out[1] * far)
                    if not life.free(pt) or any(not life.free((pt[0] + dn, pt[1] + de)) and not life.on_water((pt[0] + dn, pt[1] + de)) for dn, de in ((0.9, 0), (-0.9, 0), (0, 0.9), (0, -0.9))):
                        continue
                    if far > 1.6 and dice.random() < 0.14:
                        self.put("sapling", pt, T.terrain.at(*pt) - 0.05, 2.2, 4.8)
                    else:
                        self.put("bush", pt, T.terrain.at(*pt) - 0.1, 0.8, 2.2)

    def reeds(self):
        """In the shallows along the river, in beds with open water between; none by the quays in the middle of the town."""
        T, B, dice, life = self.T, self.B, self.dice, self.life
        for poly, is_river, *_ in life.water:
            pond = next((level for shape, level in T.ponds if shape is poly), None)
            for i in range(len(poly)):
                a, b = poly[i], poly[(i + 1) % len(poly)]
                length = math.hypot(b[0] - a[0], b[1] - a[1])
                if length < 0.5:
                    continue
                along = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
                side = (-along[1], along[0])
                mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
                if not B.inside((mid[0] + side[0] * 0.4, mid[1] + side[1] * 0.4), poly):
                    side = (-side[0], -side[1])
                at = 0.0
                while at < length:
                    p = (a[0] + along[0] * at, a[1] + along[1] * at)
                    at += 0.22
                    if not T.in_map(p, 10):
                        continue
                    # Beds: a slow wave along the bank says where they are, and how far out they reach.
                    bed = math.sin(p[0] * 0.071 + 1.3) + math.sin(p[1] * 0.053) + 0.6 * math.sin((p[0] + p[1]) * 0.19)
                    if bed < (1.5 if self.quay(p) else 0.0):
                        continue
                    out = dice.uniform(-0.5, 0.5 + 0.9 * min(bed, 2.0))
                    pt = (p[0] + side[0] * out, p[1] + side[1] * out)
                    if not T.in_map(pt, 10) or T.built_on(pt) or life.ground(pt) in (B.C_STREET, B.C_SQUARE, B.C_ROAD, B.C_RAIL):
                        continue
                    level = T.levels[T.reach(pt[0])] if is_river else pond
                    z = level - 0.35 if out > 0.0 else max(T.terrain.at(*pt), level - 0.35)
                    self.put("reed", pt, z - 0.05, 1.3, 2.3)


def grow(town, builder, life):
    plants = Plants(town, builder, life)
    plants.bushes()
    plants.reeds()
    plants.banks()
    plants.write_maps(builder.OUT)
