"""Builds L_Gruvbo: a grey-box of the level "level-gruvbo-october" (Vaesen.Framework.Mystery, Content/vaesen/levels).

Terrain with a hill to the north, a lake to the east and a tarn in the forest; one house you can walk into for each
place of the level, with its name over the door; paths between them; trees; light. Every place has a marker actor
tagged "place:<placeId>", and markers for the affordances people of a case stand at ("place:farm-kitchen"). The server
puts NPCs at those tags (VaesenNpcSubsystem, DevNpcs: Place).

People walk by waypoints, not by a navigation mesh: actors tagged "way:<id>" along the paths and in and out of every
door, each with a "to:<id>" tag for every waypoint it leads to. A place marker's "at:<id>" tag names the waypoint it
is entered from (VaesenNpcBehaviourSubsystem).

Safe to re-run: everything it made before (tag "greybox") is removed and built again; anything added by hand stays.

Run via Scripts/CreateGruvboGreybox.bat (editor commandlet), or in the editor: File > Execute Python Script.
All measures below are metres; X is north, Y is east.
"""
import glob
import json
import math
import os
import random

import unreal

# GREYBOX_SUFFIX builds the map and its meshes under another name ("_Night" gives L_Gruvbo_Night), for when a running
# server or editor still holds L_Gruvbo open and it cannot be saved over.
SUFFIX = os.environ.get("GREYBOX_SUFFIX", "")
MAP = "/Game/Vaesen/Maps/L_Gruvbo" + SUFFIX
ASSETS = "/Game/Vaesen/Maps/Gruvbo"
TAG = "greybox"
HALF = 220.0  # The ground reaches this far from the middle.
STEP = 4.0  # Ground grid.

# A place of the level: where its house stands, which way the door faces (degrees; 0 north, 90 east), the house's
# width along the door wall, its depth and wall height, and the affordances that get a marker inside or outside.
PLACES = [
    dict(id="railway-station", name="Gruvbo Station", at=(-140, 0), yaw=0, w=14, d=7, h=3.4, inside=["railway-station-waiting-room-1", "railway-station-office"], outside=["railway-station-platform"]),
    dict(id="inn", name="The Ore Wagon", at=(-88, 0), yaw=180, w=18, d=10, h=4.2, inside=["inn-taproom", "inn-guest-room-1", "inn-kitchen"], outside=["inn-stable"]),
    dict(id="library", name="The Reading Society", at=(-108, -42), yaw=90, w=10, d=8, h=4.0, inside=["library-reading-room", "library-desk"], outside=[]),
    dict(id="church", name="Gruvbo Church", at=(-45, 60), yaw=-90, w=12, d=22, h=6.5, inside=["church-sacristy"], outside=["church-bell-tower"]),
    dict(id="smithy", name="The Bergsman's Forge", at=(-25, -35), yaw=180, w=10, d=8, h=3.4, inside=["smithy-forge", "smithy-workshop"], outside=["smithy-tool-shed"]),
    dict(id="mine", name="Storgruvan", at=(95, 34), yaw=180, w=9, d=7, h=3.2, inside=["mine-counting-house"], outside=["mine-spoil-heap", "mine-mine-shaft-1"]),
    dict(id="farm", name="Östansjö Bergsmansgård", at=(-45, 148), yaw=-90, w=14, d=9, h=3.6, inside=["farm-kitchen", "farm-parlour"], outside=["farm-yard", "farm-well"], barn=(-22, 132, 180)),
    dict(id="farm-hyttbacken", name="Hyttbacken Bergsmansgård", at=(45, -135), yaw=90, w=14, d=9, h=3.6, inside=["farm-hyttbacken-kitchen", "farm-hyttbacken-parlour"], outside=["farm-hyttbacken-yard", "farm-hyttbacken-well"], barn=(22, -118, 0)),
    dict(id="farm-norrgarden", name="Norrgården", at=(150, 135), yaw=180, w=12, d=8, h=3.4, inside=["farm-norrgarden-kitchen"], outside=["farm-norrgarden-yard"], barn=(130, 152, -90)),
    dict(id="herbalist-cottage", name="The Cottage by the Tarn", at=(-150, -140), yaw=90, w=8, d=6, h=2.8, inside=["herbalist-cottage-kitchen"], outside=["herbalist-cottage-garden"]),
    dict(id="croft-kolarbacken", name="Kolarbacken", at=(160, -160), yaw=180, w=7, d=5.5, h=2.6, inside=["croft-kolarbacken-kitchen"], outside=["croft-kolarbacken-garden"]),
]
# Every affordance of the level gets a marker, so a schedule can send someone to any of them. Those named here are
# rooms of the house; those of a farm's outbuildings are at its barn; the rest are out of doors around the house.
INDOORS = ("kitchen", "parlour", "servants-quarters", "taproom", "guest-room", "office", "reading-room", "bookshelf", "desk", "archive",
           "attic", "sacristy", "crypt", "forge", "herb-store", "hiding-place", "waiting-room", "counting-house", "cellar")
AT_BARN = ("cowshed", "stable", "barn", "drying-shed")
LEVEL_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "VaesenAPI", "Framework", "Vaesen.Framework.Mystery", "Content", "vaesen", "levels", "*gruvbo*.json")


def level_affordances():
    """By place id: the ids of its affordances as the level defines them, each with the id of what it is inside of."""
    with open(glob.glob(LEVEL_FILE)[0], encoding="utf-8") as file:
        level = json.load(file)

    def walk(items, parent):
        for item in items:
            yield item["id"], parent
            yield from walk(item.get("contains") or [], item["id"])

    return {place["id"]: list(walk(place.get("affordances") or [], None)) for place in level["places"]}


# How bright the map is shown, in stops, with the sun at its daytime strength.
EXPOSURE = float(os.environ.get("GREYBOX_EXPOSURE", "0.0"))
SQUARE = (-112, 0)  # The square of mud and cinders between the station and the inn: where players arrive.
LAKE = dict(at=(-45, 222), flat=38, fall=24, drop=3.0)
TARN = dict(at=(-168, -176), flat=11, fall=10, drop=2.2)
PIT = dict(at=(132, 0), flat=10, fall=22, drop=9.0)
# Paths, from the square outwards, by place id.
PATHS = [
    [SQUARE, "railway-station"], [SQUARE, "inn"], [SQUARE, "library"], [SQUARE, (-70, -22), "smithy"],
    [(-70, -22), (-62, 30), "church"], [(-62, 30), (-50, 95), "farm"], ["smithy", (30, -10), (80, 20), "mine"], [(80, 20), PIT["at"]],
    [(30, -10), (45, -80), "farm-hyttbacken"], [(80, 20), (125, 90), "farm-norrgarden"], ["library", (-130, -95), "herbalist-cottage"],
    ["farm-hyttbacken", (105, -150), "croft-kolarbacken"],
]


def smooth(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def rough(x, y):
    """The land before anything is dug or levelled."""
    h = 2.0 * math.sin(x / 37.0) * math.cos(y / 45.0) + 1.2 * math.sin((x + y) / 21.0) + 0.5 * math.sin(x / 9.0 + 1.0) * math.sin(y / 11.0)
    h += 16.0 * smooth((x - 30.0) / 150.0)  # The ridge the mine is dug into, to the north.
    h += 8.0 * smooth((-y - 70.0) / 120.0)  # The slope Hyttbacken stands on, to the west.
    return h


def door(place):
    """The spot just outside a house's door."""
    yaw = math.radians(place["yaw"])
    reach = place["d"] / 2.0 + 3.0
    return (place["at"][0] + math.cos(yaw) * reach, place["at"][1] + math.sin(yaw) * reach)


def level_spots():
    """Where the land is levelled or dug: (x, y, height, flat radius, fall-off)."""
    spots = []
    for hollow in (LAKE, TARN, PIT):
        x, y = hollow["at"]
        spots.append((x, y, rough(x, y) - hollow["drop"], hollow["flat"], hollow["fall"]))
    spots.append((SQUARE[0], SQUARE[1], rough(*SQUARE), 16.0, 14.0))
    for place in PLACES:
        x, y = place["at"]
        height = rough(x, y)
        spots.append((x, y, height, max(place["w"], place["d"]) / 2.0 + 7.0, 12.0))
        if "barn" in place:
            spots.append((place["barn"][0], place["barn"][1], height, 11.0, 10.0))
    # The station and the inn share the square's level.
    return spots


SPOTS = level_spots()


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
    path = f"{ASSETS}/Materials/{name}"
    if unreal.EditorAssetLibrary.does_asset_exist(path):
        return unreal.load_asset(path)
    made = unreal.AssetToolsHelpers.get_asset_tools().create_asset(name, f"{ASSETS}/Materials", unreal.Material, unreal.MaterialFactoryNew())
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


def build_ground(look):
    points = [(-HALF + i * STEP, -HALF + j * STEP, GRID[i][j]) for i in range(COUNT) for j in range(COUNT)]
    triangles = []
    for i in range(COUNT - 1):
        for j in range(COUNT - 1):
            a, b, c, d = i * COUNT + j, (i + 1) * COUNT + j, (i + 1) * COUNT + j + 1, i * COUNT + j + 1
            triangles += [(a, c, b), (a, d, c)]
    return mesh_asset("SM_Gruvbo_Ground" + SUFFIX, points, triangles, look, collide=True)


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
    return mesh_asset("SM_Gruvbo_Paths" + SUFFIX, points, triangles, look, collide=False)


def near_path(x, y, reach):
    for path in path_points():
        for start, end in zip(path, path[1:]):
            dx, dy = end[0] - start[0], end[1] - start[1]
            t = max(0.0, min(1.0, ((x - start[0]) * dx + (y - start[1]) * dy) / max(dx * dx + dy * dy, 0.01)))
            if math.hypot(x - start[0] - dx * t, y - start[1] - dy * t) < reach:
                return True
    return False


def build_trees(looks):
    dice = random.Random(1872)
    planted = 0
    while planted < 420:
        x, y = dice.uniform(-HALF + 6, HALF - 6), dice.uniform(-HALF + 6, HALF - 6)
        if any(math.hypot(x - sx, y - sy) < flat + 6 for sx, sy, _, flat, _ in SPOTS) or near_path(x, y, 5.0):
            continue
        # Open land around the town, forest further out.
        if math.hypot(x + 80, y) < 110 and dice.random() < 0.85:
            continue
        tall = dice.uniform(7.0, 13.0)
        wide = tall * dice.uniform(0.3, 0.42)
        base = ground(x, y)
        spruce = dice.random() < 0.75
        block(CYLINDER, x, y, base + 0.9, (0.35, 0.35, 2.0), looks["wood"], folder="Trees", label="Tree trunk")
        if spruce:
            block(CONE, x, y, base + 1.4 + tall / 2, (wide, wide, tall), looks["spruce"], folder="Trees", label="Tree", collide=False)
        else:
            block(SPHERE, x, y, base + 1.6 + tall * 0.3, (wide * 1.3, wide * 1.3, tall * 0.6), looks["birch"], folder="Trees", label="Tree", collide=False)
        planted += 1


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

    land = block(build_ground(looks["ground"]), 0, 0, 0, (1, 1, 1), looks["ground"], folder="Land", label="Ground")
    paths = block(build_paths(looks["path"]), 0, 0, 0, (1, 1, 1), looks["path"], folder="Land", label="Paths", collide=False)
    paths.static_mesh_component.set_cast_shadow(False)
    del land

    # Water in the hollows, a little under their rim.
    for name, hollow in (("Lake", LAKE), ("Tarn", TARN)):
        x, y = hollow["at"]
        reach = (hollow["flat"] + hollow["fall"]) * 2.0
        block(CYLINDER, x, y, rough(x, y) - hollow["drop"] + 0.9 - 0.05, (reach, reach, 0.1), looks["water"], folder="Land", label=name, collide=False)

    # Walls nobody sees, so nobody walks off the edge.
    for index, (x, y, size) in enumerate([(HALF - 2, 0, (1, 2 * HALF, 80)), (-HALF + 2, 0, (1, 2 * HALF, 80)), (0, HALF - 2, (2 * HALF, 1, 80)), (0, -HALF + 2, (2 * HALF, 1, 80))]):
        edge = block(CUBE, x, y, 20, size, looks["stone"], folder="Land", label=f"Edge {index + 1}")
        edge.set_actor_hidden_in_game(True)
        edge.static_mesh_component.set_visibility(False)

    summary = []
    AFFORDANCES = level_affordances()

    # The paths as waypoints: a place's end of a path is the spot before its door.
    ways = Ways()
    doors = {place["id"]: door(place) for place in PLACES}
    for path in PATHS:
        keys = []
        for point in path:
            x, y = doors[point] if isinstance(point, str) else point
            keys.append(ways.node(f"door-{point}" if isinstance(point, str) else f"p{round(x)}_{round(y)}", x, y))
        for a, b in zip(keys, keys[1:]):
            ways.link(a, b)
    on_paths = list(ways.nodes)
    walls = {"inn": "yellow", "railway-station": "yellow", "church": "stone", "smithy": "stone", "farm-hyttbacken": "red", "farm": "wall", "herbalist-cottage": "wall"}
    for place in PLACES:
        key, base = place["id"], place_height(place)
        look = dict(looks, wall=looks[walls.get(key, "red")])
        out = house(key, place["name"], place["at"], place["yaw"], place["w"], place["d"], place["h"], base, look)
        folder = f"Places/{key}"
        stand = base + 0.12 + 1.0
        w, d = place["w"], place["d"]
        # The place itself: just inside the door, looking out.
        ix, iy = out(d / 2 - 1.3, 0)
        ways.link(ways.node(f"in-{key}", ix, iy), ways.node(f"door-{key}", *doors[key]))
        if "barn" in place:
            bx, by, byaw = place["barn"]
            turn = math.radians(byaw)
            ways.node(f"barn-{key}", bx + 2.6 * math.cos(turn), by + 2.6 * math.sin(turn))
            ways.node(f"barndoor-{key}", bx + 7.0 * math.cos(turn), by + 7.0 * math.sin(turn))
            ways.link(f"barn-{key}", f"barndoor-{key}")
            ways.link(f"barndoor-{key}", f"door-{key}")
        entries = {}
        x, y = out(d / 2 - 2.0, 0)
        marker(x, y, stand, place["yaw"], [f"place:{key}"], folder, f"Place {key}", at=f"in-{key}")
        summary.append((f"place:{key}", round(x), round(y)))
        # A marker for every affordance of the place, as the level defines them.
        spots = {}
        own = [(a, parent) for a, parent in AFFORDANCES.get(key, [])]
        kind = lambda a: a[len(key) + 1:] if a.startswith(key + "-") else a
        rooms = [a for a, parent in own if parent is None and kind(a).startswith(INDOORS) and not (key == "smithy" and kind(a) == "cellar")]
        if key == "smithy":
            rooms += [a for a, parent in own if parent is None and kind(a) == "workshop"]
        barn = [a for a, parent in own if parent is None and kind(a).startswith(AT_BARN) and "barn" in place]
        yard = [a for a, parent in own if parent is None and a not in rooms and a not in barn]
        columns = max(1, math.ceil(len(rooms) / 2))
        for index, affordance in enumerate(rooms):
            row, column = index // columns, index % columns
            lx = -d / 2 + 1.6 + row * max(1.5, (d - 4.5) / 1.0) * 0.55
            ly = (column - (columns - 1) / 2) * min(3.2, (w - 2.4) / columns)
            x, y = out(lx, ly)
            spots[affordance] = (x, y, stand, place["yaw"])
            entries[affordance] = f"in-{key}"
        for index, affordance in enumerate(yard):
            if "mine-shaft" in affordance or "spoil-heap" in affordance:
                angle = math.radians(200 + index * 35)
                x, y = PIT["at"][0] + math.cos(angle) * (PIT["flat"] + PIT["fall"] + 3), PIT["at"][1] + math.sin(angle) * (PIT["flat"] + PIT["fall"] + 3)
                facing = math.degrees(angle) + 180.0
            else:
                # Out of doors, in an arc before the door.
                angle = math.radians((index - (len(yard) - 1) / 2) * min(38.0, 150.0 / max(1, len(yard))))
                reach = d / 2 + 7.0
                x, y = out(math.cos(angle) * reach, math.sin(angle) * reach)
                facing = place["yaw"] + 180.0
            spots[affordance] = (x, y, ground(x, y) + 1.0, facing)
            entries[affordance] = ways.nearest(x, y, on_paths) if "mine-shaft" in affordance or "spoil-heap" in affordance else f"door-{key}"
        if "barn" in place:
            bx, by, byaw = place["barn"]
            turn = math.radians(byaw)
            for index, affordance in enumerate(barn):
                # In the barn, along its back wall; the barn itself is its doorway.
                lx, ly = (5.5, 0.0) if kind(affordance) == "barn" else (-1.5, (index - (len(barn) - 1) / 2) * 2.6)
                x, y = bx + lx * math.cos(turn) - ly * math.sin(turn), by + lx * math.sin(turn) + ly * math.cos(turn)
                spots[affordance] = (x, y, (ground(x, y) if kind(affordance) == "barn" else base + 0.12) + 1.0, byaw)
                entries[affordance] = f"barndoor-{key}" if kind(affordance) == "barn" else f"barn-{key}"
        for affordance, parent in own:
            # What is inside something else (a chest in the kitchen) is where that is.
            top = parent
            while top is not None and top not in spots:
                top = next((p for a, p in own if a == top), None)
            if affordance not in spots and top in spots:
                spots[affordance] = spots[top]
                entries[affordance] = entries[top]
        for affordance, (x, y, z, facing) in spots.items():
            marker(x, y, z, facing, [f"place:{affordance}"], folder, f"Place {affordance}", at=entries.get(affordance, f"door-{key}"))
            summary.append((f"place:{affordance}", round(x), round(y)))
        if "barn" in place:
            bx, by, byaw = place["barn"]
            house(f"{key} barn", "", (bx, by), byaw, 12, 8, 4.2, base, dict(looks, wall=looks["red"]), door_width=2.6, labelled=False, furnished=False)

    # What makes a place itself: the church's tower, the station's platform, the mine's whim over the pit.
    church = next(p for p in PLACES if p["id"] == "church")
    cx, cy, cz = church["at"][0], church["at"][1], place_height(church)
    block(CUBE, cx, cy + church["d"] / 2 + 2.5, cz + 7.0, (5, 5, 14), looks["stone"], folder="Places/church", label="church tower")
    station = next(p for p in PLACES if p["id"] == "railway-station")
    sx, sy, sz = station["at"][0], station["at"][1], place_height(station)
    block(CUBE, sx - station["d"] / 2 - 2.5, sy, sz - 0.6, (4, 40, 1.6), looks["stone"], folder="Places/railway-station", label="station platform")
    for side in (-0.75, 0.75):
        block(CUBE, sx - station["d"] / 2 - 6.0 + side, sy, sz + 0.05, (0.12, 80, 0.12), looks["roof"], folder="Places/railway-station", label="rail")
    px, py = PIT["at"]
    rim = rough(px, py)
    for dx, dy in ((-9, -9), (-9, 9), (9, -9), (9, 9)):
        block(CUBE, px + dx, py + dy, rim + 3.0 - 4.0, (0.5, 0.5, 14), looks["wood"], folder="Places/mine", label="whim post")
    block(CUBE, px, py, rim + 6.2, (19, 19, 0.4), looks["wood"], folder="Places/mine", label="whim deck", collide=False)
    sign("Storgruvan: the pit", px - 14, py, rim + 1.5, 180, "Places/mine", size=90.0)

    # The carriage home, beside the station: standing by it travels back to Castle Gyllencreutz (AVaesenTravelPoint).
    hx, hy = sx + 6.0, sy + 13.0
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

    # Where players arrive: on the square, looking north at the inn.
    for index in range(6):
        x, y = SQUARE[0] - 8.0 + (index // 3) * 2.5, SQUARE[1] + (index % 3 - 1) * 2.5
        spawn(unreal.PlayerStart, x, y, ground(x, y) + 1.1, yaw=0.0, folder="Arrival", label=f"Arrival {index + 1}")
    sign("GRUVBO", SQUARE[0], SQUARE[1], ground(*SQUARE) + 4.5, 180, "Arrival", size=160.0)

    ways.build()

    # A camera for looking at the playing world from a script (it renders only when asked to): find the actor labelled
    # "DevCapture" in the game world, move it, and capture. It costs nothing while it is left alone.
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
