# Uppsala

`L_Uppsala` is a grey-box of Uppsala in the 1880s, four kilometres across, built by script from map data. It is the shared town: one copy per about 80 players (world `uppsala` in `Sessions:Worlds`).

Written 7 December 2026. The data, the code and the scripts are done and compile; **the map itself has not been generated yet and nothing of it has been seen in the editor or played**. See "Not verified".

## Building it

```
python -I Scripts\Uppsala\FetchUppsalaData.py     once: fetches the map data (about 18 MB, not kept in git)
Scripts\BuildEditor.bat
Scripts\CreateUppsalaGreybox.bat                  with the editor closed
Scripts\CreateGyllencreutzGreybox.bat             after it, also with the editor closed: puts the town round the guild's castle
```

`CreateUppsalaGreybox.bat` runs two steps:

1. `Scripts/Uppsala/BuildUppsalaData.py` (plain Python, a few seconds) works the town out and writes it to `VaesenGame/Data/Uppsala/build/`, with `preview.png`: the town from above, to look at without the editor.
2. `Scripts/Editor/CreateUppsalaGreybox.py` (headless editor) builds the map from that. Re-running replaces everything it made (tag `greybox-uppsala`) and leaves what was added by hand.

`python -I Scripts\Uppsala\RenderMeshes.py out.png 250 20 130 334 -1314 castle` draws meshes from the air (here the castle), also without the editor.

## What is in it

| | |
|---|---|
| Terrain | A landscape, 2 m between points, from a 30 m satellite terrain model with roofs and trees filtered out. Castle hill, the ridge and the river valley are there; small rises are not. |
| River | Fyrisån in its bed of today, at three levels with the two weirs between them. A water surface without collision. |
| Ground | One picture of the whole map on the landscape: streets, squares, yards, parks, graveyards, fields, forest, railway. |
| Streets | Today's streets inside the town of 1880 (the grid is from 1643), and outside it only the old roads out of town. |
| Bridges | Haglunds bro, Jernbron, Dombron, Nybron, Västgötaspången, Islandsbron. Later bridges are left out. |
| Landmarks | 35 buildings that stood then and stand now (cathedral, castle, Gustavianum, University Hall, Carolina Rediviva, the station of 1866, student nations...), each on its real outline, plus the asylum at Ulleråker and the Akademiska hospital as plain blocks. |
| Houses | About 670, on the outlines of today's buildings inside the town of 1880. 157 can be entered; 26 of those are locked. |
| Trades | 80 inns, taverns, smiths, shops, offices and institutions, each in a house that can be entered, with its name over the door. |
| Farms | 10 around the town, each a house that can be entered, a barn and a shed. |
| Chimneys and smoke | 668 chimneys; 369 of them smoke, and so do the castle's. All the smoke is one mesh of ribbons that its material (`M_UppsalaSmoke`) turns to the eye, sways and fades: no particles, nothing on the server. |
| Birds | 18 flocks (about 530 birds) over the churches, Castle Gyllencreutz, the town and the fields. One mesh; its material (`M_UppsalaBirds`) flies each flock in a circle and beats the wings. |
| Castle Gyllencreutz | West of the Botanical Garden, gate to the south. The same castle as `L_Gyllencreutz`: its shape is taken from `CreateGyllencreutzGreybox.py` (`castle_shape.py`). Going in through the gate travels to the guild's own castle. |

What the town of the 1880s was is in `Scripts/Uppsala/uppsala_1880.json`: its outline, the landmarks, the bridges, the trades, the farms, where the castle stands. Change it there and build again.

## Not as it was

- **The town is bigger than it was.** The Uppsala of the 1880s ended at `townBoundary` (about 0.8 km from Stora torget). On Mattias's wish (2026-12-07) an outer town stands beyond it: today's houses and streets, houses of a house's size only, every one out to 1,250 m from the centre and thinning to none at 2,050 m (`outerTown` in `uppsala_1880.json`). Its streets are dirt roads. The map grew from 4 to 5.04 km a side for it (the same 2017 landscape points, 2.5 m apart).
- **Castle Gyllencreutz** is invented, and stands at the western edge of the old town, north of the old cemetery, about 700 m from the cathedral.
- South of the Sävja's mouth the map data has the Fyris only as a line: it is drawn 30 m wide there.

- **Ordinary houses are today's outlines**, so the blocks in the middle are too few and too large. A town of that time had some 2,000 small houses round yards.
- **The trades' names** are invented, apart from those marked "(real)", and none stands where it stood. The Freemasons' lodge is a guess that there was one.
- **The terrain is coarse.** Lantmäteriet's height data would be far better; it needs an account.
- **River levels** (4.6, 2.6 and 0.7 m) are approximate.

## In the game

| | |
|---|---|
| `AVaesenDoor` (`World/VaesenDoor.h`) | Opened and shut by interacting; "Locked" when locked. The server decides; untouched doors cost it nothing. |
| `AVaesenPlaceLabel` (`World/VaesenPlaceLabel.h`) | A name over a place, shown within its range; the second line from half of that. Clients only. |
| `AVaesenTravelPoint` in the castle gate | World `gyllencreutz`, 0.4 s: running through the gate travels. |
| `AVaesenCarriageStand` (`World/VaesenCarriage.h`) | Outside the castle fence, on Stora torget and at the station. Interacting brings a carriage of the player's own; taking another sends the old one away. |
| `AVaesenCarriage` | Interact with the driver's box to drive: the player possesses the carriage (forward goes, the view steers while it rolls, left and right turn the view, jump steps down and gives the character back). Interact with the cab to sit inside (four seats; passengers keep their character). Up to 13 m/s, a horse's gallop. Left empty for ten minutes it goes. |
| `AVaesenAnimal` (`World/VaesenAnimal.h`) | Cats and dogs about the streets, and a dog, cats and hens on every farm. Each has a temperament from its seed (bold, friendly, curious, lively) and remembers players: calm company wins its trust, running at it loses it. Shy ones run, friendly ones come over; a carriage at speed scatters them. The server decides; nobody can touch or harm them. Not shown in the scenery round the guild's castle. |
| `UVaesenGreyboxLibrary` (editor) | Makes a static mesh from a `.vmsh` file and a texture from raw pixels. |

Everyone arrives on the road outside the castle gate: the only way into town is out of the castle.

## The town seen from the castle

`L_Gyllencreutz` is the guild's own copy of the castle, on another server than the town. So that the town is still there to look at, from the grounds and from the tower, `CreateGyllencreutzGreybox.py` puts a copy of it round the fence:

- The ground is the town's landscape (`height_hub.r16`: the same heights, with the top of the hill open for the dungeon), moved so that the castle's place in the town is the middle of the level. The castle must face the same way in both, which is why `gateBearing` has to be 180.
- The smoke and the birds are there too, the castle's own among them.
- The town's houses, bridges and water are the same meshes as in `L_Uppsala`, without collision. No doors, labels, lights or people: nobody is seen walking in it.
- A travel point with `LeaveBox` covers everything more than 1.5 m outside the fence: through the gate or over the fence, half a second later one is on the way to the town itself.
- The carriage for Gruvbo stands inside the fence, east of the gate (it used to wait outside).

Without the town's data or assets the script builds the castle in rolling land of its own, as before.

## What makes it alive

All of it is the same for every player, and none of it costs the server anything worth counting: the hour and the weather are worked out on each machine from the world's clock and the weather's time (`AVaesenTownAmbience`, `VaesenTownLife.h`), and told to the materials through one parameter collection (`MPC_UppsalaTown`: Night, Late, Smoke, Mist, Roost, Uncanny, Rain, Snow, Wind). `Scripts/Uppsala/town_life.py` decides where everything is.

- **The hour.** Bells strike it (the cathedral, the parish churches); the Gunilla bell is rung at 6 and 21. 410 gas lamps light at dusk, with moths round them. 53,505 windows light of an evening and go dark one by one through the night. Chimneys smoke most at breakfast and at supper. Mist lies on the river at dawn. The jackdaws draw in to their towers at dusk, and bats come out.
- **Trades.** Smithies ring with hammering by day and glow with the forge; inns have a lantern over the door, voices inside of an evening and horses tied up outside; the cathedral's organ is heard at service hours.
- **Things that move.** A train comes through the station every 11 minutes and stops a minute; a steamboat comes up to the harbour and goes back; the mill's wheel turns; boats rock at their moorings; flags, washing, shop signs and 3,085 trees move with the wind.
- **Animals.** Cats, dogs and hens in the yards, pigeons on the squares, rats on the quays, ducks and swans on the river, horses, cattle and sheep at pasture (`AVaesenAnimal`).
- **Weather.** Rain (snow with `bWinter`), fog and wind come and go, the same for everyone. The server sends one number for it (`AVaesenGameState::GetWeatherTime`). The castle and the town go by real time (UTC), so they always have the same weather, also after a restart. A map a mystery is played in (one with a line in `Cases`, `DefaultGame.ini`) has its own, from the name of its game session. `Vaesen.Weather.Falling 1` in the console makes it rain on your own machine, `-1` gives the weather back.
- **Roofs.** Rain and snow are sheets round the camera, so they know nothing of houses. While either falls the ambience traces down on to every 25 cm square within 16 m of the camera and keeps the heights in a small texture; their materials leave out what is below. It works for anything that does not move and blocks Visibility. `Scripts/RemakeWeather.bat` makes just those two materials again.
- **What should not be there.** Some nights, in the small hours: lights over the meadows, and a fiddle by the weir.

The time of day is the real one. Every server has a region (`ServerRegion` in `DefaultGame.ini`, always Europe for now; `-ServerRegion=` on a server's command line), and every map without a mystery keeps that region's time, so the castle and the town always agree:

| Region | Time | Summer time |
|---|---|---|
| `Europe` | Central European, UTC+1 | last Sunday of March to last of October |
| `NorthAmerica` | Eastern, UTC-5 | second Sunday of March to first of November |
| `Asia` | UTC+8 (Singapore, China) | none |
| `Oceania` | Sydney, UTC+10 | first Sunday of October to first of April |

A mystery's map keeps the mystery's own clock. The sun does not follow the season: it is always October, up from 7 to half past five. Injuries in the castle and the town heal and worsen at the pace they had before, as if a day took two hours (`MinutesPerSecondInRealTime`). `Vaesen.World.Hour 12` in the server's console (or the editor's) holds the time there for testing, `-1` lets it go. The code is `AVaesenGameState` and `VaesenServerRegion`.

What to find to replace the stand-ins is in [Uppsala-Assets.md](Uppsala-Assets.md).

## Not built yet

- The town round the castle is the whole town at full detail in every guild's castle server. A cut-down copy (near part only, or one merged far mesh) would save memory there.
- One Uppsala for everyone: the API opens a single `uppsala` session. Several copies, and putting a player with their guild, is to come.
- The landscape is one actor. It can be split for streaming in the editor (Landscape mode > Manage).
- NPCs, fences, street furniture, weathervanes.
- The inns' voices, the organ and Näcken's fiddle are silent until there are recordings (`tavern`, `organ`, `fiddle`).
- Snow only falls: it does not lie.

## Not verified

- Both maps were generated headless on 2026-12-07 without errors (`L_Uppsala`: 1,176 actors; `L_Gyllencreutz` with the town round it). `L_Uppsala` has been opened in the editor and photographed (`Scripts/Editor/PhotographLevel.py`, pictures in `VaesenGame/Saved/Photos`): the town, castle, river, trees, lamps and windows are there, and all materials compile. Nothing has been played, and the castle's own level has not been looked at.
- How the castle's hill meets the town's land, and the view from the tower, are unseen.
- Every material that moves or lights something (`look_material` in `CreateUppsalaGreybox.py`: smoke, flocks, sway, windows, lamps, mist, rain, snow) is built by script and has never been seen (shaders compile when the map is first opened, and may then report errors): expect to tune speeds, sizes and brightness.
- The ambience, bells, train, steamboat, lamps and weather compile but have never run. The stand-in sounds have not been heard in the game.
- Carriages compile but have never been driven: possessing and giving back the character, seating, stepping down, how it steers and how it looks on other players' screens are all untried. Riders stand at their seats (no sitting animation; `IsSeated` on the character is for the animation Blueprint). The carriage's blocks stop nobody, only its capsule does, so its ends can pass through walls.
- Animals compile but have never been seen: how their temperaments feel, and how well they keep out of walls and the river, are untried. They walk straight lines and know no paths.
- Doors, labels and leaving the castle's grounds compile but have not been seen in play.
- Server memory and tick time with the map loaded are unmeasured; the 80 players a copy is a guess until they are.

## Walking between the castle and the town

The castle's grounds (L_Gyllencreutz) and the town (L_Uppsala) are two maps on two servers, but the same ground: the castle level shows the town round it, unturned. Going from one to the other is made to look like walking on:

- **Preloading.** Out of doors in the castle's grounds, the game loads L_Uppsala in the background. Within 150 m of the castle in the town, it loads L_Gyllencreutz. (`UVaesenLoadingScreenSubsystem::PreloadMap`.)
- **Crossing.** 1.5 m outside the fence in the castle level, or 0.5 m inside it in the town, the picture dips to black and comes back: no line of text, no loading screen (`TravelToServerQuick`). After 4 seconds, or when the other world's server had to be started first, it is the loading screen proper.
- **Arriving.** The player arrives where they were, facing as they did. The client sends the place (`?Arrive=X,Y,Z,Yaw`), and the server takes it only within 25 m of one of its travel points' boxes, and puts the player on the ground there (`AVaesenGameModeBase::RestartPlayer`).

The travel points are set up by the two map scripts (`bQuick`, `bKeepPlace`, `PlaceOffset`, `PreloadMap`, and `EnterBox` for the town's side). The hour and the weather are the same on both sides. Not done: the API is asked for the server only at the crossing, because asking reserves a place that lapses after a minute.

Never played: compiled and the maps regenerated, no more.
