"""
Draws the ground under Uppsala's grass: withered blades lying over each other, so that a slope seen face on is grass and not
bare soil between the tufts. Ours from the first dot, no pack is in it. MakeGroundSurfaces.ps1 runs it last; by itself it
needs that one to have been run once. Writes grass_c.bgra (colour, height in alpha), grass_n.bgra (normal in red and green,
roughness in blue) and the "grass" of surfaces.json in VaesenGame/Data/Uppsala/surfaces. About half a minute.
"""
import json, math, os, random

FOLDER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "VaesenGame", "Data", "Uppsala", "surfaces")
SIZE, METRES, BLADES = 2048, 3.0, 42000
# Green that is going, straw, and brown that lies underneath since last year (sRGB).
KINDS = [((104, 112, 58), 0.30), ((150, 136, 84), 0.40), ((176, 160, 108), 0.12), ((96, 78, 50), 0.18)]


def draw():
    dice = random.Random(1880)
    colour, normal, mask = bytearray(b"\x1c\x26\x2c\x00" * (SIZE * SIZE)), bytearray(b"\xf2\x80\x80\xff" * (SIZE * SIZE)), SIZE - 1
    names, weights = [kind for kind, _ in KINDS], [weight for _, weight in KINDS]
    for number in range(BLADES):
        # Later blades lie on top, in more light.
        up = number / BLADES
        base = dice.choices(names, weights)[0]
        light = (0.42 + 0.58 * up) * dice.uniform(0.82, 1.18)
        x, y, way = dice.uniform(0, SIZE), dice.uniform(0, SIZE), dice.uniform(0, 2 * math.pi)
        bend, length, wide = dice.gauss(0, 0.006), int(dice.uniform(55, 170)), dice.uniform(1.6, 3.4)
        high = int(40 + 215 * up)
        for step in range(length):
            t = step / length
            way += bend
            dx, dy = math.cos(way), math.sin(way)
            x += dx
            y += dy
            half = wide * min(1.0, 4 * t + 0.4) * (1 - t) ** 0.5
            reach = int(half + 0.5)
            along = light * (0.8 + 0.3 * t)
            for side in range(-reach, reach + 1):
                lean = side / (half + 0.6)
                # The rib down the middle is dark, the edges turn away.
                shade = along * (1 - 0.28 * lean * lean) * (0.86 if side == 0 and reach > 1 else 1.0)
                at = ((int(y + dx * side) & mask) * SIZE + (int(x - dy * side) & mask)) * 4
                colour[at] = min(255, int(base[2] * shade))
                colour[at + 1] = min(255, int(base[1] * shade))
                colour[at + 2] = min(255, int(base[0] * shade))
                colour[at + 3] = high
                normal[at + 2] = int(127.5 + 70 * lean * -dy)
                normal[at + 1] = int(127.5 + 70 * lean * dx)
                normal[at] = 225
    return colour, normal


def main():
    colour, normal = draw()
    linear = [(i / 255.0) ** 2.2 for i in range(256)]
    light = [round(sum(count * linear[i] for i, count in enumerate(map(colour[c::4].count, range(256)))) / (SIZE * SIZE), 4) for c in (2, 1, 0)]
    for name, picture in (("grass_c", colour), ("grass_n", normal)):
        with open(os.path.join(FOLDER, f"{name}.bgra"), "wb") as file:
            file.write(picture)
    path = os.path.join(FOLDER, "surfaces.json")
    with open(path, encoding="utf-8-sig") as file:
        told = json.load(file)
    told["grass"] = {"size": SIZE, "metres": METRES, "light": light}
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        json.dump(told, file, indent=4)
    print("grass  light", *light)


if __name__ == "__main__":
    main()
