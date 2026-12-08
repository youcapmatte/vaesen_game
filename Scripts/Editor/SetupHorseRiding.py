"""Sets up horse riding from the Horse Animset pack. Run inside the editor:

    python -I Scripts/Editor/RunInEditor.py Scripts/Editor/SetupHorseRiding.py

The pack is in two places. What the game uses of it (the horse, saddle, reins, their materials and textures, the
horse's animations, the pack's rider mesh for the retarget) is in Content/Vaesen/Assets/HorseAnimsetPro, in the pack's
own folder layout, and is in git. The whole pack as bought is in Content/HorseAnimsetPro, which git ignores; only the
retargeting step reads it (the pack's rider animations), and it is skipped when the pack is not there.

It makes, under /Game/Vaesen (and makes again whatever is already there):

  Animations/Riding/Retarget   IK rig for the pack's rider (UE4 mannequin) and a retargeter to our mannequin
  Animations/Riding/Rider      the pack's rider animations on our mannequin's skeleton
  Animations/Riding            BS_HorseRide and BS_RiderRide: speed across, turning up, the same shape
  (the horse's four jump animations are moved from the pack into Content/Vaesen/Assets/HorseAnimsetPro)
  Blueprints/Riding            BP_VaesenHorse: the horse with its body, saddle, reins and all of the above

Docs/Horse-Riding.md says how the pieces are used.
"""
import unreal

PACK = "/Game/HorseAnimsetPro"
ASSETS = "/Game/Vaesen/Assets/HorseAnimsetPro"
OUT = "/Game/Vaesen/Animations/Riding"
RIDER_OUT = OUT + "/Rider"
RETARGET_OUT = OUT + "/Retarget"
BLUEPRINTS = "/Game/Vaesen/Blueprints/Riding"

# The speeds the pack's gaits were animated at (cm/s: root motion distance over length), so hooves don't slide.
GAITS = [("Walk", 131.0), ("Trot", 310.0), ("Canter", 480.0), ("Gallop", 725.0), ("Sprint", 1013.0)]

# The jumps, slowest pace first: the pack's name for it, the ground speed it is used from, and when in the horse's
# animation the hooves leave the ground and come back to it (read off the animations).
JUMPS = [("Forward", 0.0, 0.33, 1.00), ("Canter", 400.0, 0.62, 1.27), ("Gallop", 600.0, 0.60, 1.27), ("Sprint", 870.0, 0.40, 1.10)]

# Rider animation names are not quite regular.
RIDER_NAMES = {
    ("Gallop", 0): "Rider_Gallop1_v2", ("Gallop", -1): "Rider_Gallop_Left1_v2", ("Gallop", 1): "Rider_Gallop_Right_v2",
}

asset_tools = unreal.AssetToolsHelpers.get_asset_tools()
eal = unreal.EditorAssetLibrary


def load(path):
    asset = unreal.load_asset(path)
    if not asset:
        raise RuntimeError("Missing asset: " + path)
    return asset


def turn_suffix(turn):
    return {-1: "_Left", 0: "", 1: "_Right"}[turn]


def horse_name(gait, turn):
    return "Horse_IP_%s%s" % (gait, turn_suffix(turn))


def rider_name(gait, turn):
    return RIDER_NAMES.get((gait, turn), "Rider_%s%s_v2" % (gait, turn_suffix(turn)))


def make_or_load(name, folder, asset_class, factory):
    path = "%s/%s" % (folder, name)
    return unreal.load_asset(path) if eal.does_asset_exist(path) else asset_tools.create_asset(name, folder, asset_class, factory)


# --- 1. The rider's animations, onto our mannequin ---

source_mesh = load(ASSETS + "/Meshes/Mannequin/Character/Mesh/SK_Mannequin")
target_mesh = load("/Game/Characters/Mannequins/Meshes/SKM_Manny")
target_rig = load("/Game/Characters/Mannequins/Rigs/IK_Mannequin")

source_rig = make_or_load("IK_HorseRider", RETARGET_OUT, unreal.IKRigDefinition, unreal.IKRigDefinitionFactory())
rig = unreal.IKRigController.get_controller(source_rig)
rig.set_skeletal_mesh(source_mesh)
rig.apply_auto_generated_retarget_definition()
rig.apply_auto_fbik()

retargeter = make_or_load("RTG_HorseRider_to_Mannequin", RETARGET_OUT, unreal.IKRetargeter, unreal.IKRetargetFactory())
rtg = unreal.IKRetargeterController.get_controller(retargeter)
rtg.set_ik_rig(unreal.RetargetSourceOrTarget.SOURCE, source_rig)
rtg.set_ik_rig(unreal.RetargetSourceOrTarget.TARGET, target_rig)
rtg.set_preview_mesh(unreal.RetargetSourceOrTarget.SOURCE, source_mesh)
rtg.set_preview_mesh(unreal.RetargetSourceOrTarget.TARGET, target_mesh)
rtg.add_default_ops()
rtg.assign_ik_rig_to_all_ops(unreal.RetargetSourceOrTarget.SOURCE, source_rig)
rtg.assign_ik_rig_to_all_ops(unreal.RetargetSourceOrTarget.TARGET, target_rig)
rtg.auto_map_chains(unreal.AutoMapChainType.FUZZY, True)
# The default root motion op takes the pelvis for the target's root (the pack's rig has no root chain to go by), which
# puts the climb into the saddle on the pelvis bone. The rider's root must carry it: the game reads where the rider
# gets on and lands from the root, and the MetaHuman body is placed from the pelvis.
for index in range(rtg.get_num_retarget_ops()):
    op = rtg.get_op_controller(index)
    if hasattr(op, "set_target_root_bone"):
        op.set_source_root_bone("root")
        op.set_target_root_bone("root")
        op.set_target_pelvis_bone("pelvis")
rtg.auto_align_all_bones(unreal.RetargetSourceOrTarget.TARGET)
eal.save_loaded_assets([source_rig, retargeter], False)

rider_sources = ["Rider_Idle01_v2", "Rider_Mount_Left_v2", "Rider_Mount_Right_v2", "Rider_Dismount_Left_v2", "Rider_Dismount_Right_v2"]
rider_sources += [rider_name(gait, turn) for gait, _ in GAITS for turn in (-1, 0, 1)]
rider_sources += ["Rider_Jump_%s_v2" % name for name, _, _, _ in JUMPS]
registry = unreal.AssetRegistryHelpers.get_asset_registry()

rider_source_paths = ["%s/Animations/Rider_Mannequin_V2/%s.%s" % (PACK, n, n) for n in rider_sources]
made = []
if all(eal.does_asset_exist(path) for path in rider_source_paths):
    inputs = unreal.IKRetargetBatchOperationInputs()
    inputs.assets_to_retarget = [registry.get_asset_by_object_path(path) for path in rider_source_paths]
    inputs.source_mesh = source_mesh
    inputs.target_mesh = target_mesh
    inputs.ik_retarget_asset = retargeter
    inputs.target_path = RIDER_OUT
    inputs.use_source_path = False
    inputs.include_referenced_assets = False
    inputs.overwrite_existing_files = True
    made = unreal.IKRetargetBatchOperation.run_batch_retarget(inputs)
    unreal.log("Riding: retargeted %d of %d rider animations to %s" % (len(made), len(rider_sources), RIDER_OUT))
else:
    unreal.log_warning("Riding: the pack is not in %s, so the rider animations already in %s are used as they are." % (PACK, RIDER_OUT))


def rider(name):
    return load("%s/%s" % (RIDER_OUT, name))


# --- 2. The blend spaces: horse and rider, sample for sample ---

horse_skeleton = load(ASSETS + "/Meshes/Horses/Horse_Skeleton")
rider_skeleton = load("/Game/Characters/Mannequins/Meshes/SK_Mannequin")
positions = [unreal.Vector2D(speed, float(turn)) for _, speed in GAITS for turn in (-1, 0, 1)]
horse_anims = [load("%s/Animations/Horse/InPlace/%s" % (ASSETS, horse_name(gait, turn))) for gait, _ in GAITS for turn in (-1, 0, 1)]
rider_anims = [rider(rider_name(gait, turn)) for gait, _ in GAITS for turn in (-1, 0, 1)]
slowest, fastest = GAITS[0][1], GAITS[-1][1]
horse_space = unreal.VaesenRidingEditorLibrary.create_riding_blend_space(OUT + "/BS_HorseRide", horse_skeleton, horse_anims, positions, slowest, fastest)
rider_space = unreal.VaesenRidingEditorLibrary.create_riding_blend_space(OUT + "/BS_RiderRide", rider_skeleton, rider_anims, positions, slowest, fastest)
if not horse_space or not rider_space:
    raise RuntimeError("A blend space could not be made; see the log.")
eal.save_loaded_assets([horse_space, rider_space], False)

# --- 3. The jumps ---

# The horse's jump animations are used by the game, so they live with the rest of what it uses of the pack (moved there
# from the pack's own folder the first time).
jumps = []
for name, min_speed, takeoff, land in JUMPS:
    asset = "Animations/Horse/InPlace/Horse_IP_Jump_%s" % name
    if not eal.does_asset_exist("%s/%s" % (ASSETS, asset)):
        if not eal.rename_asset("%s/%s" % (PACK, asset), "%s/%s" % (ASSETS, asset)):
            raise RuntimeError("Could not move %s out of the pack." % asset)
        # What the move leaves behind in the pack points here; nothing of ours reads it.
        eal.delete_asset("%s/%s" % (PACK, asset))
    jump = unreal.VaesenMountJump()
    jump.set_editor_property("horse", load("%s/%s" % (ASSETS, asset)))
    jump.set_editor_property("rider", rider("Rider_Jump_%s_v2" % name))
    jump.set_editor_property("min_speed", min_speed)
    jump.set_editor_property("takeoff_time", takeoff)
    jump.set_editor_property("land_time", land)
    jumps.append(jump)
eal.save_directory(ASSETS + "/Animations/Horse/InPlace", True, False)

# --- 4. The horse ---

factory = unreal.BlueprintFactory()
factory.set_editor_property("parent_class", unreal.VaesenHorse)
blueprint = make_or_load("BP_VaesenHorse", BLUEPRINTS, unreal.Blueprint, factory)
horse = unreal.get_default_object(blueprint.generated_class())
horse.mesh.set_editor_property("skeletal_mesh_asset", load(ASSETS + "/Meshes/Horses/SK_Horse"))
horse.get_editor_property("saddle").set_editor_property("skeletal_mesh_asset", load(ASSETS + "/Meshes/Props/SK_Horse_Saddle"))
horse.get_editor_property("reins").set_editor_property("skeletal_mesh_asset", load(ASSETS + "/Meshes/Props/SK_Horse_Reins"))
horse.set_editor_property("horse_locomotion", horse_space)
horse.set_editor_property("horse_idle", load(ASSETS + "/Animations/Horse/Common/Horse_C_Idle_01"))
horse.set_editor_property("rider_locomotion", rider_space)
horse.set_editor_property("rider_idle", rider("Rider_Idle01_v2"))
horse.set_editor_property("rider_mount_left", rider("Rider_Mount_Left_v2"))
horse.set_editor_property("rider_mount_right", rider("Rider_Mount_Right_v2"))
horse.set_editor_property("rider_dismount_left", rider("Rider_Dismount_Left_v2"))
horse.set_editor_property("rider_dismount_right", rider("Rider_Dismount_Right_v2"))
horse.set_editor_property("jumps", jumps)
unreal.BlueprintEditorLibrary.compile_blueprint(blueprint)
eal.save_loaded_asset(blueprint, False)

# Everything made here is saved here (the retargeted animations are not, by the retarget itself): left unsaved, the
# editor stops on a "Save Content" prompt when it is next asked to close.
eal.save_directory(OUT, False, True)

unreal.log("Riding: set up. BP_VaesenHorse is at %s/BP_VaesenHorse." % BLUEPRINTS)
print("Riding set up: %d rider animations retargeted, 2 blend spaces, %d jumps, BP_VaesenHorse." % (len(made), len(jumps)))
