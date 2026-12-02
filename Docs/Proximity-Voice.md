# Proximity voice

Players in the same instance hear each other by distance: a voice comes from the speaker's character and fades as you
walk away. It's the first piece of talking to NPCs by voice ([NPC-Dialogue.md](NPC-Dialogue.md)), and uses the same
LiveKit room an NPC will later listen and speak in.

**Status: a spike.** The parts are built and tested separately (see "What's tested"). Two players hearing each other
in the game hasn't worked yet: the first try stopped at a client that couldn't load the hub map.

## What happens

1. A player enters a world. Their client (`AVaesenPlayerController::JoinVoice`) asks the API for the voice room:
   `POST /api/voice/join` with the character it plays.
2. The API (`VoiceService`) answers with a LiveKit token for **the room named after the instance** the character is in
   (`gyllencreutz-{guildId}`), as that character. No token for a character that isn't in a world, or isn't the caller's.
3. The client (`UVaesenVoiceSubsystem`) joins the room and sends its microphone.
4. For every other participant whose voice arrives, the client looks for the player whose **voice identity** is that
   participant (`AVaesenPlayerState::GetVoiceIdentity`, the character's id, replicated), and plays the voice from a
   component on their character (`UVaesenVoiceSynthComponent`). Unreal's attenuation does the rest.
5. Travelling to another instance joins that instance's room instead. Back at the front end, the client leaves.

How far a voice carries is set in `DefaultGame.ini` (defaults shown, in cm):

```ini
[/Script/VaesenVoice.VaesenVoiceSubsystem]
FullVolumeDistance=300
HearingDistance=2000
```

Console commands on a client: `Vaesen.Voice.Status`, and `Vaesen.Voice.Mute [0|1]`.

## The parts

| Part | Where | What |
|---|---|---|
| Voice server | `VaesenAPI/docker-compose.yml`, `livekit.yaml` | LiveKit in Docker for development, with its own dev key. |
| Token endpoint | `VaesenAPI/Framework/Vaesen.Framework.Voice` | `POST /api/voice/join`. The "Voice" settings section holds the server's URL and key. |
| Bridge DLL | `VaesenGame/Plugins/VaesenVoice/Source/ThirdParty/LiveKit/Bridge` | A C interface around LiveKit's C++ SDK. |
| Plugin | `VaesenGame/Plugins/VaesenVoice` | The room, the microphone, and the component that plays a voice. Knows nothing about the game. |
| Game | `VaesenPlayerController`, `VaesenPlayerState`, `VaesenApiSubsystem` | Which room to join, and which character a voice belongs to. |

**Why a bridge DLL.** LiveKit has no Unreal SDK, only a C++ one. That SDK passes `std::string` and `shared_ptr`
across its DLL boundary and throws exceptions; Unreal replaces `new`/`delete` and builds without exceptions, so the two
can't share those types. The bridge keeps all of the SDK's types to itself and gives Unreal plain C.

**Dedicated servers don't join voice.** The plugin compiles to "no voice" for the server target, and when the SDK
hasn't been fetched.

## Setting it up

Once per PC (needs CMake and Visual Studio 2022):

```
Scripts\SetupVoice.bat
Scripts\BuildEditor.bat
```

`SetupVoice.bat` downloads LiveKit's C++ SDK 1.13.1 for Windows from its GitHub release, checks its SHA-256, and
builds the bridge. None of that is in git.

The voice server, next to DynamoDB:

```
cd VaesenAPI
docker compose up -d
```

## Trying it on one PC

Wear headphones, or the microphone picks up the speakers.

1. Start the API, the voice server and a game server (`RunEditorServer.bat`).
2. Start two clients as two players of the same guild, and enter the world with both.
3. In one client's console: `Vaesen.Voice.Mute 1`. Both clients share your one microphone; this leaves one speaker.
4. Listen in the muted client: you hear yourself from the other client's character. Walk away and it fades, gone
   at 20 m. Turn, and it moves between your ears.

Unreal silences a window that isn't in front. Keep the listening client focused, or set
`UnfocusedVolumeMultiplier=1.0` under `[Audio]` in `DefaultEngine.ini` while testing.

For a second PC on the network: set `LIVEKIT_NODE_IP` to the first PC's address before `docker compose up`, and
`Voice:Url` in the API to `ws://{that address}:7880`.

## What's tested

- **The API endpoint**: `VoiceTests` (the token is for the instance's room and nothing else; refused for someone
  else's character, and for a character that isn't in a world).
- **The bridge, against the real voice server**: `Scripts\TestVoiceBridge.bat`. Two connections join one room, a tone
  goes in at one and must come out at the other. No Unreal involved.
- **In the game, as far as it got (2026-11-30)**: a client started with the editor (`-game`) loads the plugin and
  reports voice as available. It never got into the world: right after the server welcomed it, loading the hub map
  failed ("Failed to load package '/Game/Vaesen/Maps/L_Gyllencreutz'"), with nothing else in the log. The server had
  loaded the same map. Why isn't known, nor whether it has to do with this branch. So joining the voice room from
  the game, and hearing a voice from a character, are untested.

For tests with several clients, `-DevCharacter="Anna Voss"` (with `-DevPlayer=`) presses Play on that character once,
so a client goes from the command line into the world.

## Not done

- **Echo cancellation.** Without headphones, others hear themselves through your microphone. The SDK can cancel echo
  if it's fed what the speakers play (`AudioProcessingModule`); see [NPC-Dialogue.md](NPC-Dialogue.md).
- **The server deciding who receives whom.** Every client now receives every voice in the instance and only plays it
  quieter with distance. A modified client could listen to the whole instance. The plan: the game server reports who
  is in range and the API sets each client's subscriptions.
- **Whisper, push-to-talk, a mute key, a speaking indicator, choosing a microphone.**
- **Noise suppression and gain control** on the microphone.
- **Reconnecting** after losing the voice server (it comes back on the next world entered).
- **Packaged builds** haven't been tried: the three DLLs are listed as runtime dependencies but that's unverified.
- **A voice server for production**, and its key in the API's secrets.
