"""Lists everybody round Stora torget by what keeps them occupied, and every occupation the town has a post for.

    python -I Scripts\\Uppsala\\list_occupations.py

Reads residents.json, personalities.json and places.json; writes Docs/Uppsala-Occupations.md. The mysteries' casts and the
occupations nobody has yet are written here by hand.
"""
import collections
import json
import os
import re

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
GAME = os.path.join(ROOT, "VaesenGame")


def read(*parts):
    with open(os.path.join(GAME, *parts), encoding="utf-8") as f:
        return json.load(f)


PEOPLE = read("Content", "Vaesen", "Data", "Uppsala", "residents.json")["people"]
SHEETS = read("Data", "Uppsala", "personalities.json")
PLACES = read("Data", "Uppsala", "places.json")
PLACES = {p["id"]: p for p in (PLACES["places"] if isinstance(PLACES, dict) and "places" in PLACES else PLACES)}
BY_ID = {p["id"]: p for p in PEOPLE}

TRADE = {"Goldsmith": "goldsmith", "Spectacle maker": "spectacle maker", "Watchmaker": "watchmaker", "Locksmith": "locksmith",
         "Coppersmith": "coppersmith", "Hatter": "hatter", "Upholsterer": "upholsterer"}
SHOP = {"Ironmonger": "ironmonger", "Tobacconist": "tobacconist", "Bookseller": "bookseller", "Grocer": "grocer"}
AT = {"chapter_house": "of the cathedral chapter", "town_hall": "at the Town Hall", "bank": "at the bank", "hotel": "at a hotel",
      "inn": "at an inn", "nation": "of a student nation", "university_building": "at the university", "photographer": "to the photographer"}


def english(place):
    return re.sub(r"\s*\((real|real name)\)", "", place["english"])


def occupation(person):
    role = person["role"]
    place = PLACES.get(person.get("work"))
    if role.endswith("'s wife"):
        husband = BY_ID.get(person.get("with"))
        return "housewife, married to the " + occupation(husband) if husband else "housewife"
    if not place:
        return role
    is_a, kind = english(place), place["kind"]
    if is_a in TRADE:
        trade = TRADE[is_a]
        return {"master": "master " + trade, "journeyman": "journeyman " + trade, "apprentice": trade + "'s apprentice"}.get(role, role)
    if is_a in SHOP and role in ("dealer", "shop assistant"):
        return SHOP[is_a] if role == "dealer" else SHOP[is_a] + "'s shop assistant"
    if role in ("clerk", "cashier", "porter", "caretaker", "curator", "assistant", "cook", "waiter", "chambermaid"):
        return role + " " + AT.get(kind, "")
    if role in ("maid", "housekeeper"):
        return role + (" at an inn" if kind == "inn" else " in a professor's house")
    return role.strip()


GROUPS = [
    ("Crafts and workshops", lambda o, p: any(t in o for t in TRADE.values()) or p["role"] in ("tailor", "seamstress", "photographer", "assistant", "seamstress working at home")),
    ("Food, drink and lodging", lambda o, p: p["role"] in ("baker", "journeyman baker", "shop girl", "confectioner", "tavern keeper", "serving maid", "hotel keeper", "innkeeper", "stable hand", "cook", "waiter", "waitress", "chambermaid", "porter") or "at an inn" in o),
    ("Shops and trade", lambda o, p: p["role"] in ("dealer", "shop assistant", "bookseller", "grocer", "apothecary", "dispenser", "market seller")),
    ("Town, bank and church", lambda o, p: p["role"] in ("mayor", "town clerk", "clerk", "caretaker", "bank director", "cashier", "chapter secretary", "vicar", "curate", "sexton", "organist")),
    ("University and students", lambda o, p: p["role"] in ("professor", "curator", "student")),
    ("Hard and heavy work", lambda o, p: p["role"] in ("day labourer", "railway worker", "brewery hand", "carter", "town porter", "washerwoman")),
    ("Servants in a home", lambda o, p: p["role"] in ("maid", "housekeeper")),
    ("Housewives", lambda o, p: p["role"].endswith("'s wife")),
    ("No work", lambda o, p: True),
]


def clock(minute):
    minute = round(minute / 15) * 15        # the walk there makes for odd minutes
    return "%d:%02d" % (minute // 60, minute % 60) if minute % 60 else "%d" % (minute // 60)


def name_of(place_id):
    return PLACES[place_id]["name"] if place_id in PLACES else place_id


def busy(person):
    """A line on how the days really go, read off the timetable."""
    home = person["home"].split("/")[0]
    out, visits, evenings, church = [], collections.Counter(), collections.Counter(), False
    weekday = person["days"][person["week"][2]]
    places = collections.Counter()
    first = last = None
    for index, (minute, what, spot) in enumerate(weekday):
        end = weekday[index + 1][0] if index + 1 < len(weekday) else 1440
        if what in ("work", "study"):
            first = minute if first is None else first
            last = end
            places[spot.split("/")[0]] += end - minute
    for number in person["week"]:
        day, been = person["days"][number], set()
        for minute, what, spot in day:
            place = spot.split("/")[0]
            if what == "errand":
                visits["square" if place == "square" else place] += 1
            elif what == "worship":
                church = True
            elif what == "leisure" and minute >= 17 * 60 and place not in (home, "square", "edge"):
                been.add(place)
        evenings.update(been)
    if first is not None:
        if person["role"] == "student":
            where = "reads at " + " and ".join(name_of(p) for p, _ in places.most_common(2))
        elif set(places) == {"edge"}:
            where = "works outside the quarter"
        elif "edge" in places:
            where = "carries goods between the square and the rest of the town"
        elif "square" in places:
            where = "stands on Stora torget"
        elif set(places) == {home}:
            where = "lives and works at " + name_of(home)
        else:
            where = "works at " + " and ".join(name_of(p) for p, _ in places.most_common(2))
        out.append("%s, %s-%s" % (where, clock(first), clock(last)))
    elif any(what == "leisure" and spot.startswith("square") for _, what, spot in weekday):
        out.append("sits about at home and on Stora torget all day")
    elif any(what == "household" for _, what, _ in weekday):
        out.append("sews at home, and keeps house" if "working at home" in person["role"] else "keeps house")
    if visits and person["role"] not in ("carter", "town porter"):
        shops = [name_of(p) if p != "square" else "the square" for p, _ in visits.most_common(2)]
        out.append("%d errands a week, mostly to %s" % (sum(visits.values()), " and ".join(shops)))
    if evenings:
        out.append("evenings at " + ", ".join("%s (%d)" % (name_of(p), n) for p, n in evenings.most_common(2)))
    if church:
        out.append("church on Sunday")
    if "heavyDrinker" in SHEETS[person["id"]]["presets"]:
        out.append("**drinks most days**")
    return "; ".join(out) or "at home"


MYSTERIES = [
    ("Uppsala, met in any mystery", [
        ("Nils Fredrik Hallgren", 58, "assistant vicar of Gamla Uppsala"), ("Karl Edvard Hägg", 44, "senior police constable"),
        ("Henrik Ekelund", 34, "university lecturer who collects folk belief"), ("Johan August Blom", 47, "newspaper editor"),
        ("Brita Strand", 52, "keeper of the coaching inn on the northern road"), ("Elin Alm", 19, "maid of all work at the Society's house")]),
    ("Gruvbo", [
        ("Stina Mårtensdotter", 56, "farm wife"), ("Jakob Hansson", 60, "mine-owning farmer (bergsman)"), ("Halvar Berggren", 49, "mine-owning farmer who sold half his share"),
        ("Hulda Jakobsdotter", 21, "young farm wife"), ("Algot Halvarsson", 27, "mining company overseer"), ("Kristina Olsdotter", 63, "wise woman, herbalist and midwife"),
        ("Ivar Lund", 66, "old soldier, night watchman at the mine"), ("Mirja Koski", 50, "widow who takes in washing"), ("Vilho Jakobsson", 24, "farmhand and part-time miner"),
        ("Signe Mikaelsdotter", 19, "farm maid"), ("Margit Halvarsdotter", 20, "dairymaid and housekeeper")]),
    ("The Dance of Dreams (from the published mystery, not invented here)", [
        ("Olaus Klint", 40, "private detective"), ("Sami Harjula", 45, "innkeeper"), ("Sophia Harjula", 16, "innkeeper's daughter, serves at the inn"),
        ("Jonathan Gnejs", 48, "farmer"), ("Lisa Finkel", 33, "chemist"), ("Niels Klarhed", 61, "vicar"), ("Ingelie Holm", 52, "cook"), ("Sven Kruse", 24, "waiter")]),
]

IDEAS = [
    ("Poor and idle", [
        ("Homeless drunk", "begs by the church in the morning, drinks what it brings, thrown out at closing, sleeps in a stable or the police cell"),
        ("Beggar", "a fixed corner on market days, the soup kitchen at noon, the poorhouse in winter"),
        ("Pauper in the poorhouse", "chops wood and picks oakum for their keep, let out on Sundays"),
        ("Gambler", "sleeps till noon, borrows, plays cards in the back room, visits the pawnbroker"),
        ("Rag and bone collector", "goes from yard to yard with a sack, sells to the dealer at dusk"),
        ("Petty thief", "watches the market crowd by day, the pawnbroker's back door by night"),
        ("Released prisoner looking for work", "asks at every workshop, is turned away, ends at the tavern"),
        ("Invalid", "sits at the window all day and sees everything in the street"),
        ("Woman with too many children and no husband", "sews by the window, queues for soup, hides from the landlady")]),
    ("Rich and idle", [
        ("Rich housewife", "orders the cook about, pays calls 1-3, tries on hats, coffee at the confectioner's, a dinner party on Thursdays"),
        ("Man of private means", "reads the papers at the hotel, walks, writes letters to the editor"),
        ("Heir who spends it", "up at noon, tailor, restaurant, theatre, cards"),
        ("Colonel's widow", "chapel, charity committee, gossip, a lapdog walked twice a day"),
        ("Eternal student", "fifteen years at the nation without an exam: punsch, songs, debts, avoids his tailor"),
        ("Marriageable daughter", "piano, embroidery, walks with a chaperone, letters nobody may see"),
        ("Charity lady", "the soup kitchen, the orphanage, and telling the poor how to live")]),
    ("On the streets", [
        ("Lamplighter", "lights the gas lamps at dusk and puts them out at dawn, sleeps by day"),
        ("Chimney sweep", "from roof to roof by the week, sees into every home"),
        ("Night-soil man", "empties the privies after midnight, asleep when others eat"),
        ("Organ grinder", "a new corner every hour, the tavern when it rains"),
        ("Pedlar", "comes with the train, sells from door to door, sleeps at the lodging house"),
        ("Fortune teller", "a booth on market days, private callers after dark"),
        ("Street preacher", "speaks on the square at noon, chapel in the evening"),
        ("Newspaper seller", "fetches the papers at five, shouts them out till they are gone"),
        ("Rat catcher", "cellars and warehouses with a dog, paid by the tail")]),
    ("Learning, art and the uncanny", [
        ("Body snatcher for the anatomists", "helps at the hospital by day, the churchyard on moonless nights"),
        ("Medium", "sleeps late, holds seances for widows on Tuesdays and Fridays"),
        ("Cunning man or woman", "cures cattle and toothache, sought in secret by those who laugh by day"),
        ("Failed poet", "writes in the mornings, reads aloud at the confectioner's, lives on coffee"),
        ("Amateur archaeologist", "digs at the mounds, bores the museum's curator"),
        ("Painter", "sells portraits to burghers, paints the river at dawn")]),
    ("Children", [
        ("Schoolchild", "school 8-2, errands, plays in the yard till called in"),
        ("Errand boy", "runs messages for pennies between shops and hotel"),
        ("Match girl", "sells matches outside the taverns until late"),
        ("Street urchin", "a gang of four with a den in a warehouse")]),
]


def main():
    lines = ["# Who does what", "",
             "Made by `Scripts/Uppsala/list_occupations.py`; do not edit by hand. An occupation here is whatever fills a person's days, paid or not.", ""]
    grouped = collections.OrderedDict((title, []) for title, _ in GROUPS)
    for person in PEOPLE:
        what = occupation(person).strip()
        grouped["Housewives" if what.startswith("housewife") else next(title for title, fits in GROUPS if fits(what, person))].append((what, person))
    cast = sum(len(c) for _, c in MYSTERIES)
    different = len({what for rows in grouped.values() for what, _ in rows if not what.startswith("housewife")}) + 1
    lines += ["- **%d people round Stora torget**, with %d different occupations (housewives counted as one)." % (len(PEOPLE), different),
              "- **%d characters from the mysteries.**" % cast]
    filled = collections.Counter(p["role"] for p in PEOPLE if p.get("work"))
    posts = collections.defaultdict(lambda: [0, collections.Counter()])
    for place in PLACES.values():
        for role, number in place.get("posts", {}).items():
            posts[role][0] += number
            posts[role][1][english(place)] += number
    ideas = sum(len(rows) for _, rows in IDEAS)
    lines += ["- **%d occupations the town has a post for**, %d of which somebody has today." % (len(posts), len([r for r in posts if filled[r]])),
              "- **%d suggestions** that nobody has and nothing is made for yet." % ideas, "", "## 1. The people round Stora torget", ""]
    for title, rows in grouped.items():
        lines += ["### %s (%d)" % (title, len(rows)), "", "| Name | Age | Occupation | What fills the days |", "|---|---|---|---|"]
        for what, person in sorted(rows, key=lambda row: (row[0], row[1]["name"])):
            lines.append("| %s | %d | %s | %s |" % (person["name"], person["age"], what, busy(person)))
        lines.append("")
    lines += ["## 2. Characters from the mysteries", ""]
    for title, rows in MYSTERIES:
        lines += ["### " + title, "", "| Name | Age | Occupation |", "|---|---|---|"] + ["| %s | %d | %s |" % row for row in rows] + [""]
    lines += ["The castle also has a caretaker and a housekeeper, without names. Editor Blom is in the Gruvbo mystery too.", "",
              "## 3. Every occupation the town has a post for", "", "From the register of places, for the whole town. \"Filled\" is how many have somebody today; the rest are empty until more of the town is peopled.", "",
              "| Occupation | Posts | Filled | Where |", "|---|---|---|---|"]
    for role, (number, where) in sorted(posts.items()):
        names = [n for n, _ in where.most_common()]
        lines.append("| %s | %d | %s | %s |" % (role, number, filled[role] or "", ", ".join(names[:4]) + (" and %d more kinds" % (len(names) - 4) if len(names) > 4 else "")))
    lines += ["", "## 4. Suggestions: not made yet", "", "Written by hand as ideas. Nobody has these, and most need routines of their own.", ""]
    for title, rows in IDEAS:
        lines += ["### " + title, "", "| Occupation | What would fill the days |", "|---|---|"] + ["| %s | %s |" % row for row in rows] + [""]
    path = os.path.join(ROOT, "Docs", "Uppsala-Occupations.md")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines).rstrip() + "\n")
    assert sum(len(r) for r in grouped.values()) == len(PEOPLE)
    print(len(PEOPLE), "people,", different, "occupations;", cast, "in mysteries;", len(posts), "posts;", ideas, "ideas")
    print({t: len(r) for t, r in grouped.items()})


main()
