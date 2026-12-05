"""Builds a grey-box Castle Gyllencreutz into L_Gyllencreutz, the Society's house and the hub: a kråkslott, a rambling
old pile of mismatched wings, leaning towers and too many chimneys.

What is in the map already (the floor, the lights, the player start, anything placed by hand) is left as it is. The
player start at the middle of the map ends up in the great hall, facing the fire. From the hall there is a library
wing to the west and a kitchen wing to the east; the door to the south leads across a walled courtyard to the gate,
where a carriage waits. Standing by the carriage travels to Gruvbo (AVaesenTravelPoint).

Markers, tagged as in the Gruvbo map: "place:hub-blom" (where the editor who brings a case stands), "place:hub-hall",
"place:hub-library", "place:hub-kitchen", "place:hub-courtyard", "place:hub-carriage".

Safe to re-run: everything it made before (tag "greybox-castle") is removed and built again.

Run via Scripts/CreateGyllencreutzGreybox.bat (editor commandlet), or in the editor: File > Execute Python Script.
All measures are metres; X is north, Y is east; the floor of the map is at height 0.
"""
import math
import random

import unreal

MAP = "/Game/Vaesen/Maps/L_Gyllencreutz"
LOOKS = "/Game/Vaesen/Maps/Gruvbo/Materials"  # The grey-box colours are shared with the Gruvbo map.
TAG = "greybox-castle"

actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
level_editor = unreal.get_editor_subsystem(unreal.LevelEditorSubsystem)
CUBE = unreal.load_asset("/Engine/BasicShapes/Cube")
CONE = unreal.load_asset("/Engine/BasicShapes/Cone")
CYLINDER = unreal.load_asset("/Engine/BasicShapes/Cylinder")


def material(name, colour, roughness=0.9):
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
    editing.recompile_material(made)
    unreal.EditorAssetLibrary.save_asset(path)
    return made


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


def marker(x, y, yaw, tag, label):
    actor = spawn(unreal.TargetPoint, x, y, 1.1, yaw, folder="Places", label=label)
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


def wall(x0, y0, x1, y1, height, look, folder, openings=(), thick=0.4, base=0.0):
    """A straight wall along X or along Y, with openings as (how far along from the start, width, height)."""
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
    for where, width, tall in sorted(openings):
        piece(at, where - width / 2, 0.0, height, f"{folder} wall")
        piece(where - width / 2, where + width / 2, tall, height, f"{folder} lintel")
        at = where + width / 2
    piece(at, length, 0.0, height, f"{folder} wall")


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


def tower(x, y, width, height, cap, looks, folder, round_=True, lean=(0.0, 0.0)):
    shape = CYLINDER if round_ else CUBE
    block(shape, x, y, height / 2, (width, width, height), looks["stone"], pitch=lean[0], roll=lean[1], folder=folder, label=f"{folder} tower")
    # The cap sits where the leaning top ends up.
    dx = math.sin(math.radians(lean[0])) * height
    block(CONE, x + dx, y, height + cap / 2 - 0.2, (width * 1.35, width * 1.35, cap), looks["roof"], pitch=lean[0], roll=lean[1], folder=folder, label=f"{folder} cap", collide=False)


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
    }

    # The grounds, reaching well past the old floor, and the floors of the rooms.
    block(CUBE, 0, 0, -0.52, (260, 260, 1.0), looks["ground"], folder="Grounds", label="Grounds")
    block(CUBE, 2, 0, 0.02, (20.8, 14.8, 0.06), looks["floor"], folder="Hall", label="Hall floor")
    block(CUBE, 2.5, -12.2, 0.02, (9.8, 10.4, 0.06), looks["floor"], folder="Library", label="Library floor")
    block(CUBE, 4, 11.2, 0.02, (8.8, 8.4, 0.06), looks["floor"], folder="Kitchen", label="Kitchen floor")
    block(CUBE, -24, 0, 0.02, (32, 3.0, 0.06), looks["path"], folder="Courtyard", label="Courtyard path", collide=False)
    block(CUBE, -44, 0, 0.02, (8, 3.0, 0.06), looks["path"], folder="Courtyard", label="Gate path", collide=False)

    # The great hall: twenty metres by fourteen, seven to the eaves, under a roof far too steep for it.
    wall(-8, -7, -8, 7, 7.0, looks["stone"], "Hall", openings=[(7.0, 2.2, 3.0)])  # South: the front door.
    wall(12, -7, 12, 7, 7.0, looks["stone"], "Hall")
    wall(-8, -7, 12, -7, 7.0, looks["stone"], "Hall", openings=[(10.0, 1.5, 2.4)])  # West: to the library.
    wall(-8, 7, 12, 7, 7.0, looks["stone"], "Hall", openings=[(12.0, 1.5, 2.4)])  # East: to the kitchen.
    rise = roof(2, 0, 7.0, 7.3, 20.4, 56.0, 90.0, looks["roof"], looks["stone"], "Hall")
    block(CUBE, 11.3, 0, 1.6, (1.0, 3.6, 3.2), looks["stone"], folder="Hall", label="Fireplace")
    block(CUBE, 11.45, 0, 0.9, (0.8, 2.2, 1.6), looks["roof"], folder="Hall", label="Hearth", collide=False)
    block(CUBE, 7.6, 0, 0.4, (1.3, 5.0, 0.8), looks["wood"], folder="Hall", label="Long table")
    for side in (-1, 1):
        block(CUBE, 7.6 + side * 1.1, 0, 0.25, (0.4, 4.6, 0.5), looks["wood"], folder="Hall", label="Bench")
    lamp(0, 0, 5.0)
    lamp(8, 0, 4.5, 3500.0)
    lamp(-5, 0, 4.0, 1800.0)
    sign("The courtyard, and the carriage for Gruvbo", -7.7, 0, 3.6, 0, size=34.0)
    sign("The library", 2, -6.7, 2.9, 90, size=30.0)
    sign("The kitchen", 4, 6.7, 2.9, -90, size=30.0)

    # The library wing, lower and older, and the kitchen wing, lower still. Neither sits square to the roof above it.
    wall(-2.4, -17.4, 7.4, -17.4, 4.5, looks["plaster"], "Library")
    wall(-2.4, -17.4, -2.4, -7, 4.5, looks["plaster"], "Library")
    wall(7.4, -17.4, 7.4, -7, 4.5, looks["plaster"], "Library")
    roof(2.5, -12.2, 4.5, 5.3, 10.4, 48.0, 0.0, looks["roof"], looks["plaster"], "Library")
    for index in range(3):
        block(CUBE, -1.8, -15.5 + index * 3.0, 1.3, (0.6, 2.4, 2.6), looks["wood"], folder="Library", label="Bookcase")
    block(CUBE, 4.5, -13, 0.4, (1.2, 2.2, 0.8), looks["wood"], folder="Library", label="Reading table")
    lamp(2.5, -12, 3.2, 2200.0, 1200.0)

    wall(-0.4, 15.4, 8.4, 15.4, 3.8, looks["plaster"], "Kitchen")
    wall(-0.4, 7, -0.4, 15.4, 3.8, looks["plaster"], "Kitchen")
    wall(8.4, 7, 8.4, 15.4, 3.8, looks["plaster"], "Kitchen")
    roof(4, 11.2, 3.8, 4.6, 8.4, 40.0, 0.0, looks["roof"], looks["plaster"], "Kitchen")
    block(CUBE, 7.6, 11.2, 0.9, (1.0, 2.6, 1.8), looks["stone"], folder="Kitchen", label="Stove")
    block(CUBE, 3, 12.5, 0.4, (1.0, 2.0, 0.8), looks["wood"], folder="Kitchen", label="Kitchen table")
    lamp(4, 11, 2.8, 2000.0, 1100.0)

    # Towers, no two alike and none of them straight.
    tower(15.5, -9.5, 6.0, 23.0, 9.0, looks, "Towers", round_=False, lean=(2.0, -1.5))
    tower(14.0, 9.5, 7.0, 16.0, 7.5, looks, "Towers", lean=(-1.5, 2.0))
    tower(-8.5, -8.5, 3.2, 14.0, 6.0, looks, "Towers", lean=(4.0, 3.0))
    tower(-8.5, 9.0, 5.0, 11.0, 5.5, looks, "Towers", lean=(0.0, -2.5))
    tower(9.5, -19.0, 4.0, 12.5, 5.0, looks, "Towers", lean=(-3.0, 0.0))
    # A turret riding the hall roof, an oriel hung on the north wall, and chimneys wherever a fire was ever wanted.
    block(CYLINDER, 3.0, 0.0, 7.0 + rise + 1.5, (2.2, 2.2, 5.0), looks["stone"], pitch=3.0, folder="Towers", label="Roof turret", collide=False)
    block(CONE, 3.2, 0.0, 7.0 + rise + 5.6, (3.2, 3.2, 4.0), looks["roof"], pitch=3.0, folder="Towers", label="Roof turret cap", collide=False)
    block(CUBE, 13.2, -2.5, 5.0, (2.6, 3.2, 3.4), looks["plaster"], folder="Towers", label="Oriel")
    block(CONE, 13.2, -2.5, 7.9, (3.6, 4.2, 2.6), looks["roof"], folder="Towers", label="Oriel cap", collide=False)
    for x, y, top, lean, turn in ((9.5, 3.4, 15.5, 3.0, 8.0), (-3.5, -2.8, 15.0, -4.0, -6.0), (4.0, 13.8, 8.5, 5.0, 12.0), (1.0, -15.5, 9.5, -3.0, 4.0), (-0.5, 3.6, 14.2, 2.0, 20.0)):
        block(CUBE, x, y, top - 3.2, (1.1, 1.1, 6.4), looks["stone"], yaw=turn, pitch=lean, folder="Chimneys", label="Chimney", collide=False)
        block(CUBE, x, y, top + 0.1, (1.5, 1.5, 0.3), looks["roof"], yaw=turn, pitch=lean, folder="Chimneys", label="Chimney cap", collide=False)
    # Dormers on the hall roof, at odds with each other.
    for x, side, turn in ((-3.0, -1, 0.0), (5.5, -1, 6.0), (0.5, 1, -5.0), (8.0, 1, 4.0)):
        block(CUBE, x, side * 3.6, 7.0 + rise * 0.48, (1.8, 2.4, 2.2), looks["plaster"], yaw=turn, folder="Towers", label="Dormer", collide=False)
        block(CONE, x, side * 3.6, 7.0 + rise * 0.48 + 1.9, (2.8, 3.2, 1.8), looks["roof"], yaw=turn, folder="Towers", label="Dormer cap", collide=False)

    # A porch over the front door.
    for side in (-1, 1):
        block(CUBE, -10.6, side * 1.7, 1.6, (0.3, 0.3, 3.2), looks["wood"], folder="Hall", label="Porch post")
    block(CUBE, -9.6, 0, 3.5, (3.2, 4.4, 0.2), looks["roof"], pitch=-14.0, folder="Hall", label="Porch roof", collide=False)

    # The courtyard wall and the gate.
    wall(-40, -20, -8, -20, 2.8, looks["stone"], "Courtyard", thick=0.7)
    wall(-40, 20, -8, 20, 2.8, looks["stone"], "Courtyard", thick=0.7)
    wall(-40, -20, -40, 20, 2.8, looks["stone"], "Courtyard", openings=[(20.0, 5.0, 2.8)], thick=0.7)
    wall(-8, -20, -8, -10.2, 2.8, looks["stone"], "Courtyard", thick=0.7)
    wall(-8, 11.6, -8, 20, 2.8, looks["stone"], "Courtyard", thick=0.7)
    for side in (-1, 1):
        block(CUBE, -40, side * 3.1, 2.2, (1.3, 1.3, 4.4), looks["stone"], pitch=side * 2.0, folder="Courtyard", label="Gate pillar")
        block(CONE, -40, side * 3.1, 5.0, (1.9, 1.9, 1.6), looks["roof"], folder="Courtyard", label="Gate pillar cap", collide=False)
    block(CUBE, -26, 11, 0.5, (2.4, 2.4, 1.0), looks["stone"], folder="Courtyard", label="Well")

    # The carriage outside the gate, and where to stand to leave.
    block(CUBE, -47.5, 4.2, 1.45, (3.4, 1.8, 1.7), looks["wood"], folder="Carriage", label="Carriage body")
    block(CUBE, -47.5, 4.2, 2.4, (3.8, 2.1, 0.15), looks["roof"], folder="Carriage", label="Carriage roof", collide=False)
    for dx in (-1.2, 1.2):
        for dy in (-1.0, 1.0):
            block(CYLINDER, -47.5 + dx, 4.2 + dy, 0.6, (1.2, 1.2, 0.15), looks["dead"], roll=90.0, folder="Carriage", label="Wheel", collide=False)
    block(CUBE, -51.2, 4.2, 1.1, (2.2, 0.7, 1.4), looks["dead"], folder="Carriage", label="Horse")
    block(CUBE, -52.4, 4.2, 2.0, (0.7, 0.5, 0.9), looks["dead"], pitch=-25.0, folder="Carriage", label="Horse head", collide=False)
    # Read from the castle side and from the road: a sign's text shows mirrored from behind.
    sign("To Gruvbo: stand here, by the carriage", -47.5, 1.4, 3.3, 0, size=42.0)
    sign("To Gruvbo: stand here, by the carriage", -47.6, 1.4, 3.3, 180, size=42.0)
    travel = spawn(unreal.load_class(None, "/Script/VaesenGame.VaesenTravelPoint"), -47.5, 1.4, 1.0, folder="Carriage", label="Travel to Gruvbo")
    travel.set_editor_property("world_id", "gruvbo")
    travel.set_editor_property("display_name", "Gruvbo")
    travel.set_editor_property("radius", 260.0)
    block(CYLINDER, -47.5, 1.4, 0.04, (5.0, 5.0, 0.04), looks["path"], folder="Carriage", label="Where to stand", collide=False)

    # Dead trees about the place.
    dice = random.Random(1872)
    planted = 0
    while planted < 26:
        x, y = dice.uniform(-75, 45), dice.uniform(-60, 60)
        if (-44 < x < 20 and -24 < y < 24) or (-56 < x < -40 and -4 < y < 10):
            continue
        tall = dice.uniform(6.0, 11.0)
        lean = dice.uniform(-9.0, 9.0)
        block(CYLINDER, x, y, tall / 2, (0.5, 0.5, tall), looks["dead"], pitch=lean, roll=dice.uniform(-6.0, 6.0), folder="Trees", label="Dead tree")
        for _ in range(3):
            up = dice.uniform(0.45, 0.9) * tall
            block(CYLINDER, x + dice.uniform(-0.8, 0.8), y + dice.uniform(-0.8, 0.8), up, (0.18, 0.18, dice.uniform(2.0, 3.6)), looks["dead"],
                  yaw=dice.uniform(0, 360), pitch=dice.uniform(40.0, 70.0), folder="Trees", label="Branch", collide=False)
        planted += 1

    # Where people stand. The editor who brings a case waits to the left of the fire, turned to whoever comes in.
    marker(6.5, -3.4, 150.0, "place:hub-blom", "Place hub-blom")
    marker(2.0, 0.0, 0.0, "place:hub-hall", "Place hub-hall")
    marker(3.0, -12.0, 90.0, "place:hub-library", "Place hub-library")
    marker(4.0, 11.0, -90.0, "place:hub-kitchen", "Place hub-kitchen")
    marker(-24.0, 0.0, 0.0, "place:hub-courtyard", "Place hub-courtyard")
    marker(-47.5, 1.4, 0.0, "place:hub-carriage", "Place hub-carriage")

    if not level_editor.save_current_level():
        raise RuntimeError(f"Could not save {MAP}")
    unreal.EditorAssetLibrary.save_directory(LOOKS)


build()
