"""Builds a grey-box Castle Gyllencreutz into L_Gyllencreutz, the Society's house and the hub: a kråkslott, tall and
narrow on its own hill, all towers, turrets and chimneys.

The shape, from the front gate (south) inwards:

- The road and the carriage at the foot of the hill, an iron fence, and a gate between two pillars with griffins.
- A path up the hill to the forecourt. The castle's door is a storey up, reached by two flights of stairs either
  side of a low door into the cellar.
- The keep, four storeys: the cellar (level with the forecourt), the great hall, the bedchambers, the study with its
  great bay window. A library wing of two storeys to the west and a kitchen wing to the east, with a wine cellar under.
- The stair tower behind the keep joins every level, from the dungeon to a lookout room above the roofs.
- The dungeon, inside the hill under the forecourt and the castle: a crypt, a corridor of cells, a vault, a cavern and
  a passage to a well chamber.

The ground is a real landscape, made from heights worked out here (ground_height): the hill, level ground inside the
fence and on the road, rolling land with low rises beyond, higher towards the edge of the map. It can be sculpted by
hand afterwards, but running this again makes it anew. The editor can't make a landscape from a script, so that goes
through UVaesenLandscapeLibrary (the VaesenGameEditor module).

Round the castle lies Uppsala. When the town has been built (Scripts/CreateUppsalaGreybox.bat), its land, houses, river,
bridges, chimney smoke and birds are put round the fence as they are in L_Uppsala, where this castle stands in the same
place: the town is seen from the grounds and from the tower. It is only to look at. Whoever leaves the grounds, through the gate or any
other way, travels to the town itself (AVaesenTravelPoint, world "uppsala"). Without the town's data the grounds are
rolling land of their own, as before, and nothing leads to the town.

What is in the map already (the lights, the sky, the old floor) is left as it is. The player start is moved into the
great hall, facing the fire, and the pickup that lay by it goes onto the hall's table. The carriage waits inside the
fence, east of the gate; standing by it travels to Gruvbo (AVaesenTravelPoint).

Markers, tagged as in the Gruvbo map: "place:hub-blom" (where the editor who brings a case stands), "place:hub-hall",
"place:hub-library", "place:hub-kitchen", "place:hub-courtyard", "place:hub-carriage", and for the new rooms
"place:hub-cellar", "place:hub-dungeon", "place:hub-gallery", "place:hub-study", "place:hub-tower".

Safe to re-run: everything it made before (tag "greybox-castle") is removed and built again.

Run via Scripts/CreateGyllencreutzGreybox.bat (editor commandlet), or in the editor: File > Execute Python Script.
All measures are metres; X is north, Y is east; the road is at height 0.
"""
import array
import json
import math
import os
import random
import sys

import unreal

MAP = "/Game/Vaesen/Maps/L_Gyllencreutz"
LOOKS = "/Game/Vaesen/Maps/Gruvbo/Materials"  # The grey-box colours are shared with the Gruvbo map.
TAG = "greybox-castle"

# The hill: flat on top between these edges, falling to the road over RUN metres on every side.
HILL = 4.0
XA, XB, YH, RUN = -24.0, 30.0, 24.0, 14.0
# Floor levels: the dungeon, the cellar (the top of the hill), the hall, the bedchambers, the study, the lookout.
DUNGEON, CELLAR, HALL, CHAMBERS, STUDY, LOOKOUT = 0.0, HILL, 7.4, 12.6, 17.0, 21.6
EAVES = 21.4
# Low rises in the grounds: (x, y, half-width north-south, half-width east-west, height).
HILLOCKS = ((10, -66, 26, 20, 4.0), (-30, 62, 24, 19, 3.5), (78, 62, 28, 24, 5.0), (78, -40, 26, 21, 4.5), (-72, -30, 20, 16, 2.5), (-70, 34, 19, 15, 2.5))
# The fence round the foot of the hill, and the road outside its gate: the ground is level there.
FENCE = (-40.0, -42.0, 48.0, 42.0)
ROAD = (-60.0, -40.0)
# The ground is a landscape: a point every metre, GROUND_PARTS * 63 metres across, the castle in the middle. BASE is
# its level where it is flat, just over the map's old floor.
GROUND_PARTS = 8
BASE = 0.03

# The town round the castle: what Scripts/Uppsala/BuildUppsalaData.py worked out, and the assets CreateUppsalaGreybox.py made.
UPPSALA_ASSETS = "/Game/Vaesen/Maps/Uppsala"
# Where the carriage for Gruvbo waits: inside the fence, along it, east of the gate.
CARRIAGE = (-38.75, 14.0)

actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
level_editor = unreal.get_editor_subsystem(unreal.LevelEditorSubsystem)
CUBE = unreal.load_asset("/Engine/BasicShapes/Cube")
CONE = unreal.load_asset("/Engine/BasicShapes/Cone")
CYLINDER = unreal.load_asset("/Engine/BasicShapes/Cylinder")


def material(name, colour, roughness=0.9, glow=0.0):
    path = f"{LOOKS}/{name}"
    if unreal.EditorAssetLibrary.does_asset_exist(path):
        return unreal.load_asset(path)
    made = unreal.AssetToolsHelpers.get_asset_tools().create_asset(name, LOOKS, unreal.Material, unreal.MaterialFactoryNew())
    editing = unreal.MaterialEditingLibrary
    base = editing.create_material_expression(made, unreal.MaterialExpressionConstant3Vector, -300, 0)
    base.set_editor_property("constant", unreal.LinearColor(colour[0], colour[1], colour[2], 1.0))
    editing.connect_material_property(base, "", unreal.MaterialProperty.MP_BASE_COLOR)
    rough = editing.create_material_expression(made, unreal.MaterialExpressionConstant, -300, 200)
    rough.set_editor_property("r", roughness)
    editing.connect_material_property(rough, "", unreal.MaterialProperty.MP_ROUGHNESS)
    if glow > 0.0:
        lit = editing.create_material_expression(made, unreal.MaterialExpressionConstant3Vector, -300, 400)
        lit.set_editor_property("constant", unreal.LinearColor(colour[0] * glow, colour[1] * glow, colour[2] * glow, 1.0))
        editing.connect_material_property(lit, "", unreal.MaterialProperty.MP_EMISSIVE_COLOR)
    editing.recompile_material(made)
    unreal.EditorAssetLibrary.save_asset(path)
    return made


def ease(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3.0 - 2.0 * t)


def ground_height(x, y):
    """How high the ground is: the hill the castle stands on, level inside the fence and on the road, rolling beyond."""
    dx, dy = max(XA - x, 0.0, x - XB), max(-YH - y, 0.0, y - YH)
    hill = HILL * (1.0 - ease(math.hypot(dx, dy) / RUN))
    # How far outside the fence, and off the road, this is.
    out = math.hypot(max(FENCE[0] - x, 0.0, x - FENCE[2]), max(FENCE[1] - y, 0.0, y - FENCE[3])) - 3.0
    if ROAD[0] < x < ROAD[1]:
        out = min(out, 0.0)
    elif x <= ROAD[0]:
        out = min(out, ROAD[0] - x)
    wild = ease(out / 18.0)
    if wild <= 0.0:
        return BASE + hill
    roll = 0.9 * math.sin(x * 0.045 + 1.3) * math.cos(y * 0.038 - 0.4) + 0.5 * math.sin(x * 0.11 - y * 0.083 + 2.1) + 0.2 * math.sin(x * 0.27 + 0.6) * math.sin(y * 0.24 + 1.9)
    for cx, cy, rx, ry, top in HILLOCKS:
        r = math.hypot((x - cx) / rx, (y - cy) / ry)
        if r < 1.0:
            roll += top * 0.5 * (1.0 + math.cos(math.pi * r))
    # The land rises towards the edge of the map, so there is a horizon and not an end.
    far = max(0.0, math.hypot(x - 4.0, y) - 110.0)
    roll += 14.0 * ease(far / 130.0) * (1.0 + 0.35 * math.sin(math.atan2(y, x - 4.0) * 5.0 + 0.7))
    return BASE + hill + wild * roll


def landscape(look):
    """The ground, as a real landscape made from ground_height (so it can be sculpted by hand afterwards)."""
    side = GROUND_PARTS * 63 + 1
    corner = -(side - 1) // 2
    heights = array.array("H")
    for row in range(side):
        y = corner + row
        for column in range(side):
            x = corner + column
            # Inside the hill it drops under the dungeon floor: the top of the hill is a slab (see build), with the
            # dungeon beneath it and the stair shaft through it.
            if XA < x < XB and -YH < y < YH:
                high = -0.6
            elif XA <= x <= XB and -YH <= y <= YH:
                high = HILL - 0.08
            else:
                high = ground_height(x, y)
            heights.append(max(0, min(65535, round(32768 + high * 128.0))))
    if sys.byteorder != "little":
        heights.byteswap()
    path = os.path.join(unreal.Paths.convert_relative_path_to_full(unreal.Paths.project_intermediate_dir()), "GyllencreutzHeights.r16")
    with open(path, "wb") as file:
        heights.tofile(file)
    # 100 up and down makes a step of the height 1/128 m.
    ground = unreal.VaesenLandscapeLibrary.create_landscape_from_heights(path, GROUND_PARTS, unreal.Vector(corner * 100.0, corner * 100.0, 0.0), unreal.Vector(100.0, 100.0, 100.0), look)
    if ground is None:
        raise RuntimeError("Could not make the landscape (see the log)")
    ground.tags = [TAG]
    ground.set_folder_path("Castle/Grounds")
    ground.set_actor_label("Grounds")
    return ground


def uppsala():
    """The town as it was last built, or None when it has not been (then the castle stands in land of its own)."""
    folder = os.path.join(unreal.Paths.convert_relative_path_to_full(unreal.Paths.project_dir()), "Data", "Uppsala", "build")
    path = os.path.join(folder, "town.json")
    if not os.path.exists(path):
        unreal.log_warning("GREYBOX no town data (Scripts/Uppsala/BuildUppsalaData.py): the castle stands in land of its own")
        return None
    with open(path, encoding="utf-8") as file:
        town = json.load(file)
    town["folder"] = folder
    missing = [m["name"] for m in town["meshes"] if m["place"] and not unreal.EditorAssetLibrary.does_asset_exist(f"{UPPSALA_ASSETS}/Meshes/SM_Uppsala_{m['name']}")]
    if missing or not unreal.EditorAssetLibrary.does_asset_exist(f"{UPPSALA_ASSETS}/T_UppsalaGround"):
        unreal.log_warning("GREYBOX the town's assets are not made yet (Scripts/CreateUppsalaGreybox.bat): the castle stands in land of its own")
        return None
    return town


def town_ground(town):
    """The town's land as this level's ground: the same landscape as L_Uppsala, moved so that the castle's place in the
    town is this level's middle, and with the top of the hill left open for the dungeon."""
    hub, size, origin = town["hub"], town["sizeCm"], town["hub"]["originCm"]
    name, path = "M_UppsalaGroundFromCastle", f"{UPPSALA_ASSETS}/M_UppsalaGroundFromCastle"
    editing = unreal.MaterialEditingLibrary
    if unreal.EditorAssetLibrary.does_asset_exist(path):
        look = unreal.load_asset(path)
        editing.delete_all_material_expressions(look)
    else:
        look = unreal.AssetToolsHelpers.get_asset_tools().create_asset(name, UPPSALA_ASSETS, unreal.Material, unreal.MaterialFactoryNew())
    # One picture of the whole town, laid on by where a point is in the world.
    where = editing.create_material_expression(look, unreal.MaterialExpressionWorldPosition, -1100, 0)
    flat = editing.create_material_expression(look, unreal.MaterialExpressionComponentMask, -900, 0)
    for channel, on in (("r", True), ("g", True), ("b", False), ("a", False)):
        flat.set_editor_property(channel, on)
    scaled = editing.create_material_expression(look, unreal.MaterialExpressionMultiply, -700, 0)
    scaled.set_editor_property("const_b", 1.0 / size)
    shift = editing.create_material_expression(look, unreal.MaterialExpressionConstant2Vector, -700, 200)
    shift.set_editor_property("r", 0.5 - origin[0] / size)
    shift.set_editor_property("g", 0.5 - origin[1] / size)
    moved = editing.create_material_expression(look, unreal.MaterialExpressionAdd, -520, 0)
    sample = editing.create_material_expression(look, unreal.MaterialExpressionTextureSample, -340, 0)
    sample.set_editor_property("texture", unreal.load_asset(f"{UPPSALA_ASSETS}/T_UppsalaGround"))
    editing.connect_material_expressions(where, "", flat, "")
    editing.connect_material_expressions(flat, "", scaled, "A")
    editing.connect_material_expressions(scaled, "", moved, "A")
    editing.connect_material_expressions(shift, "", moved, "B")
    editing.connect_material_expressions(moved, "", sample, "UVs")
    editing.connect_material_property(sample, "RGB", unreal.MaterialProperty.MP_BASE_COLOR)
    rough = editing.create_material_expression(look, unreal.MaterialExpressionConstant, -340, 250)
    rough.set_editor_property("r", 0.95)
    editing.connect_material_property(rough, "", unreal.MaterialProperty.MP_ROUGHNESS)
    editing.recompile_material(look)
    unreal.EditorAssetLibrary.save_asset(path)

    height = town["height"]
    corner, spacing = -size / 2.0, height["spacingCm"]
    ground = unreal.VaesenLandscapeLibrary.create_landscape_from_heights(
        os.path.join(town["folder"], hub["heightFile"]), (height["size"] - 1) // 63,
        unreal.Vector(origin[0] + corner, origin[1] + corner, origin[2]), unreal.Vector(spacing, spacing, 100.0), look)
    if ground is None:
        raise RuntimeError("Could not make the town's landscape (see the log)")
    ground.tags = [TAG]
    ground.set_folder_path("Castle/Grounds")
    ground.set_actor_label("Grounds and Uppsala")
    return ground


def town_around(town):
    """The town's houses, bridges and water, to be seen from the castle: nothing of it stops anyone or can be used."""
    hub = town["hub"]
    origin = hub["originCm"]
    for entry in town["meshes"]:
        if not entry["place"] or entry.get("hidden") or entry["name"] in hub["leaveOut"]:
            continue
        at = entry["location"]
        actor = actors.spawn_actor_from_class(unreal.StaticMeshActor, unreal.Vector(at[0] + origin[0], at[1] + origin[1], at[2] + origin[2]), unreal.Rotator(roll=0.0, pitch=0.0, yaw=0.0))
        actor.tags = [TAG]
        actor.set_folder_path("Castle/Uppsala")
        actor.set_actor_label(f"Uppsala {entry['name']}")
        component = actor.static_mesh_component
        component.set_static_mesh(unreal.load_asset(f"{UPPSALA_ASSETS}/Meshes/SM_Uppsala_{entry['name']}"))
        component.set_collision_enabled(unreal.CollisionEnabled.NO_COLLISION)
        if entry.get("look"):       # smoke, birds, tree crowns, lit windows...: what their materials move and light
            component.set_editor_property("bounds_scale", 1.5)
            if not entry["name"].startswith("crowns_"):
                component.set_cast_shadow(False)

    # The hour and the weather here are the town's: the same lamps and windows lit, the same rain, the same bells
    # heard over the fields, and the train seen coming in.
    moved = lambda at: unreal.Vector(at[0] + origin[0], at[1] + origin[1], at[2] + origin[2])
    def asset(path):
        return unreal.load_asset(path) if unreal.EditorAssetLibrary.does_asset_exist(path) else None
    def sound(name):
        return asset(f"/Game/Vaesen/Audio/Uppsala/{name}") or asset(f"{UPPSALA_ASSETS}/Sounds/{name}")
    def put(kind, at, label):
        actor = actors.spawn_actor_from_class(unreal.load_class(None, f"/Script/VaesenGame.{kind}"), moved(at), unreal.Rotator(roll=0.0, pitch=0.0, yaw=0.0))
        actor.tags = [TAG]
        actor.set_folder_path("Castle/Uppsala life")
        actor.set_actor_label(label)
        return actor
    collection = asset(f"{UPPSALA_ASSETS}/MPC_UppsalaTown")
    if collection is None:
        unreal.log_warning("GREYBOX the town has no parameter collection: run Scripts/CreateUppsalaGreybox.bat again")
        collection_made = False
    else:
        collection_made = True
    if collection_made:
        ambience = put("VaesenTownAmbience", (-origin[0], -origin[1], -origin[2]), "Ambience")
        ambience.set_editor_property("collection", collection)
        ambience.set_editor_property("lamp_places", [moved(at) for at in town["lamps"]])
        ambience.set_editor_property("rain_mesh", asset(f"{UPPSALA_ASSETS}/Meshes/SM_Uppsala_rain"))
        ambience.set_editor_property("snow_mesh", asset(f"{UPPSALA_ASSETS}/Meshes/SM_Uppsala_snow"))
        ambience.set_editor_property("rain_sound", sound("rain"))
        ambience.set_editor_property("wind_sound", sound("wind"))
        modes = {"strike": unreal.VaesenSoundMode.STRIKE, "ring": unreal.VaesenSoundMode.RING}
        for entry in town["sounds"]:
            if entry["mode"] not in modes:      # only the bells carry this far
                continue
            spot = put("VaesenSoundSpot", entry["location"], f"Sound {entry['sound']}")
            spot.set_editor_property("sound", sound(entry["sound"]))
            spot.set_editor_property("mode", modes[entry["mode"]])
            spot.set_editor_property("hours", entry["hours"])
            spot.set_editor_property("from_hour", float(entry["between"][0]))
            spot.set_editor_property("to_hour", float(entry["between"][1]))
            spot.set_editor_property("radius", float(entry["radiusCm"]))
            spot.set_editor_property("volume", float(entry["volume"]))
        kinds = {"train": unreal.VaesenMoverKind.TRAIN, "steamboat": unreal.VaesenMoverKind.STEAMBOAT}
        for entry in town["movers"]:
            mover = put("VaesenPathMover", entry["path"][0], entry["kind"].capitalize())
            mover.set_editor_property("kind", kinds[entry["kind"]])
            mover.set_editor_property("path", [moved(at) for at in entry["path"]])
            mover.set_editor_property("stop_at", float(entry["stopAtCm"]))
            mover.set_editor_property("speed", float(entry["speedCms"]))
            mover.set_editor_property("stop_seconds", float(entry["stopSeconds"]))
            mover.set_editor_property("period", float(entry["periodSeconds"]))
            mover.set_editor_property("returns", entry["returns"])
            mover.set_editor_property("sound", sound(entry["sound"]))
    # Leaving the grounds is going to town: outside the fence, whichever way one got there.
    south, west, north, east = (value / 100.0 for value in hub["fenceCm"])
    leave = spawn(unreal.load_class(None, "/Script/VaesenGame.VaesenTravelPoint"), (south + north) / 2, (west + east) / 2, 1.0, folder="Grounds", label="Travel to Uppsala")
    leave.set_editor_property("world_id", "uppsala")
    leave.set_editor_property("display_name", "Uppsala")
    leave.set_editor_property("board_seconds", 0.5)
    leave.set_editor_property("leave_box", unreal.Vector2D(((north - south) / 2 + 1.5) * 100.0, ((east - west) / 2 + 1.5) * 100.0))
    # The town outside is the same ground as L_Uppsala's: a dip to black, and the player walks on where they were.
    origin = hub["originCm"]
    leave.set_editor_property("quick", True)
    leave.set_editor_property("keep_place", True)
    leave.set_editor_property("place_offset", unreal.Vector(-origin[0], -origin[1], -origin[2]))
    leave.set_editor_property("preload_map", unreal.SoftObjectPath("/Game/Vaesen/Maps/L_Uppsala.L_Uppsala"))


def spawn(kind, x, y, z, yaw=0.0, pitch=0.0, roll=0.0, folder="", label=""):
    actor = actors.spawn_actor_from_class(kind, unreal.Vector(x * 100.0, y * 100.0, z * 100.0), unreal.Rotator(roll=roll, pitch=pitch, yaw=yaw))
    actor.tags = [TAG]
    actor.set_folder_path(f"Castle/{folder}" if folder else "Castle")
    if label:
        actor.set_actor_label(label)
    return actor


def block(mesh, x, y, z, size, look, yaw=0.0, pitch=0.0, roll=0.0, folder="", label="", collide=True):
    """A basic shape (one metre across) stretched to size, with its middle at x, y, z."""
    actor = spawn(unreal.StaticMeshActor, x, y, z, yaw, pitch, roll, folder, label)
    component = actor.static_mesh_component
    component.set_static_mesh(mesh)
    component.set_material(0, look)
    actor.set_actor_scale3d(unreal.Vector(size[0], size[1], size[2]))
    if not collide:
        component.set_collision_enabled(unreal.CollisionEnabled.NO_COLLISION)
    return actor


def marker(x, y, yaw, tag, label, level=0.0):
    actor = spawn(unreal.TargetPoint, x, y, level + 1.1, yaw, folder="Places", label=label)
    actor.tags = [TAG, tag]
    return actor


def sign(text, x, y, z, yaw, size=60.0, colour=(235, 225, 200)):
    actor = spawn(unreal.TextRenderActor, x, y, z, yaw, folder="Signs", label=f"Sign {text}")
    component = actor.text_render
    component.set_text(text)
    component.set_world_size(size)
    component.set_horizontal_alignment(unreal.HorizTextAligment.EHTA_CENTER)
    component.set_text_render_color(unreal.Color(r=colour[0], g=colour[1], b=colour[2], a=255))
    return actor


def wall(x0, y0, x1, y1, height, look, folder, openings=(), thick=0.5, base=0.0):
    """
    A straight wall along X or along Y. Openings are (how far along from the start, width, how high its top is) for a
    door, with a fourth number for a window: how high its sill is.
    """
    along_x = abs(x1 - x0) >= abs(y1 - y0)
    length = abs(x1 - x0) if along_x else abs(y1 - y0)
    start = min(x0, x1) if along_x else min(y0, y1)
    fixed = y0 if along_x else x0

    def piece(a, b, low, high, label):
        if b - a < 0.05 or high - low < 0.05:
            return
        middle, size = (a + b) / 2, b - a
        if along_x:
            block(CUBE, start + middle, fixed, base + (low + high) / 2, (size, thick, high - low), look, folder=folder, label=label)
        else:
            block(CUBE, fixed, start + middle, base + (low + high) / 2, (thick, size, high - low), look, folder=folder, label=label)

    at = 0.0
    for opening in sorted(openings):
        where, width, tall = opening[0], opening[1], opening[2]
        piece(at, where - width / 2, 0.0, height, f"{folder} wall")
        piece(where - width / 2, where + width / 2, tall, height, f"{folder} lintel")
        if len(opening) > 3:
            piece(where - width / 2, where + width / 2, 0.0, opening[3], f"{folder} sill")
        at = where + width / 2
    piece(at, length, 0.0, height, f"{folder} wall")


def slab(x0, y0, x1, y1, top, look, folder, label, thick=0.4, holes=()):
    """A floor with its top at a height, left open over the holes (x0, y0, x1, y1), e.g. a stairwell."""
    xs = sorted({x0, x1, *[v for h in holes for v in (h[0], h[2]) if x0 < v < x1]})
    ys = sorted({y0, y1, *[v for h in holes for v in (h[1], h[3]) if y0 < v < y1]})
    for xa, xb in zip(xs, xs[1:]):
        run = None
        for ya, yb in list(zip(ys, ys[1:])) + [(None, None)]:
            open_here = ya is None or any(h[0] <= (xa + xb) / 2 <= h[2] and h[1] <= (ya + yb) / 2 <= h[3] for h in holes)
            if not open_here:
                run = (run[0], yb) if run else (ya, yb)
            elif run:
                block(CUBE, (xa + xb) / 2, (run[0] + run[1]) / 2, top - thick / 2, (xb - xa, run[1] - run[0], thick), look, folder=folder, label=label)
                run = None


def flight(x, y, z, along, steps, riser, tread, width, look, folder, solid_to=None):
    """Stairs going up from x, y, z: along is (1, 0), (-1, 0), (0, 1) or (0, -1); x, y is the middle of the foot."""
    for index in range(steps):
        top = z + (index + 1) * riser
        low = solid_to if solid_to is not None else top - riser - 0.2
        far = (index + 0.5) * tread
        size = (tread + 0.02, width, top - low) if along[0] else (width, tread + 0.02, top - low)
        block(CUBE, x + along[0] * far, y + along[1] * far, (top + low) / 2, size, look, folder=folder, label=f"{folder} step")


def pane(x, y, z, width, height, look, across_y=True):
    """A lit window: a glowing pane just proud of a wall. across_y: the wall runs east-west."""
    block(CUBE, x, y, z, (0.1, width, height) if across_y else (width, 0.1, height), look, folder="Windows", label="Window", collide=False)


def roof(cx, cy, base, half_span, length, slope, yaw, look, wall_look, folder, gables=True):
    """A pitched roof. The ridge runs across the direction yaw points in; half_span is from ridge to eave."""
    turn = math.radians(yaw)
    cos, sin = math.cos(turn), math.sin(turn)
    run = half_span + 0.6
    rise = half_span * math.tan(math.radians(slope))
    slab = run / math.cos(math.radians(slope))
    for side in (-1, 1):
        lx = side * run / 2
        block(CUBE, cx + lx * cos, cy + lx * sin, base + (run / 2) * math.tan(math.radians(slope)) + rise - run * math.tan(math.radians(slope)) + 0.1,
              (slab, length + 1.0, 0.25), look, yaw=yaw, pitch=-side * slope, folder=folder, label=f"{folder} roof")
    if gables:
        steps = 7
        for index in range(steps):
            span = 2 * half_span * (1 - (index + 0.5) / steps)
            for side in (-1, 1):
                ly = side * (length / 2 - 0.2)
                block(CUBE, cx - ly * sin, cy + ly * cos, base + (index + 0.5) * rise / steps, (span, 0.4, rise / steps), wall_look, yaw=yaw, folder=folder, label=f"{folder} gable")
    return rise


def tower(x, y, width, height, cap, looks, folder, round_=True, lean=(0.0, 0.0), base=0.0, collide=True):
    """A solid tower from base up, with a pointed cap."""
    shape = CYLINDER if round_ else CUBE
    block(shape, x, y, base + height / 2, (width, width, height), looks["stone"], pitch=lean[0], roll=lean[1], folder=folder, label=f"{folder} tower", collide=collide)
    # The cap sits where the leaning top ends up.
    dx = math.sin(math.radians(lean[0])) * height / 2
    block(CONE, x + dx, y, base + height + cap / 2 - 0.2, (width * 1.35, width * 1.35, cap), looks["roof"], pitch=lean[0], roll=lean[1], folder=folder, label=f"{folder} cap", collide=False)


def lamp(x, y, z, strength=2500.0, reach=1600.0):
    # A lamp throws no shadows, so it is kept weak and short of reach, or it lights the yard through the walls.
    strength, reach = strength * 0.1, reach * 0.6
    light = spawn(unreal.PointLight, x, y, z, folder="Light", label="Lamp")
    component = light.light_component
    component.set_mobility(unreal.ComponentMobility.MOVABLE)
    component.set_intensity(strength)
    component.set_attenuation_radius(reach)
    component.set_light_color(unreal.LinearColor(1.0, 0.72, 0.42, 1.0))
    component.set_cast_shadows(False)
    return light


def build():
    if not level_editor.load_level(MAP):
        raise RuntimeError(f"Could not load {MAP}")
    for actor in actors.get_all_level_actors():
        if TAG in [str(tag) for tag in actor.tags]:
            actors.destroy_actor(actor)

    looks = {
        "ground": material("M_GB_Ground", (0.16, 0.2, 0.11)),
        "path": material("M_GB_Path", (0.3, 0.25, 0.19)),
        "stone": material("M_GB_CastleStone", (0.2, 0.2, 0.22)),
        "plaster": material("M_GB_CastlePlaster", (0.36, 0.33, 0.29)),
        "roof": material("M_GB_CastleRoof", (0.05, 0.05, 0.06)),
        "floor": material("M_GB_Floor", (0.3, 0.24, 0.17)),
        "wood": material("M_GB_Wood", (0.2, 0.14, 0.09)),
        "dead": material("M_GB_DeadWood", (0.11, 0.1, 0.09)),
        "iron": material("M_GB_Iron", (0.03, 0.03, 0.035), 0.6),
        "glow": material("M_GB_WindowGlow", (1.0, 0.62, 0.18), 0.5, glow=6.0),
    }
    stone, plaster = looks["stone"], looks["plaster"]

    # ------------------------------------------------------------------ The grounds and the hill
    town = uppsala()
    if town:
        town_ground(town)
        town_around(town)
    else:
        landscape(looks["ground"])
    # The top of the hill is a slab, not landscape: the dungeon is under it, and the stair tower's shaft goes down
    # through it. The dungeon's floor is another.
    shaft = (10.25, -2.95, 17.75, 2.95)
    slab(XA, -YH, XB, YH, HILL, looks["ground"], "Hill", "Hill top", thick=0.5, holes=[shaft])
    block(CUBE, (XA + XB) / 2, 0, -0.22, (XB - XA - 0.2, 2 * YH - 0.2, 0.5), looks["ground"], folder="Hill", label="Dungeon ground")
    # The path: from the gate, up the hill a metre at a time, across the forecourt to the foot of the stairs.
    block(CUBE, -42, 0, BASE + 0.03, (8, 3.5, 0.06), looks["path"], folder="Grounds", label="Gate path", collide=False)
    for step in range(int(RUN)):
        x = XA - RUN + step
        low, high = ground_height(x, 0), ground_height(x + 1, 0)
        block(CUBE, x + 0.5, 0, (low + high) / 2 + 0.03, (math.hypot(1.0, high - low) + 0.02, 3.5, 0.06), looks["path"], pitch=math.degrees(math.atan2(high - low, 1.0)),
              folder="Grounds", label="Hill path", collide=False)
    block(CUBE, -19, 0, HILL + 0.02, (10, 3.5, 0.06), looks["path"], folder="Grounds", label="Forecourt path", collide=False)

    # ------------------------------------------------------------------ The dungeon, inside the hill
    deep = 3.5  # From its floor to the underside of the hill's top.
    slab(-23, -23, 29, 23, 0.08, stone, "Dungeon", "Dungeon floor", thick=0.1)
    # The crypt under the keep, with the foot of the stair tower behind it.
    wall(10, -7, 10, 7, deep, stone, "Dungeon", openings=[(9.0, 1.4, 2.3)])
    wall(-6, -7, -6, 7, deep, stone, "Dungeon", openings=[(7.0, 2.4, 2.6)])  # South: the passage to the well.
    wall(-6, -7, 10, -7, deep, stone, "Dungeon", openings=[(7.5, 2.2, 2.6)])  # West: the cells.
    wall(-6, 7, 10, 7, deep, stone, "Dungeon", openings=[(8.0, 2.4, 2.6)])  # East: the vault.
    for x in (-2.0, 5.0):
        for y in (-3.5, 3.5):
            block(CYLINDER, x, y, deep / 2, (0.9, 0.9, deep), stone, folder="Dungeon", label="Crypt pillar")
    for y in (-4.5, -1.5, 1.5):
        block(CUBE, -4.4, y, 0.5, (2.2, 1.0, 1.0), stone, folder="Dungeon", label="Tomb")
    # The cells: a corridor west of the crypt with three cells on either side.
    wall(0, -22, 0, -7, deep, stone, "Dungeon", openings=[(2.0, 1.1, 2.1), (6.0, 1.1, 2.1), (10.0, 1.1, 2.1)])
    wall(3, -22, 3, -7, deep, stone, "Dungeon", openings=[(2.0, 1.1, 2.1), (6.0, 1.1, 2.1), (10.0, 1.1, 2.1)])
    wall(-4, -22, 7, -22, deep, stone, "Dungeon")
    wall(-4, -22, -4, -10, deep, stone, "Dungeon")
    wall(7, -22, 7, -10, deep, stone, "Dungeon")
    for y in (-18, -14, -10):
        wall(-4, y, 0, y, deep, stone, "Dungeon", thick=0.3)
        wall(3, y, 7, y, deep, stone, "Dungeon", thick=0.3)
    # The vault to the east, and from it a corridor north to the cavern behind the stair tower.
    wall(-4, 20, 8, 20, deep, stone, "Dungeon")
    wall(-4, 7, -4, 20, deep, stone, "Dungeon")
    wall(8, 7, 8, 20, deep, stone, "Dungeon", openings=[(9.5, 2.6, 2.6)])
    for index in range(4):
        block(CYLINDER, -2.6, 9.5 + index * 2.6, 0.8, (1.6, 1.6, 1.6), looks["wood"], folder="Dungeon", label="Great cask")
    wall(8, 15, 20, 15, deep, stone, "Dungeon")
    wall(8, 18, 20, 18, deep, stone, "Dungeon")
    wall(20, -10, 20, 20, deep, stone, "Dungeon", openings=[(26.5, 2.6, 2.6)])
    wall(28, -10, 28, 20, deep, stone, "Dungeon")
    wall(20, -10, 28, -10, deep, stone, "Dungeon")
    wall(20, 20, 28, 20, deep, stone, "Dungeon")
    for x, y, tall in ((22.5, -6, 2.6), (25.5, 1, 3.2), (23, 8, 2.2), (26, 13, 3.0)):
        block(CONE, x, y, tall / 2, (1.6, 1.6, tall), stone, folder="Dungeon", label="Stalagmite")
    # The passage south, under the forecourt, to the well chamber.
    wall(-18, -1.5, -6, -1.5, deep, stone, "Dungeon")
    wall(-18, 1.5, -6, 1.5, deep, stone, "Dungeon")
    wall(-18, -5, -18, 5, deep, stone, "Dungeon", openings=[(5.0, 2.6, 2.6)])
    wall(-22.5, -5, -22.5, 5, deep, stone, "Dungeon")
    wall(-22.5, -5, -18, -5, deep, stone, "Dungeon")
    wall(-22.5, 5, -18, 5, deep, stone, "Dungeon")
    block(CYLINDER, -20.4, 0, 0.45, (2.2, 2.2, 0.9), stone, folder="Dungeon", label="Old well")
    for x, y in ((2, 0), (1.5, -14.5), (2, 13.5), (14, 16.5), (24, 5), (-12, 0), (-20.3, 0)):
        lamp(x, y, 2.6, 1500.0, 1300.0)
    for x, y in ((-2, -20), (-2, -16), (-2, -12), (5, -20), (5, -16), (5, -12)):
        lamp(x, y, 2.4, 500.0, 500.0)
    sign("The crypt", 9.7, 0, 2.9, 180, size=30.0)
    sign("The cells", 1.5, -7.3, 2.95, 90, size=24.0)
    sign("The vault, and the cavern beyond", 2, 6.7, 2.95, -90, size=24.0)
    sign("To the old well", -5.7, 0, 2.95, 0, size=24.0)

    # ------------------------------------------------------------------ The keep: four storeys over the crypt
    storeys = ((CELLAR, HALL - CELLAR), (HALL, CHAMBERS - HALL), (CHAMBERS, STUDY - CHAMBERS), (STUDY, EAVES - STUDY))
    south = ([(7.0, 2.0, 2.3)], [(7.0, 2.4, 3.2)], [], [(7.0, 4.4, 3.4)])  # Cellar door, front door, -, the bay.
    north = [(9.0, 1.4, 2.3)]  # The door to the stair tower, on every floor.
    west = ([], [(9.0, 1.5, 2.4)], [(9.0, 1.5, 2.4)], [])  # To the library, and to its upper room.
    east = ([(10.0, 1.5, 2.3)], [(10.0, 1.5, 2.4)], [], [])  # To the wine cellar, and to the kitchen.
    for index, (base, height) in enumerate(storeys):
        wall(-6, -7, -6, 7, height, stone, "Keep", openings=south[index], base=base)
        wall(10, -7, 10, 7, height, stone, "Keep", openings=north, base=base)
        wall(-6, -7, 10, -7, height, stone, "Keep", openings=west[index], base=base)
        wall(-6, 7, 10, 7, height, stone, "Keep", openings=east[index], base=base)
    slab(-5.75, -6.75, 9.75, 6.75, CELLAR + 0.05, looks["floor"], "Keep", "Cellar floor", thick=0.05)
    for level, name in ((HALL, "Hall floor"), (CHAMBERS, "Chambers floor"), (STUDY, "Study floor"), (EAVES, "Attic floor")):
        slab(-6, -7, 10.25, 7, level, looks["floor"], "Keep", name)
    rise = roof(2, 0, EAVES, 7.3, 16.4, 56.0, 90.0, looks["roof"], stone, "Keep")

    # The cellar.
    for x, y in ((-4, -5), (-2.2, -5), (-4, -3.2), (6.5, -5.2), (8, -5.2)):
        block(CYLINDER, x, y, CELLAR + 0.6, (1.1, 1.1, 1.2), looks["wood"], folder="Keep", label="Barrel")
    block(CUBE, 7.5, 4.8, CELLAR + 0.5, (2.4, 1.6, 1.0), looks["wood"], folder="Keep", label="Crates")
    lamp(2, 0, CELLAR + 2.4, 1600.0, 1300.0)
    sign("The cellar", -5.7, 0, CELLAR + 2.7, 0, size=26.0)
    sign("Stairs: down to the dungeon, up to the hall", 9.7, 2, CELLAR + 2.75, 180, size=20.0)

    # The great hall.
    block(CUBE, 9.3, -3.5, HALL + 1.6, (1.0, 3.6, 3.2), stone, folder="Keep", label="Fireplace")
    block(CUBE, 9.15, -3.5, HALL + 0.9, (0.8, 2.2, 1.6), looks["roof"], folder="Keep", label="Hearth", collide=False)
    block(CUBE, 6.5, 3.4, HALL + 0.4, (1.3, 4.6, 0.8), looks["wood"], folder="Keep", label="Long table")
    for side in (-1, 1):
        block(CUBE, 6.5 + side * 1.1, 3.4, HALL + 0.25, (0.4, 4.2, 0.5), looks["wood"], folder="Keep", label="Bench")
    lamp(0, 0, HALL + 3.8)
    lamp(7, -2, HALL + 3.6, 3500.0)
    lamp(-4, 0, HALL + 3.4, 1800.0)
    sign("The forecourt, and the carriage for Gruvbo", -5.7, 0, HALL + 3.7, 0, size=30.0)
    sign("The library", 3, -6.7, HALL + 2.9, 90, size=30.0)
    sign("The kitchen", 4, 6.7, HALL + 2.9, -90, size=30.0)
    sign("The stairs", 9.7, 2, HALL + 2.8, 180, size=30.0)

    # The bedchambers: a landing by the stairs, and two rooms to the south.
    wall(2, -7, 2, 7, STUDY - CHAMBERS - 0.4, plaster, "Keep", openings=[(3.5, 1.2, 2.2), (10.5, 1.2, 2.2)], thick=0.3, base=CHAMBERS)
    wall(-6, 0, 2, 0, STUDY - CHAMBERS - 0.4, plaster, "Keep", thick=0.3, base=CHAMBERS)
    for side in (-1, 1):
        block(CUBE, -4.2, side * 4.6, CHAMBERS + 0.35, (2.2, 1.6, 0.7), looks["wood"], folder="Keep", label="Bed")
        block(CUBE, -5.2, side * 1.2, CHAMBERS + 1.0, (0.7, 1.4, 2.0), looks["wood"], folder="Keep", label="Wardrobe")
        lamp(-2, side * 3.5, CHAMBERS + 3.0, 1500.0, 1000.0)
    lamp(6, 0, CHAMBERS + 3.0, 1800.0, 1200.0)
    sign("The bedchambers", 2.2, 0, CHAMBERS + 2.9, 0, size=26.0)
    sign("The upper library", 3, -6.7, CHAMBERS + 2.9, 90, size=26.0)

    # The study, with the great bay hung on the front of the keep.
    slab(-8.2, -2.2, -6, 2.2, STUDY, looks["floor"], "Bay", "Bay floor")
    wall(-8.2, -2.2, -8.2, 2.2, 3.8, plaster, "Bay", openings=[(2.2, 3.2, 2.9, 0.9)], thick=0.3, base=STUDY)
    wall(-8.2, -2.2, -6, -2.2, 3.8, plaster, "Bay", openings=[(1.1, 1.2, 2.9, 0.9)], thick=0.3, base=STUDY)
    wall(-8.2, 2.2, -6, 2.2, 3.8, plaster, "Bay", openings=[(1.1, 1.2, 2.9, 0.9)], thick=0.3, base=STUDY)
    slab(-8.4, -2.4, -6, 2.4, STUDY + 4.0, looks["roof"], "Bay", "Bay roof", thick=0.2)
    block(CONE, -7.1, 0, STUDY + 5.2, (2.6, 5.0, 2.4), looks["roof"], folder="Bay", label="Bay cap", collide=False)
    block(CUBE, -7.1, 0, STUDY - 2.2, (2.2, 4.4, 3.6), plaster, folder="Bay", label="Bay, lower storey", collide=False)
    block(CONE, -7.1, 0, STUDY - 5.3, (2.2, 4.4, 2.6), plaster, pitch=180.0, folder="Bay", label="Bay corbel", collide=False)
    block(CUBE, 5.5, -4.5, STUDY + 0.4, (1.2, 2.4, 0.8), looks["wood"], folder="Keep", label="Desk")
    for index in range(3):
        block(CUBE, -3.5 + index * 3.0, 6.4, STUDY + 1.3, (2.4, 0.6, 2.6), looks["wood"], folder="Keep", label="Bookcase")
    lamp(2, 0, STUDY + 3.2, 2200.0, 1400.0)
    lamp(-7, 0, STUDY + 2.8, 900.0, 600.0)
    sign("The study", 9.7, -2, STUDY + 2.9, 180, size=26.0)

    # ------------------------------------------------------------------ The stair tower, from the dungeon to the lookout
    levels = (DUNGEON, CELLAR, HALL, CHAMBERS, STUDY, LOOKOUT)
    top = 27.2
    wall(18, -3.2, 18, 3.2, LOOKOUT, stone, "Stair tower")
    wall(10, -3.2, 18, -3.2, LOOKOUT, stone, "Stair tower")
    wall(10, 3.2, 18, 3.2, LOOKOUT, stone, "Stair tower")
    wall(18, -3.2, 18, 3.2, top - LOOKOUT, stone, "Stair tower", openings=[(3.2, 2.6, 2.6, 1.0)], base=LOOKOUT)
    wall(10, -3.2, 18, -3.2, top - LOOKOUT, stone, "Stair tower", openings=[(4.0, 2.6, 2.6, 1.0)], base=LOOKOUT)
    wall(10, 3.2, 18, 3.2, top - LOOKOUT, stone, "Stair tower", openings=[(4.0, 2.6, 2.6, 1.0)], base=LOOKOUT)
    wall(10, -3.2, 10, 3.2, top - EAVES, stone, "Stair tower", base=EAVES)
    # Above the lookout the tower goes on, blind, well clear of the keep's roof, to the tallest spire of the house.
    block(CUBE, 14, 0, top + 4.0, (8.5, 6.9, 8.0), stone, folder="Stair tower", label="Tower head", collide=False)
    block(CONE, 14, 0, top + 17.0, (11.5, 9.4, 18.0), looks["roof"], folder="Stair tower", label="Spire", collide=False)
    block(CYLINDER, 14, 0, top + 27.0, (0.25, 0.25, 4.0), looks["iron"], folder="Stair tower", label="Spire finial", collide=False)
    for y in (-1.6, 1.6):
        pane(9.72, y, top + 4.5, 1.0, 2.2, looks["glow"])
    run_of_flight = 5.0
    for low, high in zip(levels, levels[1:]):
        steps = 2 * math.ceil((high - low) / 0.21 / 2)
        riser, tread, half = (high - low) / steps, run_of_flight / (steps // 2), steps // 2
        flight(11.5, -1.52, low, (1, 0), half, riser, tread, 2.85, looks["wood"], "Stair tower")
        block(CUBE, 17.12, 0, low + half * riser - 0.125, (1.26, 5.9, 0.25), looks["wood"], folder="Stair tower", label="Half landing")
        flight(16.5, 1.52, low + half * riser, (-1, 0), half, riser, tread, 2.85, looks["wood"], "Stair tower")
    for level in levels[1:-1]:
        block(CUBE, 10.87, 0, level - 0.125, (1.26, 5.9, 0.25), looks["wood"], folder="Stair tower", label="Landing")
        lamp(13, 0, level + 2.6, 900.0, 800.0)
    lamp(13, 0, DUNGEON + 2.6, 900.0, 800.0)
    # The lookout: a floor round the head of the stairs.
    slab(10.25, -2.95, 17.75, 2.95, LOOKOUT, looks["wood"], "Stair tower", "Lookout floor", thick=0.25, holes=[(11.5, 0.1, 16.5, 2.95)])
    block(CUBE, 14.0, 0.02, LOOKOUT + 0.5, (5.0, 0.12, 1.0), looks["wood"], folder="Stair tower", label="Rail")
    block(CUBE, 16.56, 1.5, LOOKOUT + 0.5, (0.12, 2.9, 1.0), looks["wood"], folder="Stair tower", label="Rail")
    block(CYLINDER, 16.9, -1.6, LOOKOUT + 1.2, (0.25, 0.25, 1.4), looks["iron"], pitch=60.0, folder="Stair tower", label="Telescope", collide=False)
    lamp(14, -1.2, LOOKOUT + 3.4, 1200.0, 900.0)
    sign("The lookout", 10.4, -1.5, LOOKOUT + 2.9, 0, size=24.0)

    # ------------------------------------------------------------------ The wings
    # The library, west: two storeys on a blind base.
    wing_top = CHAMBERS + 4.0
    wall(-2, -17, 8, -17, wing_top - CELLAR, plaster, "Library", base=CELLAR)
    wall(-2, -17, -2, -7, wing_top - CELLAR, plaster, "Library", base=CELLAR)
    wall(8, -17, 8, -7, wing_top - CELLAR, plaster, "Library", base=CELLAR)
    slab(-2, -17, 8, -7, HALL, looks["floor"], "Library", "Library floor")
    slab(-2, -17, 8, -7, CHAMBERS, looks["floor"], "Library", "Upper library floor")
    roof(3, -12, wing_top, 5.3, 10.4, 48.0, 0.0, looks["roof"], plaster, "Library")
    for level in (HALL, CHAMBERS):
        for index in range(3):
            block(CUBE, -1.4, -15.5 + index * 3.0, level + 1.3, (0.6, 2.4, 2.6), looks["wood"], folder="Library", label="Bookcase")
        lamp(3, -12, level + 3.0, 2200.0, 1200.0)
    block(CUBE, 5, -13, HALL + 0.4, (1.2, 2.2, 0.8), looks["wood"], folder="Library", label="Reading table")
    block(CUBE, 5.5, -15.8, CHAMBERS + 1.3, (2.4, 0.6, 2.6), looks["wood"], folder="Library", label="Bookcase")
    # The kitchen, east, with the wine cellar under it.
    kitchen_top = HALL + 3.8
    wall(0, 15, 8, 15, kitchen_top - CELLAR, plaster, "Kitchen", base=CELLAR)
    wall(0, 7, 0, 15, kitchen_top - CELLAR, plaster, "Kitchen", base=CELLAR)
    wall(8, 7, 8, 15, kitchen_top - CELLAR, plaster, "Kitchen", base=CELLAR)
    slab(0, 7, 8, 15, HALL, looks["floor"], "Kitchen", "Kitchen floor")
    roof(4, 11, kitchen_top, 4.6, 8.4, 40.0, 0.0, looks["roof"], plaster, "Kitchen")
    block(CUBE, 7.2, 11, HALL + 0.9, (1.0, 2.6, 1.8), stone, folder="Kitchen", label="Stove")
    block(CUBE, 3, 12.5, HALL + 0.4, (1.0, 2.0, 0.8), looks["wood"], folder="Kitchen", label="Kitchen table")
    lamp(4, 11, HALL + 2.8, 2000.0, 1100.0)
    for index in range(3):
        block(CYLINDER, 1.2 + index * 1.5, 14.0, CELLAR + 0.6, (1.2, 1.2, 1.2), looks["wood"], roll=90.0, folder="Kitchen", label="Wine cask")
    lamp(4, 11, CELLAR + 2.4, 900.0, 800.0)
    sign("The wine cellar", 4, 6.7, CELLAR + 2.7, -90, size=22.0)

    # ------------------------------------------------------------------ The front: the landing and its two flights
    slab(-8.8, -5, -6.25, 5, HALL, stone, "Front stairs", "Landing")
    for side in (-1, 1):
        block(CUBE, -7.52, side * 3.6, (CELLAR + HALL - 0.4) / 2, (2.55, 2.8, HALL - 0.4 - CELLAR), stone, folder="Front stairs", label="Landing pier")
        flight(-13.9, side * 3.6, CELLAR, (1, 0), 17, (HALL - CELLAR) / 17, 0.3, 2.8, stone, "Front stairs", solid_to=CELLAR)
        block(CUBE, -7.52, side * 4.9, HALL + 0.5, (2.55, 0.2, 1.0), stone, folder="Front stairs", label="Balustrade")
        tower(-14.9, side * 6.3, 2.4, 5.2, 3.2, looks, "Front stairs", base=CELLAR)
        lamp(-7.5, side * 2.0, HALL + 2.6, 900.0, 700.0)
    block(CUBE, -8.7, 0, HALL + 0.5, (0.2, 4.4, 1.0), stone, folder="Front stairs", label="Balustrade")
    lamp(-8, 0, CELLAR + 2.2, 500.0, 500.0)

    # ------------------------------------------------------------------ Towers, turrets and chimneys
    tower(-6.5, -8.6, 6.4, 27.0, 12.0, looks, "Towers", lean=(1.2, -0.8), base=CELLAR)  # The great round tower.
    tower(-6.3, 8.2, 4.4, 17.0, 7.5, looks, "Towers", lean=(-0.8, 1.0), base=CELLAR)
    tower(10.9, -7.9, 3.0, 13.0, 6.5, looks, "Towers", base=CHAMBERS, collide=False)  # Hung on the corners.
    tower(10.8, 7.8, 2.8, 9.0, 5.5, looks, "Towers", base=STUDY - 1.5, collide=False)
    for x, y, base in ((10.9, -7.9, CHAMBERS), (10.8, 7.8, STUDY - 1.5)):
        block(CONE, x, y, base - 1.2, (2.8, 2.8, 2.4), stone, pitch=180.0, folder="Towers", label="Turret corbel", collide=False)
    tower(8.5, -17.3, 3.6, 16.0, 6.0, looks, "Towers", lean=(-1.5, 0.0), base=CELLAR)  # At the library's corner.
    tower(8.3, 15.3, 2.8, 10.5, 4.5, looks, "Towers", base=CELLAR)  # At the kitchen's corner.
    # A turret riding the keep's roof, and chimneys wherever a fire was ever wanted.
    block(CYLINDER, 1.0, 0.0, EAVES + rise + 1.5, (2.2, 2.2, 5.0), stone, pitch=2.0, folder="Towers", label="Roof turret", collide=False)
    block(CONE, 1.1, 0.0, EAVES + rise + 6.4, (3.2, 3.2, 5.6), looks["roof"], pitch=2.0, folder="Towers", label="Roof turret cap", collide=False)
    for x, y, high, lean, turn in ((8.2, -3.6, EAVES + 12.5, 2.0, 8.0), (-3.5, 3.0, EAVES + 11.0, -3.0, -6.0), (4.0, 13.6, kitchen_top + 7.0, 4.0, 12.0),
                                   (1.0, -15.5, wing_top + 8.0, -3.0, 4.0), (6.0, 4.2, EAVES + 10.0, 2.0, 20.0)):
        block(CUBE, x, y, high - 4.5, (1.1, 1.1, 9.0), stone, yaw=turn, pitch=lean, folder="Chimneys", label="Chimney", collide=False)
        block(CUBE, x, y, high + 0.1, (1.5, 1.5, 0.3), looks["roof"], yaw=turn, pitch=lean, folder="Chimneys", label="Chimney cap", collide=False)
    for x, side, turn in ((-3.0, -1, 0.0), (5.5, -1, 6.0), (0.5, 1, -5.0), (7.0, 1, 4.0)):
        block(CUBE, x, side * 3.6, EAVES + rise * 0.48, (1.8, 2.4, 2.2), plaster, yaw=turn, folder="Towers", label="Dormer", collide=False)
        block(CONE, x, side * 3.6, EAVES + rise * 0.48 + 1.9, (2.8, 3.2, 1.8), looks["roof"], yaw=turn, folder="Towers", label="Dormer cap", collide=False)
        pane(x, side * 4.85, EAVES + rise * 0.48, 1.0, 1.3, looks["glow"], across_y=False)

    # ------------------------------------------------------------------ Lit windows
    for level, tall in ((HALL, 2.6), (CHAMBERS, 2.0)):
        for y in (-4.6, 4.6):
            pane(-6.3, y, level + 2.3, 1.2, tall, looks["glow"])
    for y in (-4.8, 4.8):
        pane(-6.3, y, STUDY + 2.2, 1.0, 1.8, looks["glow"])
    for y in (-1.3, 0.0, 1.3):
        pane(-8.25, y, STUDY - 2.2, 0.9, 2.4, looks["glow"])
    for level in (HALL, CHAMBERS, STUDY):
        pane(-4.0, 7.3, level + 2.3, 1.1, 2.0, looks["glow"], across_y=False)
        pane(-4.0, -7.3, level + 2.3, 1.1, 2.0, looks["glow"], across_y=False) if level == STUDY else None
        pane(9.0, 7.3, level + 2.3, 0.9, 1.8, looks["glow"], across_y=False) if level != HALL else None
    for level in (HALL, CHAMBERS):
        pane(-2.3, -12, level + 2.2, 1.6, 2.2, looks["glow"])
        for x in (1.0, 5.0):
            pane(x, -17.3, level + 2.2, 1.2, 2.2, looks["glow"], across_y=False)
    pane(-0.3, 11, HALL + 1.9, 1.4, 1.6, looks["glow"])
    pane(4, 15.3, HALL + 1.9, 1.4, 1.6, looks["glow"], across_y=False)
    for high in (9.0, 15.0, 21.0, 26.5):  # Slits up the great round tower, turned to the front.
        pane(-9.75, -8.6 - 0.2, CELLAR + high, 0.5, 1.6, looks["glow"])
    for high in (5.0, 10.5, 14.5):
        pane(-8.55, 8.2, CELLAR + high, 0.4, 1.3, looks["glow"])
    for side in (-1, 1):
        pane(-16.15, side * 6.3, CELLAR + 3.4, 0.35, 1.0, looks["glow"])

    # ------------------------------------------------------------------ The forecourt, the gate and the fence
    block(CYLINDER, -19, 9, HILL + 0.5, (2.4, 2.4, 1.0), stone, folder="Forecourt", label="Well")
    # The fence goes all the way round the foot of the hill; the only way through is the gate.
    fence = FENCE

    def fence_run(x0, y0, x1, y1, gate=None):
        """A low wall with iron bars on it, along X or along Y; gate is (how far along, width) left open."""
        along_x = abs(x1 - x0) > abs(y1 - y0)
        length = abs(x1 - x0) if along_x else abs(y1 - y0)
        wall(x0, y0, x1, y1, 1.0, stone, "Fence", openings=[(gate[0], gate[1], 1.0)] if gate else (), thick=0.6)
        spans = [(0.0, gate[0] - gate[1] / 2 - 0.8), (gate[0] + gate[1] / 2 + 0.8, length)] if gate else [(0.0, length)]
        for a, b in spans:
            middle = (a + b) / 2
            at = (min(x0, x1) + middle, y0) if along_x else (x0, min(y0, y1) + middle)
            size = (b - a, 0.1, 0.1) if along_x else (0.1, b - a, 0.1)
            block(CUBE, at[0], at[1], 3.4, size, looks["iron"], folder="Fence", label="Fence rail", collide=False)
            # The bars are too thin to stop anyone, so something unseen does.
            stop = (b - a, 0.2, 2.6) if along_x else (0.2, b - a, 2.6)
            block(CUBE, at[0], at[1], 2.3, stop, looks["iron"], folder="Fence", label="Fence, what stops you").set_actor_hidden_in_game(True)
            far = a + 0.6
            while far < b - 0.3:
                bx, by = (min(x0, x1) + far, y0) if along_x else (x0, min(y0, y1) + far)
                block(CUBE, bx, by, 2.5, (0.08, 0.08, 3.0), looks["iron"], folder="Fence", label="Fence bar", collide=False)
                block(CONE, bx, by, 4.15, (0.2, 0.2, 0.3), looks["iron"], folder="Fence", label="Fence point", collide=False)
                far += 1.2

    fence_run(fence[0], fence[1], fence[0], fence[3], gate=(-fence[1], 5.0))
    fence_run(fence[2], fence[1], fence[2], fence[3])
    fence_run(fence[0], fence[1], fence[2], fence[1])
    fence_run(fence[0], fence[3], fence[2], fence[3])
    for x in (fence[0], fence[2]):
        for y in (fence[1], fence[3]):
            block(CUBE, x, y, 2.2, (1.1, 1.1, 4.4), stone, folder="Fence", label="Fence corner post")
            block(CONE, x, y, 5.0, (1.5, 1.5, 1.2), looks["roof"], folder="Fence", label="Fence corner cap", collide=False)
    for side in (-1, 1):
        block(CUBE, -40, side * 3.3, 3.25, (1.6, 1.6, 6.5), stone, pitch=side * 1.0, folder="Gate", label="Gate pillar")
        block(CUBE, -40, side * 3.3, 6.6, (2.0, 2.0, 0.3), stone, folder="Gate", label="Gate pillar top")
        # A griffin on each pillar, looking down the road: haunches, chest, head, beak and two raised wings.
        block(CUBE, -39.8, side * 3.3, 7.25, (1.2, 0.7, 0.9), looks["dead"], pitch=-28.0, folder="Gate", label="Griffin", collide=False)
        block(CUBE, -40.45, side * 3.3, 8.0, (0.5, 0.45, 0.5), looks["dead"], folder="Gate", label="Griffin head", collide=False)
        block(CONE, -40.85, side * 3.3, 7.95, (0.25, 0.25, 0.45), looks["dead"], pitch=100.0, folder="Gate", label="Griffin beak", collide=False)
        for wing in (-1, 1):
            block(CUBE, -39.5, side * 3.3 + wing * 0.5, 8.0, (0.9, 0.1, 1.5), looks["dead"], pitch=-20.0, roll=wing * 24.0, folder="Gate", label="Griffin wing", collide=False)

    # The carriage, inside the fence east of the gate and turned along it, and where to stand to leave. (Outside the
    # fence is the town.)
    cx, cy = CARRIAGE
    block(CUBE, cx, cy, 1.45, (1.8, 3.4, 1.7), looks["wood"], folder="Carriage", label="Carriage body")
    block(CUBE, cx, cy, 2.4, (2.1, 3.8, 0.15), looks["roof"], folder="Carriage", label="Carriage roof", collide=False)
    for dx in (-1.0, 1.0):
        for dy in (-1.2, 1.2):
            block(CYLINDER, cx + dx, cy + dy, 0.6, (1.2, 1.2, 0.15), looks["dead"], pitch=90.0, folder="Carriage", label="Wheel", collide=False)
    block(CUBE, cx, cy + 3.7, 1.1, (0.7, 2.2, 1.4), looks["dead"], folder="Carriage", label="Horse")
    block(CUBE, cx, cy + 4.9, 2.0, (0.5, 0.7, 0.9), looks["dead"], roll=25.0, folder="Carriage", label="Horse head", collide=False)
    stand = (cx + 2.6, cy)
    # Read from the castle side and from the fence: a sign's text shows mirrored from behind.
    sign("To Gruvbo: stand here, by the carriage", stand[0], stand[1], 3.6, 0, size=42.0)
    sign("To Gruvbo: stand here, by the carriage", stand[0] - 0.1, stand[1], 3.6, 180, size=42.0)
    travel = spawn(unreal.load_class(None, "/Script/VaesenGame.VaesenTravelPoint"), stand[0], stand[1], ground_height(*stand) + 1.0, folder="Carriage", label="Travel to Gruvbo")
    travel.set_editor_property("world_id", "gruvbo")
    travel.set_editor_property("display_name", "Gruvbo")
    travel.set_editor_property("radius", 260.0)
    block(CYLINDER, stand[0], stand[1], ground_height(*stand) + 0.06, (5.0, 5.0, 0.04), looks["path"], folder="Carriage", label="Where to stand", collide=False)

    # Dead trees about the place: on the slopes of the hill, on the hillocks and along the road, never on the path or
    # by the carriage. With the town round the castle they keep inside the fence: beyond it is the town's land.
    dice = random.Random(1872)
    planted = 0
    while planted < 34:
        x, y = (dice.uniform(fence[0] + 2, fence[2] - 2), dice.uniform(fence[1] + 2, fence[3] - 2)) if town else (dice.uniform(-85, 60), dice.uniform(-72, 72))
        on_top = XA - 1 < x < XB + 1 and -YH - 1 < y < YH + 1
        if (on_top and not (x < -15 and abs(y) > 11)) or (x < XA and abs(y) < 5) or (x < -33 and 6 < y < 22) or min(abs(x - fence[0]), abs(x - fence[2])) < 1.5 or min(abs(y - fence[1]), abs(y - fence[3])) < 1.5:
            continue
        foot = ground_height(x, y) - 0.4
        tall = dice.uniform(6.0, 11.0)
        lean = dice.uniform(-9.0, 9.0)
        block(CYLINDER, x, y, foot + tall / 2, (0.5, 0.5, tall), looks["dead"], pitch=lean, roll=dice.uniform(-6.0, 6.0), folder="Trees", label="Dead tree")
        for _ in range(3):
            up = dice.uniform(0.45, 0.9) * tall
            block(CYLINDER, x + dice.uniform(-0.8, 0.8), y + dice.uniform(-0.8, 0.8), foot + up, (0.18, 0.18, dice.uniform(2.0, 3.6)), looks["dead"],
                  yaw=dice.uniform(0, 360), pitch=dice.uniform(40.0, 70.0), folder="Trees", label="Branch", collide=False)
        planted += 1

    # Where people stand. The editor who brings a case waits by the fire, turned to whoever comes in.
    marker(7.0, -1.0, 170.0, "place:hub-blom", "Place hub-blom", HALL)
    marker(1.0, 0.0, 0.0, "place:hub-hall", "Place hub-hall", HALL)
    marker(3.0, -12.0, 90.0, "place:hub-library", "Place hub-library", HALL)
    marker(4.0, 11.0, -90.0, "place:hub-kitchen", "Place hub-kitchen", HALL)
    marker(-19.0, 0.0, 0.0, "place:hub-courtyard", "Place hub-courtyard", HILL)
    marker(CARRIAGE[0] + 2.6, CARRIAGE[1], 0.0, "place:hub-carriage", "Place hub-carriage", ground_height(CARRIAGE[0] + 2.6, CARRIAGE[1]))
    marker(2.0, 0.0, 0.0, "place:hub-cellar", "Place hub-cellar", CELLAR)
    marker(2.0, 0.0, 0.0, "place:hub-dungeon", "Place hub-dungeon", DUNGEON)
    marker(6.0, 0.0, 0.0, "place:hub-gallery", "Place hub-gallery", CHAMBERS)
    marker(2.0, 0.0, 180.0, "place:hub-study", "Place hub-study", STUDY)
    marker(14.0, -1.5, 0.0, "place:hub-tower", "Place hub-tower", LOOKOUT)

    # What the map had already: the player arrives in the hall, facing the fire, and the pickup lies on the table.
    for actor in actors.get_all_level_actors():
        if isinstance(actor, unreal.PlayerStart):
            actor.set_actor_location_and_rotation(unreal.Vector(-100.0, 0.0, (HALL + 0.95) * 100.0), unreal.Rotator(roll=0.0, pitch=0.0, yaw=0.0), False, False)
        elif actor.get_actor_label() == "BP_Pickup":
            actor.set_actor_location(unreal.Vector(650.0, 340.0, (HALL + 0.95) * 100.0), False, False)

    if not level_editor.save_current_level():
        raise RuntimeError(f"Could not save {MAP}")
    unreal.EditorAssetLibrary.save_directory(LOOKS)


build()
