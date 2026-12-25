"""Checks the register of places against itself, the mystery engine's words and the town it was made with.

    python -I Scripts/Uppsala/CheckPlaces.py        after BuildUppsalaData.py; ends with 1 if anything is wrong
"""
import collections
import json
import math
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DATA = os.path.join(ROOT, "VaesenGame", "Data", "Uppsala")
WORDS = os.path.join(ROOT, "VaesenAPI", "Framework", "Vaesen.Framework.Mystery", "Content", "vaesen", "vocabulary.json")


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def main():
    places, town = load(os.path.join(DATA, "places.json"))["places"], load(os.path.join(DATA, "build", "town.json"))
    book, era = load(os.path.join(ROOT, "Scripts", "Uppsala", "places_1880.json")), load(os.path.join(ROOT, "Scripts", "Uppsala", "uppsala_1880.json"))
    tags = {t["id"] for t in load(WORDS)["tags"]}
    wrong = []
    ids = collections.Counter(p["id"] for p in places)
    wrong += [f"two places are called {i}" for i, n in ids.items() if n > 1]
    names = collections.Counter(p["name"] for p in places)
    wrong += [f"two places have the name {i}" for i, n in names.items() if n > 1]
    wanted = {e["title"]: e["kind"] for e in era["establishments"]["list"] + era["landmarks"]["buildings"]}
    wanted.update({b["title"]: b["kind"] for b in era["placed"]["buildings"] if b.get("enter")})
    have = {p["name"]: p["kind"] for p in places}
    wrong += [f"{t} has no place" for t in wanted if t not in have]
    wrong += [f"{t} is a {have[t]}, not a {k}" for t, k in wanted.items() if t in have and have[t] != k]
    wrong += [f"no place is a {k}" for k in book["kinds"] if k not in have.values()]
    doors = {}
    for door in town["doors"]:
        doors.setdefault((door["location"][0] // 500, door["location"][1] // 500), []).append(door["location"])
    for p in places:
        used = {p["tag"]} | {r["tag"] for r in p["rooms"]}
        wrong += [f"{p['id']}: the mystery engine has no word {t}" for t in used - tags]
        cell = p["door"][0] // 500, p["door"][1] // 500
        near = [d for i in (-1, 0, 1) for j in (-1, 0, 1) for d in doors.get((cell[0] + i, cell[1] + j), ())]
        if not near or min(math.dist(d, p["door"]) for d in near) > (700 if "/" not in p["source"] and p["rooms"] else 150):
            wrong.append(f"{p['id']}: no door by its door")
        turn = math.radians(p["yaw"] + 180.0)
        rooms = {r["id"]: r for r in p["rooms"]}
        if len(rooms) != len(p["rooms"]):
            wrong.append(f"{p['id']}: two rooms of one name")
        for i, r in enumerate(p["rooms"]):
            if i and r.get("from") not in rooms:
                wrong.append(f"{p['id']}: no way into {r['id']}")
            for s in r["spots"]:
                n, e = s["at"][0] - r["at"][0], s["at"][1] - r["at"][1]
                along, ahead = -n * math.sin(turn) + e * math.cos(turn), n * math.cos(turn) + e * math.sin(turn)
                if abs(along) > r["sizeCm"][0] / 2 + 2 or abs(ahead) > r["sizeCm"][1] / 2 + 2:
                    wrong.append(f"{p['id']}: {s['id']} is outside its room")
        for h in p["homes"]:
            if not h["sleeps"]:
                wrong.append(f"{p['id']}: nobody can sleep in {h['id']}")
        first = p["rooms"][0]
        if p["posts"] and p["group"] not in ("homes", "farms") and not any(s["use"] == "work" for r in p["rooms"] for s in r["spots"]):
            wrong.append(f"{p['id']}: nowhere to work")
        if not first["spots"] and first["kind"] not in ("passage", "entrance", "coach_house", "engine_house", "barn_floor", "warehouse", "timber_store"):
            wrong.append(f"{p['id']}: nothing to do in its {first['id']}")
    beds = {"bed", "bunk", "ward_bed", "cell_bunk"}
    for p in places:
        for r in p["rooms"]:
            chief = book["rooms"][r["kind"]]["props"][:1]
            if chief and chief[0].split("/")[0] in beds and not any(s["thing"] in beds for s in r["spots"]):
                wrong.append(f"{p['id']}: no bed in {r['id']}")
    bare = collections.Counter(r["kind"] for p in places for r in p["rooms"] if not r["spots"])
    print(f"{len(places)} places, {sum(len(p['rooms']) for p in places)} rooms, {sum(len(r['spots']) for p in places for r in p['rooms'])} spots, "
          f"beds for {sum(h['sleeps'] for p in places for h in p['homes'])} at home; rooms without a spot: {dict(bare)}")
    for line in wrong[:60]:
        print("WRONG", line)
    print(f"{len(wrong)} wrong")
    return 1 if wrong else 0


sys.exit(main())
