"""Draws the meshes BuildUppsalaData.py wrote, seen from the air, to check them without the editor.

    python -I Scripts/Uppsala/RenderMeshes.py out.png <look towards, compass degrees> <tilt down, degrees> <metres across> <north> <east> [name prefix]

north, east: the middle of the picture in metres from the map's origin. Only meshes whose name starts with the prefix
are drawn (all of them without one).
"""
import importlib.util
import json
import math
import os
import struct
import sys

here = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("build", os.path.join(here, "BuildUppsalaData.py"))
build = importlib.util.module_from_spec(spec)
spec.loader.exec_module(build)


def main():
    out, bearing, tilt, across, north, east = sys.argv[1], math.radians(float(sys.argv[2])), math.radians(float(sys.argv[3])), float(sys.argv[4]), float(sys.argv[5]), float(sys.argv[6])
    prefix = sys.argv[7] if len(sys.argv) > 7 else ""
    size = 1000
    scale = size / across
    forward = (math.cos(bearing) * math.cos(tilt), math.sin(bearing) * math.cos(tilt), -math.sin(tilt))
    right = (-math.sin(bearing), math.cos(bearing), 0.0)
    up = (math.cos(bearing) * math.sin(tilt), math.sin(bearing) * math.sin(tilt), math.cos(tilt))
    sun = (0.4, -0.5, 0.77)
    town = json.load(open(os.path.join(build.OUT, "town.json"), encoding="utf-8"))
    tris = []
    for mesh in town["meshes"]:
        if not mesh["place"] or mesh.get("hidden") or not mesh["name"].startswith(prefix):
            continue
        data = open(os.path.join(build.OUT, mesh["file"]), "rb").read()
        count = struct.unpack_from("<i", data, 4)[0]
        ox, oy = mesh["location"][0] / 100.0 - north, mesh["location"][1] / 100.0 - east
        verts = [struct.unpack_from("<6f4B", data, 8 + i * 28) for i in range(count)]
        for i in range(0, count, 3):
            pts, depth = [], 0.0
            for v in verts[i:i + 3]:
                p = (v[0] / 100.0 + ox, v[1] / 100.0 + oy, v[2] / 100.0)
                sx = size / 2 + (p[0] * right[0] + p[1] * right[1]) * scale
                sy = size / 2 - (p[0] * up[0] + p[1] * up[1] + p[2] * up[2]) * scale
                depth += p[0] * forward[0] + p[1] * forward[1] + p[2] * forward[2]
                pts.append((sx, sy))
            if max(p[0] for p in pts) < 0 or min(p[0] for p in pts) > size or max(p[1] for p in pts) < 0 or min(p[1] for p in pts) > size:
                continue
            v = verts[i]
            light = 0.45 + 0.55 * max(0.0, v[3] * sun[0] + v[4] * sun[1] + v[5] * sun[2])
            tris.append((depth, pts, tuple(int(c * light) for c in v[6:9])))
    tris.sort(key=lambda t: -t[0])
    buf = bytearray(bytes((150, 152, 96, 255)) * (size * size))
    for _, pts, colour in tris:
        px = bytes(colour) + b"\xff"
        def emit(y, a, b):
            buf[(y * size + a) * 4:(y * size + b) * 4] = px * (b - a)
        build.scan(pts, size, size, emit)
    build.png_write(out, size, size, buf)
    print(len(tris), "triangles drawn to", out)


main()
