"""Makes the people of a quarter of Uppsala: who lives in each home, what they do, and how their week goes.

    python -I Scripts/Uppsala/town_people.py            after town_ways.py
    python -I Scripts/Uppsala/town_people.py --check    only checks what is there; ends with 1 if anything is wrong

What there is to choose from is in residents_1880.json, the homes, posts and hours in places.json, the ways in ways.json.
The same data gives the same people. Only grown people are made: the game has no children's bodies.

Writes:
    VaesenGame/Content/Vaesen/Data/Uppsala/residents.json   for the game server (UVaesenResidentSubsystem). A person has
        id, name, sex, age, role, home ("place/home"), work (a place) if any, seed (their looks), days and week. days: the
        different days they have, each a list of [from, activity, spot]: at minute `from` they set off for the spot, and
        stay there until the next. week: which of them each weekday is, Monday first. A spot is one of ways.json's,
        "square/n" or "edge/n" (gone into the rest of the town, out of sight).
    Docs/Uppsala-Residents.md                               the same people for people

Data/Uppsala/personalities.json, if it is there (GivePersonalities.py), has everybody's personality by id: the sociable go
out more, those who drink go to the tavern.
"""
import bisect
import collections
import hashlib
import heapq
import json
import math
import os
import random
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
DATA = os.path.join(ROOT, "VaesenGame", "Data", "Uppsala")
OUT = os.path.join(ROOT, "VaesenGame", "Content", "Vaesen", "Data", "Uppsala")
WALK = 206.0 * 60.0         # cm a minute, as AVaesenBaseCharacter::NpcWalkSpeed
DAY = 24 * 60
SUNDAY = 6
WEEKDAYS = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"]
KEPT_OPEN = {"food and lodging", "faith", "health"}     # at work on a Sunday too
DESKS, SERVING, COOKING = {"desk", "counter"}, {"counter", "bar"}, {"hearth", "work_table", "bread_oven"}


def load(*path):
    with open(os.path.join(*path), encoding="utf-8") as f:
        return json.load(f)


class Quarter:
    """Where everything is and how long it takes to walk there."""

    def __init__(self):
        self.book, self.ways = load(HERE, "residents_1880.json"), load(OUT, "ways.json")
        self.places = {p["id"]: p for p in load(DATA, "places.json")["places"] if p["id"] in self.ways["places"]}
        nodes = self.ways["nodes"]
        self.near = [[] for _ in nodes]
        for a, b, _ in self.ways["links"]:
            d = math.dist(nodes[a][:2], nodes[b][:2])
            self.near[a].append((b, d))
            self.near[b].append((a, d))
        self.spots = {name: s[0] for name, s in self.ways["spots"].items()}
        self.spots.update({f"square/{i}": n for i, n in enumerate(self.ways["square"])})
        self.spots.update({f"edge/{i}": n for i, n in enumerate(self.ways["edge"])})
        self.far = {}
        self.sorted = collections.defaultdict(list)
        self.room = {}
        for p in self.places.values():
            for r in p["rooms"]:
                for s in r["spots"]:
                    self.room[f"{p['id']}/{s['id']}"] = r

    def minutes(self, a, b):
        """How long the walk from one spot to another takes."""
        a, b = sorted((self.spots[a], self.spots[b]))
        if a not in self.far:
            far, heap = {a: 0.0}, [(0.0, a)]
            while heap:
                d, n = heapq.heappop(heap)
                if d > far[n]:
                    continue
                for m, length in self.near[n]:
                    if d + length < far.get(m, 1e18):
                        far[m] = d + length
                        heapq.heappush(heap, (d + length, m))
            self.far[a] = far
        return self.far[a][b] / WALK

    def beds_and_seats(self, home):
        """What there is to sleep in, and to sit and work at, in a home, a rented room or the street."""
        if home == "street":
            return [f"edge/{len(self.ways['edge']) - 1}"], [f"square/{i}" for i in range(len(self.ways["square"]))]
        place, name = home.split("/")
        if name in [h["id"] for h in self.places[place]["homes"]]:
            return self.of(place, "sleep", home=name), self.of(place, "sit", home=name) + self.of(place, "work", home=name)
        its = {use: [s for s in self.of(place, use) if self.room.get(s, {}).get("id") == name] for use in ("sleep", "sit")}
        return its["sleep"], its["sit"]

    def of(self, place, use=None, things=None, home=None):
        """The spots of a place: of the trade (home None) or of one of its homes."""
        if not self.sorted:
            for name, s in self.ways["spots"].items():
                self.sorted[name.split("/")[0], self.room[name].get("home") if name in self.room else None].append((name, s[2], s[3]))
        return [name for name, does, thing in self.sorted.get((place, home), ()) if (not use or does == use) and (not things or thing in things)]


class Taken:
    """Who has which spot when, so that two people do not stand in each other."""

    def __init__(self):
        self.by = collections.defaultdict(list)

    def free(self, day, spot, a, b):
        return spot.startswith("edge/") or all(b <= x or a >= y for x, y in self.by[day, spot])

    def take(self, day, spot, a, b):
        if not spot.startswith("edge/"):
            bisect.insort(self.by[day, spot], (a, b))


def dice(*what):
    return random.Random(int.from_bytes(hashlib.sha256(repr(what).encode()).digest()[:8], "big"))


# ---------------------------------------------------------------- who

def make_people(Q):
    book, people, names = Q.book, [], set()
    rank = {role: r for r, roles in book["ranks"].items() for role in roles}

    def person(key, role, home, work=None, sex=None, age=None, surname=None, kind="worker"):
        d = dice(book["seed"], key)
        sex = sex or ("female" if role in book["women"] or (role in book["eitherSex"] and d.random() < 0.5) else "male")
        lo, hi = book["ages"].get(age or role, book["ages"][""])
        standing = rank.get(role, "common")
        family = book["surnames"][{"burgher": "artisan"}.get(standing, standing)]
        for _ in range(60):
            name = f"{d.choice(book['firstNames'][sex])} {surname or d.choice(family)}"
            if name not in names:
                break
        names.add(name)
        # The lowest bit of a seed is the sex of the look (AVaesenPlayerCharacter::ApplyGeneratedAppearance).
        seed = d.randrange(1, 1 << 24) * 2 + (1 if sex == "male" else 0)
        made = {"id": f"resident-{len(people) + 1:03d}", "name": name, "sex": sex, "age": d.randint(lo, hi), "role": role, "rank": standing, "home": home, "work": work, "seed": seed, "kind": kind}
        people.append(made)
        return made

    def partner(head, home):
        """Whoever a head of a household is married to, about as old."""
        d = dice(book["seed"], "married", head["id"])
        sex = "female" if head["sex"] == "male" else "male"
        made = person(("partner", head["id"]), f"{head['role']}'s wife" if sex == "female" else "day labourer", home, None, sex, None, head["name"].split(" ", 1)[1], "home" if sex == "female" else "away")
        made["rank"], made["age"] = head["rank"], max(20, head["age"] - d.randint(-2, 6))
        made["with"], head["with"] = head["id"], made["id"]
        return made

    # A home is free as long as it has beds one can get to.
    homes = {}
    for p in Q.places.values():
        for h in p["homes"]:
            beds = [s for s in Q.of(p["id"], "sleep", home=h["id"])]
            if beds and Q.of(p["id"], "sit", home=h["id"]) + Q.of(p["id"], "work", home=h["id"]):
                homes[f"{p['id']}/{h['id']}"] = {"beds": 2 * len(beds), "place": p}
    posts = []
    for p in Q.places.values():
        for role, n in p["posts"].items():
            posts += [(p["id"], role, i) for i in range(n)]
    left, room = [], {}
    # Whoever keeps a place lives in it, with those of the trade who live in, as many as there are beds for.
    for name, p in Q.places.items():
        own = f"{name}/home"
        its = [post for post in posts if post[0] == name]
        if own not in homes or not its or p["group"] == "homes":
            left += its if p["group"] != "homes" else []
            continue
        head = person(its[0], its[0][1], own, name)
        room[own] = homes[own]["beds"] - 1
        if head["age"] > 26 and room[own] > 0 and dice(book["seed"], "alone", name).random() < 0.8:
            partner(head, own)
            room[own] -= 1
        for post in its[1:]:
            if post[1] in book["livesIn"] and room[own] > 0:
                person(post, post[1], own, name)
                room[own] -= 1
            else:
                left.append(post)
    # The professor's house has the first professor of the quarter in it.
    for name, p in Q.places.items():
        if p.get("rank") == "learned" and f"{name}/home" in homes:
            post = next((post for post in left if post[1] == "professor"), None)
            if post:
                left.remove(post)
                head = person(post, post[1], f"{name}/home", post[0])
                partner(head, f"{name}/home")
                for role, n in p["posts"].items():
                    for i in range(n):
                        person((name, role, i), role, f"{name}/home", name)
                room[f"{name}/home"] = 0
    free = [h for h in homes if h not in room]
    dice(book["seed"], "homes").shuffle(free)
    # Everybody else with a post here rents near it; the better off have more than one room.
    left.sort(key=lambda post: {"learned": 0, "burgher": 0, "artisan": 1}.get(rank.get(post[1], ""), 2))
    for post in left:
        if not free:
            print("  no home left for", post)
            continue
        at = Q.places[post[0]]["outside"]
        well_off = rank.get(post[1]) in ("learned", "burgher")
        home = min(free, key=lambda h: math.dist(homes[h]["place"]["outside"][:2], at[:2]) - (60000 if well_off and homes[h]["beds"] > 2 else 0))
        free.remove(home)
        head = person(post, post[1], home, post[0])
        if head["age"] > 26 and homes[home]["beds"] > 1 and dice(book["seed"], "alone", home).random() < 0.6:
            partner(head, home)
    # And in the rest live those whose work is elsewhere, or anywhere.
    others = [o for o in book["others"] for _ in range(o["share"])]
    for home in free:
        d = dice(book["seed"], "other", home)
        o = d.choice(others)
        head = person(("other", home), o["role"], home, None, o["sex"], o.get("age"), kind=o["day"])
        head["hours"] = o["hours"]
        if o["role"] == "student":
            head["rank"] = "student"
        if not o.get("alone") and head["age"] > 26 and homes[home]["beds"] > 1 and d.random() < 0.65:
            partner(head, home)
        elif o["role"] == "student" and homes[home]["beds"] > 2:
            second = person(("mate", home), "student", home, None, "male", kind="student")
            second["hours"], second["rank"] = o["hours"], "student"
    # And some whose days are like nobody else's.
    for role, c in book["characters"].items():
        if role == "note":
            continue
        d, where, was = dice(book["seed"], "character", role), c["in"], None
        if where != "street" and where not in [p["kind"] for p in Q.places.values()]:
            was = next((p for p in people if p["role"] == where and "steps" not in p and not p["work"] and (where.endswith("'s wife") or p["home"] not in shared(people, p))), None)
            if not was:
                raise SystemExit(f"{role}: no {where} to be instead of")
            was["role"] = role
        elif where == "street":
            was = person(("character", role), role, "street", None, c["sex"])
        else:
            lodged = [p["home"] for p in people]
            inn = min((p for p in Q.places.values() if p["kind"] == where), key=lambda p: p["id"])
            rooms = [f"{inn['id']}/{r['id']}" for r in inn["rooms"] if r["kind"] == "guest_room"]
            was = person(("character", role), role, next(r for r in rooms if r not in lodged), None, c["sex"], None, d.choice(book["surnames"][c.get("rank", "common")]))
        if "age" in c:
            was["age"] = d.randint(*c["age"])
        was.update(kind="own", steps=c["steps"], up=c["up"], rank=c.get("rank", "common"))
    return people


def shared(people, one):
    """The homes somebody else lives in too."""
    return {p["home"] for p in people if p is not one}


# ---------------------------------------------------------------- how their days go

class Week:
    def __init__(self, Q, people, nature):
        self.Q, self.people, self.nature, self.taken = Q, people, nature, Taken()
        self.of_kind = collections.defaultdict(list)
        for p in Q.places.values():
            self.of_kind[p["kind"]].append(p)
        self.beds = collections.Counter()
        self.at_work, self.bed = {}, {}
        # A rented room is its lodger's.
        self.rented = {s for one in people if "/guest-room" in one["home"] for some in Q.beds_and_seats(one["home"]) for s in some}
        for one in people:
            beds = Q.beds_and_seats(one["home"])[0]
            self.bed[one["id"]] = beds[self.beds[one["home"]] // 2 % len(beds)]
            self.beds[one["home"]] += 1
            if one["work"]:
                self.at_work[one["id"]] = self.work_spots(one)

    def work_spots(self, one):
        """Where somebody stands at their work, the likeliest first."""
        Q, place, role = self.Q, one["work"], one["role"]
        if Q.places[place]["group"] == "homes":
            home = one["home"].split("/")[1]
            return Q.of(place, "work", home=home) + Q.of(place, "sit", home=home)
        its = Q.of(place, "work")
        if role in ("cook",):
            first = Q.of(place, "work", COOKING) + (Q.of(place, "work", COOKING, "home") if ("home" in [h["id"] for h in Q.places[place]["homes"]]) else [])
        elif role in ("shop girl", "shop assistant", "cashier", "waitress", "waiter", "serving maid", "hotel keeper", "porter", "innkeeper", "tavern keeper"):
            first = Q.of(place, "work", SERVING)
        elif role in ("clerk", "mayor", "town clerk", "bank director", "chapter secretary", "professor", "curator"):
            first = Q.of(place, "work", DESKS)
        elif role in ("chambermaid", "maid"):
            first = [s for s in Q.of(place, "sit") if Q.room.get(s, {}).get("kind") == "guest_room" and s not in self.rented]
        else:
            first = [s for s in its if Q.ways["spots"][s][3] not in SERVING]
        rest = [s for s in its if s not in first]
        # Where every bench and counter is taken, they are on the floor.
        rest += Q.of(place, "visit")
        return first + rest

    def hours(self, one):
        """From when to when somebody works on an ordinary day."""
        place = self.Q.places[one["work"]] if one["work"] else None
        if not place:
            # A husband who came with his wife's post works like any other of his trade.
            return one.get("hours") or next((o["hours"] for o in self.Q.book["others"] if o["role"] == one["role"]), None)
        if not place["hours"]:
            return 7, 19
        a, b = place["hours"]
        if b - a <= 12:
            return a, b
        # Open longer than anybody can stand: some come early, some late.
        mates = [p["id"] for p in self.people if p["work"] == one["work"]]
        late = mates.index(one["id"]) % 2 == 1
        return (max(a, 13), min(b, 23)) if late else (max(a, 6), max(a, 6) + 10)

    def open(self, place, day, a, b):
        if day == SUNDAY and place["group"] not in KEPT_OPEN:
            return False
        return bool(place["hours"]) and place["hours"][0] * 60 <= a and b <= place["hours"][1] * 60

    def of_kind_any(self, kinds):
        return self.Q.places.values() if kinds == "any" else [p for k in kinds.split() for p in self.of_kind[k]]

    def day(self, one, day):
        Q = self.Q
        d = dice(Q.book["seed"], one["id"], day)
        home_place, home = (one["home"] + "/").split("/")[:2]
        bed = self.bed[one["id"]]
        at_home = Q.beds_and_seats(one["home"])[1]
        nature = self.nature.get(one["id"], {})
        sociable = nature.get("facets", {}).get("sociability", 3)
        drinks = "heavyDrinker" in nature.get("presets", []) or "drinks" in " ".join(nature.get("habits", []))
        habit = dice(Q.book["seed"], one["id"])
        jitter = lambda most: d.randint(-most, most)
        wants = []          # (from, to, activity, the spots that would do): what the day is made of; the rest is home

        def stints(a, b, activity, spots, least=35, most=100):
            """A long stay, moved about in."""
            if not spots:
                return
            while b - a > 5:
                c = b if b - a < most else min(b, a + d.randint(least, most))
                if b - c < least:
                    c = b
                some = spots[:]
                if len(some) > 1:       # the likeliest first, mostly
                    i = min(int(d.expovariate(0.7)), len(some) - 1)
                    some.insert(0, some.pop(i))
                wants.append((a, c, activity, some))
                a = c

        def errand(a, minutes):
            kinds, weights = zip(*[(k, w) for k, w in Q.book["errands"].items() if k == "square" or any(self.open(p, day, a, a + minutes) for p in self.of_kind[k])] or [("square", 1)])
            kind = d.choices(kinds, weights)[0]
            if kind == "square":
                spots = [f"square/{i}" for i in d.sample(range(len(Q.ways["square"])), min(8, len(Q.ways["square"])))]
            else:
                places = [p for p in self.of_kind[kind] if self.open(p, day, a, a + minutes)]
                # Everybody has a shop they go to, and now and then goes to another.
                place = places[habit.randrange(len(places))] if d.random() < 0.7 else d.choice(places)
                spots = Q.of(place["id"], "visit") + Q.of(place["id"], "sit")
            if spots:
                wants.append((a, a + minutes, "errand", spots))

        def away(a, b, activity):
            wants.append((a, b, activity, [f"edge/{habit.randrange(len(Q.ways['edge']))}"]))

        def step(a, b, activity, where, more={}):
            """One of the things somebody's own days are made of (characters in residents_1880.json)."""
            if day not in more.get("days", range(7)) or d.random() > more.get("chance", 1.0):
                return
            a, b = a * 60 + (0 if where == "lamps" else jitter(5)), b * 60
            how, _, rest = where.partition(" ")
            its = [p for k in rest.split() for p in self.of_kind[k] if self.open(p, day, a, b) or p["hours"] == [0, 24] or k == "church"] if how != "home" else []
            stay = more.get("stay", [35, 90])
            if how == "lamps":
                # The round goes from each to the next.
                left, here, t = Q.of("street", "stand", {"lamp"}), self.bed[one["id"]], a
                rounds = list(self.round) if hasattr(self, "round") else []
                if not rounds:
                    while left:
                        here = min(left, key=lambda s: Q.minutes(here, s))
                        left.remove(here)
                        rounds.append(here)
                    self.round = rounds
                here = rounds[0]
                for lamp in rounds:
                    t += Q.minutes(here, lamp) if t > a else 0
                    long = 3.2 if "stay" not in more else d.randint(*stay)
                    if t + long > b:
                        return
                    wants.append((t, t + long, activity, [lamp]))
                    here, t = lamp, t + long
                return
            while b - a > 5:
                c = b if b - a < stay[1] + stay[0] * 0.5 else a + d.randint(*stay)
                if how == "square":
                    i = sum(map(ord, one["id"]))
                    n = len(Q.ways["square"])
                    spots = [f"square/{(i + k) % n}" for k in range(n)] if more.get("same") else [f"square/{k}" for k in d.sample(range(n), min(10, n))]
                elif how == "edge":
                    spots = [f"edge/{sum(map(ord, where + one['id'])) % len(Q.ways['edge'])}"]
                elif how == "bed":
                    spots = [bed]
                elif how == "own":
                    spots = d.sample(at_home, len(at_home))
                elif how == "home":
                    hosts = [p for p in self.people if p["role"] == rest]
                    spots = [s for h in d.sample(hosts, len(hosts)) for s in Q.beds_and_seats(h["home"])[1]]
                elif how == "door":
                    doors = Q.of("street", "stand", {"door"})
                    named = {f"street/{p['id']}-{n}" for p in self.of_kind_any(rest) for n in (1, 2)}
                    spots = [s for s in doors if s in named]
                    if more.get("same"):
                        spots.sort()
                    else:
                        d.shuffle(spots)
                else:           # sit or visit
                    spots = []
                    for p in d.sample(its, len(its)):
                        some = [s for s in Q.of(p["id"], how) if Q.room.get(s, {}).get("kind") != "guest_room"]
                        spots += d.sample(some, len(some))[:12]
                if not spots:
                    if how in ("sit", "visit") and all(self.of_kind[k] for k in rest.split()):
                        return      # shut today
                    raise SystemExit(f"{one['role']}: nowhere for {where}")
                wants.append((a, c, activity, spots))
                a = c + (2 if how in ("door", "square") else 0)

        work, kind = self.hours(one), one["kind"]
        for some in one.get("steps", ()):
            step(*some)
        works = bool(work) and (day != SUNDAY or (one["work"] and Q.places[one["work"]]["group"] in KEPT_OPEN))
        start, end = (work[0] * 60, work[1] * 60) if works else (0, 0)
        if works and one["work"]:
            spots = self.at_work[one["id"]]
            noon = 12 * 60 + habit.randrange(0, 60, 5)
            if start >= 11 * 60 or end <= 13 * 60 or one["home"].startswith(one["work"] + "/") and one["role"] in ("cook", "maid", "housekeeper"):
                stints(start, end, "work", spots)
            else:
                stints(start, noon, "work", spots)
                far = Q.minutes(spots[0], bed)
                if far < 4.0:
                    wants.append((noon + math.ceil(far), noon + 45, "meal", at_home))
                    back = noon + 45 + math.ceil(far)
                else:
                    eat = [s for k in ("inn", "tavern", "hotel") for p in self.of_kind[k] if self.open(p, day, noon, noon + 45) for s in Q.of(p["id"], "sit") if Q.room[s]["kind"] != "guest_room"]
                    eat.sort(key=lambda s: Q.minutes(spots[0], s) + d.random())
                    wants.append((noon + 5, noon + 40, "meal", eat[:12] or Q.of(one["work"], "sit") or spots))
                    back = noon + 50
                # Somebody is always sent out for something.
                if one["role"] in ("apprentice", "shop girl", "shop assistant", "porter", "maid", "caretaker", "journeyman baker", "clerk") and d.random() < 0.8 and end - back > 150:
                    out = back + d.randrange(30, end - back - 60)
                    stints(back, out, "work", spots)
                    errand(out + 4, d.randint(6, 14))
                    stints(out + 25, end, "work", spots)
                else:
                    stints(back, end, "work", spots)
        elif works and kind == "away":
            away(start + jitter(10), end + jitter(15), "work")
        elif works and kind == "market":
            stall = [f"square/{(habit.randrange(1000) + i) % len(Q.ways['square'])}" for i in range(len(Q.ways["square"]))]
            wants.append((start, end, "work", stall))
        elif works and kind == "carrying":
            t = start
            while t < end - 20:
                if 12 * 60 <= t < 12 * 60 + 40:
                    wants.append((t, t + 40, "meal", at_home))
                    t += 45
                elif d.random() < 0.35:
                    wants.append((t, t + 15, "work", [f"edge/{d.randrange(len(Q.ways['edge']))}"]))
                    t += 15
                elif d.random() < 0.45:
                    stay = d.randint(10, 35)
                    wants.append((t, t + stay, "work", [f"square/{i}" for i in d.sample(range(len(Q.ways["square"])), 8)]))
                    t += stay
                else:
                    errand(t, d.randint(5, 12))
                    t += 14
                t += d.randint(3, 9)
        elif works and kind == "student":
            halls = [s for p in self.of_kind["university_building"] if self.open(p, day, start, end) for s in Q.of(p["id"], "sit")]
            books = [s for p in self.of_kind["nation"] for s in Q.of(p["id"], "sit", {"reading_table"})]
            d.shuffle(halls), d.shuffle(books)
            a = start + d.choice((0, 60))
            wants.append((a, a + 105, "study", halls or books))
            if d.random() < 0.7:
                wants.append((a + 120, a + 210, "study", books or halls))
            if d.random() < 0.5:
                errand(16 * 60 + d.randrange(60), d.randint(8, 20))
        elif works and kind == "idle":
            t = start + d.randrange(60)
            while t < end - 40:
                wants.append((t, t + 40, "leisure", [f"square/{i}" for i in d.sample(range(len(Q.ways["square"])), 10)]))
                t += d.randint(70, 160)
        if kind == "home" and day != SUNDAY:
            for t in ((8 * 60 + 20 + d.randrange(100)), (10 * 60 + 30 + d.randrange(90)), (14 * 60 + d.randrange(150)))[:3 if d.random() < 0.4 else 2]:
                errand(t, d.randint(7, 18))
        if day == SUNDAY and kind != "own":
            pews = [s for p in self.of_kind["church"] for s in Q.of(p["id"], "sit", {"pew"})]
            busy = works and start < 12 * 60
            if pews and not busy and habit.random() < 0.85:
                d.shuffle(pews)
                wants.append((10 * 60 - d.randrange(1, 14), 11 * 60 + 40 + d.randrange(1, 8), "worship", pews[:40]))
            if not works and d.random() < 0.6:          # a walk
                a = 13 * 60 + d.randrange(120)
                if d.random() < 0.5:
                    away(a, a + d.randint(40, 90), "walk")
                else:
                    wants.append((a, a + d.randint(15, 40), "walk", [f"square/{i}" for i in d.sample(range(len(Q.ways["square"])), 10)]))
        # An evening out.
        women = one["sex"] == "female"
        what = "women" if women else "student" if one["rank"] == "student" else one["rank"] if one["rank"] in ("learned", "burgher") else "worker"
        chance = {"women": 0.06, "student": 0.5, "learned": 0.3, "burgher": 0.3, "worker": 0.28}[what] * (0.4 + 0.2 * sociable) * (1.4 if day in (5, SUNDAY) else 1.0)
        over = max((w[1] for w in wants), default=0)
        late = 0
        if kind != "own" and over < 21 * 60 and d.random() < (0.85 if drinks and not women else chance):
            a = max(over + 45, 19 * 60 + d.randrange(0, 75))
            b = min(a + d.randint(50, 150), 22 * 60 + 45)
            choice = {"tavern": 1} if drinks else Q.book["evenings"][what]
            kinds = [k for k in choice if any(self.open(p, day, a, b) or p["hours"] == [0, 24] for p in self.of_kind[k])]
            if kinds and b - a >= 30:
                k = d.choices(kinds, [choice[k] for k in kinds])[0]
                places = [p for p in self.of_kind[k] if self.open(p, day, a, b)]
                spots = [s for s in Q.of(d.choice(places)["id"], "sit") if Q.room[s]["kind"] != "guest_room"]
                if spots:
                    d.shuffle(spots)
                    wants.append((a, b, "leisure", spots))
                    late = b
        # Up in time for work, to bed when it is over.
        wants.sort(key=lambda w: w[0])
        first = wants[0][0] if wants else 9 * 60
        up = min(7 * 60 + habit.randrange(45), max(first - 60, 4 * 60)) if day != SUNDAY else min(8 * 60 + habit.randrange(40), max(first - 60, 4 * 60))
        if kind == "own":
            up = one["up"] * 60
        down = max(21 * 60 + 15 + habit.randrange(75), max((w[1] for w in wants), default=0) + 25)
        down = min(down, DAY - 10)

        now, here, at = [[0, "sleep", bed]], bed, 0
        def go(a, b, activity, spots):
            """Sets off so as to be there at a, or as soon as may be, and stays until b."""
            nonlocal here, at
            for spot in spots:
                way = Q.minutes(here, spot)
                leave = max(at, a - way)
                # Nobody lingers where the next is waiting for the place.
                if leave > at and spot != here and not self.taken.free(day, here, at, leave):
                    leave = at
                early = activity in ("errand", "leisure") and spot not in at_home and leave + way < a - 10
                if leave + way <= b - 3 and not early and self.taken.free(day, spot, leave + way, b):
                    break
            else:
                return False
            if spot != here:
                self.taken.take(day, here, at, leave)
            self.taken.take(day, spot, leave + way, b)
            if spot != here or now[-1][1] != activity:
                if now[-1][0] >= round(leave):
                    leave = now[-1][0] + 1
                now.append([round(leave), activity, spot])
            here, at = spot, b
            return True

        def fill(until):
            """At home until then."""
            while until - at > 12:
                back = Q.minutes(here, bed)
                a = at + back
                if until - a < 12:
                    return
                b = min(until, a + d.randint(35, 95))
                if until - b < 15:
                    b = until
                some = at_home[:]
                d.shuffle(some)
                hour = a / 60.0
                activity = "household" if women and 8 < hour < 19 else "meal" if any(m <= hour < m + 0.6 for m in (6, 7, 12, 18)) else "leisure"
                if not go(a, b, activity, some) and not go(a, b, activity, [bed]):
                    # No room at home: out, on the square or further off, sooner than back to bed.
                    stand = [f"square/{i}" for i in d.sample(range(len(Q.ways["square"])), 10)]
                    off = f"edge/{habit.randrange(len(Q.ways['edge']))}"
                    if not go(at + Q.minutes(here, stand[0]), b, "walk", stand) and not go(at + Q.minutes(here, off), max(b, at + Q.minutes(here, off) + 10), "walk", [off]):
                        return

        at = up
        if one["role"] == "seamstress working at home":
            at_home = Q.of(home_place, "work", home=home) + at_home
        for a, b, activity, spots in wants:
            # Home between two things only if it is worth the way there and back.
            gap = a - at
            if here == bed or gap > 2 * Q.minutes(here, bed) + 25:
                fill(a - min(Q.minutes(bed, s) for s in spots[:3]))
            go(a, b, activity, spots)
        fill(down)
        leave = max(at, now[-1][0] + 1, down - Q.minutes(here, bed))
        now.append([min(DAY - 1, round(leave)), "sleep", bed])
        return now

    def make(self):
        for one in self.people:
            one["days"], one["week"] = [], []
        # Those with a post choose their spots first.
        order = sorted(self.people, key=lambda p: (not p["work"], p["kind"] != "own", p["kind"] != "market", p["id"]))
        for day in range(7):
            for one in order:
                made = self.day(one, day)
                if made not in one["days"]:
                    one["days"].append(made)
                one["week"].append(one["days"].index(made))


# ---------------------------------------------------------------- output and checks

ELSEWHERE = ("day labourer", "railway worker", "brewery hand", "carter", "town porter", "market seller", "washerwoman")


def write(Q, people):
    keep = ("id", "name", "sex", "age", "role", "rank", "home", "work", "with", "seed", "week", "days")
    with open(os.path.join(OUT, "residents.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write('{"note":"Made by Scripts/Uppsala/town_people.py: change residents_1880.json, not this.",\n"people":[\n')
        f.write(",\n".join(json.dumps({k: p[k] for k in keep if p.get(k) is not None}, ensure_ascii=False, separators=(",", ":")) for p in people))
        f.write("\n]}\n")
    by = collections.defaultdict(list)
    for p in people:
        if p["home"] != "street":
            by[p["home"].split("/")[0]].append(p)
    lines = ["# The people round Stora torget", "",
             "Made by `Scripts/Uppsala/town_people.py`: change `residents_1880.json`, not this page. How it works is in [Uppsala-Map.md](Uppsala-Map.md), \"The people\". All of them are invented.", "",
             f"{len(people)} grown people in {len({p['home'] for p in people})} homes; {sum(1 for p in people if p['work'])} of them work in one of the quarter's places.", "",
             "| Lives at | Name | Age | What | Works at |", "|---|---|---|---|---|"]
    for place in sorted(by, key=lambda i: Q.places[i]["name"]):
        for p in by[place]:
            work = Q.places[p["work"]]["name"] if p.get("work") else ""
            lines.append(f"| {Q.places[place]['name']}, {Q.places[place]['street'] or Q.places[place]['near']} | {p['name']} | {p['age']} | {p['role']} | {work} |")
    lines += [f"| The street | {p['name']} | {p['age']} | {p['role']} |  |" for p in people if p["home"] == "street"]
    with open(os.path.join(ROOT, "Docs", "Uppsala-Residents.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def check(Q):
    people, wrong = load(OUT, "residents.json")["people"], []
    wrong += [f"two people are called {n}" for n, c in collections.Counter(p["id"] for p in people).items() if c > 1]
    wrong += [f"two people are named {n}" for n, c in collections.Counter(p["name"] for p in people).items() if c > 1]
    walks, out, there = [], collections.Counter(), collections.defaultdict(list)
    for p in people:
        place, home = (p["home"] + "/").split("/")[:2]
        if place != "street" and not home.startswith("guest-room") and (place not in Q.places or home not in [h["id"] for h in Q.places[place]["homes"]]):
            wrong.append(f"{p['id']}: no such home as {p['home']}")
        if len(p["week"]) != 7 or not all(0 <= d < len(p["days"]) for d in p["week"]):
            wrong.append(f"{p['id']}: their week does not add up")
            continue
        for day, index in enumerate(p["week"]):
            some = p["days"][index]
            spent = collections.Counter()
            for i, (at, activity, _) in enumerate(some):
                spent[activity] += (some[i + 1][0] if i + 1 < len(some) else DAY) - at
            if spent["sleep"] > 12 * 60:
                wrong.append(f"{p['id']} {p['role']} {WEEKDAYS[day]}: {spent['sleep'] / 60:.0f} hours in bed")
            if day != SUNDAY and spent["work"] < 3 * 60 and (p.get("work") or p["role"] in ELSEWHERE):
                wrong.append(f"{p['id']} {p['role']} {WEEKDAYS[day]}: works {spent['work']} minutes")
            if some[0][0] != 0 or some[0][1] != "sleep" or some[-1][1] != "sleep" or some[0][2] != some[-1][2]:
                wrong.append(f"{p['id']} {WEEKDAYS[day]}: does not wake and go to bed in the same bed")
            for i, (at, activity, spot) in enumerate(some):
                end = some[i + 1][0] if i + 1 < len(some) else DAY
                if spot not in Q.spots:
                    wrong.append(f"{p['id']} {WEEKDAYS[day]}: no such spot as {spot}")
                    continue
                if not 0 <= at < DAY or end <= at:
                    wrong.append(f"{p['id']} {WEEKDAYS[day]}: {activity} at {at} is out of order")
                if i:
                    way = Q.minutes(some[i - 1][2], spot)
                    if way > end - at + 1:
                        wrong.append(f"{p['id']} {WEEKDAYS[day]}: {way:.0f} minutes to {spot}, {end - at} to do it in")
                    if way > 0.5:
                        walks.append(way)
                        for m in range(at, int(at + way) + 1):
                            out[day, m // 30] += 1 / 30
                    if activity != "sleep" and not spot.startswith("edge/"):
                        there[day, spot].append((at + way, end, p["id"]))
                    owner = Q.places.get(spot.split("/")[0])
                    if owner and activity in ("errand", "leisure") and owner["hours"] and spot in Q.of(owner["id"]) and not (owner["hours"][0] * 60 - 2 <= at + way and at + way < owner["hours"][1] * 60):
                        wrong.append(f"{p['id']} {WEEKDAYS[day]}: comes to {owner['id']} at {at // 60}:{at % 60:02d} when it is shut")
    double = 0
    for (day, spot), some in there.items():
        some.sort()
        double += sum(1 for a, b in zip(some, some[1:]) if b[0] < a[1] - 4 and a[2] != b[2])
    jobs = collections.Counter((p["work"], p["role"]) for p in people if p.get("work"))
    for place in Q.places.values():
        if place["group"] != "homes":
            for role, n in place["posts"].items():
                if jobs[place["id"], role] != n:
                    wrong.append(f"{place['id']}: {jobs[place['id'], role]} of {n} {role}")
    walks.sort()
    print(f"{len(people)} people, {sum(1 for p in people if p.get('work'))} with a post, {len({p['home'] for p in people})} homes; {len(walks) / 7 / len(people):.1f} walks a day each, "
          f"half of them under {walks[len(walks) // 2]:.1f} minutes, the longest {walks[-1]:.1f}; {double} times in the week two at one spot")
    for day in (2, SUNDAY):
        print(f"  walking at a time on a {WEEKDAYS[day]}: " + " ".join(f"{h}h:{(out[day, 2 * h] + out[day, 2 * h + 1]) / 2:.0f}" for h in range(4, 24)))
    if double > 40:
        wrong.append(f"{double} times two at one spot")
    for line in wrong[:50]:
        print("WRONG", line)
    print(f"{len(wrong)} wrong")
    return 1 if wrong else 0


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    Q = Quarter()
    if "--check" not in sys.argv:
        nature = os.path.join(DATA, "personalities.json")
        people = make_people(Q)
        Week(Q, people, load(nature) if os.path.exists(nature) else {}).make()
        write(Q, people)
    return check(Q)


if __name__ == "__main__":
    sys.exit(main())
