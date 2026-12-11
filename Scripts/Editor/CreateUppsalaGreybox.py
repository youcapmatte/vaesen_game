"""Builds L_Uppsala, the grey-box of Uppsala in the 1880s, from what Scripts/Uppsala/BuildUppsalaData.py worked out:
the terrain as a landscape, the ground coloured by what it is (street, yard, field, park, water), the houses as meshes
that can be walked into where they have a doorway, doors, a name over every place that is something, a lamp in every
house that can be entered, Castle Gyllencreutz outside the town with the way to the guild's own castle in its gate,
and where players arrive.

The map is a World Partition map, four kilometres across: the middle of the map is the origin, X is north, Y is east.

Safe to re-run: everything it made before (tag "greybox-uppsala") is removed and built again, and the meshes, the
ground's texture and the materials in /Game/Vaesen/Maps/Uppsala are made anew. What is added to the map by hand
without that tag is left alone.

Run via Scripts/CreateUppsalaGreybox.bat (it runs BuildUppsalaData.py first), or in the editor: File > Execute
Python Script.
"""
import json
import math
import os

import unreal

MAP = "/Game/Vaesen/Maps/L_Uppsala"
ASSETS = "/Game/Vaesen/Maps/Uppsala"
TAG = "greybox-uppsala"
DATA = os.path.join(unreal.Paths.convert_relative_path_to_full(unreal.Paths.project_dir()), "Data", "Uppsala", "build")

actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
level_editor = unreal.get_editor_subsystem(unreal.LevelEditorSubsystem)
editing = unreal.MaterialEditingLibrary


def new_material(name):
    """A material by this name with nothing in it: the old one is emptied, so a re-run builds it afresh."""
    path = f"{ASSETS}/{name}"
    if unreal.EditorAssetLibrary.does_asset_exist(path):
        made = unreal.load_asset(path)
        editing.delete_all_material_expressions(made)
        return made
    return unreal.AssetToolsHelpers.get_asset_tools().create_asset(name, ASSETS, unreal.Material, unreal.MaterialFactoryNew())


def greybox_material():
    """Shows a mesh in the colours its corners carry. Seen from both sides, as the meshes are open underneath."""
    made = new_material("M_UppsalaGreybox")
    made.set_editor_property("two_sided", True)
    colour = editing.create_material_expression(made, unreal.MaterialExpressionVertexColor, -600, 0)
    # The corners carry colours as on screen; the material works in light.
    light = editing.create_material_expression(made, unreal.MaterialExpressionPower, -350, 0)
    light.set_editor_property("const_exponent", 2.2)
    editing.connect_material_expressions(colour, "", light, "Base")
    editing.connect_material_property(light, "", unreal.MaterialProperty.MP_BASE_COLOR)
    rough = editing.create_material_expression(made, unreal.MaterialExpressionConstant, -350, 200)
    rough.set_editor_property("r", 0.9)
    editing.connect_material_property(rough, "", unreal.MaterialProperty.MP_ROUGHNESS)
    editing.recompile_material(made)
    return made


class Graph:
    """A material being put together: nodes made and joined by name, and a wrong name stops the script."""

    def __init__(self, material, collection=None):
        self.material, self.made, self.collection = material, 0, collection

    def told(self, name):
        """What the map's ambience says of the hour or the weather: Night, Late, Smoke, Mist, Roost, Uncanny, Rain, Snow, Wind."""
        self.made += 1
        made = unreal.VaesenGreyboxLibrary.add_collection_parameter(self.material, self.collection, name, -2400 + 160 * (self.made % 14), 140 * (self.made // 14))
        if made is None:
            raise RuntimeError(f"The town's parameter collection has no {name}")
        return made

    def where(self):
        return self.node("WorldPosition")

    def part(self, source, channels):
        """Some of a vector's parts, as "rg" or "b"."""
        return self.one("ComponentMask", source, **{c: c in channels for c in "rgba"})

    def node(self, kind, **properties):
        self.made += 1
        made = editing.create_material_expression(self.material, getattr(unreal, "MaterialExpression" + kind), -2400 + 160 * (self.made % 14), 140 * (self.made // 14))
        for name, value in properties.items():
            made.set_editor_property(name, value)
        return made

    def join(self, source, target, pin="", output=""):
        if not editing.connect_material_expressions(source, output, target, pin):
            raise RuntimeError(f"Could not join {source.get_name()} to {target.get_name()} ({pin or 'its input'})")
        return target

    def two(self, kind, a, b):
        """a and b through a node with inputs A and B; either may be a plain number, or (node, output)."""
        made = self.node(kind)
        for pin, value in (("A", a), ("B", b)):
            if isinstance(value, (int, float)):
                made.set_editor_property("const_" + pin.lower(), float(value))
            elif isinstance(value, tuple):
                self.join(value[0], made, pin, value[1])
            else:
                self.join(value, made, pin)
        return made

    def times(self, a, b):
        return self.two("Multiply", a, b)

    def plus(self, a, b):
        return self.two("Add", a, b)

    def minus(self, a, b):
        return self.two("Subtract", a, b)

    def one(self, kind, value, **properties):
        made = self.node(kind, **properties)
        if isinstance(value, tuple):
            return self.join(value[0], made, "", value[1])
        return self.join(value, made)

    def vector(self, x, y, z):
        return self.node("Constant3Vector", constant=unreal.LinearColor(x, y, z, 1.0))

    def to(self, source, what, output=""):
        if not editing.connect_material_property(source, output, what):
            raise RuntimeError(f"Could not join {source.get_name()} to the material")


# How far the roofs go that the ambience finds round the camera before they start over (VaesenTownLife.cpp: RoofSide * RoofCell).
ROOFS_CM = 3200.0

TOLD = ["Night", "Late", "Smoke", "Mist", "Roost", "Uncanny", "Rain", "Snow", "Wind"]


def look_material(name, look, collection, noise):
    """The material for one of the town's looks (town.json, "looks"): each shows a mesh whose corners carry numbers in
    their colours (Scripts/Uppsala/town_life.py says which), and moves or lights it by the clock, the hour and the
    weather. No particles and nothing ticking: the graphics card does it all."""
    made = new_material("M_Uppsala" + name.capitalize())
    made.set_editor_property("two_sided", True)
    g = Graph(made, collection)
    corner, clock = g.node("VertexColor"), g.node("Time")
    red, green, blue, own = ((corner, channel) for channel in "RGBA")
    kind = look["type"]
    wind = math.radians(look.get("wind", 70.0))
    downwind = lambda: g.vector(math.cos(wind), math.sin(wind), 0.0)
    colour = lambda: g.one("Power", corner, const_exponent=2.2)      # the corners carry colours as on screen
    position, opacity, emissive = unreal.MaterialProperty.MP_WORLD_POSITION_OFFSET, unreal.MaterialProperty.MP_OPACITY, unreal.MaterialProperty.MP_EMISSIVE_COLOR
    base = unreal.MaterialProperty.MP_BASE_COLOR
    if kind in ("smoke", "mist", "rain", "snow"):
        made.set_editor_property("blend_mode", unreal.BlendMode.BLEND_TRANSLUCENT)

    if kind == "smoke":
        # Chimney smoke: flat ribbons turned to face whoever looks, swaying, thin at the edges, the chimney and the
        # top, with blots moving up them. Red: the side of the ribbon; green: its width; blue: how far up; alpha: the
        # plume's own number. Thicker at breakfast and at supper.
        side = g.plus(g.times(red, 2.0), -1.0)
        across = g.one("Normalize", g.two("CrossProduct", g.minus(g.node("CameraPositionWS"), g.where()), g.vector(0.0, 0.0, 1.0)))
        turned = g.times(g.minus(across, g.vector(0.0, 1.0, 0.0)), g.times(side, g.times(green, look["halfCm"])))
        sway = g.times(g.one("Sine", g.plus(g.times(clock, 0.07), own)), g.times(g.times(g.times(blue, blue), 140.0), g.plus(g.told("Wind"), 0.4)))
        g.to(g.plus(turned, g.times(downwind(), sway)), position)
        edge = g.one("OneMinus", g.one("Abs", side))
        ends = g.times(g.one("OneMinus", blue), g.one("Saturate", g.times(blue, 8.0)))
        u = g.plus(g.times(red, 0.5), own)
        v = g.plus(g.minus(g.times(blue, 1.5), g.times(clock, 0.07)), g.times(own, 3.0))
        blots = g.join(g.two("AppendVector", u, v), g.node("TextureSample", texture=noise), "UVs")
        thick = g.times(g.times(edge, ends), g.plus(g.times((blots, "R"), 1.1), 0.25))
        g.to(g.times(g.one("Saturate", thick), g.times(g.told("Smoke"), 0.6)), opacity)
        g.to(g.vector(0.42, 0.42, 0.44), base)       # lit, so it darkens with the evening

    elif kind == "flock":
        # Small flat things flying a circle round where they were put, each turned the way it goes: birds, bats,
        # moths, ducks, and lights that should not be there. Red and green: where on the thing a corner is (along
        # and across); blue: the thing's own number; alpha: the flock's.
        shown = g.told(look["gate"]) if look.get("gate") else None       # nothing at all unless it is night, say
        sized = lambda value: g.times(value, shown) if shown else value
        along = sized(g.times(g.plus(g.times(red, 2.0), -1.0), look["longCm"]))
        wing = g.plus(g.times(green, 2.0), -1.0)
        across = sized(g.times(wing, look["wideCm"]))
        turn = g.plus(g.times(clock, look["turns"]), own)       # Sine and Cosine here take turns, not angles
        sine, cosine = g.one("Sine", turn), g.one("Cosine", turn)
        flat = lambda x, y: g.two("AppendVector", g.two("AppendVector", x, y), g.node("Constant", r=0.0))
        out, ahead = flat(cosine, sine), flat(g.times(sine, -1.0), cosine)
        radius = look["radiusCm"]
        if look.get("roost"):       # at nightfall the flock draws in to its tower
            radius = g.times(g.plus(g.times(g.told("Roost"), -0.8), 1.0), look["radiusCm"])
        flying = g.plus(g.plus(g.times(out, g.plus(across, radius)), g.times(ahead, along)), g.times(flat(along, across), -1.0))
        lift = g.times(g.one("Sine", g.plus(g.times(clock, 0.09), blue)), look["bobCm"])
        if look["flapCm"] > 0.0:
            lift = g.plus(lift, sized(g.times(g.times(g.one("Abs", wing), g.one("Sine", g.plus(g.times(clock, look["flapHz"]), g.times(blue, 7.0)))), look["flapCm"])))
        g.to(g.plus(flying, g.times(g.vector(0.0, 0.0, 1.0), lift)), position)
        g.to(g.vector(*look["colour"]), base)
        if look.get("glow", 0.0) > 0.0:
            g.to(g.times(g.vector(*look["colour"]), look["glow"]), emissive)
        g.to(g.node("Constant", r=0.9), unreal.MaterialProperty.MP_ROUGHNESS)

    elif kind == "sway":
        # Tree crowns, flags, washing and signs: in their own colours, moved by the wind as much as their alpha says
        # (0 where they are fastened), in waves that travel over the town.
        wave = g.times(g.two("DotProduct", g.where(), g.vector(0.0007, 0.0007, 0.0)), 1.0)
        slow = g.one("Sine", g.plus(g.times(clock, 0.35), wave))
        quick = g.times(g.one("Sine", g.plus(g.times(clock, 1.3), g.times(wave, 3.0))), 0.3)
        push = g.times(g.times(g.plus(slow, quick), own), g.times(g.plus(g.told("Wind"), 0.4), 22.0))
        g.to(g.times(downwind(), push), position)
        g.to(colour(), base)
        g.to(g.node("Constant", r=0.9), unreal.MaterialProperty.MP_ROUGHNESS)

    elif kind == "bob":
        # Boats at their moorings, rocking out of step.
        g.to(g.times(g.vector(0.0, 0.0, 1.0), g.times(g.one("Sine", g.plus(g.times(clock, 0.3), own)), 5.0)), position)
        g.to(colour(), base)

    elif kind == "windows":
        # Dark glass by day; lit of an evening, and going dark one by one as the night goes on (alpha: how late).
        lit = g.times(g.one("Saturate", g.times(g.minus(own, g.told("Late")), 40.0)), g.told("Night"))
        g.to(g.vector(0.02, 0.025, 0.03), base)
        g.to(g.times(g.vector(1.0, 0.62, 0.25), g.times(lit, 5.0)), emissive)
        g.to(g.node("Constant", r=0.25), unreal.MaterialProperty.MP_ROUGHNESS)

    elif kind == "glow":
        # The street lamps' lanterns: glass by day, flame by night.
        g.to(g.vector(0.05, 0.05, 0.05), base)
        g.to(g.times(colour(), g.plus(g.times(g.told("Night"), 25.0), 0.05)), emissive)

    elif kind == "mist":
        drifting = g.plus(g.times(g.part(g.where(), "rg"), 0.00012), g.times(clock, 0.004))
        blots = g.join(drifting, g.node("TextureSample", texture=noise), "UVs")
        g.to(g.times((blots, "R"), g.times(g.told("Mist"), 0.55)), opacity)
        g.to(colour(), base)

    elif kind in ("rain", "snow"):
        # Sheets round the camera, with streaks (or flakes) running down them, as thick as it rains (or snows).
        rain = kind == "rain"
        u = g.two("DotProduct", g.where(), g.vector(0.012, 0.012, 0.0) if rain else g.vector(0.004, 0.004, 0.0))
        v = g.plus(g.times(g.part(g.where(), "b"), 0.0006 if rain else 0.004), g.times(clock, 1.6 if rain else 0.12))
        blots = g.join(g.two("AppendVector", u, v), g.node("TextureSample", texture=noise), "UVs")
        falling = g.one("Saturate", g.times(g.plus((blots, "R"), -0.58 if rain else -0.72), 5.0 if rain else 9.0))
        # Only under the open sky: the ambience (AVaesenTownAmbience::FindRoofs) keeps how high the topmost thing is, in
        # metres, over every square round the camera. Until it has (RoofsKnown) it falls everywhere.
        roofs = g.join(g.times(g.part(g.where(), "rg"), 1.0 / ROOFS_CM), g.node("TextureSampleParameter2D", parameter_name="Roofs", texture=noise), "UVs")
        under = g.one("Saturate", g.times(g.minus((roofs, "R"), g.times(g.part(g.where(), "b"), 0.01)), 8.0))
        falling = g.times(falling, g.one("OneMinus", g.times(under, g.node("ScalarParameter", parameter_name="RoofsKnown", default_value=0.0))))
        g.to(g.times(falling, g.times(g.told("Rain" if rain else "Snow"), 0.5 if rain else 0.9)), opacity)
        g.to(g.vector(0.7, 0.75, 0.8) if rain else g.vector(0.95, 0.95, 0.95), base)

    else:
        raise RuntimeError(f"No look of the kind {kind}")
    editing.recompile_material(made)
    return made


def sound_named(name, town):
    """The sound of this name: a recording put in /Game/Vaesen/Audio/Uppsala if there is one, else the stand-in that
    Scripts/Uppsala/MakeSounds.py made, else none (and whatever was to play it is silent)."""
    own = f"/Game/Vaesen/Audio/Uppsala/{name}"
    if unreal.EditorAssetLibrary.does_asset_exist(own):
        return unreal.load_asset(own)
    file = os.path.join(DATA, "sounds", name + ".wav")
    if not os.path.exists(file):
        unreal.log_warning(f"GREYBOX no sound for {name}: put one at {own} (Docs/Uppsala-Assets.md)")
        return None
    task = unreal.AssetImportTask()
    task.set_editor_property("filename", file)
    task.set_editor_property("destination_path", f"{ASSETS}/Sounds")
    task.set_editor_property("destination_name", name)
    task.set_editor_property("automated", True)
    task.set_editor_property("replace_existing", True)
    task.set_editor_property("save", True)
    unreal.AssetToolsHelpers.get_asset_tools().import_asset_tasks([task])
    made = unreal.load_asset(f"{ASSETS}/Sounds/{name}")
    if made is not None and name in LOOPS:
        made.set_editor_property("looping", True)
        unreal.EditorAssetLibrary.save_loaded_asset(made)
    return made


# The sounds that go round and round.
LOOPS = {"rain", "wind", "river", "fire", "tavern", "organ", "fiddle"}


def ground_material(texture, size_cm):
    """The landscape's look: one picture of the whole map laid over it by where a point is in the world."""
    made = new_material("M_UppsalaGround")
    where = editing.create_material_expression(made, unreal.MaterialExpressionWorldPosition, -1100, 0)
    flat = editing.create_material_expression(made, unreal.MaterialExpressionComponentMask, -900, 0)
    for channel, on in (("r", True), ("g", True), ("b", False), ("a", False)):
        flat.set_editor_property(channel, on)
    scaled = editing.create_material_expression(made, unreal.MaterialExpressionMultiply, -700, 0)
    scaled.set_editor_property("const_b", 1.0 / size_cm)
    moved = editing.create_material_expression(made, unreal.MaterialExpressionAdd, -520, 0)
    moved.set_editor_property("const_b", 0.5)
    sample = editing.create_material_expression(made, unreal.MaterialExpressionTextureSample, -340, 0)
    sample.set_editor_property("texture", texture)
    editing.connect_material_expressions(where, "", flat, "")
    editing.connect_material_expressions(flat, "", scaled, "A")
    editing.connect_material_expressions(scaled, "", moved, "A")
    editing.connect_material_expressions(moved, "", sample, "UVs")
    editing.connect_material_property(sample, "RGB", unreal.MaterialProperty.MP_BASE_COLOR)
    rough = editing.create_material_expression(made, unreal.MaterialExpressionConstant, -340, 250)
    rough.set_editor_property("r", 0.95)
    editing.connect_material_property(rough, "", unreal.MaterialProperty.MP_ROUGHNESS)
    editing.recompile_material(made)
    return made


def spawn(kind, location, yaw=0.0, pitch=0.0, folder="", label=""):
    actor = actors.spawn_actor_from_class(kind, unreal.Vector(location[0], location[1], location[2]), unreal.Rotator(roll=0.0, pitch=pitch, yaw=yaw))
    if actor is None:
        raise RuntimeError(f"Could not make a {kind} ({label})")
    actor.tags = [TAG]
    actor.set_folder_path(f"Uppsala/{folder}" if folder else "Uppsala")
    if label:
        actor.set_actor_label(label)
    return actor


def build_light():
    sun = spawn(unreal.DirectionalLight, (0, 0, 20000), yaw=215.0, pitch=-32.0, folder="Light", label="Sun")
    sun.light_component.set_mobility(unreal.ComponentMobility.MOVABLE)      # AVaesenWorldTime turns it with the hour
    sun.light_component.set_intensity(7.0)
    sky = spawn(unreal.SkyLight, (0, 0, 21000), folder="Light", label="Sky light")
    sky.light_component.set_mobility(unreal.ComponentMobility.MOVABLE)
    sky.light_component.set_editor_property("real_time_capture", True)
    spawn(unreal.SkyAtmosphere, (0, 0, 0), folder="Light", label="Sky")
    fog = spawn(unreal.ExponentialHeightFog, (0, 0, 1000), folder="Light", label="Fog")
    fog.component.set_editor_property("fog_density", 0.004)
    spawn(unreal.VolumetricCloud, (0, 0, 0), folder="Light", label="Clouds")
    # A fixed exposure, as in the other maps: or the camera would make night look like day.
    exposure = spawn(unreal.PostProcessVolume, (0, 0, 0), folder="Light", label="Exposure")
    exposure.set_editor_property("unbound", True)
    settings = exposure.get_editor_property("settings")
    settings.set_editor_property("override_auto_exposure_method", True)
    settings.set_editor_property("auto_exposure_method", unreal.AutoExposureMethod.AEM_MANUAL)
    settings.set_editor_property("override_auto_exposure_apply_physical_camera_exposure", True)
    settings.set_editor_property("auto_exposure_apply_physical_camera_exposure", False)
    settings.set_editor_property("override_auto_exposure_bias", True)
    settings.set_editor_property("auto_exposure_bias", float(os.environ.get("GREYBOX_EXPOSURE", "0.0")))
    exposure.set_editor_property("settings", settings)


def build():
    town_file = os.path.join(DATA, "town.json")
    if not os.path.exists(town_file):
        raise RuntimeError(f"{town_file} is missing: run Scripts/Uppsala/BuildUppsalaData.py first")
    with open(town_file, encoding="utf-8") as file:
        town = json.load(file)

    if unreal.EditorAssetLibrary.does_asset_exist(MAP):
        if not level_editor.load_level(MAP):
            raise RuntimeError(f"Could not load {MAP}")
        for actor in actors.get_all_level_actors():
            if TAG in [str(tag) for tag in actor.tags]:
                actors.destroy_actor(actor)
    elif not level_editor.new_level(MAP, True):
        raise RuntimeError(f"Could not create {MAP}")

    library = unreal.VaesenGreyboxLibrary
    greybox = greybox_material()
    # What the ambience tells the materials the hour and the weather through, and the materials themselves.
    collection = library.create_parameter_collection(f"{ASSETS}/MPC_UppsalaTown", TOLD)
    noise = library.create_texture_from_file(os.path.join(DATA, town["noise"]["file"]), f"{ASSETS}/T_UppsalaSmokeNoise", town["noise"]["size"], True)
    if collection is None or noise is None:
        raise RuntimeError("Could not make the town's parameter collection or its noise texture (see the log)")
    unreal.EditorAssetLibrary.save_loaded_asset(collection)
    looks = {None: greybox}
    for name, look in town["looks"].items():
        looks[name] = look_material(name, look, collection, noise)
    sounds = {}
    def sound(name):
        if name not in sounds:
            sounds[name] = sound_named(name, town)
        return sounds[name]

    # ------------------------------------------------------------------ The ground
    size_cm = town["sizeCm"]
    picture = library.create_texture_from_file(os.path.join(DATA, town["ground"]["file"]), f"{ASSETS}/T_UppsalaGround", town["ground"]["size"])
    if picture is None:
        raise RuntimeError("Could not make the ground's texture (see the log)")
    height = town["height"]
    corner, spacing = -size_cm / 2.0, height["spacingCm"]
    # 100 up and down makes a step of the height 1/128 m.
    ground = unreal.VaesenLandscapeLibrary.create_landscape_from_heights(
        os.path.join(DATA, height["file"]), (height["size"] - 1) // 63, unreal.Vector(corner, corner, 0.0), unreal.Vector(spacing, spacing, 100.0),
        ground_material(picture, size_cm))
    if ground is None:
        raise RuntimeError("Could not make the landscape (see the log)")
    ground.tags = [TAG]
    ground.set_folder_path("Uppsala/Ground")
    ground.set_actor_label("Ground")

    # ------------------------------------------------------------------ Houses, bridges, water, the castle
    meshes = {}
    for entry in town["meshes"]:
        mesh = library.create_static_mesh_from_file(os.path.join(DATA, entry["file"]), f"{ASSETS}/Meshes/SM_Uppsala_{entry['name']}", looks[entry.get("look")], entry["collide"])
        if mesh is None:
            raise RuntimeError(f"Could not make the mesh {entry['name']} (see the log)")
        meshes[entry["name"]] = mesh
        if not entry["place"]:
            continue
        actor = spawn(unreal.StaticMeshActor, entry["location"], folder="Town", label=f"Uppsala {entry['name']}")
        component = actor.static_mesh_component
        component.set_static_mesh(mesh)
        if not entry["collide"]:
            component.set_collision_enabled(unreal.CollisionEnabled.NO_COLLISION)
        if entry.get("hidden"):
            actor.set_actor_hidden_in_game(True)
        if entry.get("look"):
            # Moved by its material beyond where the mesh itself lies. Tree crowns throw shadows; nothing else here does.
            component.set_editor_property("bounds_scale", 1.5)
            actor.set_folder_path("Uppsala/Life")
            if not entry["name"].startswith("crowns_"):
                component.set_cast_shadow(False)
            if entry["name"].split("_")[0] not in ("crowns", "windows", "cloth"):
                # One mesh for the whole town (smoke, birds, mist...): always there.
                actor.set_editor_property("is_spatially_loaded", False)

    # ------------------------------------------------------------------ Doors
    door_class = unreal.load_class(None, "/Script/VaesenGame.VaesenDoor")
    for index, entry in enumerate(town["doors"]):
        door = spawn(door_class, entry["location"], yaw=entry["yaw"], folder="Doors", label=f"Door {index + 1} {entry['name']}".strip())
        door.get_door_mesh().set_static_mesh(meshes[town["doorMesh"]])
        door.set_editor_property("open_angle", 100.0 * entry["swing"])
        door.set_editor_property("locked", entry["locked"])
        if entry["name"]:
            door.set_editor_property("door_name", entry["name"])

    # ------------------------------------------------------------------ Names over places
    label_class = unreal.load_class(None, "/Script/VaesenGame.VaesenPlaceLabel")
    for entry in town["labels"]:
        label = spawn(label_class, entry["location"], folder="Labels", label=f"Label {entry['title']}")
        label.set_editor_property("title", entry["title"])
        label.set_editor_property("subtitle", entry["subtitle"])
        label.set_editor_property("range", float(entry["range"]))

    # ------------------------------------------------------------------ A lamp in every house that can be entered
    flame_class = unreal.load_class(None, "/Script/VaesenGame.VaesenFlameLight")
    for entry in town["lights"]:
        lamp = spawn(flame_class, entry["location"], folder="Lamps", label="Lamp")
        lamp.set_editor_property("intensity", 250.0)
        lamp.set_editor_property("radius", float(entry["radius"]))
    # A forge in every smithy, and a lantern over the door of every inn.
    for entry in town["flames"]:
        flame = spawn(flame_class, entry["location"], folder="Lamps", label="Forge" if entry["forge"] else "Lantern")
        flame.set_editor_property("intensity", 1100.0 if entry["forge"] else 350.0)
        flame.set_editor_property("radius", 800.0 if entry["forge"] else 550.0)
        flame.set_editor_property("forge", entry["forge"])

    # ------------------------------------------------------------------ The hour, the weather and what is heard
    ambience = spawn(unreal.load_class(None, "/Script/VaesenGame.VaesenTownAmbience"), (0, 0, 0), folder="Life", label="Ambience")
    ambience.set_editor_property("collection", collection)
    ambience.set_editor_property("lamp_places", [unreal.Vector(*at) for at in town["lamps"]])
    ambience.set_editor_property("rain_mesh", meshes.get("rain"))
    ambience.set_editor_property("snow_mesh", meshes.get("snow"))
    ambience.set_editor_property("rain_sound", sound("rain"))
    ambience.set_editor_property("wind_sound", sound("wind"))

    spot_class = unreal.load_class(None, "/Script/VaesenGame.VaesenSoundSpot")
    modes = {"loop": unreal.VaesenSoundMode.LOOP, "strike": unreal.VaesenSoundMode.STRIKE, "ring": unreal.VaesenSoundMode.RING, "now_and_then": unreal.VaesenSoundMode.NOW_AND_THEN}
    for entry in town["sounds"]:
        spot = spawn(spot_class, entry["location"], folder="Sounds", label=f"Sound {entry['sound']}")
        spot.set_editor_property("sound", sound(entry["sound"]))
        spot.set_editor_property("mode", modes[entry["mode"]])
        spot.set_editor_property("hours", entry["hours"])
        spot.set_editor_property("from_hour", float(entry["between"][0]))
        spot.set_editor_property("to_hour", float(entry["between"][1]))
        spot.set_editor_property("radius", float(entry["radiusCm"]))
        spot.set_editor_property("volume", float(entry["volume"]))
        spot.set_editor_property("uncanny_only", entry["uncanny"])

    # ------------------------------------------------------------------ The train, the steamboat and the mill wheel
    mover_class = unreal.load_class(None, "/Script/VaesenGame.VaesenPathMover")
    kinds = {"train": unreal.VaesenMoverKind.TRAIN, "steamboat": unreal.VaesenMoverKind.STEAMBOAT}
    for entry in town["movers"]:
        mover = spawn(mover_class, entry["path"][0], folder="Life", label=entry["kind"].capitalize())
        mover.set_editor_property("kind", kinds[entry["kind"]])
        mover.set_editor_property("path", [unreal.Vector(*at) for at in entry["path"]])
        mover.set_editor_property("stop_at", float(entry["stopAtCm"]))
        mover.set_editor_property("speed", float(entry["speedCms"]))
        mover.set_editor_property("stop_seconds", float(entry["stopSeconds"]))
        mover.set_editor_property("period", float(entry["periodSeconds"]))
        mover.set_editor_property("returns", entry["returns"])
        mover.set_editor_property("sound", sound(entry["sound"]))
        mover.set_editor_property("is_spatially_loaded", False)
    for entry in town["spinners"]:
        spinner = spawn(unreal.load_class(None, "/Script/VaesenGame.VaesenSpinner"), entry["location"], yaw=entry["yaw"], folder="Life", label=f"Spinner {entry['mesh']}")
        spinner.static_mesh_component.set_static_mesh(meshes[entry["mesh"]])
        spinner.set_editor_property("rate", float(entry["rate"]))

    # ------------------------------------------------------------------ Travel and arrival
    travel_class = unreal.load_class(None, "/Script/VaesenGame.VaesenTravelPoint")
    for entry in town["travel"]:
        travel = spawn(travel_class, entry["location"], folder="Travel", label=f"Travel to {entry['displayName']}")
        travel.set_editor_property("world_id", entry["worldId"])
        travel.set_editor_property("display_name", entry["displayName"])
        travel.set_editor_property("radius", float(entry["radius"]))
        travel.set_editor_property("board_seconds", float(entry["seconds"]))
        if entry.get("enterBoxCm"):     # a place next door, walked into: see AVaesenTravelPoint::bQuick
            travel.set_editor_property("enter_box", unreal.Vector2D(*entry["enterBoxCm"]))
            travel.set_editor_property("quick", True)
            travel.set_editor_property("keep_place", True)
            travel.set_editor_property("place_offset", unreal.Vector(*entry["placeOffsetCm"]))
            travel.set_editor_property("preload_map", unreal.SoftObjectPath(entry["map"] + "." + entry["map"].rsplit("/", 1)[1]))
            travel.set_editor_property("is_spatially_loaded", False)
    animal_class = unreal.load_class(None, "/Script/VaesenGame.VaesenAnimal")
    kinds = {name: getattr(unreal.VaesenAnimalKind, name.upper()) for name in ("cat", "dog", "hen", "pigeon", "rat", "horse", "cow", "sheep")}
    for index, entry in enumerate(town["animals"]):
        animal = spawn(animal_class, entry["location"], yaw=entry["yaw"], folder="Animals", label=f"{entry['kind'].capitalize()} {index + 1}")
        animal.set_editor_property("kind", kinds[entry["kind"]])
        animal.set_editor_property("seed", entry["seed"])
        animal.set_editor_property("tethered", entry.get("tethered", False))
    stand_class = unreal.load_class(None, "/Script/VaesenGame.VaesenCarriageStand")
    for entry in town["carriageStands"]:
        spawn(stand_class, entry["location"], yaw=entry["yaw"], folder="Carriages", label=f"Carriage stand {entry['name']}")
    for index, entry in enumerate(town["playerStarts"]):
        start = spawn(unreal.PlayerStart, entry["location"], yaw=entry["yaw"], folder="Arrival", label=f"Arrival {index + 1}")
        if entry.get("tag"):
            start.set_editor_property("player_start_tag", entry["tag"])

    build_light()

    if not level_editor.save_current_level():
        raise RuntimeError(f"Could not save {MAP}")
    unreal.EditorAssetLibrary.save_directory(ASSETS)
    # A World Partition map keeps each actor in a file of its own: those are saved here.
    unreal.EditorLoadingAndSavingUtils.save_dirty_packages(True, True)
    unreal.log(f"GREYBOX built {MAP}: {len(actors.get_all_level_actors())} actors, {len(town['meshes'])} meshes, "
               f"{len(town['doors'])} doors, {len(town['labels'])} labels")


def remake_weather():
    """Only the materials of the rain and the snow, in place: the maps and everything else stay as they are."""
    collection, noise = (unreal.load_asset(f"{ASSETS}/{name}") for name in ("MPC_UppsalaTown", "T_UppsalaSmokeNoise"))
    if collection is None or noise is None:
        raise RuntimeError("The town's assets are not made yet: run Scripts/CreateUppsalaGreybox.bat")
    for name in ("rain", "snow"):
        if not unreal.EditorAssetLibrary.save_loaded_asset(look_material(name, {"type": name}, collection, noise)):
            raise RuntimeError(f"Could not save the material of the {name}")
    unreal.log("GREYBOX remade the rain and the snow")


if os.environ.get("UPPSALA_ONLY") == "weather":
    remake_weather()
else:
    build()
