"""Draws the inside of places from the meshes BuildUppsalaData.py wrote, cut off at a man's height, to look at them
without the editor.

    python -I Scripts/Uppsala/DrawPlace.py out.png <place id> [<place id> ...]     up to nine, side by side

Seen from above and a little from the front, the door at the bottom.
"""
import importlib.util
import json
import math
import os
import struct
import sys

here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, here)
spec = importlib.util.spec_from_file_location("build", os.path.join(here, "BuildUppsalaData.py"))
build = importlib.util.module_from_spec(spec)
spec.loader.exec_module(build)
CUT, SIZE = 1.5, 620


def main():
    wanted = sys.argv[2:11]
    places = {p["id"]: p for p in json.load(open(os.path.join(build.DATA, "places.json"), encoding="utf-8"))["places"]}
    meshes = [m for m in json.load(open(os.path.join(build.OUT, "town.json"), encoding="utf-8"))["meshes"] if m["name"].startswith(("rooms_", "town_"))]
    columns = min(3, len(wanted))
    lines = -(-len(wanted) // columns)
    width, height = SIZE * columns, SIZE * lines
    buf = bytearray(bytes((40, 40, 44, 255)) * (width * height))
    for index, name in enumerate(wanted):
        place = places[name]
        dn, de, floor = [v / 100.0 for v in place["door"]]
        turn = math.radians(place["yaw"] + 180.0)        # the way into the house
        ahead, right = (math.cos(turn), math.sin(turn)), (-math.sin(turn), math.cos(turn))
        pts = []
        for room in place["rooms"]:
            for sx in (-1, 1):
                for sy in (-1, 1):
                    n, e = room["at"][0] / 100.0 - dn, room["at"][1] / 100.0 - de
                    pts.append((n * right[0] + e * right[1] + sx * room["sizeCm"][0] / 200.0, n * ahead[0] + e * ahead[1] + sy * room["sizeCm"][1] / 200.0))
        x0, x1, y0, y1 = min(p[0] for p in pts) - 0.6, max(p[0] for p in pts) + 0.6, min(p[1] for p in pts) - 0.8, max(p[1] for p in pts) + 0.6
        scale = (SIZE - 24) / max(x1 - x0, y1 - y0 + 0.9)
        ox, oy = SIZE * (index % columns) + SIZE / 2, SIZE * (index // columns) + SIZE / 2
        tris = []
        reach = math.hypot(x1 - x0, y1 - y0) + 5.0
        for mesh in meshes:
            if max(abs(mesh["location"][0] / 100.0 - dn), abs(mesh["location"][1] / 100.0 - de)) > 180.0 + reach:
                continue
            data = open(os.path.join(build.OUT, mesh["file"]), "rb").read()
            count = struct.unpack_from("<i", data, 4)[0]
            mn, me = mesh["location"][0] / 100.0 - dn, mesh["location"][1] / 100.0 - de
            for i in range(0, count, 3):
                v = [struct.unpack_from("<6f4B", data, 8 + (i + k) * 28) for k in range(3)]
                if abs(v[0][0] / 100.0 + mn) > reach or abs(v[0][1] / 100.0 + me) > reach:
                    continue
                low = min(c[2] for c in v) / 100.0 - floor
                if low > CUT - 0.01 or max(c[2] for c in v) / 100.0 - floor < -0.05:
                    continue
                out = []
                for c in v:
                    n, e, z = c[0] / 100.0 + mn, c[1] / 100.0 + me, min(CUT, c[2] / 100.0 - floor)
                    out.append((n * right[0] + e * right[1], n * ahead[0] + e * ahead[1], z))
                if max(p[0] for p in out) < x0 or min(p[0] for p in out) > x1 or max(p[1] for p in out) < y0 or min(p[1] for p in out) > y1:
                    continue
                light = 0.62 + 0.38 * max(0.0, v[0][5]) + 0.12 * (v[0][3] * right[0] + v[0][4] * right[1])
                tris.append((sum(p[2] for p in out) / 3.0 - sum(p[1] for p in out) / 3.0 * 0.02, out, tuple(min(255, int(k * light)) for k in v[0][6:9])))
        tris.sort(key=lambda t: t[0])
        for _, out, colour in tris:
            shape = [(ox + (p[0] - (x0 + x1) / 2) * scale, oy - (p[1] + p[2] * 0.45 - (y0 + y1) / 2 - 0.3) * scale) for p in out]
            px = bytes(colour) + b"\xff"
            left, end, top, bottom = SIZE * (index % columns) + 4, SIZE * (index % columns + 1) - 4, SIZE * (index // columns) + 4, SIZE * (index // columns + 1) - 4
            def emit(y, a, b):
                a, b = max(a, left), min(b, end)
                if top <= y < bottom and b > a:
                    buf[(y * width + a) * 4:(y * width + b) * 4] = px * (b - a)
            build.scan(shape, width, height, emit)
        print(name, len(tris), "triangles,", ", ".join(r["id"] for r in place["rooms"]))
    build.png_write(sys.argv[1], width, height, buf)


main()
