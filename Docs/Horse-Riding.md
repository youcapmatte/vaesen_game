# Horse Riding in Vaesen

This describes how riding is built (Unreal Engine 5.8, C++ with the Horse Animset pack), as of the branch `feature/horse-riding`.

**State:** played in the editor on the test map, alone: getting on from both sides, riding at a trot and a gallop, turning, holding the reins and getting off all work, with the mannequin and with a MetaHuman character. Not yet played with two players on a server. See "What is left".

The same rule as everywhere else: **the server decides, clients ask**.

---

## 1. Trying it

1. Open `Content/Vaesen/Maps/Dev/L_RidingTest` and play. A horse stands near the start. On any other map, press **H**: a horse appears three metres in front of the character. Each player has one called horse: pressing H again brings it to where the player is now, unless someone is riding it, and it goes when the player leaves the game. (`SpawnHorse` in the console does the same.)
2. Look at the horse: the card says **Horse / Ride**. Press **E**. The character climbs on from the side it stands on.
3. Ride:

| Key | Does |
| --- | --- |
| W A S D | Points the horse. It trots toward where it is pointed, turning as it goes. |
| Left Shift (held) | Gallop. |
| Left Ctrl | Switches between walking and trotting. |
| Space | Jumps: about a metre high, and as far as the horse is going fast (some three metres from standing, nine at a gallop). |
| E, looking at nothing | Climbs down: on the horse's left if there is room, else its right. |
| Mouse, wheel | Camera, as on foot (first person works from the saddle too). |

Letting go of the movement keys stops the horse. The horse stands while the rider climbs on or off, and doesn't jump then.

---

## 2. How it works

### The player's character stays the player's pawn

The obvious way to build riding is to have the player possess the horse. Vaesen does not, because a lot hangs on the player's pawn being the player's character: the inventory and quick bar, interaction, proximity voice and what NPCs hear, the first and third person camera, the MetaHuman look.

So instead **the horse is carried under the rider**:

- The rider's capsule is the horse's feet. It stays on the ground, under the saddle, and moves as before.
- The horse actor is attached under the rider with its own collision and movement switched off.
- The rider's movement component switches to moving like a horse.
- The rider's body is lifted into the saddle by its own animation, not by moving the mesh.

Getting off undoes all of it and leaves the horse standing where it is.

### The horse: `AVaesenHorse` and `BP_VaesenHorse`

A character without a controller; it stands on the ground by itself. `BP_VaesenHorse` (`Content/Vaesen/Blueprints/Riding`) gives it the pack's horse, saddle and reins and all the animations below. The plain C++ class shows a grey block horse, so the system still works with no art.

It has an interaction component ("Ride") and a box round its body for the player's look to hit. Cameras pass through it.

Its settings, category **Riding**:

- **Movement**: walk 131, trot 310 and gallop 1013 cm/s (the speeds the pack's walk, trot and sprint were animated at, so the hooves don't slide), acceleration, braking, turn rate, and how much speed it keeps in a tight turn. Pointed sideways the horse keeps three quarters of its speed, so a turn at the gallop stays a gallop.
- **Animation**: Horse Locomotion (a blend space), Horse Idle, the Seat Bone (`CG`, the middle of the horse's back) and the rein bones.
- **Rider**: Rider Locomotion and Rider Idle, the four climbs (mount and dismount, left and right), Seat Height, Rider Raise (how much higher the rider's eyes are, for the camera and interaction), the mounted capsule radius and the rider's hand bones.

### Moving like a horse: `UVaesenCharacterMovementComponent`

Every Vaesen character now has this movement component. On foot it is the engine's own. While riding:

- The movement keys say where the rider **points** the horse. The horse turns toward that at its turn rate and only ever drives the way it faces, so it rides in arcs, and pointing it behind itself makes it slow down and come round.
- Top speed is the gait's: a trot, unless Left Shift is held (gallop) or walking is switched on.

- **A jump** is the engine's own character jump (the jump key travels with each movement update, so it is predicted on the rider's machine and checked by the server like a jump on foot), with the mount's numbers: it leaves the ground at the mount's Jump Speed (450 cm/s, about a metre), goes forward at Standing Jump Speed at least (so a jump from standing clears what is in front), and keeps its speed in the air where a character on foot brakes.

The gait keys travel to the server inside each movement update (two spare flags of the engine's saved move). The rider's machine and the server therefore always agree on the speed, and changing gait never causes a correction.

### Animation: `UVaesenRidingAnimInstance`

Horse and rider run the same animation class, written in C++ (no animation Blueprint), each with its own animations of the same shape:

- **Standing:** an idle loop.
- **Moving:** a blend space with **ground speed across** (walk, trot, canter, gallop and sprint samples at the speeds they were animated at) and **turning up** (-1 the pack's left-turn variants, 1 the right). So the horse passes through the canter on its way from trot to gallop, and leans into turns.
- **A jump over those:** one animation on each, at a time the horse sets (below).
- **A one-off over it:** the rider climbing on or off.

The horse works out, once a frame, how fast it goes, how hard it is turning, and where in its stride it is (a phase from 0 to 1). Both blend spaces are sampled at that same place and phase, so:

- the gaits blend foot for foot, and
- the rider's body moves exactly with the horse's.

Two more things come from that state:

- **The seat follows the horse's back.** The pack's rider animations sit still and leave the rest to the horse: its back rises and falls with the stride (up to 30 cm at a gallop) and banks 10 to 15 degrees into a turn at speed. The horse works out where its Seat Bone is this frame, compared with where it rests, and the rider's root is moved and tilted by the same amount. That is what makes the rider lean into a gallop turn.
- **The reins are in the rider's hands.** The reins are a mesh on the horse's skeleton with a bone at each of the rider's ends. Once the rider is seated, those two bones are moved to the rider's hands (the visible body's: the MetaHuman's when there is one). So the reins follow the hands whatever the rider's proportions.

**Jumping.** The pack has a jump animation for the horse and one for the rider at each of four paces (from standing or a trot, a canter, a gallop, a sprint). `Jumps` on the horse lists them, slowest first, each with the speed it is used from and the two moments in the horse's animation when the hooves leave the ground and come back to it. Nothing about the jump is sent over the network for the animation: every machine sees the rider's movement leave the ground, and the horse then

- picks the jump for its speed and starts it just before the take-off (the jump key lifts the horse at once, so the gathering before it is skipped),
- plays the time in the air at the pace of the real jump (its length on flat ground, from Jump Speed and gravity), and waits near the end of it, legs reaching down, if the ground is further away,
- plays the landing when the rider's movement is on the ground again, and blends out into the stride.

Riding off an edge shows the second half of the same animation once the fall has lasted 0.15 seconds. The rider's animation is kept at the same moment as the horse's, and the seat follows the horse's back through the jump as it does in the stride.

The blend spaces are ordinary assets (`BS_HorseRide`, `BS_RiderRide` in `Content/Vaesen/Animations/Riding`) and can be opened and adjusted.

### Getting on and off: `AVaesenPlayerCharacter`

The character has one replicated value, the **mount state**: the horse, the phase (riding or dismounting), the side, when the phase began (server time) and where the rider stood. Every machine makes itself match it.

- **Mounting** needs the character on the ground, riding nothing, and the horse free. The server moves the character to the horse and picks the side the character was standing on. Each machine plays the climb from the moment the server began it, and eases the body in from where the character stood, so there is no snap. Someone who joins later sees the rider already seated.
- **Getting off**: the server checks for room on the left, then the right, and starts the climb down. When it ends, the character is placed exactly where the animation put its feet, facing the way it ended. With no room on either side the character is simply off, in place.
- Just after getting off, character and horse pass through each other until they have stepped apart, because the climb ends closer to the horse than two capsules allow.
- A rider who leaves the game leaves the horse standing. A horse that is destroyed sets its rider down first.

### The rider's animations: retargeting

The pack's rider animations are for the UE4 mannequin. `Scripts/Editor/SetupHorseRiding.py` retargets the ones riding uses (20 of them) to our mannequin's skeleton, into `Content/Vaesen/Animations/Riding/Rider`. A MetaHuman character follows the mannequin as it always does, through the runtime retargeter.

One thing in that script matters: the engine's default retarget puts the rider's root motion on the pelvis. The script sets the root motion step to use the root bone on both sides. Without that the climb looks right on the mannequin but the game can't tell where the rider lands, and a MetaHuman body would be misplaced.

---

## 3. Setting it up again

The pack is in two places:

- `Content/Vaesen/Assets/HorseAnimsetPro` holds what the game uses of it, in the pack's own folder layout: the horse, saddle and reins with their materials and textures, the horse's animations, and the pack's rider mesh (which the retarget rig needs). 61 assets, 107 MB, in git.
- `Content/HorseAnimsetPro` is the rest of the pack as bought (about 430 MB). Git ignores it. Nothing under `Content/Vaesen` refers to it, so the game works without it. Only retargeting reads it, for the pack's rider animations.

To use another asset from the pack, move it in the editor's Content Browser to the same place under `Content/Vaesen/Assets/HorseAnimsetPro` (the editor moves what it depends on only if you move those too; check its Reference Viewer).

`Scripts/Editor/SetupHorseRiding.py` makes everything under `Content/Vaesen/Animations/Riding` and `BP_VaesenHorse`, and can be run again. Without the bought pack in `Content/HorseAnimsetPro` it skips the retargeting and keeps the rider animations that are there. With the editor open:

```
python -I Scripts/Editor/RunInEditor.py Scripts/Editor/SetupHorseRiding.py
```

Then save all. Project Settings > Vaesen > Riding > Horse Class says which horse `SpawnHorse` brings.

---

## 4. What is left

**To check:** two players on a server (what the other player sees of a climb, a ride and a jump); getting on and off beside a wall; jumping onto and over things (the jump has only been tried on flat ground).

**Known rough edges:**

- The horse's head and rump reach further than the rider's capsule, so they can pass through walls.
- The rider gets on wherever the animation starts, beside the saddle; the body is eased there from where the character stood, over 0.4 seconds.

**Not built:**

- Whose horse it is, stabling, and remembering horses between sessions. Any player can ride any horse.
- A horse that does anything by itself (follow, wander, shy at vaesen).
- Stamina, riding in combat (the pack has rider animations for weapons).
- A long fall on horseback costs nothing, and the horse holds one pose all the way down.
- Hoof sounds, and a gait indicator on screen.
- Input actions for the gait keys: they are plain keys for now (Gallop Action and Walk Action on the player character override them).
