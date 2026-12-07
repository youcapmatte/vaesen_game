# Talking NPCs: an overview for discussion

Written 2026-12-01 as a single document to talk through. It covers what the feature is, how it works in the game,
how it's built, what exists today, and what is still undecided. The working documents are
[NPC-Dialogue.md](NPC-Dialogue.md) (design) and [Proximity-Voice.md](Proximity-Voice.md) (the voice layer).

**Where it stands in one line:** players can be in a voice room together from inside the game, and an AI-driven NPC
that listens and answers by voice is built but has not yet spoken, because it has not been run with real service keys.

---

## 1. What it is

Players talk to NPCs by speaking, in their own words, through their microphone. The NPC answers in a voice of its
own. There is no dialogue screen, no list of lines to pick from, and no special mode. A conversation with an NPC
happens the way a conversation between two players happens: you walk up, you look at them, you talk.

Three things make it different from dialogue in most games:

1. **It is open.** The NPC is played by an AI model (Claude) that has been told who the character is, what they know
   and what they hide. It can answer anything, in character, and it can refuse to answer in character.
2. **It is shared.** Several players can stand around one NPC. All of them can speak, all of them hear the same
   answer, and the NPC knows who said what.
3. **It listens when you are not talking to it.** An NPC hears what is said near it, including what players say to
   each other. It does not answer that, but it remembers it and can use it later.

The third point is the one that matters most for a mystery game. If two investigators plan in front of a suspect, the
suspect now knows the plan.

### What it is deliberately not

- **Not a cinematic.** The camera stays where it is. Nobody is locked in place. Another player can walk past, join
  in, or leave.
- **Not a chatbot in a box.** There is no text field to type into as the main way in. Typed text is planned as a
  second way to say something, entering the same conversation.
- **Not push-to-talk-to-the-NPC.** There is no key that means "this is for the NPC". Who you are speaking to is
  worked out from what you do, the way people work it out.

---

## 2. How it works in the game

### A single player and one NPC

You arrive in Castle Gyllencreutz. A caretaker stands a few metres away.

1. You walk toward him. Once you are within about eight metres he can hear you. Nothing visible happens yet.
2. You look at him and say "Good evening. Are you the caretaker here?"
3. He turns to face you while you are still speaking. This happens at once, and covers most of the wait.
4. A second or two after you stop, he answers aloud, in his own voice, from where he stands: quieter if you are
   further away, and from the left if he is to your left.
5. You keep talking. As long as it is just the two of you, you don't have to keep looking at him; he takes what you
   say as a continuation for about half a minute after his last answer.
6. You walk away. Past his hearing distance he no longer hears you, and stops answering.

### Several players and one NPC

Three players stand near the caretaker.

- Ylva looks at him and asks about the cellar. He answers Ylva, and everyone nearby hears it.
- Erik, looking at Ylva, says "Let's go down there tonight when he's asleep." The caretaker does not answer. But he
  heard it, marked as something said to someone else.
- Ylva turns back and asks for the cellar key. The caretaker's answer can now take Erik's remark into account.
- Erik says "Holm, we mean no harm." He isn't looking at the caretaker, but he used his name, so it counts as said
  to him.

### Talking in private

There are three ways, and all of them belong to the world rather than to a menu:

- **Walk away.** Out of earshot is out of earshot.
- **Whisper** (planned). A key that shortens how far your voice carries, to players and NPCs alike.
- **Talk outside the game.** Players will use Discord, and that cannot be stopped. NPCs only hear the in-game voice.
  So speaking in the world is a choice with a risk and a reward, not a rule that can be enforced.

### Interrupting

If you start talking to an NPC while it is speaking, it stops after about two of your words and listens. It
remembers only the part of its sentence it actually got out, so it can react to being cut off. Players murmuring to
each other do not stop it.

### Mood

Every reply has a mood: neutral, warm, amused, wary, afraid, angry, sad, hushed or urgent. The AI chooses it, and
can change it mid-reply. The mood does three things:

- It shapes what the NPC says, since the same model picks the words.
- It changes how the voice sounds: a frightened voice is less steady and faster, a hushed one steadier and slower.
- It is sent back to the game server, so body language and facial animation can follow it later.

### What the player sees

Almost nothing, on purpose. The NPC's attention is the interface: it turns to whoever it is listening to. Planned
additions are subtitles for everything an NPC says, and a small cue that shows when an NPC can hear you. That cue is
needed for honesty too, because a player's voice is sent to a transcription service while they are within earshot.

---

## 3. The rules the NPC follows

These are the decisions that give the feature its character. They are worth challenging.

**Hearing is not being addressed.** Everything said within earshot goes into the NPC's memory of the conversation,
labelled with who said it and whether it was said to the NPC or overheard. Only what is said to the NPC gets an
answer.

**Who is being spoken to** is decided cheaply first, in this order:

1. The speaker is looking at the NPC.
2. The speaker said the NPC's name, or something it is called ("caretaker").
3. The speaker is the one the NPC just answered, nobody else is near, and it was less than about 25 seconds ago.

If none of those hold, the line is treated as overheard.

**The AI has the last word.** Even when a line passes those checks, Claude may decide it needed no answer and reply
with silence.

**When in doubt, stay silent.** An NPC that butts into a private conversation is far worse than one that misses a
cue. If it misses one, the player just says it again to its face.

**One mind per NPC.** There is not one conversation per player. There is one shared memory per NPC per world
instance, and every player near it hears the same answer.

**The server decides who is heard.** The game server, not the player's own client, says which players are within an
NPC's earshot. An NPC only ever listens to those players.

---

## 4. How it is built

There are five parts. Two of them already existed for other purposes.

| Part | What it does | Where it lives |
|---|---|---|
| Voice server | Carries live voice between everyone in a world instance | LiveKit, in Docker for development |
| Voice plugin | Puts the game client in the voice room, sends the microphone, plays each voice from its character | `VaesenGame/Plugins/VaesenVoice` |
| API | Gives a player a pass into the voice room of the instance their character is in | `VaesenAPI`, `POST /api/voice/join` |
| Game server | Reports who is near each NPC and who looks at it; turns the NPC to face the speaker | `UVaesenNpcSubsystem` |
| NPC director | Gives NPCs ears, a mind and a voice | `NpcDirector/` (Python) |

### One room per instance

Each running instance of a world (a guild's hub, a guild's dungeon) has one voice room, named after the instance.
Every player in the instance is in it. Each NPC that has someone near it joins the same room as a participant of its
own. That is the trick that keeps the game simple: to the game client, an NPC's voice is just one more voice in the
room, and it plays it from the NPC's character exactly as it plays a player's voice from theirs.

### The director

The director is a separate small service. It was modelled on the Nexus Table Gamemaster and uses the same three
outside services:

- **Deepgram** turns speech into text.
- **Claude** decides what the NPC says.
- **ElevenLabs** turns the reply into speech.

For each NPC with someone near it, the director holds:

- **Ears:** one transcription stream per nearby player. Because each player's voice arrives separately, the director
  always knows who said what, even when people talk over each other.
- **A mind:** the character file, the conversation so far, and the rules from section 3.
- **A voice:** an ElevenLabs voice of its own, with settings that shift with mood.

### A character file

Each NPC is one small file. The caretaker's holds:

- his name and what else people call him;
- who he is, in a paragraph;
- what he knows (facts he will share);
- what he keeps to himself, each with the condition under which he might let it slip;
- how he speaks;
- his voice and how it sounds at rest;
- words the transcription should expect near him (names, places).

Later these should come from the Mystery framework's character files, so an NPC in a generated mystery knows its
part of the case.

### One exchange, step by step

1. The game server notices a player within the caretaker's hearing distance and tells the director, twice a second,
   who is near and who is looking at him.
2. The director brings the caretaker into the voice room and starts listening to that player only.
3. The player speaks. Deepgram returns the words, and then a signal that the player has stopped.
4. The mind decides the line was said to the caretaker. The director tells the game server he is attending to that
   player, and the server turns him to face them.
5. After a short pause, in case more is coming, Claude is asked for the reply, with the character and the whole
   conversation. The reply streams back with a mood at the front.
6. As each sentence completes, it is sent to ElevenLabs with that mood's voice settings, and the sound is played
   into the room as the caretaker.
7. Every client near enough plays it from the caretaker's character.
8. What he actually said is added to his memory.

### The wait

The expected wait from the end of the player's line to the NPC's first sound is roughly one and a half to two
seconds. That is an estimate from the design, not a measurement; the director logs the real figure for every reply.
Three things are done about it: the NPC turns to the speaker immediately, the reply is spoken a sentence at a time
while the rest is still being written, and the cheap checks for "is this for me" run before any AI model does.

### Choices made, and their alternatives

- **Which Claude model.** The default is Claude Sonnet 5.5 with thinking off, as the Gamemaster uses. Claude Haiku
  5.5 answers sooner and costs much less, with less depth. One setting switches it.
- **Which voice model.** The default is ElevenLabs' fast model, for the short wait. Its mood effect is modest.
  ElevenLabs' v3 models act on stage directions such as a whisper and are far more expressive, but ElevenLabs does
  not recommend them for live conversation because they respond slower. One setting switches it; that path is
  untested.
- **Why LiveKit.** It carries live voice and lets a server-side program join the call as a participant, hear each
  player separately and speak back. It has no Unreal SDK, so the game uses its C++ SDK behind a small bridge of our
  own.

---

## 5. What exists today

| Piece | State |
|---|---|
| Voice server in Docker, API pass for the room | Built and tested |
| Bridge to LiveKit's C++ SDK | Built; a test tone passes through the real server |
| Game client joins the room and sends the microphone | Works in the game (seen 2026-11-30) |
| Hearing another player from their character, fading with distance | Built, **not yet heard**: needs two players |
| NPC director: mind, addressing rules, mood, interruptions, echo guard | Built; 30 unit tests pass |
| Director joins a room when the server reports someone near | Works against the real voice server, with placeholder keys |
| Game server spawns the caretaker and reports who is near | Built; the server log shows him spawned |
| An NPC hearing a player and answering by voice | **Not yet run.** Needs the three service keys |
| NPC visible and turning to the speaker in the game | Built, not yet seen |

So the next concrete step is small: add the three keys, start the director, walk up to the caretaker and speak.

### Known gaps in what is built

- **No echo cancellation.** Players need headphones. Without them, others hear themselves through your microphone,
  and an NPC could hear its own voice. The NPC has a guard against answering itself, but the real fix is to cancel
  echo in the client.
- **Everyone receives every voice in the instance.** Distance only makes it quieter. A modified client could listen
  to the whole instance. The plan is for the server to decide who receives whom.
- **The NPC's body is borrowed.** The caretaker uses the player character with a made-up look, until NPCs have their
  own.
- **Only one test NPC, spawned from a settings file,** not placed in a map.
- **Nothing has been measured**: not the wait, not the cost, not how often an NPC answers something not meant for it.

---

## 6. What comes after

Roughly in the order it would be worth doing:

1. **First real conversation.** Keys in, talk to the caretaker, measure the wait and how it feels.
2. **Two players.** Hear each other by distance; both talk to the NPC; check that overhearing works as intended.
3. **Subtitles and the "can hear you" cue.**
4. **Echo cancellation,** so headphones are not required.
5. **Server-enforced hearing range** for players, and **whisper.**
6. **NPCs that do things:** hand over an item, open a door, walk off, refuse to talk and leave.
7. **Body language from mood,** and lip movement.
8. **Characters from the Mystery framework,** so NPCs know their part of a generated case, and what they learn in
   conversation flows back into the case.
9. **Memory between sessions.**
10. **NPCs that speak first,** or to each other.
11. **Typed text** as a second way in.
12. **Production:** a hosted voice server, the director run as a service, keys in the API's secrets.

---

## 7. Open questions worth discussing

**Feel**

- Is one and a half to two seconds acceptable if the NPC visibly turns and reacts first? What would a "thinking"
  sound or gesture add?
- Should an NPC ever cut in on players? How rarely, and what should trigger it?
- How long should "we are still in conversation" last without looking at the NPC? 25 seconds is a guess.
- How far should an NPC hear? Eight metres is a guess. Should it differ per NPC, or by how loudly a player speaks?

**Fairness and trust**

- Should players always be shown when an NPC can hear them, or is discovering that part of the game?
- Players' voices go to a transcription service while they are near an NPC. What must be said to players, and when?
  This also has a legal side that differs by region.
- Discord makes overhearing avoidable. Is that fine, or should the game reward speaking in the world?

**Game design**

- What can an NPC know about the mystery, and who decides what it may reveal? The character file has "what you keep
  to yourself" with conditions; is that enough for a clue that must not leak early?
- Should what an NPC overhears have mechanical consequences, such as a suspect fleeing or hiding evidence?
- How do the tabletop rules fit in? When does a conversation call for a skill test (Manipulation, Observation), and
  who calls for it: the NPC's AI, a game-master AI above it, or the player?
- Can an NPC lie? Can it be persuaded, frightened or bribed, and does that need rules or just good characterisation?

**Scale and cost**

- Every player near an NPC is transcribed continuously, and every reply costs a model call and speech synthesis.
  What does an hour of play cost? Unknown until measured.
- How many NPCs can be "awake" at once in one instance? Each one near a player is a participant in the room.
- Which languages? Swedish and English at least affects the choice of transcription and voices.

**Safety**

- Players will try to make NPCs break character or say things they shouldn't. The character is told to stay in the
  fiction, and Claude can decline, in which case the NPC deflects in its own words. Is more needed?
- What about what players say to each other near an NPC that has nothing to do with the game?

---

## 8. Words used here

- **Earshot:** the distance within which an NPC hears a player. Decided by the game server.
- **Addressed:** said to the NPC, as opposed to overheard.
- **Overheard:** said near the NPC to someone else. Remembered, not answered.
- **Instance:** one running copy of a world, such as one guild's hub.
- **Voice room:** the live voice call of one instance.
- **Director:** the service that runs the NPCs' hearing, thinking and speaking.
- **Character file:** the description of one NPC that the AI plays from.
- **Mood:** the feeling a reply is spoken in; it shapes the voice.
- **Barge-in:** a player interrupting an NPC by starting to speak to it.
