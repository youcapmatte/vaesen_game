# Playing the Gruvbo case

How to start the prologue at Castle Gyllencreutz and travel to Gruvbo, on one machine, from the `feature/npc-knowledge` worktree (`F:\Projects\Vaesen-npc-knowledge`). Written after the night of 4 December 2026. Nothing here has been played from a client yet: see "Not verified" at the end.

## What there is

- **Castle Gyllencreutz** (`L_Gyllencreutz`, the hub): a grey-box kråkslott. You arrive in the great hall. Editor Johan August Blom stands to the left of the fire with the case: a wolf hunt at Gruvbo and a silver ball. The caretaker and the housekeeper are there as before. The library is through the west door, the kitchen through the east.
- **The carriage**: out of the front door behind you, across the courtyard and through the gate. Stand in the marked circle beside it for four seconds and you travel to Gruvbo.
- **Gruvbo** (`L_Gruvbo_Night`): the village, with the eleven people of the case. They walk their schedules by the world's clock: milking at five, work, meals, the inn of an evening, bed. On Thursday night the hunt gathers at Hyttbacken.
- **The ledger**: what people tell you is recorded, and people who were waiting for you to know something open up once you do.

## Start it

1. **Sign in to AWS.** The API reads characters and guilds from DynamoDB, and the sign-in had expired during the night ("SSO Token has expired"). Until you sign in again, character select fails.

```bash
aws sso login --profile vaesen
```

2. **Close last night's Gruvbo server** (the console window on port 7777, started 22:01). It runs the old code and holds the old `L_Gruvbo` map file open. I could not close it: the safety check refused, since you had started it.

3. **The API and the NPC director** were left running from this worktree, each in a console window with "(npc-knowledge worktree)" in its title. If they are gone:

```bash
dotnet run --project VaesenAPI\Api\Vaesen.Api
```

```bash
cd NpcDirector && set UV_PYTHON_INSTALL_DIR=F:\Caches\uv-python && uv run director.py
```

4. **The voice server** (Docker, port 7880) was not touched and was running.

5. **Start the two game servers.** The argument is the id of your character's guild; it names the hub's voice room.

```bash
Scripts\RunMystery.bat upsala-society
```

6. **Play.** Open the editor on this worktree's project, play Standalone, log in, pick a character and press Play. You land in the great hall.

## The world's clock

The world starts on Wednesday at 15:00, when the Society arrives. One in-world minute takes two real seconds, so a day is 48 real minutes.

```bash
Scripts\WorldClock.bat
```

```bash
Scripts\WorldClock.bat skip 22:30
```

```bash
Scripts\WorldClock.bat rate 2
```

```bash
Scripts\WorldClock.bat reset
```

`pause` and `run` work the same way. After a skip everyone is placed for the new time. In a server's console, `Vaesen.Npc.Schedule` logs where each person is bound.

## Things left lying about

- **`L_Gruvbo` is the old map.** The new one is `L_Gruvbo_Night`, because the running server held `L_Gruvbo` open. To have the new village under the proper name, close the old server and run `Scripts\CreateGruvboGreybox.bat`, then change the Gruvbo world's map in `VaesenAPI\Api\Vaesen.Api\appsettings.json` and the default in `Scripts\RunMystery.bat`.
- **`*.inuse` files** beside the game's binaries (`VaesenGame\Binaries\Win64`, `VaesenGame\Plugins\VaesenVoice\Binaries\Win64`) are the binaries your running server had loaded. I moved them aside to build next to it. They can be deleted once that server is closed.
- **`Scripts\BuildEditorBeside.bat`** builds while an editor or server of the project is running. `BuildEditor.bat` is the normal one.
- **The voice SDK** in `VaesenGame\Plugins\VaesenVoice\Source\ThirdParty\LiveKit` was copied from the main checkout (it is not in git). Without it this worktree built without voice.
- **`NpcDirector\.env.local`** is a copy of the main checkout's.

## Not verified

- **Nothing was seen from a client.** With the AWS sign-in expired, no character could log in. Walking the castle, boarding the carriage, arriving in Gruvbo and talking by voice there are all untried.
- **The carriage** calls a new API endpoint (`POST api/sessions/worlds/gruvbo/travel`). It answered correctly for an unknown world and reached the character lookup, which failed on the expired sign-in.
- **The voice rooms** the servers are started with (`gyllencreutz-<guild>` and `gruvbo`) are read from the API's code, not tried.
- **Doors and furniture.** People walk by waypoints through door openings. On the test server most arrived by walking; one was put at his place after getting stuck a metre from it.

## What is still missing for a whole case

- **Clues that are not people.** The case's physical clues, rolls and items are not in the map.
- **A journal.** The ledger exists in the API (`GET api/npc/ledger/{society}/{mystery}`); nothing shows it in the game.
- **An ending.** No way to state the answer, no beats, no climax.
- **Coming back.** There is no carriage from Gruvbo to the castle. Logging in again within ten minutes returns you to Gruvbo; after that, to the hall.
