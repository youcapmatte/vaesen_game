"""Builds L_Uppsala, the grey-box of Uppsala in the 1880s, from what Scripts/Uppsala/BuildUppsalaData.py worked out:
the terrain as a landscape, the ground coloured by what it is (street, yard, field, park, water), the houses as meshes
that can be walked into where they have a doorway, doors, a name over every place that is something, a lamp in every
house that can be entered, and Castle Gyllencreutz, where players arrive.

The castle is a level of its own (L_Gyllencreutz, CreateGyllencreutzGreybox.py), put into this one: build that first. Each
guild has its own copy of the whole, town and castle.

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


def painted_ground_material(picture, size_cm):
    """The landscape's look without any surfaces: the picture of the whole map laid over it by where a point is in the world."""
    made = new_material("M_UppsalaGround")
    g = Graph(made)
    at = g.plus(g.times(g.part(g.where(), "rg"), 1.0 / size_cm), 0.5)
    g.to(g.join(at, g.node("TextureSample", texture=picture), "UVs"), unreal.MaterialProperty.MP_BASE_COLOR, "RGB")
    g.to(g.node("Constant", r=0.95), unreal.MaterialProperty.MP_ROUGHNESS)
    editing.recompile_material(made)
    return made


# How the colours of the map's picture and of a surface go together, for each surface: how much of its colour is the
# picture's (the rest is its own), and how light the picture's colour is made, as it was painted to be told apart from the air.
TINTED = {"fieldstone": (0.55, 0.9), "setts": (0.55, 0.75), "earth": (0.85, 0.75), "grass": (0.9, 0.65)}

GROUND_CODE = """
// Earth and grass are each laid twice, the second time turned and larger, in patches: so nothing in them comes back in rows.
float other = smoothstep(0.42, 0.58, Patches);
C2 = lerp(C2, D2, other);
C3 = lerp(C3, D3, other);
float2 soil2 = lerp(N2.xy * 2 - 1, mul(float2x2(0.8, -0.6, 0.6, 0.8), E2.xy * 2 - 1), other);
float2 soil3 = lerp(N3.xy * 2 - 1, mul(float2x2(0.8, -0.6, 0.6, 0.8), E3.xy * 2 - 1), other);

// Which surface is on top here: most of it, and where two meet, the higher grain or stone.
float4 much = float4(Made.rgb, saturate(1 - Made.r - Made.g - Made.b)) * (0.35 + float4(C0.a, C1.a, C2.a, C3.a));
float top = max(max(much.x, much.y), max(much.z, much.w));
much = max(much - top + 0.12, 0);
much /= dot(much, 1);

// Seen from far off, a surface that repeats every few metres makes a weave: there it gives way to its average colour.
float far = saturate((Away - 1500) / 11000);
far = 1 - (1 - far) * (1 - far);
float3 colour = 0;
float3 own[4] = { lerp(C0.rgb, Light[0], far), lerp(C1.rgb, Light[1], far), lerp(C2.rgb, Light[2], far), lerp(C3.rgb, Light[3], far) };
for (int i = 0; i < 4; i++)
    colour += much[i] * lerp(own[i], pow(min(own[i] / Light[i], 4), 0.7) * Painted * Tint[i].y, Tint[i].x);
colour *= lerp(0.8, 1.15, Blots) * lerp(0.84, 1.16, Patches);
Colour = lerp(dot(colour, float3(0.3, 0.6, 0.1)), colour, 0.75);

// The rows of stones are turned the way the streets run, and so is the way their sides lean.
float2 stones = (N0.xy * 2 - 1) * much.x + (N1.xy * 2 - 1) * much.y;
float2 soil = soil2 * much.z + soil3 * much.w;
float2 lean = (float2(stones.x * Turn.x - stones.y * Turn.y, stones.x * Turn.y + stones.y * Turn.x) + soil) * (1 - far);
Normal = normalize(float3(lean, sqrt(saturate(1 - dot(lean, lean)))));
return dot(much, float4(N0.z, N1.z, N2.z, N3.z));
"""


def ground_material(town):
    """
    The landscape's look close by: fieldstone, setts, earth and grass, each where the map says, in the colours of the map's
    picture. They come from Scripts/Uppsala/MakeGroundSurfaces.ps1 and are not in git; without them the ground is the picture alone.
    """
    library, ground, size_cm = unreal.VaesenGreyboxLibrary, town["ground"], town["sizeCm"]
    def texture(file, name, size, tile=False, colour=True):
        made = library.create_texture_from_file(file, f"{ASSETS}/{name}", size, tile)
        if made is None:
            raise RuntimeError(f"Could not make {name} (see the log)")
        made.set_editor_property("srgb", colour)
        if tile or not colour:
            made.set_editor_property("compression_settings", unreal.TextureCompressionSettings.TC_BC7)
        if not unreal.EditorAssetLibrary.save_loaded_asset(made):
            raise RuntimeError(f"Could not save {name}")
        return made

    picture = texture(os.path.join(DATA, ground["file"]), "T_UppsalaGround", ground["size"])
    folder = os.path.join(os.path.dirname(DATA), "surfaces")
    if not os.path.exists(os.path.join(folder, "surfaces.json")):
        unreal.log_warning("GREYBOX no surfaces for the ground, so it is only painted: run Scripts/Uppsala/MakeGroundSurfaces.ps1 and build again")
        return painted_ground_material(picture, size_cm)
    with open(os.path.join(folder, "surfaces.json"), encoding="utf-8") as file:
        surfaces = json.load(file)
    made_of = texture(os.path.join(DATA, ground["madeOf"]), "T_UppsalaGroundMadeOf", ground["size"], colour=False)
    noise = unreal.load_asset(f"{ASSETS}/T_UppsalaSmokeNoise")

    made = new_material("M_UppsalaGround")
    g = Graph(made)
    def sample(what, at, colour=True, tile=True):
        return g.join(at, g.node("TextureSample", texture=what,
                                 sampler_type=unreal.MaterialSamplerType.SAMPLERTYPE_COLOR if colour else unreal.MaterialSamplerType.SAMPLERTYPE_LINEAR_COLOR,
                                 sampler_source=unreal.SamplerSourceMode.SSM_WRAP_WORLD_GROUP_SETTINGS if tile else unreal.SamplerSourceMode.SSM_CLAMP_WORLD_GROUP_SETTINGS), "UVs")
    flat = g.part(g.where(), "rg")
    # Nothing ends in a straight line: the map is read up to about a metre to the side, by the noise.
    aside = g.two("AppendVector", (sample(noise, g.times(flat, 1.0 / 1300.0)), "R"), (sample(noise, g.times(flat, -1.0 / 1700.0)), "R"))
    at = g.plus(g.times(g.plus(flat, g.times(g.minus(aside, 0.5), 260.0)), 1.0 / size_cm), 0.5)
    turn = math.radians(ground["streetsRun"])
    along = g.two("AppendVector", g.two("DotProduct", flat, g.node("Constant2Vector", r=math.cos(turn), g=math.sin(turn))),
                  g.two("DotProduct", flat, g.node("Constant2Vector", r=-math.sin(turn), g=math.cos(turn))))

    joined = {"Painted": (sample(picture, at, tile=False), "RGB"), "Made": (sample(made_of, at, colour=False, tile=False), "RGB"),
              "Blots": (sample(noise, g.times(flat, 1.0 / 5300.0)), "R"), "Patches": (g.part(aside, "r"), ""),
              "Away": (g.node("PixelDepth"), "")}
    lights, tints = [], []
    for i, name in enumerate(("fieldstone", "setts", "earth", "grass")):
        told = surfaces[name]
        place = g.times(along if i < 2 else flat, 0.01 / told["metres"])
        for part, colour in (("c", True), ("n", False)):
            what = texture(os.path.join(folder, f"{name}_{part}.bgra"), f"Surfaces/T_{name.capitalize()}_{part.upper()}", told["size"], True, colour)
            joined[f"{part.upper()}{i}"] = (sample(what, place, colour), "RGBA" if colour else "RGB")
        if i >= 2:
            turned = g.two("AppendVector", g.two("DotProduct", flat, g.node("Constant2Vector", r=0.8, g=0.6)), g.two("DotProduct", flat, g.node("Constant2Vector", r=-0.6, g=0.8)))
            turned = g.times(turned, 0.0063 / told["metres"])
            joined[f"D{i}"] = (sample(unreal.load_asset(f"{ASSETS}/Surfaces/T_{name.capitalize()}_C"), turned), "RGBA")
            joined[f"E{i}"] = (sample(unreal.load_asset(f"{ASSETS}/Surfaces/T_{name.capitalize()}_N"), turned, False), "RGB")
        lights.append("float3(%g, %g, %g)" % tuple(told["light"]))
        tints.append("float2(%g, %g)" % TINTED[name])

    def named(kind, name, type_name, value):
        entry = kind()
        entry.set_editor_property(name, value[0])
        if type_name:
            entry.set_editor_property(type_name, value[1])
        return entry
    head = (f"const float3 Light[4] = {{ {', '.join(lights)} }};\nconst float2 Tint[4] = {{ {', '.join(tints)} }};\n"
            f"const float2 Turn = float2({math.cos(turn):g}, {math.sin(turn):g});\n")
    float3 = unreal.CustomMaterialOutputType.CMOT_FLOAT3
    code = g.node("Custom", description="Ground", code=head + GROUND_CODE, output_type=unreal.CustomMaterialOutputType.CMOT_FLOAT1,
                  inputs=[named(unreal.CustomInput, "input_name", None, (name,)) for name in joined],
                  additional_outputs=[named(unreal.CustomOutput, "output_name", "output_type", (name, float3)) for name in ("Colour", "Normal")])
    for name, (source, output) in joined.items():
        g.join(source, code, name, output)
    g.to(code, unreal.MaterialProperty.MP_BASE_COLOR, "Colour")
    g.to(code, unreal.MaterialProperty.MP_NORMAL, "Normal")
    g.to(code, unreal.MaterialProperty.MP_ROUGHNESS, "return")
    editing.recompile_material(made)
    unreal.log(f"GREYBOX ground: {editing.get_statistics(made)}")
    return made


def tree_mesh(path):
    """
    A tree out of a pack, made to be seen from afar. Leaves are cut out of a picture by its alpha, and in the picture's small
    copies, for the distance, the alpha is averaged away until the tree is hardly there: here it is made to cover as much in
    them all. (Nanite was tried instead: dearer, and thinner still.)
    """
    mesh = unreal.load_asset(path)
    if mesh is None:
        raise RuntimeError(f"{path} is missing: run Scripts/Uppsala/CopyTrees.ps1, then build again")
    registry, leaves = unreal.AssetRegistryHelpers.get_asset_registry(), 0
    registry.search_all_assets(True)
    for slot in mesh.get_editor_property("static_materials"):
        material = slot.material_interface.get_base_material()
        cut = material.get_editor_property("opacity_mask_clip_value")
        for name in registry.get_dependencies(material.get_package().get_name(), unreal.AssetRegistryDependencyOptions()) or []:
            if not str(name).endswith("Atlas_BC"):
                continue
            leaves += 1
            texture = unreal.load_asset(str(name))
            if texture.get_editor_property("do_scale_mips_for_alpha_coverage"):
                continue
            texture.set_editor_property("lod_bias", 0)          # the pack shows a quarter of the picture's size
            texture.set_editor_property("do_scale_mips_for_alpha_coverage", True)
            texture.set_editor_property("alpha_coverage_thresholds", unreal.Vector4(0.0, 0.0, 0.0, cut))
            if not unreal.EditorAssetLibrary.save_loaded_asset(texture):
                raise RuntimeError(f"Could not save {name}")
            unreal.log(f"GREYBOX the leaves of {texture.get_name()} keep their cover from afar (cut at {cut:.2f})")
        # The far version, a picture on a few upright planes, also trims itself where a plane is seen from the side.
        if material.get_name().endswith("Billboard") and cut > 0.3:
            material.set_editor_property("opacity_mask_clip_value", 0.2)
            material.set_editor_property("dither_opacity_mask", False)      # at so low a cut its grain would show round the tree
            editing.recompile_material(material)
            if not unreal.EditorAssetLibrary.save_loaded_asset(material):
                raise RuntimeError(f"Could not save {material.get_path_name()}")
    if leaves == 0:
        raise RuntimeError(f"Found no picture of leaves (..Atlas_BC) for {path}")
    return mesh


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
    height = town["height"]
    corner, spacing = -size_cm / 2.0, height["spacingCm"]
    # 100 up and down makes a step of the height 1/128 m.
    ground = unreal.VaesenLandscapeLibrary.create_landscape_from_heights(
        os.path.join(DATA, height["file"]), (height["size"] - 1) // 63, unreal.Vector(corner, corner, 0.0), unreal.Vector(spacing, spacing, 100.0),
        ground_material(town))
    if ground is None:
        raise RuntimeError("Could not make the landscape (see the log)")
    ground.tags = [TAG]
    ground.set_folder_path("Uppsala/Ground")
    ground.set_actor_label("Ground")

    # ------------------------------------------------------------------ Houses, bridges, water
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
        # The whole town is 20 MB of meshes and is seen from the castle's tower: it is always there. What stands in it
        # (doors, lamps, names, animals, sounds) is loaded near the player.
        actor.set_editor_property("is_spatially_loaded", False)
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

    # ------------------------------------------------------------------ Trees that have a model
    for path, places in town["trees"].items():
        mesh = tree_mesh(path)
        # They sink a little, so that no root ends in the air on a slope.
        trees = library.place_many(unreal.get_editor_subsystem(unreal.UnrealEditorSubsystem).get_editor_world(), mesh, [
            unreal.Transform(unreal.Vector(x, y, z - 8.0), unreal.Rotator(roll=0.0, pitch=0.0, yaw=yaw), unreal.Vector(size, size, size)) for x, y, z, yaw, size in places], 6000)
        if trees is None:
            raise RuntimeError(f"Could not place {path} (see the log)")
        trees.tags = [TAG]
        trees.set_folder_path("Uppsala/Trees")
        trees.set_actor_label(f"Trees {mesh.get_name()}")
        trees.set_editor_property("is_spatially_loaded", False)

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

    # ------------------------------------------------------------------ The castle, where players arrive
    world = unreal.get_editor_subsystem(unreal.UnrealEditorSubsystem).get_editor_world()
    castle = library.place_level(world, town["hub"]["level"], unreal.Vector(*town["hub"]["location"]))
    if castle is None:
        raise RuntimeError("Could not put the castle into the town (see the log)")
    castle.tags = [TAG]
    castle.set_folder_path("Uppsala/Castle")
    castle.set_actor_label("Castle Gyllencreutz")
    start = spawn(unreal.PlayerStart, town["hub"]["arrival"], folder="Castle", label="Arrival in the hall")
    start.set_editor_property("is_spatially_loaded", False)

    # ------------------------------------------------------------------ Animals and carriages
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


def remake_ground():
    """Only the ground's textures and its material, in place: the map stays as it is."""
    with open(os.path.join(DATA, "town.json"), encoding="utf-8") as file:
        if not unreal.EditorAssetLibrary.save_loaded_asset(ground_material(json.load(file))):
            raise RuntimeError("Could not save the ground's material")
    unreal.log("GREYBOX remade the ground")


if os.environ.get("UPPSALA_ONLY") == "weather":
    remake_weather()
elif os.environ.get("UPPSALA_ONLY") == "ground":
    remake_ground()
else:
    build()
