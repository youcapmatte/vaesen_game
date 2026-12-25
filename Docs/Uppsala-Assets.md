# Uppsala: assets to find

Everything in the town is a grey block, a flat shape moved by a material, or a sound made out of arithmetic. This is the list of what to find to replace them. The game logic is finished for all of it: where things stand, how they move, when they sound and what every player sees is decided already, so each asset only has to be put in.

Three kinds of work, marked on each row:

- **Drop in**: put the file where the row says, run `Scripts\CreateUppsalaGreybox.bat`, and it is used. No code.
- **Hook up**: a small change by me once the asset is in the project (pointing a class at a mesh and an animation Blueprint).
- **Rework**: the stand-in works a different way (a flat shape moved by a material), so the real asset replaces that part.

Put what you find under `VaesenGame/Content/Vaesen/` in the folder the section names, and tell me the names.

## What to ask of every asset

- Period: Sweden, 1880s. Nothing electric, no motor vehicles, no modern signage.
- Skeletal meshes as FBX or as Unreal assets (5.x). Fab and Marketplace packs are fine.
- Animals and horses: one skeleton per kind, animations in place (no root motion), looping where the list says loop.
- Sounds: WAV, mono for anything placed in the world, stereo only for rain and wind. 44.1 or 48 kHz. Loops must loop without a click.
- Buildings and props: sized in centimetres, pivot at the base.

## 1. Sounds (drop in)

Folder: `Content/Vaesen/Audio/Uppsala/`. The name must be exactly as given. Nine have a synthesised stand-in today; three are **silent until you provide them**.

| Name | What | Now | Notes |
|---|---|---|---|
| `bell_cathedral` | One stroke of a great church bell, with its full ring-out (6 to 10 s) | Stand-in | Strikes the hour: one file is played once per stroke, overlapping |
| `bell_gunilla` | One stroke of a middling bell (the Gunilla bell by the castle) | Stand-in | Rung at 6 and 21 |
| `bell_church` | One stroke of a smaller parish bell | Stand-in | Trinity church and others strike the hour |
| `hammer` | One hammer blow on an anvil | Stand-in | Played a few at a time at smithies, 7 to 18 |
| `whistle` | A steam whistle, 2 to 3 s | Stand-in | Train and steamboat, coming in and setting off |
| `rain` | Steady rain, loop | Stand-in | Follows the player |
| `wind` | Wind, loop | Stand-in | Follows the player; louder with the weather |
| `river` | Water over a weir, loop | Stand-in | At the weirs and the mill |
| `fire` | A forge or hearth fire, loop | Stand-in | Smithies |
| `tavern` | Muffled voices, laughter, a fiddle, heard through a wall, loop of a minute or more | **Silent** | Inns, 17 to midnight |
| `organ` | A church organ heard from outside, loop of a minute or more | **Silent** | The cathedral, at service hours |
| `fiddle` | A lone fiddle, slow and strange, loop | **Silent** | Näcken by the weir, on uncanny nights only |

Sounds that have no place to play yet (hook up, so find them and I add where they are heard):

- Carriage: wheels on cobbles (loop), wheels on dirt (loop), hooves at a walk and at a trot (loops), harness jingle, a horse's snort and whinny, brake creak.
- Train: engine chuffing (loop), wheels on rails (loop), steam let off at the stop.
- Steamboat: paddle or engine thump (loop).
- Cat: purr (loop), miaow, hiss. Dog: bark, growl, whine, panting. Hen: clucking. Pigeon: cooing, a clatter of wings. Rat: squeak.
- Horse, cow, sheep at pasture: whinny, lowing, bleating.
- Birds: jackdaws calling (a flock at roost), ducks, a swan, bats are silent.
- Town beds: a quiet town by day, a quiet town by night, the countryside (loops).
- Doors: open, close, locked rattle.

## 2. The carriage (hook up)

The castle's carriage, hired at the stand by the gate. One horse, a closed cab with room for four inside and a driver's box.

| Asset | What |
|---|---|
| Carriage body | A closed four-seat carriage of the 1880s (a landau, brougham or coupé), open doorways or doors that can stand open, the inside modelled with two facing benches. About 3.2 m long, 1.6 m wide |
| Wheels | Separate meshes (or bones) so they can turn: two large, two small |
| Shafts and harness | Fitted to the horse |
| Horse | A rigged draught or carriage horse (see the horse's animations in section 3) |
| Lamps | Two carriage lanterns, if the model has them: they will be lit at night |

Animations for the player's character (on the project's own skeleton):

- Sit down on a bench, sitting idle (loop), stand up from a bench.
- Climb to the driver's box, driving idle holding reins (loop), driving with a flick of the reins, climb down.
- Optional: being jolted while seated.

## 3. Animals (hook up)

Each animal already knows what it is doing; the model's animation Blueprint reads `Mood` (Resting, Wandering, Watching, Approaching, Greeting, Fleeing, GoingHome), `IsMoving` and `Kind`. A few colour variants of each are welcome: each animal has a number that picks its coat.

| Animal | How many | Animations |
|---|---|---|
| Cat | Many, in yards and streets | Idle sitting (loop), idle lying (loop), walk (loop), run (loop), look round, rub against legs (loop), groom, hiss or arch |
| Dog | Many | Idle standing (loop), sitting (loop), lying (loop), walk, trot, run (loops), sniff, bark, wag, sit down |
| Hen | Yards | Idle, peck, walk, run with wings out |
| Pigeon | Squares | Idle, peck, walk, take off, fly a short way (loop), land |
| Rat | Quays | Idle, sniff, scurry (loop) |
| Horse | Pastures, tethered at inns, and the carriage horse | Idle (loop), graze (loop), walk, trot, canter (loops), shift weight, toss head; for the carriage: walk and trot in harness, stand in harness |
| Cow | Pastures | Idle, graze, walk, trot off, lie down chewing |
| Sheep | Pastures | Idle, graze, walk, run |

## 4. Birds and small flying things (rework)

Today these are flat shapes circling. The simplest replacement keeps that and only swaps the shape for a small textured card or a low model; a fuller one would be a Niagara flock.

| What | Where | Wanted |
|---|---|---|
| Jackdaws | Round the cathedral and the castle, drawing in to roost at dusk | A low-poly bird with a two or three frame wing-beat (a flipbook texture or a vertex-animated mesh) |
| Ducks | On the river in parties | A floating duck, a few colours |
| Swans | On the river in pairs | A floating swan |
| Bats | By the river and the churches at night | A bat silhouette with a wing-beat |
| Moths | Round every lit street lamp | A soft dot or a tiny flipbook |
| Will-o'-the-wisps | Over the meadows on uncanny nights | A glowing light effect (a Niagara system or a soft sprite), pale green-blue |

## 5. Smoke, fire and weather (rework)

| What | Now | Wanted |
|---|---|---|
| Chimney smoke | Ribbons with a noise texture | A tiling smoke texture or flipbook, or a Niagara chimney-smoke system light enough for hundreds of chimneys |
| Forge fire and sparks | A flickering light only | A fire effect and a burst of sparks for the hammer blows |
| Hearth and candle flames | A flickering light only | A small flame flipbook |
| Street-lamp flame | A glowing block | A gas-flame sprite |
| Rain | Streaked sheets round the camera | A rain streak texture, splashes on the ground, and a wet-surface look for the streets |
| Snow | The same, slower | A snowflake texture; later, snow lying on roofs and ground |
| River mist | A sheet over the water | A soft fog-card texture |
| Train and steamboat smoke | None | A thick stack-smoke effect and a white steam puff |
| Sky | The engine's default | Clouds that suit rain and clear weather, stars and a moon for night |

## 6. Things that move (hook up)

| What | Now | Wanted |
|---|---|---|
| Train | Blocks: an engine and three coaches | An 1870s or 1880s steam locomotive with tender, two or three wooden passenger coaches, a goods wagon. Wheels separate if they are to turn |
| Steamboat | Blocks | A small river passenger steamer, about 20 to 25 m, with a funnel and an awning |
| Rowing boats | 55 small shapes that bob | One or two rowing boats and a flat river barge |
| Mill wheel | A turning block wheel | A wooden undershot water wheel, about 5 m across, pivot at the axle |
| Flags, washing, shop signs | Flat shapes that sway | A Swedish flag of the period (the union mark in the canton until 1905), washing on a line, hanging trade signs (baker, shoemaker, smith, inn, apothecary, bookseller) |
| Weathervanes | Not built | A cock and an arrow vane |

## 7. The town itself (hook up, the big one)

The houses are extruded blocks on the real street plan. Replacing them is the largest job and can go quarter by quarter.

| What | How many now | Wanted |
|---|---|---|
| Town houses | Thousands of footprints | A modular kit: Swedish wooden town houses of one and two storeys (plank fronts in red, yellow, grey), plastered stone houses of two to four storeys for the centre, tiled and sheet-metal roofs, chimneys, doors, windows, gateways into yards, plank fences |
| Windows | 53,505 lit panes | A window texture or mesh with a lit and an unlit state (the lighting through the night is already decided per window) |
| Landmarks | Blocks | The cathedral (as it was before the 1885 to 1893 restoration, or after: your choice), Uppsala Castle, the Gunilla bell tower, Gustavianum, Carolina Rediviva, Trinity church, the university's new main building (under construction in the 1880s), the central station, the mills by the river, the bridges |
| Castle Gyllencreutz | Blocks | Its own model or kit, inside and out, when the grey box is approved |
| Street lamps | 410 | A cast-iron gas street lamp, about 3.5 m |
| Trees | 11,718: six poplars from Meadow - Environment Set, four firs from Environment Set and a pine from European Alleys | Birch, lime, elm and oak, with wind, and a winter state if snow is to be used. A few sizes of each |
| Ground | Fieldstone, setts and earth from two packs, matted grass of our own | Still wanted: gravel, ploughed field, mud, river bank |
| Plants | Grass, weeds, ferns, flowers, leaves, bushes, saplings and tall grass as reeds, from four packs | Real reeds and bulrushes, garden bushes (lilac, currant), hedges, ivy |
| Water | Done: runs, with froth at the weirs | Weirs of timber and stone, and quays, to go with it |
| Street furniture | None | Water pumps, horse troughs, hitching posts, barrels, crates, handcarts, market stalls, benches, quay bollards, gravestones and crosses for the churchyards, milestones, railway signals and track |
| Doors | A block that swings | Period doors that fit the kit |

## 8. In what order

If you want the most life for the least searching:

1. The three silent sounds (`tavern`, `organ`, `fiddle`) and better bells: they drop in with no work.
2. The carriage, its horse and the sitting animations: it is how everyone gets about.
3. Cat and dog: the animals with the most behaviour.
4. Trees, street lamps and a ground material set: they change the whole look at once.
5. The house kit and the landmarks.
