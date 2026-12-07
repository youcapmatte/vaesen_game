"""Builds L_WitchCatInn: a grey-box of the level "level-witch-cat-inn-november" (Vaesen.Framework.Mystery,
Content/vaesen/levels), where the mystery The Dance of Dreams is played.

A crossroads in spruce forest; the inn north of it with its stable to the east and, behind it, the overgrown garden
with the fallen conservatory and the root cellar; the road south to Billby Church and its churchyard (two kilometres
in the story, some 150 metres here). The inn is one storey and one room: the rooms of both floors and the attic are
markers along its walls, far enough apart that a clue at one is not found from the next (ClueRadius is 3.5 m).

Markers and waypoints are as in the Gruvbo map (CreateGruvboGreybox.py, which the helpers here are copied from):
"place:<placeId or affordanceId>" with "at:<waypoint>", and "way:<id>" with "to:<id>".

Safe to re-run: everything it made before (tag "greybox") is removed and built again; anything added by hand stays.

Run via Scripts/CreateWitchCatInnGreybox.bat (editor commandlet), or in the editor: File > Execute Python Script.
All measures below are metres; X is north, Y is east.
"""
import glob
import json
import math
import os
import random

import unreal

SUFFIX = os.environ.get("GREYBOX_SUFFIX", "")
MAP = "/Game/Vaesen/Maps/L_WitchCatInn" + SUFFIX
ASSETS = "/Game/Vaesen/Maps/WitchCatInn"
LOOKS = "/Game/Vaesen/Maps/Gruvbo/Materials"  # The grey-box colours are shared with the Gruvbo map.
TAG = "greybox"
HALF = 130.0  # The ground reaches this far from the middle.
STEP = 4.0  # Ground grid.

PLACES = [
    dict(id="inn", name="The Witch Cat Inn", at=(72, 0), yaw=180, w=40, d=18, h=4.6, barn=(72, 34, 180)),
    dict(id="church", name="Billby Church", at=(-92, 10), yaw=0, w=10, d=18, h=5.5),
]
# Where each affordance's marker stands. Indoors: (out of the door, to the right of it) from the middle of the house.
INDOORS = {
    "inn-taproom": (4.0, 0.0), "inn-kitchen": (5.0, -14.0), "inn-kitchen-pantry": (5.5, -18.5), "inn-staff-room": (-1.0, -17.5),
    "inn-parlour": (5.0, 12.0),
    "inn-guest-room-1": (-7.0, -17.5), "inn-guest-room-2": (-7.0, -12.5), "inn-guest-room-3": (-7.0, -7.5),
    "inn-guest-room-4": (-7.0, -2.5), "inn-guest-room-5": (-7.0, 2.5),
    "inn-locked-room": (-5.5, 8.0), "inn-locked-room-desk": (-7.5, 6.5), "inn-locked-room-bookshelf": (-7.5, 9.5),
    "inn-keepers-room": (-7.0, 14.0), "inn-daughters-room": (-7.0, 18.5),
    "inn-attic": (0.0, 17.5), "inn-attic-theatre": (3.5, 18.0),
    "church-sacristy": (-6.5, 2.5),
}
# Out of doors: where it is in the map, and the waypoint it is entered from.
OUTDOORS = {
    "inn-garden": ((94, 0), "garden"), "inn-conservatory": ((99, 11), "garden"), "inn-root-cellar": ((101, -10), "garden"),
    "church-bell-tower": ((-66, 20), "door-church"),
}
LEVEL_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "VaesenAPI", "Framework", "Vaesen.Framework.Mystery", "Content", "vaesen", "levels", "*witch-cat*.json")
EXPOSURE = float(os.environ.get("GREYBOX_EXPOSURE", "0.0"))
SQUARE = (40, 0)  # The crossroads below the inn: where the coach sets the players down.
GARDEN = (94, 0)
LAKE = dict(at=(128, -128), flat=30, fall=22, drop=3.0)
# Roads and paths, by place id or point: to the inn door, south to Billby, west to the ferry, the Uppsala road, and
# round the west end of the house to the garden.
PATHS = [
    [SQUARE, "inn"], [SQUARE, (0, 0), (-50, 6), "church"], [SQUARE, (40, -122)], [SQUARE, (44, 122)],
    ["inn", (60, -26), (92, -26), GARDEN],
]


def level_affordances():
    """By place id: the ids of its affordances as the level defines them, each with the id of what it is inside of."""
    with open(glob.glob(LEVEL_FILE)[0], encoding="utf-8") as file:
        level = json.load(file)

    def walk(items, parent):
        for item in items:
            yield item["id"], parent
            yield from walk(item.get("contains") or [], item["id"])

    return {place["id"]: list(walk(place.get("affordances") or [], None)) for place in level["places"]}

def level_names(place_id):
    """Every affordance of a place, at any depth, as the level defines it."""
    with open(glob.glob(LEVEL_FILE)[0], encoding="utf-8") as file:
        level = json.load(file)

    def walk(items):
        for item in items:
            yield item
            yield from walk(item.get("contains") or [])

    return [a for place in level["places"] if place["id"] == place_id for a in walk(place.get("affordances") or [])]


def smooth(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)

def rough(x, y):
    """The land before anything is dug or levelled: low, rolling forest ground."""
    return 1.2 * math.sin(x / 37.0) * math.cos(y / 45.0) + 0.8 * math.sin((x + y) / 21.0) + 0.3 * math.sin(x / 9.0 + 1.0) * math.sin(y / 11.0)


def level_spots():
    """Where the land is levelled or dug: (x, y, height, flat radius, fall-off)."""
    x, y = LAKE["at"]
    spots = [(x, y, rough(x, y) - LAKE["drop"], LAKE["flat"], LAKE["fall"])]
    inn = PLACES[0]
    level = rough(*inn["at"])
    # The inn, its yard down to the crossroads, the stable and the garden share one level.
    spots.append((inn["at"][0], inn["at"][1], level, 30.0, 14.0))
    spots.append((SQUARE[0], SQUARE[1], level, 12.0, 12.0))
    spots.append((inn["barn"][0], inn["barn"][1], level, 11.0, 10.0))
    spots.append((GARDEN[0] + 4, GARDEN[1], level, 16.0, 10.0))
    church = PLACES[1]
    spots.append((church["at"][0], church["at"][1], rough(*church["at"]), 24.0, 12.0))
    return spots


SPOTS = level_spots()


def door(place):
    """The spot just outside a house's door."""
    yaw = math.radians(place["yaw"])
    reach = place["d"] / 2.0 + 3.0
    return (place["at"][0] + math.cos(yaw) * reach, place["at"][1] + math.sin(yaw) * reach)


def height(x, y):
    h = rough(x, y)
    for sx, sy, level, flat, fall in SPOTS:
        distance = math.hypot(x - sx, y - sy)
        if distance < flat + fall:
            weight = 1.0 - smooth((distance - flat) / fall)
            h = h + (level - h) * weight
    return h

COUNT = int(2 * HALF / STEP) + 1
GRID = [[height(-HALF + i * STEP, -HALF + j * STEP) for j in range(COUNT)] for i in range(COUNT)]


def ground(x, y):
    """The height of the ground as it is built: the grid, read between its points."""
    u = min(max((x + HALF) / STEP, 0.0), COUNT - 1.001)
    v = min(max((y + HALF) / STEP, 0.0), COUNT - 1.001)
    i, j = int(u), int(v)
    a, b = u - i, v - j
    return (GRID[i][j] * (1 - a) + GRID[i + 1][j] * a) * (1 - b) + (GRID[i][j + 1] * (1 - a) + GRID[i + 1][j + 1] * a) * b


def place_height(place):
    return rough(*place["at"])

# ---------------------------------------------------------------------------------------------------------------------

actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
level_editor = unreal.get_editor_subsystem(unreal.LevelEditorSubsystem)
CUBE = unreal.load_asset("/Engine/BasicShapes/Cube")
CONE = unreal.load_asset("/Engine/BasicShapes/Cone")
CYLINDER = unreal.load_asset("/Engine/BasicShapes/Cylinder")
SPHERE = unreal.load_asset("/Engine/BasicShapes/Sphere")


def find(owner, wanted):
    """An engine function by its name without underscores: Python's spelling of 'IDs' and the like differs by version."""
    for name in dir(owner):
        if name.replace("_", "").lower() == wanted.lower():
            return getattr(owner, name)
    raise RuntimeError(f"{owner} has no {wanted}")


def material(name, colour, roughness=0.9):
    path = f"{LOOKS}/{name}"
    if unreal.EditorAssetLibrary.does_asset_exist(path):
        return unreal.load_asset(path)
    made = unreal.AssetToolsHelpers.get_asset_tools().create_asset(name, LOOKS, unreal.Material, unreal.MaterialFactoryNew())
    editing = unreal.MaterialEditingLibrary
    base = editing.create_material_expression(made, unreal.MaterialExpressionConstant3Vector, -300, 0)
    base.set_editor_property("constant", unreal.LinearColor(colour[0], colour[1], colour[2], 1.0))
    editing.connect_material_property(base, "", unreal.MaterialProperty.MP_BASE_COLOR)
    rough_node = editing.create_material_expression(made, unreal.MaterialExpressionConstant, -300, 200)
    rough_node.set_editor_property("r", roughness)
    editing.connect_material_property(rough_node, "", unreal.MaterialProperty.MP_ROUGHNESS)
    editing.recompile_material(made)
    unreal.EditorAssetLibrary.save_asset(path)
    return made


def vector(x, y, z):
    return unreal.Vector(x * 100.0, y * 100.0, z * 100.0)


def spawn(kind, x, y, z, yaw=0.0, pitch=0.0, folder="", label=""):
    actor = actors.spawn_actor_from_class(kind, vector(x, y, z), unreal.Rotator(roll=0.0, pitch=pitch, yaw=yaw))
    actor.tags = [TAG]
    if folder:
        actor.set_folder_path(f"Greybox/{folder}")
    if label:
        actor.set_actor_label(label)
    return actor


def block(mesh, x, y, z, size, look, yaw=0.0, pitch=0.0, folder="", label="", collide=True):
    """A basic shape (one metre across) stretched to size, with its middle at x, y, z."""
    actor = spawn(unreal.StaticMeshActor, x, y, z, yaw, pitch, folder, label)
    component = actor.static_mesh_component
    component.set_static_mesh(mesh)
    component.set_material(0, look)
    actor.set_actor_scale3d(unreal.Vector(size[0], size[1], size[2]))
    if not collide:
        component.set_collision_enabled(unreal.CollisionEnabled.NO_COLLISION)
    return actor


def marker(x, y, z, yaw, tags, folder, label, at=None):
    actor = spawn(unreal.TargetPoint, x, y, z, yaw, folder=folder, label=label)
    actor.tags = [TAG] + tags + ([f"at:{at}"] if at else [])
    return actor


class Ways:
    """The waypoints people walk by, and which lead to which."""

    def __init__(self):
        self.nodes, self.links = {}, {}

    def node(self, key, x, y):
        self.nodes.setdefault(key, (x, y))
        self.links.setdefault(key, set())
        return key

    def link(self, a, b):
        self.links[a].add(b)
        self.links[b].add(a)

    def nearest(self, x, y, among=None):
        return min(among or self.nodes, key=lambda k: math.hypot(self.nodes[k][0] - x, self.nodes[k][1] - y))

    def build(self):
        for key, (x, y) in self.nodes.items():
            actor = spawn(unreal.TargetPoint, x, y, ground(x, y) + 1.0, folder="Ways", label=f"Way {key}")
            actor.tags = [TAG, f"way:{key}"] + [f"to:{other}" for other in sorted(self.links[key])]


def sign(text, x, y, z, yaw, folder, size=85.0):
    actor = spawn(unreal.TextRenderActor, x, y, z, yaw, folder=folder, label=f"Sign {text}")
    component = actor.text_render
    component.set_text(text)
    component.set_world_size(size)
    component.set_horizontal_alignment(unreal.HorizTextAligment.EHTA_CENTER)
    component.set_text_render_color(unreal.Color(r=30, g=26, b=22, a=255))
    return actor


def house(key, name, at, yaw, w, d, h, base, looks, door_width=1.3, labelled=True, furnished=True):
    """Walls with a door in the middle of the front, a floor and a pitched roof. Local x points out of the door."""
    folder = f"Places/{key}"
    turn = math.radians(yaw)
    cos, sin = math.cos(turn), math.sin(turn)

    def out(lx, ly):
        return at[0] + lx * cos - ly * sin, at[1] + lx * sin + ly * cos

    def part(label, lx, ly, lz, size, look, pitch=0.0):
        x, y = out(lx, ly)
        return block(CUBE, x, y, base + lz, size, look, yaw, pitch, folder, f"{key} {label}")

    wall, floor = 0.25, 0.12
    door_height = 2.2
    # The floor goes well into the ground, so no gap shows where the land is not quite level.
    part("floor", 0, 0, floor - 1.0, (d, w, 2.0), looks["floor"])
    part("back wall", -d / 2 + wall / 2, 0, floor + h / 2, (wall, w, h), looks["wall"])
    for side in (-1, 1):
        part("side wall", 0, side * (w / 2 - wall / 2), floor + h / 2, (d, wall, h), looks["wall"])
        width = (w - door_width) / 2
        part("front wall", d / 2 - wall / 2, side * (door_width / 2 + width / 2), floor + h / 2, (wall, width, h), looks["wall"])
    part("lintel", d / 2 - wall / 2, 0, floor + (h + door_height) / 2, (wall, door_width, h - door_height), looks["wall"])

    # The roof: two slabs meeting at a ridge that runs along the front.
    slope = 35.0
    run = d / 2 + 0.5
    length = run / math.cos(math.radians(slope))
    rise = run * math.tan(math.radians(slope))
    for side in (-1, 1):
        part("roof", side * run / 2, 0, floor + h + rise / 2 + 0.05, (length, w + 0.8, 0.18), looks["roof"], pitch=-side * slope)
    # The gable ends, closed with a stepped wall.
    steps = 5
    for index in range(steps):
        span = d * (1 - (index + 0.5) / steps)
        for side in (-1, 1):
            part("gable", 0, side * (w / 2 - wall / 2), floor + h + (index + 0.5) * (d / 2 * math.tan(math.radians(slope))) / steps, (span, wall, d / 2 * math.tan(math.radians(slope)) / steps), looks["wall"])

    # A lamp under the roof: without one the sky's light does not reach indoors and the room is black.
    lx, ly = out(0, 0)
    lamp = spawn(unreal.PointLight, lx, ly, base + floor + h - 0.5, folder=folder, label=f"{key} lamp")
    lamp.light_component.set_mobility(unreal.ComponentMobility.MOVABLE)
    # Weak and short of reach: it throws no shadows, so a strong one would light the ground outside through the walls.
    lamp.light_component.set_intensity(110.0 + 6.0 * w * d / 10.0)
    lamp.light_component.set_attenuation_radius(max(w, d) * 55.0 + 150.0)
    lamp.light_component.set_light_color(unreal.LinearColor(1.0, 0.76, 0.5, 1.0))
    lamp.light_component.set_cast_shadows(False)

    if furnished:
        part("table", -d / 2 + 1.3, w / 4, floor + 0.375, (0.8, 1.6, 0.75), looks["wood"])
        part("bench", -d / 2 + 0.55, w / 4, floor + 0.225, (0.35, 1.6, 0.45), looks["wood"])
    if labelled:
        x, y = out(d / 2 + 0.06, 0)
        sign(name, x, y, base + floor + min(h - 0.35, door_height + 0.55), yaw, folder)
    return out


def remove_earlier():
    for actor in actors.get_all_level_actors():
        if TAG in [str(tag) for tag in actor.tags]:
            actors.destroy_actor(actor)


def mesh_asset(name, points, triangles, look, collide):
    """A static mesh from points (metres) and triangles, saved under ASSETS."""
    path = f"{ASSETS}/Meshes/{name}"
    if unreal.EditorAssetLibrary.does_asset_exist(path):
        unreal.EditorAssetLibrary.delete_asset(path)
    lists = unreal.GeometryScript_List
    edit = unreal.GeometryScript_MeshEdits
    mesh = unreal.DynamicMesh()
    find(edit, "addverticestomesh")(mesh, find(lists, "convertarraytovectorlist")([vector(*p) for p in points]))
    find(edit, "addtrianglestomesh")(mesh, find(lists, "convertarraytotrianglelist")([unreal.IntVector(a, b, c) for a, b, c in triangles]))
    options = unreal.GeometryScriptCreateNewStaticMeshAssetOptions()
    options.set_editor_property("enable_recompute_normals", True)
    options.set_editor_property("enable_recompute_tangents", True)
    options.set_editor_property("enable_collision", collide)
    options.set_editor_property("collision_mode", unreal.CollisionTraceFlag.CTF_USE_COMPLEX_AS_SIMPLE)
    made = find(unreal.GeometryScript_NewAssetUtils, "createnewstaticmeshassetfrommesh")(mesh, path, options)
    asset = made[0] if isinstance(made, tuple) else made
    if not isinstance(asset, unreal.StaticMesh):
        asset = unreal.load_asset(path)
    if asset is None:
        raise RuntimeError(f"Could not make {path}: {made}")
    asset.set_material(0, look)
    unreal.EditorAssetLibrary.save_asset(path)
    return asset


def path_points():
    by_id = {place["id"]: door(place) for place in PLACES}
    return [[by_id[p] if isinstance(p, str) else p for p in path] for path in PATHS]


def build_paths(look):
    """Ribbons lying just over the ground, to show the way between places."""
    points, triangles = [], []
    for path in path_points():
        for start, end in zip(path, path[1:]):
            length = math.hypot(end[0] - start[0], end[1] - start[1])
            if length < 0.5:
                continue
            ax, ay = (end[0] - start[0]) / length, (end[1] - start[1]) / length
            count = max(1, int(length / 2.0))
            first = len(points)
            for k in range(count + 1):
                x, y = start[0] + ax * length * k / count, start[1] + ay * length * k / count
                for side in (-1.4, 1.4):
                    px, py = x - ay * side, y + ax * side
                    points.append((px, py, ground(px, py) + 0.12))
            for k in range(count):
                a = first + 2 * k
                triangles += [(a, a + 3, a + 2), (a, a + 1, a + 3)]
    return mesh_asset("SM_WitchCatInn_Paths" + SUFFIX, points, triangles, look, collide=False)


def near_path(x, y, reach):
    for path in path_points():
        for start, end in zip(path, path[1:]):
            dx, dy = end[0] - start[0], end[1] - start[1]
            t = max(0.0, min(1.0, ((x - start[0]) * dx + (y - start[1]) * dy) / max(dx * dx + dy * dy, 0.01)))
            if math.hypot(x - start[0] - dx * t, y - start[1] - dy * t) < reach:
                return True
    return False


def build_light():
    sun = spawn(unreal.DirectionalLight, 0, 0, 80, yaw=215.0, pitch=-32.0, folder="Light", label="Sun")
    sun.light_component.set_mobility(unreal.ComponentMobility.MOVABLE)
    sun.light_component.set_intensity(7.0)
    sky = spawn(unreal.SkyLight, 0, 0, 90, folder="Light", label="Sky light")
    sky.light_component.set_mobility(unreal.ComponentMobility.MOVABLE)
    sky.light_component.set_editor_property("real_time_capture", True)
    spawn(unreal.SkyAtmosphere, 0, 0, 0, folder="Light", label="Sky")
    fog = spawn(unreal.ExponentialHeightFog, 0, 0, 10, folder="Light", label="Fog")
    fog.component.set_editor_property("fog_density", 0.008)
    spawn(unreal.VolumetricCloud, 0, 0, 0, folder="Light", label="Clouds")

    # A fixed exposure for the whole map. Left to itself the camera brightens a dark scene until it looks like day,
    # and the night the world's clock brings (AVaesenWorldTime turns the sun) would never look like night.
    exposure = spawn(unreal.PostProcessVolume, 0, 0, 0, folder="Light", label="Exposure")
    exposure.set_editor_property("unbound", True)
    settings = exposure.get_editor_property("settings")
    settings.set_editor_property("override_auto_exposure_method", True)
    settings.set_editor_property("auto_exposure_method", unreal.AutoExposureMethod.AEM_MANUAL)
    settings.set_editor_property("override_auto_exposure_apply_physical_camera_exposure", True)
    settings.set_editor_property("auto_exposure_apply_physical_camera_exposure", False)
    settings.set_editor_property("override_auto_exposure_bias", True)
    settings.set_editor_property("auto_exposure_bias", EXPOSURE)
    exposure.set_editor_property("settings", settings)

def build_ground(look):
    points = [(-HALF + i * STEP, -HALF + j * STEP, GRID[i][j]) for i in range(COUNT) for j in range(COUNT)]
    triangles = []
    for i in range(COUNT - 1):
        for j in range(COUNT - 1):
            a, b, c, d = i * COUNT + j, (i + 1) * COUNT + j, (i + 1) * COUNT + j + 1, i * COUNT + j + 1
            triangles += [(a, c, b), (a, d, c)]
    return mesh_asset("SM_WitchCatInn_Ground" + SUFFIX, points, triangles, look, collide=True)


def build_trees(looks):
    dice = random.Random(1822)
    planted = 0
    while planted < 380:
        x, y = dice.uniform(-HALF + 6, HALF - 6), dice.uniform(-HALF + 6, HALF - 6)
        if any(math.hypot(x - sx, y - sy) < flat + 4 for sx, sy, _, flat, _ in SPOTS) or near_path(x, y, 5.0):
            continue
        tall = dice.uniform(8.0, 14.0)
        wide = tall * dice.uniform(0.3, 0.42)
        base = ground(x, y)
        block(CYLINDER, x, y, base + 0.9, (0.35, 0.35, 2.0), looks["wood"], folder="Trees", label="Tree trunk")
        if dice.random() < 0.9:
            block(CONE, x, y, base + 1.4 + tall / 2, (wide, wide, tall), looks["spruce"], folder="Trees", label="Tree", collide=False)
        else:
            block(SPHERE, x, y, base + 1.6 + tall * 0.3, (wide * 1.3, wide * 1.3, tall * 0.6), looks["birch"], folder="Trees", label="Tree", collide=False)
        planted += 1


def build():
    if unreal.EditorAssetLibrary.does_asset_exist(MAP):
        level_editor.load_level(MAP)
        remove_earlier()
    elif not level_editor.new_level(MAP):
        raise RuntimeError(f"Could not create {MAP}")

    looks = {
        "ground": material("M_GB_Ground", (0.16, 0.2, 0.11)),
        "path": material("M_GB_Path", (0.3, 0.25, 0.19)),
        "wall": material("M_GB_Wall", (0.55, 0.53, 0.5)),
        "red": material("M_GB_WallRed", (0.42, 0.12, 0.09)),
        "yellow": material("M_GB_WallYellow", (0.62, 0.5, 0.2)),
        "stone": material("M_GB_Stone", (0.4, 0.4, 0.42)),
        "roof": material("M_GB_Roof", (0.12, 0.11, 0.11)),
        "floor": material("M_GB_Floor", (0.3, 0.24, 0.17)),
        "wood": material("M_GB_Wood", (0.2, 0.14, 0.09)),
        "water": material("M_GB_Water", (0.03, 0.07, 0.11), roughness=0.15),
        "spruce": material("M_GB_Spruce", (0.05, 0.11, 0.06)),
        "birch": material("M_GB_Birch", (0.3, 0.3, 0.12)),
    }

    block(build_ground(looks["ground"]), 0, 0, 0, (1, 1, 1), looks["ground"], folder="Land", label="Ground")
    paths = block(build_paths(looks["path"]), 0, 0, 0, (1, 1, 1), looks["path"], folder="Land", label="Paths", collide=False)
    paths.static_mesh_component.set_cast_shadow(False)

    x, y = LAKE["at"]
    reach = (LAKE["flat"] + LAKE["fall"]) * 2.0
    block(CYLINDER, x, y, rough(x, y) - LAKE["drop"] + 0.9 - 0.05, (reach, reach, 0.1), looks["water"], folder="Land", label="Lake", collide=False)

    # Walls nobody sees, so nobody walks off the edge.
    for index, (x, y, size) in enumerate([(HALF - 2, 0, (1, 2 * HALF, 80)), (-HALF + 2, 0, (1, 2 * HALF, 80)), (0, HALF - 2, (2 * HALF, 1, 80)), (0, -HALF + 2, (2 * HALF, 1, 80))]):
        edge = block(CUBE, x, y, 20, size, looks["stone"], folder="Land", label=f"Edge {index + 1}")
        edge.set_actor_hidden_in_game(True)
        edge.static_mesh_component.set_visibility(False)

    summary = []
    affordances = level_affordances()

    # The paths as waypoints: a place's end of a path is the spot before its door.
    ways = Ways()
    doors = {place["id"]: door(place) for place in PLACES}
    for path in PATHS:
        keys = []
        for point in path:
            px, py = doors[point] if isinstance(point, str) else point
            name = f"door-{point}" if isinstance(point, str) else "garden" if point == GARDEN else f"p{round(px)}_{round(py)}"
            keys.append(ways.node(name, px, py))
        for a, b in zip(keys, keys[1:]):
            ways.link(a, b)

    walls = {"inn": "yellow", "church": "wall"}
    for place in PLACES:
        key, base = place["id"], place_height(place)
        look = dict(looks, wall=looks[walls[key]])
        out = house(key, place["name"], place["at"], place["yaw"], place["w"], place["d"], place["h"], base, look, furnished=False)
        folder = f"Places/{key}"
        stand = base + 0.12 + 1.0
        d = place["d"]
        ix, iy = out(d / 2 - 1.3, 0)
        ways.link(ways.node(f"in-{key}", ix, iy), ways.node(f"door-{key}", *doors[key]))
        px, py = out(d / 2 - 2.0, 0)
        marker(px, py, stand, place["yaw"], [f"place:{key}"], folder, f"Place {key}", at=f"in-{key}")
        summary.append((f"place:{key}", round(px), round(py)))

        spots, entries = {}, {}
        own = affordances.get(key, [])
        for affordance, parent in own:
            if affordance in INDOORS:
                lx, ly = INDOORS[affordance]
                px, py = out(lx, ly)
                spots[affordance], entries[affordance] = (px, py, stand, place["yaw"]), f"in-{key}"
                # Each room has its name on the floor before it, since there are no inner walls to tell them apart.
                name = next((a["name"] for a in level_names(key) if a["id"] == affordance), affordance)
                sign(name, px, py, stand + 1.6, place["yaw"], folder, size=26.0)
            elif affordance in OUTDOORS:
                (px, py), entry = OUTDOORS[affordance]
                spots[affordance], entries[affordance] = (px, py, ground(px, py) + 1.0, 0.0), entry
        if "barn" in place:
            bx, by, byaw = place["barn"]
            turn = math.radians(byaw)
            ways.node(f"barn-{key}", bx + 2.6 * math.cos(turn), by + 2.6 * math.sin(turn))
            ways.node(f"barndoor-{key}", bx + 7.0 * math.cos(turn), by + 7.0 * math.sin(turn))
            ways.link(f"barn-{key}", f"barndoor-{key}")
            ways.link(f"barndoor-{key}", f"door-{key}")
            house(f"{key} stable", "Stable", (bx, by), byaw, 12, 8, 4.2, base, dict(looks, wall=looks["red"]), door_width=2.6, furnished=False)
            px, py = bx - 1.5 * math.cos(turn), by - 1.5 * math.sin(turn)
            spots[f"{key}-stable"], entries[f"{key}-stable"] = (px, py, base + 0.12 + 1.0, byaw), f"barn-{key}"
        missing = [a for a, _ in own if a not in spots]
        if missing:
            raise RuntimeError(f"No spot for {missing}: add them to INDOORS or OUTDOORS")
        for affordance, (px, py, pz, facing) in spots.items():
            marker(px, py, pz, facing, [f"place:{affordance}"], folder, f"Place {affordance}", at=entries[affordance])
            summary.append((f"place:{affordance}", round(px), round(py)))

    # The garden behind the inn: a wall round it, the fallen conservatory and the mound of the root cellar.
    gz = ground(*GARDEN)
    for (wx, wy), size in (((110, 0), (0.5, 44, 1.6)), ((97, -22), (26, 0.5, 1.6)), ((97, 22), (26, 0.5, 1.6))):
        block(CUBE, wx, wy, gz + 0.8, size, looks["stone"], folder="Places/inn garden", label="Garden wall")
    sign("The garden", 86, 0, gz + 2.6, 180, "Places/inn garden", size=60.0)
    cx, cy = OUTDOORS["inn-conservatory"][0]
    for index, (dx, dy, pitch) in enumerate(((2.5, 0, 12.0), (2.5, 3, -35.0), (4.5, -2, 60.0), (3.5, 2, 80.0))):
        block(CUBE, cx + dx, cy + dy, gz + 1.0, (0.12, 0.12, 3.0), looks["roof"], pitch=pitch, folder="Places/inn garden", label=f"Conservatory frame {index + 1}", collide=False)
    block(CUBE, cx + 3.5, cy, gz + 0.15, (5.0, 6.0, 0.3), looks["stone"], folder="Places/inn garden", label="Conservatory footing")
    sign("The fallen conservatory", cx, cy, gz + 2.4, 180, "Places/inn garden", size=40.0)
    rx, ry = OUTDOORS["inn-root-cellar"][0]
    block(SPHERE, rx + 4.5, ry, gz - 0.2, (9.0, 8.0, 5.0), looks["ground"], folder="Places/inn garden", label="Root cellar mound")
    block(CUBE, rx + 0.6, ry, gz + 0.9, (0.2, 1.3, 1.8), looks["wood"], folder="Places/inn garden", label="Root cellar door", collide=False)
    sign("The root cellar", rx, ry, gz + 2.6, 180, "Places/inn garden", size=40.0)

    # Billby: the churchyard wall, a few crosses, the bell frame at the gate.
    church = PLACES[1]
    bx, by, bz = church["at"][0], church["at"][1], place_height(church)
    for (wx, wy), size in (((bx + 20, by), (0.5, 44, 1.0)), ((bx - 20, by), (0.5, 44, 1.0)), ((bx, by - 22), (40, 0.5, 1.0)), ((bx, by + 22), (40, 0.5, 1.0))):
        if wx == bx + 20:
            # The gate: the north wall is two lengths with the road between them.
            for side in (-1, 1):
                block(CUBE, wx, by + side * 13.0, bz + 0.5, (0.5, 18, 1.0), looks["stone"], folder="Places/church", label="Churchyard wall")
            continue
        block(CUBE, wx, wy, bz + 0.5, size, looks["stone"], folder="Places/church", label="Churchyard wall")
    dice = random.Random(50)
    for index in range(14):
        gx, gy = bx + dice.uniform(-17, 17), by + (-1 if index % 2 else 1) * dice.uniform(8, 19)
        block(CUBE, gx, gy, bz + 0.6, (0.12, 0.12, 1.2), looks["wood"], folder="Places/church", label="Grave cross", collide=False)
        block(CUBE, gx, gy, bz + 0.9, (0.12, 0.6, 0.12), looks["wood"], folder="Places/church", label="Grave cross arm", collide=False)
    tx, ty = OUTDOORS["church-bell-tower"][0]
    block(CUBE, tx, ty, bz + 3.0, (2.2, 2.2, 6.0), looks["wood"], folder="Places/church", label="Bell frame")
    sign("Billby churchyard", bx + 20.5, by, bz + 3.0, 0, "Places/church", size=70.0)

    # The carriage home, at the crossroads: standing by it travels back to Castle Gyllencreutz (AVaesenTravelPoint).
    hx, hy = SQUARE[0] - 6.0, SQUARE[1] + 12.0
    hz = ground(hx, hy)
    block(CUBE, hx, hy, hz + 1.45, (3.4, 1.8, 1.7), looks["wood"], yaw=90.0, folder="Arrival", label="Carriage body")
    block(CUBE, hx, hy, hz + 2.4, (3.8, 2.1, 0.15), looks["roof"], yaw=90.0, folder="Arrival", label="Carriage roof", collide=False)
    block(CUBE, hx, hy + 3.6, hz + 1.1, (2.2, 0.7, 1.4), looks["roof"], yaw=90.0, folder="Arrival", label="Horse")
    block(CYLINDER, hx - 3.0, hy, hz + 0.05, (5.0, 5.0, 0.04), looks["path"], folder="Arrival", label="Where to stand", collide=False)
    sign("To Castle Gyllencreutz: stand here, by the carriage", hx - 3.0, hy, hz + 3.3, 180, "Arrival", size=42.0)
    sign("To Castle Gyllencreutz: stand here, by the carriage", hx - 2.9, hy, hz + 3.3, 0, "Arrival", size=42.0)
    home = spawn(unreal.load_class(None, "/Script/VaesenGame.VaesenTravelPoint"), hx - 3.0, hy, hz + 1.0, folder="Arrival", label="Travel to Gyllencreutz")
    home.set_editor_property("world_id", "gyllencreutz")
    home.set_editor_property("display_name", "Castle Gyllencreutz")
    home.set_editor_property("radius", 260.0)

    # Where players arrive: at the crossroads, looking north at the inn.
    for index in range(6):
        x, y = SQUARE[0] - 4.0 + (index // 3) * 2.5, SQUARE[1] + (index % 3 - 1) * 2.5
        spawn(unreal.PlayerStart, x, y, ground(x, y) + 1.1, yaw=0.0, folder="Arrival", label=f"Arrival {index + 1}")
    sign("THE WITCH CAT INN", SQUARE[0] + 8, SQUARE[1], ground(*SQUARE) + 5.5, 180, "Arrival", size=120.0)
    sign("Billby Church: south", SQUARE[0] - 10, SQUARE[1] - 3, ground(*SQUARE) + 2.5, 0, "Arrival", size=45.0)

    ways.build()

    dev = spawn(unreal.SceneCapture2D, SQUARE[0], SQUARE[1], 30, folder="Dev", label="DevCapture")
    dev.tags = [TAG, "dev-capture"]
    dev.capture_component2d.set_editor_property("capture_every_frame", False)
    dev.capture_component2d.set_editor_property("capture_on_movement", False)
    build_trees(looks)
    build_light()

    if not level_editor.save_current_level():
        raise RuntimeError(f"Could not save {MAP}")
    unreal.EditorAssetLibrary.save_directory(ASSETS)
    unreal.log(f"GREYBOX built {MAP}: {len(actors.get_all_level_actors())} actors")
    for tag, x, y in summary:
        unreal.log(f"GREYBOX marker {tag} at {x}, {y}")


build()
