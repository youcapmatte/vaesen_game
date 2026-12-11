# NPC movement

How NPCs stand, turn, walk and look at people. Built on 2026-12-11 with Epic's Game Animation Sample (Unreal 5.4) and
Pose Search, the engine's motion matching. Players' characters move as they did.

## What one sees

- **Standing.** A long, breathing idle, and now and then something to pass the time (a shift of weight, a look round),
  never while attending to someone.
- **Turning.** The feet step round, by 45, 90, 135 or 180 degrees, instead of the whole body swivelling.
- **Walking.** Setting off, also to the side or backwards, walking, curving and coming to a stop are separate
  animations, and the one whose pose and path fit best is chosen all the time (motion matching).
- **Looking.** Someone an NPC talks with is looked at, with head, neck and a little of the back. Further than 50 degrees
  to the side the body turns as well, and after two seconds already from 20 degrees.
- **Feet** follow uneven ground, up to 30 cm.

## How it works

Server: `UVaesenNpcSubsystem::TurnNpcs` sets the character's replicated `LookTarget` to whoever the voice director says
it attends to, and turns the actor, at once. `UVaesenNpcBehaviourSubsystem` gives movement input; the movement component
does the rest. `AVaesenBaseCharacter::BecomeNpc` sets its speeds.

Clients: `UVaesenNpcAnimInstance` animates the hidden mannequin, which the MetaHuman follows as for players. It has no
animation Blueprint. Its nodes (`VaesenNpcAnimNodes.cpp`, with the numbers to tune at the top) are, in order:

| Node | Does |
|---|---|
| `FAnimNode_VaesenNpcMotion` | Chooses the animation and blends to it. Holds the body's own heading, which follows the actor's: by a turning animation when standing, smoothly when walking. |
| `FAnimNode_PoseSearchHistoryCollector` | The engine's; remembers the last poses for the search. |
| `FAnimNode_VaesenNpcFeet` | Puts the feet on the ground (`Vaesen.Npc.FootIk 0` turns it off). |
| `FAnimNode_VaesenNpcLook` | Turns head, neck and back to the look target. |

Speeds and animations belong together: the sample walks at 206 cm/s and reaches and leaves that within a third of a
second. `NpcWalkSpeed`, the acceleration and the braking are set to the same, and changing them makes the feet slide.

## The animations

`Scripts/Editor/SetupNpcMovement.py` makes everything in `/Game/Vaesen/Animations/Npc`; its header says which parts of the
(free) sample to copy in first. The sample itself isn't in git. Three things it took a while to find:

- Retarget with the sample's own `RTG_UEFN_to_UE5_Mannequin`. Aligning the skeletons by rule bends the feet down.
- That retargeter has no Root Motion op; without one the root stands still.
- Animations in a Pose Search database need **Force Root Lock**, or the root's movement is counted twice.

`DA_NpcMovement` (`NpcMovement` in the Vaesen settings) says which animation is for what. Without it, NPCs get the
players' animations.

## Testing

| Command | Where | Does |
|---|---|---|
| `Vaesen.Npc.Attend <npc id> [0]` | server | That NPC attends to the nearest player, without a conversation; 0 ends it. |
| `Vaesen.Npc.Movement` | client | Logs what each NPC's body is doing. |
| `Vaesen.Npc.TestDrive [wait]` | server | Puts an NPC by the first player and has it stand, look, turn, walk and stop. |
| `Vaesen.Npc.TestWatch [seconds] [picture every]` | client | Follows it with a camera, logs how much the feet slide and how far off the look is, and takes pictures to `Saved/NpcMovement`. |

In `-game` runs of the editor, run `Module Load VaesenGameEditor` first. Otherwise the faces' animation Blueprint doesn't
compile and the MetaHumans' heads stay at rest, with the neck out of the collar. Play in editor and packaged games don't
have that.

## Not done

- The eyes look straight ahead; only the head is aimed.
- Setting off in quite another direction, the feet slide for up to a second.
- NPCs only walk at one speed, and don't look at players who aren't talking to them.
