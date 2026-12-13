# Testing locally on Linux

How to try the game on one machine, from the editor alone up to the whole stack. Use the lowest level that covers what
you are working on. Written 2026-12-12 against version 0.9.0.

| Level | Covers | Needs |
|---|---|---|
| 1. In the editor | Objects, NPCs walking and standing, interaction, inventory, replication | The editor |
| 2. Talking by typing | What an NPC answers | An Anthropic key |
| 3. The full game | Login, characters, travel between worlds | .NET 10, Docker, a game server |
| 4. GameLift Anywhere (optional) | Creating game sessions, a server per guild, accepting and rejecting players | Level 3, AWS access, a packaged Linux server |

In the commands, `$UE` is the engine's folder (the one with `Engine` in it) and the working directory is the repository
unless something else is said.

## Level 1: in the editor

1. Open `Content/Vaesen/Maps/L_Gyllencreutz`.
2. In the menu beside Play, set **Net Mode** to **Play As Listen Server**.
3. Press Play.

With **Play Standalone** there are no NPCs: `UVaesenNpcSubsystem` spawns them only on a server.

| Net Mode | Use it for |
|---|---|
| Play As Listen Server | Everyday work: you are both the server and a player |
| Play As Client, 2 players | Checking what another player sees |

There is no login and no character from the API here, so travel and speech do not work.

## Level 2: talking to an NPC by typing

The quickest way to write and tune an NPC. The game is not involved: actions the NPC takes are only printed.

Uses the real AI, so it costs a little. Put `ANTHROPIC_API_KEY=...` in `NpcDirector/.env.local` (ignored by git), then:

```bash
cd NpcDirector && uv run talk.py caretaker
```

`caretaker` is the name of a file in `NpcDirector/npcs/`; a new NPC needs one of its own. Start a line with `-` to have
the NPC only overhear it. NPCs of a case, such as `miller`, also need the API.

## Level 3: the full game

1. Install the .NET 10 SDK and the ASP.NET runtime. On Arch: `sudo pacman -S dotnet-sdk aspnet-runtime`.
2. Start Docker, then the local database and voice server:

   ```bash
   cd VaesenAPI && docker compose up -d
   ```

3. Run the API against that database instead of the team's table in AWS:

   ```bash
   cd VaesenAPI && env DataService__TableName=vaesen-local DataService__ServiceUrl=http://localhost:8000 \
     DataService__CreateTableIfMissing=true dotnet run --project Api/Vaesen.Api --launch-profile http
   ```

   Its pages are at http://localhost:5230/docs. The database starts empty: an account, a guild and a character have to
   be made first. See [DynamoDB.md](../VaesenAPI/docs/DynamoDB.md), section 3.

4. Start a game server from the editor build, as `Scripts/RunEditorServer.bat` does on Windows:

   ```bash
   "$UE/Engine/Binaries/Linux/UnrealEditor" "$PWD/VaesenGame/VaesenGame.uproject" /Game/Vaesen/Maps/L_Gyllencreutz \
     -server -port=7777 -NoGameLift -log
   ```

5. In the editor, open `L_Login` and play Standalone.

Speech also needs the LiveKit SDK (`Scripts/SetupVoiceLinux.ps1`) and the NPC director with its three keys. Playing the
Gruvbo case is described in [Playing-Gruvbo.md](Playing-Gruvbo.md).

## Level 4: GameLift Anywhere (optional)

Runs the game servers on your machine while the real GameLift in AWS manages them. Only needed for testing GameLift
itself: for everything else, Level 3 with `-NoGameLift` is enough. The steps follow `Scripts/RegisterAnywhereCompute.bat`
and `Scripts/RunAnywhereServer.bat`, which are for Windows; **they have not been tried on Linux yet**.

### What you need

- **A packaged Linux server**, built from the same code as your branch. The editor can't be used: the GameLift SDK is
  only compiled into the dedicated server, so the editor ignores `-GameLiftAnywhere`. Epic's ready-made Linux engine
  can't build the server either; that takes an engine built from source. The easiest way is to get one from someone who
  has that on Windows: `Scripts\PackageServer.bat Linux Development` puts it in `Builds/Server/Linux/Development`.
- **The AWS CLI.** On Arch: `sudo pacman -S aws-cli-v2`.
- **Access to the team's AWS account**, as a profile named `vaesen` with GameLift permissions. Check that it works with
  `aws sts get-caller-identity --profile vaesen`.
- **The Anywhere fleet's id and location.** They are in the `http (GameLift Anywhere)` profile in
  `VaesenAPI/Api/Vaesen.Api/Properties/launchSettings.json`. Ask the team whether that fleet is still in use.

Anywhere is billed to the team's AWS account, so ask before using it.

### Steps

Replace the words in capitals. `my-linux-pc` is the name your machine gets in the fleet; choose one nobody else uses.

1. Register your machine (once). This prints an address starting with `wss://`, used in step 3:

   ```bash
   aws gamelift register-compute --profile vaesen --region eu-central-1 \
     --fleet-id FLEET_ID --compute-name my-linux-pc --ip-address 127.0.0.1 \
     --location custom-vaesen-dev \
     --query Compute.GameLiftServiceSdkEndpoint --output text
   ```

   With `127.0.0.1`, only your own machine can join.

2. Get a token. It is short-lived, so get a new one every time you start servers, and don't commit or share it:

   ```bash
   aws gamelift get-compute-auth-token --profile vaesen --region eu-central-1 \
     --fleet-id FLEET_ID --compute-name my-linux-pc --query AuthToken --output text
   ```

3. Start a server, from the folder of the packaged server:

   ```bash
   ./VaesenGameServer.sh -port=7777 -log -GameLiftAnywhere \
     -GameLiftWebSocketUrl=WSS_ADDRESS -GameLiftFleetId=FLEET_ID \
     -GameLiftHostId=my-linux-pc -GameLiftAuthToken=TOKEN -GameLiftRegion=eu-central-1
   ```

   It is ready when the log says `ProcessReady on port 7777; waiting for a game session.` A server runs one world at a
   time, so start one for each world you want open at once, on ports 7777, 7778 and so on. They can share the token.

4. Start the database and the API as in Level 3, but with the Anywhere profile:

   ```bash
   cd VaesenAPI && env DataService__TableName=vaesen-local DataService__ServiceUrl=http://localhost:8000 \
     DataService__CreateTableIfMissing=true dotnet run --project Api/Vaesen.Api --launch-profile "http (GameLift Anywhere)"
   ```

5. In the editor, open `L_Login` and play Standalone. The server's log should say `Starting game session ...` and then
   `Accepted player session ...`.

When you are done, stop the servers and remove your machine from the fleet:

```bash
aws gamelift deregister-compute --profile vaesen --region eu-central-1 \
  --fleet-id FLEET_ID --compute-name my-linux-pc
```

### If it doesn't work

| What happens | Likely cause |
|---|---|
| `InitSDK failed` in the server's log | The token has expired, or the address, fleet or machine name is wrong |
| The API can't create a session | No free server: start another one, or check that the fleet and location match |
| You are sent to a server that isn't yours | Someone else has servers in the same location. Ask for a location of your own, use it in step 1, and add `-- --Sessions:GameLift:Location=YOUR_LOCATION` to the end of the command in step 4 |
| The server refuses the editor as a different version | The server was built with another engine build. Use a client packaged with the same engine |
