"""Fetches the map data BuildUppsalaData.py works from, into VaesenGame/Data/Uppsala/raw (not kept in git):

    osm_uppsala.json     streets, water, railways, land use and building outlines of Uppsala today, from OpenStreetMap
                         through the Overpass API (c) OpenStreetMap contributors, ODbL
    terrain/*.png        terrain heights, Terrarium tiles from the Mapzen terrain tiles on AWS Open Data

    python -I Scripts/Uppsala/FetchUppsalaData.py [--again]

What is there already is kept unless --again is given. OpenStreetMap changes from day to day, so a fresh fetch can
move a house or two.
"""
import math
import os
import sys
import urllib.parse
import urllib.request

RAW = os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))), "VaesenGame", "Data", "Uppsala", "raw")
AGENT = {"User-Agent": "map-data-fetch/1.0"}
# South, west, north, east: a little more than the map, so nothing is cut at its edge.
BOX = (59.823, 17.590, 59.875, 17.690)
ZOOM = 13

QUERY = f"""[out:json][timeout:180][bbox:{BOX[0]},{BOX[1]},{BOX[2]},{BOX[3]}];
(
  way["highway"];
  way["railway"];
  way["waterway"];
  way["natural"="water"];
  relation["natural"="water"];
  way["natural"="wood"];
  way["building"];
  relation["building"];
  way["landuse"];
  relation["landuse"];
  way["leisure"~"park|garden"];
  relation["leisure"~"park|garden"];
  way["amenity"="grave_yard"];
);
out geom;"""


def fetch(url, path, data=None):
    request = urllib.request.Request(url, data=data, headers=AGENT)
    with urllib.request.urlopen(request, timeout=300) as response:
        body = response.read()
    with open(path, "wb") as file:
        file.write(body)
    print(f"{os.path.relpath(path, RAW)}: {len(body)} bytes")


def tile(lat, lon):
    n = 2 ** ZOOM
    return int((lon + 180.0) / 360.0 * n), int((1.0 - math.asinh(math.tan(math.radians(lat))) / math.pi) / 2.0 * n)


def main():
    again = "--again" in sys.argv
    os.makedirs(os.path.join(RAW, "terrain"), exist_ok=True)
    osm = os.path.join(RAW, "osm_uppsala.json")
    if again or not os.path.exists(osm):
        fetch("https://overpass-api.de/api/interpreter", osm, urllib.parse.urlencode({"data": QUERY}).encode("utf-8"))
    x0, y0 = tile(BOX[2], BOX[1])
    x1, y1 = tile(BOX[0], BOX[3])
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            path = os.path.join(RAW, "terrain", f"{ZOOM}_{x}_{y}.png")
            if again or not os.path.exists(path):
                fetch(f"https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{ZOOM}/{x}/{y}.png", path)


if __name__ == "__main__":
    main()
