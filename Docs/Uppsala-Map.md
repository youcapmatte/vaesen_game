# Uppsala

`L_Uppsala` is a grey-box of Uppsala in the 1880s, five kilometres across, built by script from map data, with Castle Gyllencreutz standing in it. It is each guild's own world: one server runs the castle and the town round it for one guild (world `gyllencreutz`, kind `GuildHub`, in `Sessions:Worlds`). Players arrive in the castle's hall and walk or ride out of the gate into town.

Until 17 December 2026 the castle and the town were two maps on two servers, the town shared by everyone. When the game stopped being an MMO that split had no purpose left, and they became one. Mysteries are still maps of their own, travelled to by carriage.

## Building it

```
python -I Scripts\Uppsala\FetchUppsalaData.py     once: fetches the map data (about 18 MB, not kept in git)
Scripts\Uppsala\MakeGroundSurfaces.ps1             once: the ground's surfaces, from two Fab packs and one of our own (not kept in git)
Scripts\Uppsala\CopyTrees.ps1                      once: the trees, from one of the same packs (not kept in git either)
Scripts\Uppsala\CopyPlants.ps1                     once: grass, flowers, bushes, reeds and most trees, from five packs (not kept in git either)
Scripts\Uppsala\CopyWater.ps1                      once: the ripples and froth of the water, from another (nor this)
Scripts\BuildEditor.bat
Scripts\CreateGyllencreutzGreybox.bat             with the editor closed: the castle's level
Scripts\CreateUppsalaGreybox.bat                  after it, also with the editor closed: the town, with the castle put into it
```

`CreateUppsalaGreybox.bat` runs two steps:

1. `Scripts/Uppsala/BuildUppsalaData.py` (plain Python, a few seconds) works the town out and writes it to `VaesenGame/Data/Uppsala/build/`, with `preview.png`: the town from above, to look at without the editor.
2. `Scripts/Editor/CreateUppsalaGreybox.py` (headless editor) builds the map from that. Re-running replaces everything it made (tag `greybox-uppsala`) and leaves what was added by hand.

`python -I Scripts\Uppsala\RenderMeshes.py out.png 250 20 130 334 -1314 town` draws meshes from the air, also without the editor (not the castle, which is a level of its own).

## What is in it

| | |
|---|---|
| Terrain | A landscape, 2.5 m between points, from a 30 m satellite terrain model with roofs and trees filtered out. Castle hill, the ridge and the river valley are there; small rises are not. See "How true the terrain is". |
| River | Fyrisån in its bed of today, at three levels with the two weirs between them, running south. Nothing stops a player from walking into it. See "The water". |
| Ground | Fieldstone in the streets, squared setts on the squares, earth on roads and yards, grass in parks and fields. Where each goes and in what colour comes from two pictures of the whole map. See "The ground". |
| Streets | Inside the town of 1880 today's streets, which are the straight grid of 1643. Outside it dirt roads: the streets of today bent into tracks (see "Not as it was"). |
| Bridges | Haglunds bro, Jernbron, Dombron, Nybron, Västgötaspången, Islandsbron. Later bridges are left out. |
| Landmarks | 35 buildings that stood then and stand now (cathedral, castle, Gustavianum, University Hall, Carolina Rediviva, the station of 1866, student nations...), each on its real outline, plus the asylum at Ulleråker and the Akademiska hospital as plain blocks. All can be entered. |
| Houses | On the outlines of today's buildings. Every one in the old town that is large enough, rectangular and by a street can be entered, and a few in the outer town: 469 in all. |
| Trades | 193 inns, taverns, smiths, shops, offices and institutions, each in a house that can be entered, with its name over the door. |
| Farms | 10 around the town, each a house and a barn that can be entered, and a shed. |
| People | 209 round Stora torget, each with a home and a week of their own. See "The people". |
| Places | 527 that can be entered, with rooms and furniture, all of them in a register. See "The places". |
| Chimneys and smoke | 668 chimneys; 369 of them smoke, and so do the castle's. All the smoke is one mesh of ribbons that its material (`M_UppsalaSmoke`) turns to the eye, sways and fades: no particles, nothing on the server. |
| Birds | 18 flocks (about 530 birds) over the churches, Castle Gyllencreutz, the town and the fields. One mesh; its material (`M_UppsalaBirds`) flies each flock in a circle and beats the wings. |
| Castle Gyllencreutz | In the south-eastern part of the old town, between the river and the railway, gate to the south: the level `L_Gyllencreutz`, put into the town. See "The castle in the town". |

What the town of the 1880s was is in `Scripts/Uppsala/uppsala_1880.json`: its outline, the landmarks, the bridges, the trades, the farms, where the castle stands. Change it there and build again.

## The places

Every building that can be entered is a place of a kind (bakery, police office, professor's home, workers' tenement: 95 kinds) with its rooms and their furniture. `Scripts/Uppsala/town_places.py` lays them out when the town is built.

- **What there is to choose from** is in `Scripts/Uppsala/places_1880.json`: the kinds (who owns it, who works there, the hours, the rooms), the rooms (what stands in each) and what share of the ordinary houses in each part of the town are which sort of home. Which trade is which kind is in `uppsala_1880.json`. The shapes of the furniture are in `furniture.py`: coloured blocks until there are models.
- **The register** is `VaesenGame/Data/Uppsala/places.json`, in git, one place a line: `id`, `kind`, `name`, `street`, `near`, `door`, `outside` (where one stands before the door), `yaw` (the way the front faces), `locked`, `hours` (from, to), `posts` (who works there and how many), `homes` (which rooms make a household's home, how many it sleeps) and `rooms`. A room has the room it is entered from, and `spots`: where somebody works, sits or sleeps, at which thing, facing which way. Positions are centimetres in `L_Uppsala`. `tag`s are the mystery engine's own words.
- **To read it**: [Uppsala-Places.md](Uppsala-Places.md), made at the same time, lists every trade with its street and counts the homes.
- **Each piece of furniture** and where it stands is in `Data/Uppsala/build/things.json` (not in git), for models to take the blocks' place.
- **To check it**: `python -I Scripts\Uppsala\CheckPlaces.py`. **To look at one from above** without the editor: `python -I Scripts\Uppsala\DrawPlace.py out.png bageri-osterberg`.

An `id` is made of the name, and an ordinary house's name of its street and a number: they stay the same as long as the trades and the map data do. Adding a trade can take a house that was a home, and number its neighbours anew.

**The light indoors** is a lamp for every seven metres or so of a house (`AVaesenFlameLight`, `bIndoors`): by day it stands in for the daylight the painted windows do not let in, by night it is dimmer and warmer. The outer walls stop it, and it is out beyond some 40 m. After changing them, run `BuildUppsalaData.py` and `Scripts\RemakeLamps.bat`: half a minute, against twenty for the whole map.

Only ground floors have rooms. The people round Stora torget live by the register (see "The people"); the rest of the town is still empty. There are no marks in the map for a mystery's NPCs to find (`place:<id>`).

## The people

212 grown people live round Stora torget, in 113 homes, two hotel and inn rooms and one on the street; 104 of them work in one of the quarter's places. The cathedral, just outside the quarter, is reckoned in because they go there on Sundays. They are listed in [Uppsala-Residents.md](Uppsala-Residents.md). [Uppsala-Occupations.md](Uppsala-Occupations.md) has them by what keeps them occupied, with every occupation the town has a post for (`list_occupations.py`, run last). All are invented, and so are their days: what is in `residents_1880.json` is judgement, not from sources.

**Making them**, in this order, all without the editor and without rebuilding the map:

```
python -I Scripts\Uppsala\BuildUppsalaData.py      the town and its streets
python -I Scripts\Uppsala\town_ways.py             where one can walk (about 45 s)
python -I Scripts\Uppsala\town_people.py           who lives where, and everybody's week (about 16 s)
python -I Scripts\Uppsala\GivePersonalities.py     a personality for each, from the mystery engine's CaseLab, without a language model
python -I Scripts\Uppsala\town_people.py           again: sociability and drinking decide the evenings
```

- **What there is to choose from** is in `Scripts/Uppsala/residents_1880.json`: the quarter, names, ranks, trades, who lives in, errands, evenings.
- **What the game reads** is `VaesenGame/Content/Vaesen/Data/Uppsala/ways.json` and `residents.json`, staged as loose data (`DirectoriesToAlwaysStageAsUFS`). The personalities are in `VaesenGame/Data/Uppsala/personalities.json`; the game does not read those yet.
- `GivePersonalities.py` needs CaseLab, which is on branch `feature/npc-personality` until that is merged.
- **Days like nobody else's:** ten of them (homeless drunk, beggar, gambler, colonel's widow, rich housewife, eternal student, lamplighter, rag and bone collector, newspaper seller, street preacher) have a day of their own, written as steps under `characters` in `residents_1880.json`: from hour, to hour, what, where. Another one is another few lines there. They stand at the spots `street/<place>-1` and `-2` beside each door and `street/lamp-<n>` at each street lamp, which `town_ways.py` finds. The lamplighter's round is 26 of the quarter's 72 lamps; the lamps light by themselves.
- `town_people.py --check` only checks: nobody in two places, no spot taken twice, nobody at work before the doors open, nobody in bed for more than twelve hours, nobody with a trade who does not work at it.

**In the game** (`UVaesenResidentSubsystem`, server only, settings in `DefaultGame.ini` under `[/Script/VaesenGame.VaesenResidentSubsystem]`):

- Everybody is always somewhere by the clock: at a spot, or so far along the way to the next. Reckoning all 209 takes under 2 ms, once.
- Only those near a player have a body: within 65 m out of doors, 22 m indoors, at most `MaxBodies` (24). A body appears and goes out of sight where it can, walks the way itself, keeps to the right, and opens, unlocks, shuts and locks the doors it passes. One that gets stuck for some seconds is moved to its next point, and the log says where.
- Those asleep, and those gone out of the quarter, have no body.
- They look at a player who comes close. They are bystanders (`AVaesenBaseCharacter::IsBystander`): the NPC director is not told of them and they do not talk.
- Where they are drawn they do with less far off (`AVaesenPlayerCharacter::TendBystander`): fewer animation steps, less detail, no hair shadows, no face rig. This is needed, not a nicety. With `Vaesen.Residents.Spare 0`, six people indoors took the graphics card from 13 to 195 ms a frame on an RTX 2080; the likely cause is the strand hair filling its memory.

**To test**, in the server's console (not in Shipping):

| Command | |
|---|---|
| `Vaesen.Residents.List [text]` | Who is where, for everybody with that text in their name, trade or whereabouts |
| `Vaesen.Residents.Test all [part] [parts] [quit]` | Walks somebody from the street into every room of every place |
| `Vaesen.Residents.Watch <minutes> [quit]` | The player stands on the square; then says how everybody got on |
| `Vaesen.Residents.Blind 1` or `2` | Breaks the doors, or the finding of ways, to see that the test notices |
| `Vaesen.Residents.Weekday 0-6`, `.Bodies N`, `.Spare 0` | Monday is 0; the most bodies; no savings in drawing |
| `Vaesen.World.HourPasses 1` | An hour told with `Vaesen.World.Hour` runs on from there |

**Tested on 25 December 2026**: all 769 rooms of the 35 places walked to from the street, none failed and nobody helped on; with the doors broken, 39 of 39 were stuck in the one place tried. Watched for eight minutes on a Wednesday morning and at the end of the service on a Sunday: nobody got stuck.

**Measured** the same day at 2560 x 1440 (52% drawn), RTX 2080, uncooked editor build with the server in the same process. Milliseconds a frame, one or a few runs of some seconds each:

| | With people | Without |
|---|---|---|
| Stora torget, Wednesday 9:24, about 9 bodies | 15.4-16.6 | 12.2-13.4 |
| In the cathedral during the service, 24 bodies | 21 | 12 |
| Outside as the service ends, 24 walking at once | 18-26 | 15 |

What is left out:

- They stand where they would sit or lie: there are no such animations. They wear the MetaHuman's underwear until there are published clothes for them.
- There are no children.
- Four of the quarter's 39 places have no way in: `fiskhandel-vid-fyristorg`, `akademikvarnen`, `kvarnbron-1`, and `norrlands-nation`, whose door opens on a closed yard (a fault in the layout of the places). A few back rooms are also cut off: the chamber of Apoteket Kronan, the workshop side of Apoteket Lejonet, and a kitchen and chamber at Tobakshandel Wahlström.

## Not as it was

- **What is where indoors is made up.** The rooms, their furniture, the opening hours and how many work in a place are a judgement of what was usual, not taken from sources. Many houses are too large, being today's: a shop has several tenants' homes behind it because of it.
- **Addresses.** Streets have today's names; those plainly named later are left out by judgement (`laterStreets`), others may have slipped through. House numbers are invented.

- **The town is bigger than it was.** The Uppsala of the 1880s ended at `townBoundary` (about 0.8 km from Stora torget). On Mattias's wish (2026-12-07) an outer town stands beyond it: today's houses and streets, houses of a house's size only, every one out to 1,250 m from the centre and thinning to none at 2,050 m (`outerTown` in `uppsala_1880.json`). Its streets are dirt roads. The map grew from 4 to 5.04 km a side for it (the same 2017 landscape points, 2.5 m apart).
- **Castle Gyllencreutz** is invented. It stands inside the town but off its middle, about 630 m from Stora torget and 2-3 minutes on foot (before 24 December 2026 it stood west of the town, more than 5 minutes away). Today's streets end at a lane round its fence (`end_roads_at`), and 61 small houses that are on no map fill the bare ground in the quarter round it (`small_houses`, `quarterMeters`).
- South of the Sävja's mouth the map data has the Fyris only as a line: it is drawn 30 m wide there.

- **Roads.** The straight streets and square crossings of the centre are right: the town was laid out so in 1643, and its main streets ran on as straight country roads. The outer town is today's suburbs, so its roads and the houses along them are bent together by one soft field of shifts (`bend_outer_town`, `outerTown.bend`); dead-straight stretches over 150 m went from 37% of its roads to 1%, square corners from 55% to 28%. Roundabouts and second carriageways are undone (`undo_motor_traffic`), and all roads have worn edges and cut corners.
- **Ordinary houses are not those of the 1870s.** They stand on today's outlines: 697 in the old town, half of them over 420 m² and a third over 600 m², 269 of them so large or crooked that they have a flat roof. Then the blocks were yards: a house or two of one or two storeys to the street, many of them wooden, with sheds and stables behind. Their storeys here are chance (up to three near the centre). The landmarks are the real buildings.
- **The trades' names** are invented, apart from those marked "(real)", and none stands where it stood. The Freemasons' lodge is a guess that there was one.
- **The terrain is coarse.** Lantmäteriet's height data would be far better; it needs an account.
- **River levels** (4.6, 2.6 and 0.7 m) are approximate.

## How true the terrain is

Checked on 24 December 2026 against a second model (EU-DEM) and the few real heights found. The shape is right: hills, ridge, valley and river lie where they should, at true scale. The heights are estimates.

The terrain model sees roofs and treetops, so it reads too high, and not equally everywhere. `sourceError` in `uppsala_1880.json` says what is taken off: 3 m on open land (Ärna airfield and Lake Mälaren), 7 m in built-up parts (the central station, 7 m above the sea), 6 m more in woods (fitted over the map). Before that day 6.9 m was taken off everywhere, which left the hills and the open land 3 to 5 m too low.

- The town rests on one real height, the station's. Others would show whether 7 m is right elsewhere.
- Castle hill is some 43 m high here, and probably some metres too high: part of the castle's own building is in it.
- The model does not know the river. Its levels are given (`riverLevels`), and the ground within 150 m is eased down to it (`BANK_M`, `BANK_SLOPE`, `BANK_RISE`).
- It is today's ground, not that of the 1880s.

## The ground

`M_UppsalaGround` is made by `ground_material` in `CreateUppsalaGreybox.py`. It reads two pictures of the map, 1.2 m a pixel, that `BuildUppsalaData.py` paints: `ground.bgra`, the colours, and `ground_made_of.bgra`, how much fieldstone, setts and earth there is (the rest is grass; the table is `MADE_OF`). The material does the rest itself:

- Edges wander by up to about a metre, and where two surfaces meet the higher stones and grains show through, so no road ends in a line.
- The rows of stones follow the grid of the old town (`streetsRun`, worked out from the streets). In a street that runs another way they lie askew.
- Earth and grass are laid twice, turned and at two sizes, and every surface gives way to its average colour from 15 m on: otherwise it repeats in rows, and makes a weave from the air.

After changing a colour, `MADE_OF` or the material, run `BuildUppsalaData.py` (if it was that) and `Scripts\RemakeGround.bat`: half a minute, and the map is not touched. `TINTED` says how much of each surface's colour is the map's, and how light.

**The surfaces are not in git.** The repository is public, and the packs' licence lets the game use them, not the repository hand them on. A checkout without them has holes in its ground: before packaging from a new worktree run `MakeGroundSurfaces.ps1` and `RemakeGround.bat`, or copy `Content/Vaesen/Maps/Uppsala/Surfaces` from one that has them. A town built without them gets the painted picture alone, and the log says so.

The surfaces cost no more than a painted ground: one view drawn with each in turn on 24 December 2026 differed by 0.1 ms, within what the measurement wavers.

Still missing: kerbs, gutters and wheel tracks; ground that is wet from rain or white from snow; grass that stands up. The path from the castle's gate is still a plain grey-box slab, as it belongs to the castle's level.

## The plain and what lies beyond

- **Fields.** `paint_fields` lays the country out in blocks and strips, as after the land reforms, with a grassy ditch between strips: ley, stubble, winter rye and ploughed clay. Each is a colour of its own (`C_FIELDS`), which also says what grows. Within some 1,300 m of the centre, among the houses, it is grass only. The strips are drawn by lot, not after old maps.
- **Islets** of rock with a few trees stand in some of the fields (`islets`); the rock itself is not there yet.
- **Beyond the map** a mesh without collision, `beyond`, carries the plain on to wooded ridges ten kilometres off (`build_beyond`). It is only to be looked at. Without it the world ended in a dark blue band.

## The trees

11,718 trees stand where `town_life.py` puts them: in woods (`wood`: pine and spruce, birch and aspen at the edges and in glades), parks, graveyards and yards, and along the river (`trees_by_the_river`). Each is a conifer or a broadleaf tree, and `trees` in `uppsala_1880.json` says which models a kind may have and how high they are. A tree gets one by lot among those that suit its height. The broadleaf trees are six poplars from Meadow - Environment Set, whose pale bark passes for birch and aspen; the conifers are four firs from Environment Set and European Alleys' pine. (The Scots pine of the Kite demo was tried: from afar it is a black slab.) A model marked `"spare"` is used only when none of the others is on the computer.

- All trees of a model are one actor (`PlaceMany`) and stop nobody. What players walk into is a thin post inside the trunk, in the houses' meshes: when trees move, those must be built again (`CreateUppsalaGreybox.bat`).
- **Autumn is in the packs' own materials.** `turn_with_the_year` puts a node called LateOctober into them, which gives every tree and bush a colour of its own between yellow-green and russet. It changes the copies in this project, and is done again on every build.
- The poplars' picture of leaves is never streamed (`never_stream`): the far models do not tell the engine how sharp a picture they need, and blurred, each spray of leaves is a slab.
- Nanite was tried on the earlier broadleaf trees: dearer, and thinner from afar.
- **They are not in git**, for the same reason as the ground's surfaces, but the map asks for them: before packaging from another checkout run the copy scripts under "Building it" and build the map, or copy `EuropeanAlleys`, `KiteDemo`, `MegascansMeadowPack`, `Meadow_Environment_Set`, `Environment_Set` and `WaterMaterials` in `Content` from one that has them.

- The firs keep their own far card, a picture on one plane, which makes a wood affordable. The pack's materials have the same names as the meadow's, so `evergreen` keeps autumn off them.
- A material that is not marked for instances is drawn in plain grey in the game, and only the log says so. `plant_mesh` marks them.

Still missing: lime and elm; bare trees for winter; avenues.

## What grows

`town_plants.py` works out where; `GROWS` in `CreateUppsalaGreybox.py` says what, how much and how large. It is the end of October: the grass is half straw, a few flowers are left, and leaves lie under the trees.

- **Grass, weeds, ferns, flowers, fallen leaves** are grown by the engine round whoever looks (landscape grass), out to 25 to 120 m, and never on a server. Two pictures of the whole map (`plants_a`, `plants_b`) say how thickly each of six kinds stands: meadow, lawn, wood, wayside, field, leaves. The last dozen metres to the river are meadow, whatever lies behind.
- Grass takes after the colour of the ground it stands on, by the same LateOctober node as the trees: a lawn stays green, the rest is straw.
- **The ground under it is drawn as matted grass** (`MakeMattedGrass.py`, ours). Seen along the ground, tufts close up; seen face on, as on a slope, what is between them shows, and it used to be bare soil.
- **11,486 bushes, 38,453 clumps of reeds, 2,106 young spruces and 572 saplings** stand in the map itself, in squares of 500 m. By the river they stand thickest where there are no houses (`quay` in `town_plants.py`).
- Each square is loaded by the size saved with it. Until 25 December 2026 that size was nothing, at the middle of the map, so no bush or reed was ever loaded in the game away from the castle. `PlaceMany` now works it out, and refuses to go on without one.
- The models are from Megascans Meadow Pack, Open World Demo Collection (Kite), European Alleys and Meadow - Environment Set. `plant_mesh` mends them: cut-out pictures that keep their fullness far away, and no crossed cards from afar.
- `Scripts\RemakePlants.bat` changes only this and the trees, in half a minute. The game grows only what was saved with the landscape (`learn_grass`), so changing the material alone is not enough.
- The noise that thins the grass is read as a colour: its middle value is 0.13, not 0.4. `let_grow` allows for it.
- Judge it in the game with `Vaesen.Look.Test` (below), once its shaders are ready: until then grass is grey chequers.

- The engine's light from the sky takes a crown for a solid lump, which made the woods pitch dark. `let_light_through` leaves trees and plants out of it.

Still to do: the lawns are thin where they meet a street, the graveyard's lawn is blotchy, the reeds are really tall grass, and deep shade in the woods is still very dark.

## The water

`shape_shores` in `BuildUppsalaData.py` lays the surface flat at each level, lets it fall at the two weirs, and gives the ground at its edge the slope that makes a smooth shore between points 2.5 m apart. `water_material` in `CreateUppsalaGreybox.py` is its look: Unreal's single layer water, brown and clear for about a knee's depth, with ripples that run the way the river does (`flow.bgra`, from the direction the map data draws it), wind and rain on top from the town's weather, froth below the weirs. The ponds only have the wind's ripples.

- `Scripts\RemakeWater.bat` changes only the look.
- The ripples come from **"Water Materials" by tharlevfx (CC BY): the game's credits must name it.** Without the pack the water is built flat and still.

Still to do: the weirs are only falling water, with no timber or stone behind it, and the town's quays are bare earth banks.

### How fast it is

`Vaesen.Look.Test <file> [wait] [settle]` in the console (not in Shipping) looks from the places in a file, one on a line (`name x y z pitch yaw | commands`), writes a picture of each to `Saved/Look` and says in the log how long the graphics card and the whole frame took, and at what size. Run it with `t.MaxFPS 0` and `r.VSync 0`.

Measured on 25 December 2026 (RTX 2080, i7-9700K, the game alone, nobody else in it, 2560 x 1440, high, 52% drawn and scaled up; 60 frames a second allow 16.7 ms):

| From | Graphics card | Its slowest twentieth | Whole frame |
|---|---|---|---|
| In a wood on the ridge | 14.8 ms | 17.4 ms | 16.0 ms |
| In a wood in the south-west | 14.7 ms | 16.6 ms | 15.2 ms |
| Stubble | 12.7 ms | 15.5 ms | 13.7 ms |
| Winter rye | 12.7 ms | 14.4 ms | 14.3 ms |
| Ley | 12.7 ms | 15.3 ms | 13.9 ms |
| Meadow | 15.0 ms | 18.0 ms | 15.9 ms |
| A country road | 11.0 ms | 12.6 ms | 13.5 ms |
| A park | 13.8 ms | 18.1 ms | 15.3 ms |
| A lawn | 14.4 ms | 16.2 ms | 14.9 ms |
| The graveyard | 14.8 ms | 16.8 ms | 15.4 ms |
| A yard in town | 10.6 ms | 12.5 ms | 13.3 ms |
| By a bridge in town | 11.7 ms | 16.1 ms | 13.5 ms |
| A paved square | 8.4 ms | 10.1 ms | 12.7 ms |
| Beside the castle | 9.9 ms | 11.6 ms | 13.7 ms |
| The river bank | 13.2 ms | 16.5 ms | 14.6 ms |

The slowest twentieth of whole frames took 18 to 52 ms: single frames are late. Another Unreal program was at work on the computer in between and may have had a part in that; the river bank had 19 to 27 ms when nothing else ran.

From the castle's door and tower the graphics card needed 8 to 12 ms, but whole frames took 12 to 19 ms: there the processor is what holds it back. The walk test, with the server on the same computer, passed at 17 to 29 ms a frame outdoors, also the processor's time (its window was 500 lines high). None of this has been measured in a packaged game, which spends less on the processor.

Earlier figures here (17 to 19 ms at 1920 x 1080) were wrong: the game had drawn a much smaller window. Always read the size in the log.

`UVaesenGraphicsSubsystem` chooses the quality the first time the game starts on a computer: it lets the engine measure the graphics card, and sets the level and how much of each frame is drawn before it is scaled up. An RTX 2080 gets high and 52% at 1440 lines; without it the game would start at epic, at 30 ms by the river. It chooses once (`Choice` in `[Vaesen.Graphics]` of `GameUserSettings.ini`); after that the settings are the player's. What other cards get is reckoned from the RTX 2080's figures and has not been tried.

## In the game

| | |
|---|---|
| `AVaesenDoor` (`World/VaesenDoor.h`) | Opened and shut by interacting; "Locked" when locked. The server decides; untouched doors cost it nothing. |
| `AVaesenPlaceLabel` (`World/VaesenPlaceLabel.h`) | A name over a place, shown within its range; the second line from half of that. Clients only. |
| `AVaesenTravelPoint` by the carriage inside the castle's fence | Standing there for four seconds travels to Gruvbo. |
| `AVaesenCarriageStand` (`World/VaesenCarriage.h`) | Outside the castle fence, on Stora torget and at the station. Interacting brings a carriage of the player's own; taking another sends the old one away. |
| `AVaesenCarriage` | Interact with the driver's box to drive: the player possesses the carriage (forward goes, the view steers while it rolls, left and right turn the view, jump steps down and gives the character back). Interact with the cab to sit inside (four seats; passengers keep their character). Up to 13 m/s, a horse's gallop. Left empty for ten minutes it goes. |
| `AVaesenAnimal` (`World/VaesenAnimal.h`) | Cats and dogs about the streets, and a dog, cats and hens on every farm. Each has a temperament from its seed (bold, friendly, curious, lively) and remembers players: calm company wins its trust, running at it loses it. Shy ones run, friendly ones come over; a carriage at speed scatters them. The server decides; nobody can touch or harm them. |
| `UVaesenGreyboxLibrary` (editor) | Makes a static mesh from a `.vmsh` file and a texture from raw pixels. |

Everyone arrives in the castle's hall.

## The castle in the town

`L_Gyllencreutz` is still a level of its own, so the castle can be opened and worked on by itself. `CreateUppsalaGreybox.py` puts it into `L_Uppsala` as an embedded level instance: when the game is cooked its actors become the town's own.

- **Only for working on it.** The castle level's ground, sun, sky, fog and player start are marked "main world only". They are there when the level is opened by itself, and are left out in the town, which has its own.
- **The ground.** The town's landscape is level inside the castle's fence, with the top of the hill left open: the castle has a slab there, and the dungeon under it.
- **What is loaded.** The server has everything. A client always has the houses, trees and windows of the whole town (20 MB of meshes) and the castle's walls, floors and stairs, so the town is seen from the tower, the castle from the town, and nobody falls through a floor that is not there yet. Doors, lamps, names, animals, sounds, and the castle's dungeon, lamps and signs are loaded within about 250 m of the player.
- **Starting twice.** On a client, what is loaded near the player is put away when they leave and its `BeginPlay` runs again when they come back. Bind events there with `AddUniqueDynamic`, or the game stops for seconds in Development builds (the pickup in the hall did).
- **Start-up.** The castle is loaded a moment after the map. The server waits for it before anyone is let in (`AVaesenGameModeBase::StartPlay`), and the castle's people are placed after that.
- **After a change to the castle** by hand or by script, build the town again if the hill, the fence or where players arrive has moved. Other changes are picked up when the game is cooked.

`Vaesen.GuildWorld.Test 30` in a client's console (not in Shipping) walks the player from the hall down the stairs, out of the gate and along the road, logs each stop, takes pictures of it and of the views to `Saved/GuildWorld`, and looks from far away and from the hall twice. Wait a minute between runs on one server: a client that was killed leaves its character standing in the road until it times out. It ends with PASSED or FAILED in the log.

**Measured on 17 December 2026** (Linux Development server in Docker, held to 2 CPUs of an i7-9700K, nobody connected):

| Server | Memory (RSS) | Of one core |
| --- | --- | --- |
| The castle alone, 0.10.0 | 445 MB | 5% |
| The town alone, 0.10.0 | 443 MB | 4% |
| The two as one | 448 MB | 6-7% |

Most of the memory is the engine, so one server for both costs what one of them did. Animals far from every player do not think (`AVaesenAnimal::Think`).

## What makes it alive

All of it is the same for every player, and none of it costs the server anything worth counting: the hour and the weather are worked out on each machine from the world's clock and the weather's time (`AVaesenTownAmbience`, `VaesenTownLife.h`), and told to the materials through one parameter collection (`MPC_UppsalaTown`: Night, Late, Smoke, Mist, Roost, Uncanny, Rain, Snow, Wind). `Scripts/Uppsala/town_life.py` decides where everything is.

- **The hour.** Bells strike it (the cathedral, the parish churches); the Gunilla bell is rung at 6 and 21. 410 gas lamps light at dusk, with moths round them. 53,505 windows light of an evening and go dark one by one through the night. Chimneys smoke most at breakfast and at supper. Mist lies on the river at dawn. The jackdaws draw in to their towers at dusk, and bats come out.
- **Trades.** Smithies ring with hammering by day and glow with the forge; inns have a lantern over the door, voices inside of an evening and horses tied up outside; the cathedral's organ is heard at service hours.
- **Things that move.** A train comes through the station every 11 minutes and stops a minute; a steamboat comes up to the harbour and goes back; the mill's wheel turns; boats rock at their moorings; flags, washing, shop signs and the trees move with the wind.
- **Animals.** Cats, dogs and hens in the yards, pigeons on the squares, rats on the quays, ducks and swans on the river, horses, cattle and sheep at pasture (`AVaesenAnimal`).
- **Weather.** Rain (snow with `bWinter`), fog and wind come and go, the same for everyone. The server sends one number for it (`AVaesenGameState::GetWeatherTime`). The guild's world goes by real time (UTC), so every guild has the same weather, also after a restart. A map a mystery is played in (one with a line in `Cases`, `DefaultGame.ini`) has its own, from the name of its game session. `Vaesen.Weather.Falling 1` in the console makes it rain on your own machine, `-1` gives the weather back.
- **Roofs.** Rain and snow are sheets round the camera, so they know nothing of houses. While either falls the ambience traces down on to every 25 cm square within 16 m of the camera and keeps the heights in a small texture; their materials leave out what is below. It works for anything that does not move and blocks Visibility. `Scripts/RemakeWeather.bat` makes just those two materials again.
- **What should not be there.** Some nights, in the small hours: lights over the meadows, and a fiddle by the weir.

The time of day is the real one. Every server has a region (`ServerRegion` in `DefaultGame.ini`, always Europe for now; `-ServerRegion=` on a server's command line), and every map without a mystery keeps that region's time, so it is the same hour for every guild:

| Region | Time | Summer time |
|---|---|---|
| `Europe` | Central European, UTC+1 | last Sunday of March to last of October |
| `NorthAmerica` | Eastern, UTC-5 | second Sunday of March to first of November |
| `Asia` | UTC+8 (Singapore, China) | none |
| `Oceania` | Sydney, UTC+10 | first Sunday of October to first of April |

A mystery's map keeps the mystery's own clock. The sun does not follow the season: it is always October, up from 7 to half past five. Injuries in the castle and the town heal and worsen at the pace they had before, as if a day took two hours (`MinutesPerSecondInRealTime`). `Vaesen.World.Hour 12` in the server's console (or the editor's) holds the time there for testing, `-1` lets it go. The code is `AVaesenGameState` and `VaesenServerRegion`.

What to find to replace the stand-ins is in [Uppsala-Assets.md](Uppsala-Assets.md).

## Not built yet

- The landscape is one actor. It can be split for streaming in the editor (Landscape mode > Manage).
- People outside the quarter round Stora torget, and talking with those in it.
- Fences, street furniture, weathervanes.
- The inns' voices, the organ and Näcken's fiddle are silent until there are recordings (`tavern`, `organ`, `fiddle`).
- Snow only falls: it does not lie.

## Not verified

- The rooms have been looked at in pictures from the editor (`PHOTO_VIEWS=room` and `front`, `Scripts/Editor/PhotographLevel.py`), and `CheckPlaces.py` and the layout's own test say that every room can be walked to. Those round Stora torget have been walked through in the game by the residents' test. No player has walked through them, seen them by night, or measured what the 2,427 lamps cost to draw.
- The residents have run in the packaged 0.11.0 (26 December 2026: Linux server in Docker, Development; one packaged Windows client joined; the 209 people of that release, not the later ten). The server finds their files. `Vaesen.Residents.Test all 0 6` on it: 6 places, 135 rooms walked to, nobody failed. The client sees them stand and walk on Stora torget. Not tried: several players at once, a whole day, a server on AWS, and nobody has played with them. Whether the walking looks smooth has only been judged from still pictures.

  | On the packaged server | One processor core | Memory |
  |---|---|---|
  | nobody joined | 7% | 798 MB |
  | one player, no residents | 9% | 771 MB |
  | one player, 10 residents near | 11% | 796 MB |
  | one player, 24 residents (the most; `IndoorRange` raised to get so many) | 24% | 832 MB |

  The client drew the square with people about in 13–18 ms a frame at 2560x1440 (RTX 2080). They still wear only underclothes, and the green ring in a Development build is the interaction trace (`bDrawDebugTrace`), not theirs.
- The castle's hill, the path, the gate and the road have been walked by the test above, also with a packaged Windows client on a packaged Linux server; nobody has played it.
- Every material that moves or lights something (`look_material` in `CreateUppsalaGreybox.py`: smoke, flocks, sway, windows, lamps, mist, rain, snow) is built by script and has never been seen (shaders compile when the map is first opened, and may then report errors): expect to tune speeds, sizes and brightness.
- The ambience, bells, train, steamboat, lamps and weather compile but have never run. The stand-in sounds have not been heard in the game.
- Carriages compile but have never been driven: possessing and giving back the character, seating, stepping down, how it steers and how it looks on other players' screens are all untried. Riders stand at their seats (no sitting animation; `IsSeated` on the character is for the animation Blueprint). The carriage's blocks stop nobody, only its capsule does, so its ends can pass through walls.
- Animals compile but have never been seen: how their temperaments feel, and how well they keep out of walls and the river, are untried. They walk straight lines and know no paths.
- Doors and labels compile but have not been seen in play.
- The server's load with a whole guild in town (players, carriages, animals awake) is unmeasured.
