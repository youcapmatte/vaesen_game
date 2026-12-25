"""Photographs the level that is open in the editor from a few places, so that it can be looked at without anyone
sitting at it. Run with the editor's window up (it needs a viewport to draw):

    UnrealEditor.exe VaesenGame.uproject /Game/Vaesen/Maps/L_Uppsala -ExecutePythonScript=Scripts/Editor/PhotographLevel.py

The pictures go to VaesenGame/Saved/Photos/<map>_<n>_<name>.png, and done.txt beside them when the last is taken. The
editor is left open. PHOTO_VIEWS=ground takes only the views whose names begin so. In a World Partition map everything is loaded first.
"""
import json
import os
import time

import unreal

OUT = os.path.join(unreal.Paths.convert_relative_path_to_full(unreal.Paths.project_saved_dir()), "Photos")

# name: (where the camera is, yaw, pitch), in cm and degrees.
VIEWS = {
    "L_Uppsala": [
        ("whole_town", (-90000, -210000, 110000), 50.0, -32.0),
        ("castle_gate", (42500, 32500, 3600), 40.0, -14.0),
        ("castle_to_town", (52500, 42500, 4800), 313.0, -10.0),
        ("out_of_the_castle_gate", (50700, 40000, 1130), 180.0, 0.0),
        ("cathedral_hill", (80000, -62000, 9000), 52.0, -14.0),
        ("centre_street", (87700, -18900, 1570), 45.0, 0.0),
        ("outer_town_west", (60000, -150000, 9000), 35.0, -14.0),
        ("town_from_north_east", (190000, 110000, 35000), 222.0, -22.0),
        ("river_and_bridges", (69673, -827, 6500), 335.0, -18.0),
        ("castle_hill", (64673, 7173, 5000), 215.0, -5.0),
        # The trees, from the height of the eyes, and the whole town with them.
        ("trees_wood", (52194, -63580, 3121), 43.0, 4.0),
        ("trees_by_the_castle", (50700, 40000, 1130), 180.0, 6.0),
        ("trees_from_the_air", (20000, -70000, 12000), 60.0, -18.0),
        # The ground, from the height of the eyes.
        ("ground_square", (98135, -4608, 1498), 305.0, -14.0),
        ("ground_street", (173707, -31645, 880), 274.0, -14.0),
        ("ground_road_and_field", (190262, 70975, 1195), 273.0, -14.0),
        ("ground_park_and_street", (10030, -24428, 2904), 97.0, -14.0),
        ("ground_forest_road", (-49519, 50788, 2061), 191.0, -14.0),
        ("ground_from_above", (41000, 26000, 11000), 45.0, -28.0),
        # What grows: each view from the height of the eyes.
        ("plants_wood", (52194, -63580, 3121), 43.0, -10.0),
        ("plants_park", (10030, -24428, 2904), 97.0, -8.0),
        ("water_from_the_bridge", (99000, -21500, 730), 137.0, -14.0),
        ("water_weir", (54300, 10400, 420), -20.0, -8.0),
        ("water_shore", (1500, 41900, 330), -40.0, -16.0),
        ("plants_reeds", (1900, 42300, 420), -48.0, -12.0),
        ("plants_field", (190262, 70975, 1195), 273.0, -8.0),
        ("ground_at_the_feet", (98135, -4608, 1498), 305.0, -55.0),
    ],
    "L_Gyllencreutz": [
        ("castle_from_outside_gate", (-7000, 0, 600), 0.0, 4.0),
        ("from_gate_towards_town", (-4300, 600, 500), 95.0, 2.0),
        ("above_castle_towards_town", (-1500, 3000, 5000), 98.0, -10.0),
        ("castle_from_air", (-14000, -14000, 9000), 45.0, -25.0),
    ],
}

# Inside places of Uppsala's register (Data/Uppsala/places.json): from the door, at the height of the eyes. PHOTO_VIEWS=room
ROOMS = ["bageri-osterberg", "slaktare-johansson", "poliskammaren", "krogen-tre-kronor", "hovslagare-lindqvist", "uppsala-domkyrka", "radhuset", "katedralskolan", "asgrand-2"]
REGISTER = os.path.join(unreal.Paths.convert_relative_path_to_full(unreal.Paths.project_dir()), "Data", "Uppsala", "places.json")
if os.path.exists(REGISTER):
    with open(REGISTER, encoding="utf-8") as register:
        for place in json.load(register)["places"]:
            if place["id"] in ROOMS:
                x, y, z = place["door"]
                turn = unreal.MathLibrary.degrees_to_radians(place["yaw"] + 180.0)
                ahead = unreal.MathLibrary.cos(turn), unreal.MathLibrary.sin(turn)
                VIEWS["L_Uppsala"].append((f"room_{place['id']}", (x + ahead[0] * 40, y + ahead[1] * 40, z + 165), place["yaw"] + 180.0, -10.0))
                VIEWS["L_Uppsala"].append((f"front_{place['id']}", (x - ahead[0] * 900, y - ahead[1] * 900, z + 170), place["yaw"] + 180.0, 0.0))

WARM_UP = float(os.environ.get("PHOTO_WARM_UP", "150"))      # seconds for meshes and shaders before the first picture
BETWEEN = 10.0       # seconds the camera looks at a view before its picture is kept

state = {"began": time.time(), "next": 0, "at": 0.0, "shot": False, "handle": None, "loaded": False, "camera": None, "target": None}


def tick(_):
    now = time.time()
    world = unreal.get_editor_subsystem(unreal.UnrealEditorSubsystem).get_editor_world()
    if world is None:
        return
    name = world.get_name()
    views = [view for view in VIEWS.get(name, []) if view[0].startswith(os.environ.get("PHOTO_VIEWS", ""))]
    if not state["loaded"] and now - state["began"] > 8.0:
        state["loaded"] = True
        os.makedirs(OUT, exist_ok=True)
        try:
            found = unreal.WorldPartitionBlueprintLibrary.get_actor_descs()
            descs = found[1] if isinstance(found, tuple) else found
            guids = [desc.get_editor_property("guid") for desc in descs or []]
            if guids:
                unreal.WorldPartitionBlueprintLibrary.load_actors(guids)
            unreal.log_warning(f"PHOTO loaded {len(guids)} actors of {name}")
        except Exception as error:      # not a World Partition map, or nothing to load
            unreal.log_warning(f"PHOTO nothing loaded: {error}")
        # A camera of its own that draws to a picture: it works whether or not the editor's window is in front.
        state["target"] = unreal.RenderingLibrary.create_render_target2d(world, 1600, 900, unreal.TextureRenderTargetFormat.RTF_RGBA8)
        camera = unreal.get_editor_subsystem(unreal.EditorActorSubsystem).spawn_actor_from_class(unreal.SceneCapture2D, unreal.Vector(0, 0, 0), unreal.Rotator(roll=0.0, pitch=0.0, yaw=0.0))
        camera.set_actor_label("Photograph camera (delete me)")
        camera.set_editor_property("is_spatially_loaded", False)
        capture = camera.capture_component2d
        capture.set_editor_property("texture_target", state["target"])
        capture.set_editor_property("capture_source", unreal.SceneCaptureSource.SCS_FINAL_COLOR_LDR)
        capture.set_editor_property("capture_every_frame", False)
        capture.set_editor_property("capture_on_movement", False)
        capture.set_editor_property("always_persist_rendering_state", True)
        capture.set_editor_property("fov_angle", 80.0)
        # A capture leaves out the light that comes back from sky and walls unless it is told to have it.
        light = capture.get_editor_property("post_process_settings")
        light.set_editor_property("override_dynamic_global_illumination_method", True)
        light.set_editor_property("dynamic_global_illumination_method", unreal.DynamicGlobalIlluminationMethod.LUMEN)
        light.set_editor_property("override_auto_exposure_bias", True)
        light.set_editor_property("auto_exposure_bias", float(os.environ.get("PHOTO_BRIGHTER", "0")) + light.get_editor_property("auto_exposure_bias"))
        capture.set_editor_property("post_process_settings", light)
        capture.set_editor_property("post_process_blend_weight", 1.0)
        state["camera"] = camera
        if views:
            look_from(views[0][1])
            camera.set_actor_location_and_rotation(unreal.Vector(*views[0][1]), unreal.Rotator(roll=0.0, pitch=views[0][3], yaw=views[0][2]), False, False)
        state["at"] = now + WARM_UP
        return
    if not state["loaded"]:
        return
    camera = state["camera"]
    if now < state["at"]:
        # Drawn again and again while it waits, so that the light has settled by the time the picture is kept.
        if camera is not None and now - state.get("drawn", 0.0) > 0.5:
            state["drawn"] = now
            camera.capture_component2d.capture_scene()
            if views:
                look_from(views[min(state["next"], len(views) - 1)][1])
        return
    if state["next"] >= len(views):
        unreal.get_editor_subsystem(unreal.EditorActorSubsystem).destroy_actor(camera)
        with open(os.path.join(OUT, f"{name}_done.txt"), "w") as file:
            file.write(f"{len(views)} pictures")
        unreal.log_warning(f"PHOTO done: {len(views)} pictures of {name}")
        unreal.unregister_slate_post_tick_callback(state["handle"])
        if os.environ.get("PHOTO_QUIT"):        # nobody is sitting at it
            unreal.SystemLibrary.quit_editor()
        return
    label, place, yaw, pitch = views[state["next"]]
    if not state["shot"]:
        camera.set_actor_location_and_rotation(unreal.Vector(*place), unreal.Rotator(roll=0.0, pitch=pitch, yaw=yaw), False, False)
        state["shot"], state["at"] = True, now + BETWEEN
        return
    camera.capture_component2d.capture_scene()
    unreal.RenderingLibrary.export_render_target(world, state["target"], OUT, f"{name}_{state['next'] + 1}_{label}.png")
    state["shot"], state["next"], state["at"] = False, state["next"] + 1, now + 1.0


def look_from(place):
    """The ground grows its grass where the engine thinks somebody looks from, and it does not count this camera."""
    unreal.VaesenLandscapeLibrary.look_from(unreal.Vector(*place), 2.0)


state["handle"] = unreal.register_slate_post_tick_callback(tick)
