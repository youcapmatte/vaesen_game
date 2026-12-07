"""Castle Gyllencreutz as Scripts/Editor/CreateGyllencreutzGreybox.py builds it, without the editor.

That script makes the guild's castle (L_Gyllencreutz) out of stretched cubes, cylinders and cones. Here it is run with
a stand-in for the editor that only writes down what it is asked to make, so the castle outside the gate in Uppsala is
the same castle, and stays the same when that script changes.

    shape = load()          # .blocks: what the castle is made of, .ground(x, y): the height of its hill
"""
import math
import os
import re
import runpy
import sys
import tempfile
import types

SCRIPT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "Editor", "CreateGyllencreutzGreybox.py")

# Not part of the castle seen from the town: what is under the ground, and the carriage that leaves from the guild's own castle.
LEFT_OUT = {"Castle/Dungeon", "Castle/Carriage", "Castle/Places", "Castle/Signs", "Castle/Light", "Castle/Grounds"}


class Anything:
    """Takes any call and any attribute, and gives another of itself back."""

    def __getattr__(self, name):
        if name.startswith("__"):
            raise AttributeError(name)
        return Anything()

    def __call__(self, *args, **kwargs):
        return Anything()

    def __iter__(self):
        return iter(())


class Vector:
    def __init__(self, x=0.0, y=0.0, z=0.0):
        self.x, self.y, self.z = x, y, z


class Rotator:
    def __init__(self, roll=0.0, pitch=0.0, yaw=0.0):
        self.roll, self.pitch, self.yaw = roll, pitch, yaw


class Component(Anything):
    def __init__(self, actor):
        self.actor = actor

    def set_static_mesh(self, mesh):
        self.actor.mesh = mesh

    def set_material(self, index, look):
        self.actor.look = look

    def set_collision_enabled(self, value):
        self.actor.collide = False


class Actor(Anything):
    def __init__(self, kind, location, rotation):
        self.kind, self.location, self.rotation = kind, location, rotation
        self.mesh = self.look = None
        self.scale = Vector(1.0, 1.0, 1.0)
        self.collide, self.hidden, self.folder, self.tags = True, False, "", []
        self.static_mesh_component = Component(self)

    def set_actor_scale3d(self, scale):
        self.scale = scale

    def set_folder_path(self, folder):
        self.folder = folder

    def set_actor_hidden_in_game(self, hidden):
        self.hidden = hidden


class Actors(Anything):
    def __init__(self):
        self.made = []

    def spawn_actor_from_class(self, kind, location, rotation=None):
        actor = Actor(kind, location, rotation or Rotator())
        self.made.append(actor)
        return actor

    def get_all_level_actors(self):
        return []


class Block:
    """One stretched shape: kind is "cube", "cylinder" or "cone"; at and size in metres; turned by Unreal's angles."""

    def __init__(self, kind, at, size, rotation, look, collide, hidden, folder):
        self.kind, self.at, self.size, self.look, self.collide, self.hidden, self.folder = kind, at, size, look, collide, hidden, folder
        pitch, yaw, roll = (math.radians(a) for a in rotation)
        sp, cp, sy, cy, sr, cr = math.sin(pitch), math.cos(pitch), math.sin(yaw), math.cos(yaw), math.sin(roll), math.cos(roll)
        # Unreal's rotation matrix: where the shape's own X, Y and Z point.
        self.axes = ((cp * cy, cp * sy, sp),
                     (sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp),
                     (-(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp))

    def point(self, x, y, z):
        """A point of the unit shape (half a metre from its middle to a side), where it ends up."""
        x, y, z = x * self.size[0], y * self.size[1], z * self.size[2]
        a = self.axes
        return (self.at[0] + a[0][0] * x + a[1][0] * y + a[2][0] * z,
                self.at[1] + a[0][1] * x + a[1][1] * y + a[2][1] * z,
                self.at[2] + a[0][2] * x + a[1][2] * y + a[2][2] * z)


class Shape:
    def __init__(self, blocks, ground, colours, script_globals):
        self.blocks, self.ground, self.colours = blocks, ground, colours
        self.hill = script_globals["HILL"]
        self.fence = script_globals["FENCE"]       # (south, west, north, east) in the castle's own metres
        self.base = script_globals["BASE"]
        self.globals = script_globals


def load():
    actors = Actors()
    fake = types.ModuleType("unreal")
    kinds = {name: name for name in ("StaticMeshActor", "TargetPoint", "TextRenderActor", "PointLight", "PlayerStart")}
    scratch = tempfile.mkdtemp(prefix="castle_shape_")

    def editor_subsystem(kind):
        return actors if kind == "EditorActorSubsystem" else Anything()

    paths = Anything()
    paths.project_intermediate_dir = lambda: scratch
    paths.project_dir = lambda: scratch         # no town data there: the script builds the castle in land of its own
    paths.convert_relative_path_to_full = lambda path: path
    assets = Anything()
    assets.does_asset_exist = lambda path: True
    landscapes = Anything()
    landscapes.create_landscape_from_heights = lambda *args: Anything()
    fixed = {"get_editor_subsystem": editor_subsystem, "load_asset": lambda path: path, "Vector": Vector, "Rotator": Rotator,
             "EditorActorSubsystem": "EditorActorSubsystem", "Paths": paths, "EditorAssetLibrary": assets,
             "VaesenLandscapeLibrary": landscapes, "PlayerStart": type("PlayerStart", (), {}), **{k: v for k, v in kinds.items() if k != "PlayerStart"}}
    fake.__getattr__ = lambda name: fixed[name] if name in fixed else Anything()
    for name, value in fixed.items():
        setattr(fake, name, value)

    before = sys.modules.get("unreal")
    sys.modules["unreal"] = fake
    try:
        script_globals = runpy.run_path(SCRIPT)
    finally:
        if before is None:
            del sys.modules["unreal"]
        else:
            sys.modules["unreal"] = before
        for name in os.listdir(scratch):
            os.remove(os.path.join(scratch, name))
        os.rmdir(scratch)

    source = open(SCRIPT, encoding="utf-8").read()
    colours = {name: tuple(float(v) for v in rgb.split(",")) for name, rgb in re.findall(r'material\("(\w+)", \(([\d., ]+)\)', source)}

    blocks = []
    for actor in actors.made:
        if actor.kind != "StaticMeshActor" or not isinstance(actor.mesh, str) or actor.folder in LEFT_OUT:
            continue
        kind = actor.mesh.rsplit("/", 1)[-1].lower()
        look = actor.look.rsplit("/", 1)[-1] if isinstance(actor.look, str) else ""
        blocks.append(Block(kind, (actor.location.x / 100.0, actor.location.y / 100.0, actor.location.z / 100.0),
                            (actor.scale.x, actor.scale.y, actor.scale.z), (actor.rotation.pitch, actor.rotation.yaw, actor.rotation.roll),
                            look, actor.collide, actor.hidden, actor.folder))
    return Shape(blocks, script_globals["ground_height"], colours, script_globals)


if __name__ == "__main__":
    shape = load()
    folders = {}
    for block in shape.blocks:
        folders[block.folder] = folders.get(block.folder, 0) + 1
    print(len(shape.blocks), "blocks:", folders)
    print("colours:", shape.colours)
