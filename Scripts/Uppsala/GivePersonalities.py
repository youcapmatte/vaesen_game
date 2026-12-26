"""Gives everybody in residents.json a personality, from the mystery engine's own service (Docs/NPC-Personalities.md): the
Big Five and their facets drawn by code, with ready-made words. No model is asked, so it costs nothing.

    python -I Scripts/Uppsala/GivePersonalities.py <folder of Vaesen.Mystery.CaseLab, built>

CaseLab must be one that knows `personality` (feature/npc-personality). Run it after town_people.py, and town_people.py
once more after it: how sociable people are, and whether they drink, says how they spend their evenings. Writes
VaesenGame/Data/Uppsala/personalities.json. The same person gets the same personality each time.
"""
import concurrent.futures
import json
import os
import random
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DATA = os.path.join(ROOT, "VaesenGame", "Data", "Uppsala")
PEOPLE = os.path.join(ROOT, "VaesenGame", "Content", "Vaesen", "Data", "Uppsala", "residents.json")
SEED, MOST = 188000, 50


def ask(tool, first, count, presets=""):
    command = ["dotnet", tool, "personality", "--count", str(count), "--seed", str(SEED + first), "--detail", "basic"] + (["--presets", presets] if presets else [])
    made = json.loads(subprocess.run(command, capture_output=True, check=True, encoding="utf-8").stdout)
    return {first + i: made[f"p{i + 1}"] for i in range(count)}


def main():
    tool = os.path.join(sys.argv[1], "Vaesen.Mystery.CaseLab.dll")
    with open(PEOPLE, encoding="utf-8") as f:
        people = json.load(f)["people"]
    # One man in ten drinks more than is good for him.
    asked = [(tool, i, min(MOST, len(people) - i)) for i in range(0, len(people), MOST)]
    with open(os.path.join(ROOT, "Scripts", "Uppsala", "residents_1880.json"), encoding="utf-8") as f:
        own = json.load(f)["characters"]
    asked += [(tool, i, 1, "heavyDrinker") for i, p in enumerate(people) if p["sex"] == "male" and p["role"] not in own and random.Random(SEED + i).random() < 0.1]
    asked += [(tool, i, 1, own[p["role"]]["presets"]) for i, p in enumerate(people) if "presets" in own.get(p["role"], ())]
    sheets = {}
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        for made in pool.map(lambda a: ask(*a), asked):         # in order: the drinkers last, over what they had
            sheets.update(made)
    with open(os.path.join(DATA, "personalities.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write("{\n" + ",\n".join(f"{json.dumps(p['id'])}:{json.dumps(sheets[i], ensure_ascii=False, separators=(',', ':'))}" for i, p in enumerate(people)) + "\n}\n")
    print(f"{len(sheets)} personalities, {len(asked) - (len(people) + MOST - 1) // MOST} of them drink")


main()
