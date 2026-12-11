# NPC dialogue: talking to NPCs by voice, several players at once

**Status: design, nothing built.** How players talk with AI-driven NPCs in the game. Voice first, typed text as well.

## What we want

- **No dialogue mode.** The camera stays where it is, nobody is locked in place, there is no dialogue screen.
- **Several players in one conversation.** Anyone nearby can speak, and the NPC knows who said what.
- **The NPC hears what's said near it**, including what players say to each other. It can use that later.
- **Players can still talk in private**, in a way that belongs to the world rather than to a menu.
- **Interruptions work**: a player cutting the NPC off, players talking over each other, and (rarely) the NPC cutting in.

## The idea: hearing is not being addressed

Dialogue isn't a state a player enters. It's something the NPC perceives.

- Everything said within an NPC's **earshot** goes into one transcript for that NPC, labelled with who said it.
  There is one mind per NPC, shared by everyone, so all players hear the same reply.
- For each thing it hears, the NPC decides one of: **ignore**, **react without speaking** (look, frown),
  **reply**, or **cut in** (rare).
- Speech that isn't for the NPC is only added to what it remembers. It costs no model call until the NPC next speaks.
  In a mystery this is the point: careless talk in front of a suspect has consequences.

### Who is being spoken to

In order, cheapest first:

1. Is the speaker looking at the NPC? (The game server knows.)
2. Did they say its name? (The NPC names are speech-to-text keyterms, as in the Gamemaster's `speech_keyterms`.)
3. Did the NPC just ask something, or is this speaker already in conversation with it?
4. Only if those don't settle it: a small, fast model reads the last few lines and decides.

**When in doubt the NPC stays silent** and looks at the speaker. An NPC that butts into a private chat is far worse
than one that misses a cue; the player just says it again, to its face.

### Talking in private

- **Walk away.** Out of earshot is out of earshot.
- **Whisper.** Holding the whisper key shrinks how far your voice carries, to both players and NPCs.
- **Outside the game.** Players will use Discord and we can't stop it. NPCs hear only the in-game voice, so speaking
  in the world is a choice with a risk and a reward, not a rule.

### What the player sees

- **The NPC's attention is the interface.** It turns its head to whoever it's listening to. No prompt, no dialogue box.
- **A small cue when an NPC can hear you.** Players' voices go to a transcription service, so they must know when.
  The same cue tells them when to walk away to talk privately.
- **Subtitles for everything an NPC says.** They also cover a reply that came from a misheard line.
- **Interact on an NPC** is an "excuse me": it gets the NPC's attention. It doesn't open anything.

## How it's built

It reuses the pipeline of the Nexus Table Gamemaster (`NexusTable/GmAgent`): LiveKit, Deepgram, Claude, ElevenLabs,
with the reply streamed and spoken a sentence at a time. The difference: the Gamemaster listens only while a player
holds the talk key. Here the microphone is open, and **earshot replaces the talk key**.

```
player mics ──► LiveKit room (one per game instance) ──► NPC director (agent)
                                                            │  one Deepgram stream per player in earshot
game server ── earshot, gaze, whisper ────────────────────► │  transcript per NPC, speaker-labelled
game server ◄─ attention, speaking, emotes, actions ─────── │  Claude decides and replies
player ears ◄── one audio track per speaking NPC ◄───────── │  ElevenLabs, one voice per NPC
```

- **One LiveKit room per game instance**, named like the instance (`{worldId}-{guildId}`, see
  [Level-Travel.md](Level-Travel.md)). The players' voices are in it. So is one **NPC director**, an agent that holds
  every NPC mind of that instance.
- **Earshot decides whose voice is transcribed.** The game server knows where everyone is and tells the director which
  players each NPC can hear. The director transcribes only those players. Nobody near an NPC means no transcription
  and no cost.
- **One transcription stream per player**, so the speaker is always known and overlapping voices stay apart.
- **Each speaking NPC has its own audio track.** The client plays it from the NPC's actor, so the voice comes from
  where the NPC stands. Players' voices are placed the same way.
- **The game server is in charge of the facts.** A client can't claim to be out of earshot.
  - Server to director: who is in whose earshot, who looks at which NPC, who is whispering, what the NPC can see.
  - Director to server: who the NPC attends to, whether it's speaking, emotes, and actions it decides on
    (hand over an item, open a door, walk off). The server carries them out and replicates them.
- **What an NPC knows** comes from the Mystery framework's character files (`Vaesen.Framework.Mystery`), the way the
  Gamemaster gets its brief: who it is, what it knows, what it hides. What it has heard this session is added to it.
- **Typed text** enters the same transcript as a spoken line, from where the player stands, with the same earshot.

### Taking turns

- **The NPC waits for a short silence** before it answers, so it answers everything just said rather than each line.
- **A reply in the making is dropped** if something new and relevant is said before it's spoken.
- **Only speech addressed to the NPC cuts it off.** Players murmuring to each other don't stop it mid-sentence.
- **When it's cut off, the transcript keeps only what it actually said**, so it knows it didn't finish.
- **The NPC cuts in rarely**, depending on its character and how much the subject matters to it.

### The wait before an answer

Expect about 1.5 to 2 seconds from the end of a player's line to the NPC's first sound (end of speech detected,
final transcript, Claude's first words, first audio). That wait breaks the illusion more than anything else, so:

- The NPC **turns to the speaker the moment they start talking**. The game can do that at once.
- The reply is **spoken a sentence at a time** as it streams, as the Gamemaster does.
- The cheap checks for who is addressed run before any model does.

## What's built: the NPC director

A first version (2026-11-30), in `NpcDirector/` (Python) and `VaesenGame/Source/VaesenGame/*/Npc/`. Its logic is
tested and its plumbing was tried against the voice server. **An NPC answering a player by voice hasn't been tried
yet**: that needs keys for Deepgram, Claude and ElevenLabs.

**Update 2026-12-01:** the first spoken conversation worked, one player and two NPCs, with the NPC's first sound
2.25 seconds after the player's line ended.

```
game server ── who is near each NPC, who looks at it ──► NPC director ◄── character files (npcs/*.json)
            ◄─ whom each NPC attends to ───────────────      │
                                                             │ each NPC joins the voice room as "npc-{id}"
players' voices ──► Deepgram (one stream per player near) ──► the NPC's mind ──► Claude ──► ElevenLabs ──► the room
```

- **The game server reports** twice a second which players are within each NPC's earshot, and where those players
  have looked over the last three seconds (`UVaesenNpcSubsystem`, to `POST /instances/{room}/report`). The director
  listens to those players and no others, once each however many NPCs stand near.
- **One decision per line** (since 2026-12-01): the director decides whom each line is for and gives it to every NPC
  in earshot, as said to it or overheard. Two NPCs never answer the same line. The rules, and what is built of them,
  are in [NPC-Dialogue-Requirements.md](NPC-Dialogue-Requirements.md), Parts 0 and 1.
- **An NPC is any character with an `NpcId`** (`AVaesenBaseCharacter`). Until NPCs are placed in maps, the server
  spawns the ones listed under `DevNpcs` in `DefaultGame.ini`, near the first player start. They borrow the players'
  character class for a body, with a made-up look.
- **Each NPC is a participant of its own** in the instance's voice room, so the game plays its voice from its
  character exactly as it plays a player's (see [Proximity-Voice.md](Proximity-Voice.md)).
- **Who is spoken to**, with one NPC near: looking at it, saying its name, or carrying on a conversation alone with
  it. With several near, the rules of the requirements, Part 1. Claude has the last word and may answer `[silent]`.
- **Mood.** Claude starts every reply with a mood (`[wary]`, `[afraid]`, `[amused]`...). The mood moves the NPC's
  ElevenLabs voice settings (steadiness, expressiveness, speed), and the server gets it back for animation later.
  With the fast voice model the effect is modest; the words carry most of it. ElevenLabs' v3 models act on stage
  directions and are far more expressive but slower (`NPC_TTS_MODEL`; that path is untested).
- **A voice of its own.** Each character file names an ElevenLabs voice and how it sounds at rest.
- **Interruptions.** Two words into talking over an NPC, at it, and it stops; it remembers only what it got out.
- **Its own voice coming back** through a player's microphone is recognized and ignored, until echo is cancelled.
- **The NPC turns to whoever speaks to it** (the server does this from the director's answer).
- **Subtitles** (since 2026-12-01): each sentence an NPC says is shown at the bottom of the screen as "Name: sentence",
  from the moment it begins to sound, to every player near enough to hear the voice. The director returns the
  NPC's latest sentences in its answer to the game server, the server passes new ones to the clients
  (`AVaesenBaseCharacter::MulticastSay`), and the client draws them (`SVaesenSubtitles`). A sentence appears up to
  half a second after its sound, because the server asks twice a second. No setting to turn them off yet.

Running it: copy `NpcDirector/.env.example` to `.env.local`, fill in the three keys, then `uv run director.py`.
`uv run talk.py caretaker` talks to an NPC by typing, with only the Claude key, for writing character files.
`uv run pytest` runs the tests.

Since 2026-12-01 an NPC can also be swayed (skill checks made from what players say), hand over an item, leave or
refuse a conversation, give itself away to a sharp-eyed listener, and speak first to someone arriving. What of that
is built and what isn't is listed in [NPC-Dialogue-Requirements.md](NPC-Dialogue-Requirements.md), Part 0,
section 3. None of it has been played yet.

Not in this version: whisper, NPCs talking to each other, NPCs moving (walking off, following), memory between
sessions, character files from the Mystery framework, the "an NPC can hear you" cue, and
telling clients whom an NPC attends to (it only turns).

An NPC looks at the player it attends to, and turns to them: [NPC movement](NPC-Movement.md).

## Proximity voice between players

Players hear each other by distance, through the same LiveKit room and the same code that plays NPC voices.
A first version is built: [Proximity-Voice.md](Proximity-Voice.md).

- **Each voice is played from its character.** The client gets every nearby speaker as its own stream of sound and
  plays it from that player's (or NPC's) actor, so Unreal's attenuation does distance and direction.
- **The server decides who can receive whom.** The game server reports who is within hearing range, and the API tells
  LiveKit which voices each client is subscribed to (`UpdateSubscriptions`). A voice out of range isn't sent at all,
  so nobody can listen in with a modified client. Subscribe a little beyond hearing range, so a voice doesn't cut in
  and out at the edge.
- **Whisper** is a shorter range for both, players and NPCs.
- **One microphone stream per player** serves both: other players hear it, and the NPC director transcribes it.

## LiveKit in the Unreal client

Checked 2026-11-30.

- **LiveKit has no Unreal SDK.** Its game-engine SDK is for Unity only.
- **Its C++ SDK is the way in** ([livekit/client-sdk-cpp](https://github.com/livekit/client-sdk-cpp), Apache 2.0).
  It's official, at v1.13.1, with releases every week or two and prebuilt Windows x64 and Linux binaries. It has what
  we need:
  - each remote voice as its own stream of decoded sound (`AudioStream`), which is what proximity needs;
  - microphone capture with echo cancellation, noise suppression and gain control (`PlatformAudio`), or our own
    sound pushed in (`AudioSource`);
  - subscribing per voice, data messages and RPC.
- **We'd write our own small plugin around it.** The SDK is plain C++ (`std::string`, `shared_ptr`, exceptions), so it
  goes behind a thin wrapper DLL with a C interface, and Unreal talks to that.
- **A community plugin shows it works** ([mgwilt/livekit-unreal](https://github.com/mgwilt/livekit-unreal), UE 5.8,
  Windows and Apple). It's one person's project, pinned to the old C++ SDK 1.3.0, and it lets the SDK play the room's
  sound straight to the speakers. That rules out proximity, so it's a reference, not something to build on.
- **The hard part is echo.** The SDK's built-in echo cancellation expects to play the sound itself. We play it through
  Unreal instead, so we must feed Unreal's final mix to the SDK's `AudioProcessingModule` as the reference. Until
  that works, players need headphones.
- **The game server doesn't join the room.** It reports positions; the API mints the clients' tokens and sets
  subscriptions through LiveKit's server API.

## Not known yet

- **Echo.** See "LiveKit in the Unreal client" below: playing voices through Unreal's audio engine means we must
  cancel echo ourselves, or players on speakers will be heard twice (and transcribed twice).
- **Several players per agent.** LiveKit's `AgentSession` appears built for one user per agent (to be confirmed). The
  director would then run its own transcription per player and its own turn-taking. The Gamemaster already replaces
  much of that.
- **How the game server reaches the director**: through the room's data messages, or through the API.
- **Cost per hour of play**, which depends mostly on how much time players spend near NPCs.
- **Consent and the law** on sending players' voices to a transcription service, per region.
- **Languages.** Swedish and English at least; affects the choice of speech-to-text and voices.

## First test

**Before any NPC:** two clients in one room hearing each other by distance, through the C++ SDK and Unreal's audio
engine. That proves the plugin, and shows how bad echo is without headphones.

**Then:** one NPC, two players, open microphones, one room. Measure:

1. The wait from the end of a line to the NPC's first sound.
2. How often the NPC answers something that wasn't meant for it, and how often it misses something that was.
3. Whether talking over each other and cutting the NPC off feel right.
