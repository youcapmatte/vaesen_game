"""Makes the animations NPCs stand, turn and walk with, from Epic's Game Animation Sample (UE 5.4). Headless:

    UnrealEditor-Cmd.exe VaesenGame.uproject -run=pythonscript -script=<this file>

or in an open editor with Scripts/Editor/RunInEditor.py. The sample (free on Fab) is not in git: first copy these of its
Content/Characters to VaesenGame/Content/Characters, which git ignores, and delete them afterwards.

    UEFN_Mannequin/Meshes, UEFN_Mannequin/Rigs, UE5_Mannequins/Meshes, UE5_Mannequins/Rigs, UEFN_Mannequin/Animations/Idle (M_Neutral_Stand_*) and
    UEFN_Mannequin/Animations/Walk (M_Neutral_Walk_*_F_* and M_Neutral_Walk_Loop_F)

It makes, in /Game/Vaesen/Animations/Npc (and makes again whatever is already there):

  Clips               the sample's animations on our mannequin's skeleton, without the sample's notifies and curves
  PSS_NpcWalk         the motion matching schema (what makes one pose like another), kept as it is if it exists
  PSD_NpcWalk         the walking animations, indexed by it
  DA_NpcMovement      all of it together, for UVaesenSettings::NpcMovement

Docs/NPC-Movement.md says how the pieces are used.
"""
import unreal

SAMPLE = "/Game/Characters/UEFN_Mannequin"
OUT = "/Game/Vaesen/Animations/Npc"
CLIPS = OUT + "/Clips"

IDLE = "M_Neutral_Stand_Idle_Loop"
BREAKS = ["M_Neutral_Stand_Idle_Break_v0%d" % n for n in range(1, 7)]
TURNS = [("M_Neutral_Stand_Turn_%03d_%s" % (angle, side), angle * (1 if side == "R" else -1))
         for angle in (45, 90, 135, 180) for side in ("L", "R")]
STOPS = ["M_Neutral_Walk_Stop_F_Lfoot", "M_Neutral_Walk_Stop_F_Rfoot"]
WALKS = ["M_Neutral_Walk_Loop_F", "M_Neutral_Walk_Loop_F_L_20", "M_Neutral_Walk_Loop_F_R_20",
         "M_Neutral_Walk_Start_F_Lfoot", "M_Neutral_Walk_Start_F_Rfoot"]
WALKS += ["M_Neutral_Walk_Reface_Start_F_%s_%s" % (side, angle) for side in "LR" for angle in ("090", "180")]
WALKS += ["M_Neutral_Walk_Arc_F_%s_%s" % (size, side) for size in ("Small", "Tight", "Wide") for side in "LR"]
WALKS += STOPS
LOOPS = [IDLE] + [w for w in WALKS if "_Loop_" in w]

asset_tools = unreal.AssetToolsHelpers.get_asset_tools()
eal = unreal.EditorAssetLibrary
library = unreal.VaesenNpcMovementEditorLibrary


def load(path):
    asset = unreal.load_asset(path)
    if not asset:
        raise RuntimeError("Missing asset: " + path)
    return asset


def make_or_load(name, folder, asset_class, factory):
    path = "%s/%s" % (folder, name)
    return unreal.load_asset(path) if eal.does_asset_exist(path) else asset_tools.create_asset(name, folder, asset_class, factory)


def sample_path(name):
    folder = "Walk" if "_Walk_" in name else "Idle"
    return "%s/Animations/%s/%s" % (SAMPLE, folder, name)


names = [IDLE] + BREAKS + [name for name, _ in TURNS] + WALKS
target_mesh = load("/Game/Characters/Mannequins/Meshes/SKM_Manny")

# --- 1. The animations, onto our mannequin ---

if eal.does_asset_exist(sample_path(IDLE)):
    source_mesh = load(SAMPLE + "/Meshes/SKM_UEFN_Mannequin")
    # Epic's own: its retarget pose has the feet flat and the arms hanging, which aligning the bones by rule hasn't.
    retargeter = load("/Game/Characters/UE5_Mannequins/Rigs/RTG_UEFN_to_UE5_Mannequin")
    rtg = unreal.IKRetargeterController.get_controller(retargeter)
    # It leaves the root standing still, for want of this.
    rtg.add_retarget_op("/Script/IKRig.IKRetargetRootMotionOp")
    for index in range(rtg.get_num_retarget_ops()):
        op = rtg.get_op_controller(index)
        unreal.log("NPC movement: retarget op %s" % rtg.get_op_name(index))
        if hasattr(op, "set_target_root_bone"):
            # The root carries where the character goes and turns.
            op.set_source_root_bone("root")
            op.set_target_root_bone("root")
            op.set_target_pelvis_bone("pelvis")

    # The retarget writes beside animations that are loaded already (as M_..._091) instead of over them.
    if eal.does_directory_exist(CLIPS):
        eal.delete_directory(CLIPS)
    registry = unreal.AssetRegistryHelpers.get_asset_registry()
    registry.scan_paths_synchronous([SAMPLE, "/Game/Characters/UE5_Mannequins"], True)
    inputs = unreal.IKRetargetBatchOperationInputs()
    inputs.assets_to_retarget = [eal.find_asset_data(sample_path(name)) for name in names]
    inputs.source_mesh = source_mesh
    inputs.target_mesh = target_mesh
    inputs.ik_retarget_asset = retargeter
    inputs.target_path = CLIPS
    inputs.use_source_path = False
    inputs.include_referenced_assets = False
    inputs.overwrite_existing_files = True
    made = unreal.IKRetargetBatchOperation.run_batch_retarget(inputs)
    unreal.log("NPC movement: retargeted %d of %d animations to %s" % (len(made), len(names), CLIPS))
else:
    unreal.log_warning("NPC movement: the sample is not in %s, so the animations already in %s are used." % (SAMPLE, CLIPS))

clips = {}
for name in names:
    clip = load("%s/%s" % (CLIPS, name))
    library.clean_animation(clip)
    clip.set_editor_property("loop", name in LOOPS)
    clips[name] = clip
    moved = library.measure_root_motion(clip)
    length = clip.get_play_length()
    unreal.log("NPC movement: %-40s %5.2f s  forward %7.1f  right %7.1f  turned %7.1f  %6.1f cm/s" % (name, length, moved.x, moved.y, moved.z, (moved.x ** 2 + moved.y ** 2) ** 0.5 / length))

# --- 2. What the walk is searched in ---

database = library.create_walk_database(OUT + "/PSS_NpcWalk", OUT + "/PSD_NpcWalk", target_mesh, [clips[name] for name in WALKS])
if not database:
    raise RuntimeError("The walk database could not be made; see the log.")

# --- 3. All of it together ---

factory = unreal.DataAssetFactory()
factory.set_editor_property("data_asset_class", unreal.VaesenNpcMovementSet)
movement = make_or_load("DA_NpcMovement", OUT, unreal.VaesenNpcMovementSet, factory)
turns = []
for name, angle in TURNS:
    turn = unreal.VaesenNpcTurn()
    turn.set_editor_property("animation", clips[name])
    turn.set_editor_property("angle", float(angle))
    turns.append(turn)
movement.set_editor_property("idle", clips[IDLE])
movement.set_editor_property("idle_breaks", [clips[name] for name in BREAKS])
movement.set_editor_property("turns", turns)
movement.set_editor_property("walk", database)
movement.set_editor_property("stops", [clips[name] for name in STOPS])
eal.save_directory(OUT, False, True)
unreal.log("NPC movement set up: %d animations, %s" % (len(clips), movement.get_path_name()))
