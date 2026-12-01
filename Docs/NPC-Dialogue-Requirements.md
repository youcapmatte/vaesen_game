# NPC Dialogue System: Requirements

Requirements for the whole spoken NPC dialogue system in the game: hearing, addressing, replying, voice, memory and
the link to the mystery engine. Changes and additions to what [Talking-NPCs-Overview.md](Talking-NPCs-Overview.md)
describes as built. Written 2026-12-01; more parts will be added. Language: English only, for speech, transcription,
voices and text.

**Status: requirements. None of this is built unless a part says "as built".** All figures marked "start" are
guesses to be tuned; none has been measured.

Parts:

0. The total wait, and build order. **[New]**
1. Addressee resolution: who a spoken line is meant for.
2. Typed text: playing without speaking.
3. Voices and mood.
4. Character data from the mystery engine.
5. Proximity voice and whispering.
6. Automatic skill checks in conversation.
7. NPCs that act.
8. NPCs that speak first.
9. Consent and stored speech.
10. Delays and poor connections.

More parts to follow.

## How changes are marked

This version includes the changes from the review on 2026-12-01. A point marked **[Changed]** was altered from the
first draft, and **[New]** was added. Unmarked text is as first written.

| Part | What changed |
| --- | --- |
| 0 | New: one budget for the wait before an NPC speaks, and the order to build in |
| 1 | The server sends gaze history, the director works out dwell; body facing dropped; a mentioned name is not an address; a content check added; the fast call is merged with Part 6 |
| 2 | Text-only mode no longer keeps the text field open |
| 3 | Uniqueness comes from the no-clash rule, not from settings; pronunciation of Swedish names added |
| 4 | Knowledge is saved when a conversation ends, with a live flag for overheard threats; context ordered for caching |
| 5 | The whisper key decides privacy; detection is a role-play bonus that can only shrink range; a spike is required |
| 6 | What was said weighs most; attempts span several lines; "read" is a passive check; one merged fast call |
| 7 | The model is told what the NPC holds; a smaller first action list |
| 9 | Stored speech is treated as personal data; training is a separate opt-in; the two cues are one |
| 10 | Timing is as the server hears it, with a grace period; the thinking cue starts at 2.5 s |

# Part 0: The total wait, and build order **[New]**

## 1. One budget for the wait

Several parts add a step between the end of a player's line and the NPC's first sound. Each looks cheap alone.
Together they decide whether the NPC feels alive, so they share one budget.

- **Target for first sound:** 1.5 to 2 seconds after the player stops speaking (start; unmeasured).
- **Before the reply call starts,** everything must fit inside the existing short pause (0.6 s, as built): the
  addressing rules, the line triage call (below), and the skill check in code.
- **One fast call, not two.** Addressee resolution (Part 1) and attempt detection (Part 6) are one call to a fast
  model, the **line triage call**. It returns the addressee when the rules could not decide, and the kind and
  quality of any social attempt.
- **Nothing else waits in front of speech.** The character context (Part 4) is fetched when a player comes near,
  not when they speak. The runtime guard (Part 4) and action validation (Part 7) run alongside the streamed reply
  and may hold back one sentence, never the whole reply.
- **Measured on every line:** end of speech, triage done, first reply words, first sound. A part that breaks the
  budget is changed, not the budget.

## 2. Build order

No NPC has answered a player by voice yet. That comes first, and each later step is tested in play before the next.

1. One NPC answering one player by voice, with the wait measured.
2. Subtitles, the recording indicator and consent (Parts 9 and 10), so others can test it.
3. The central addressee decision with rules only, then with the triage call (Part 1). Two NPCs, two players.
4. Typed text (Part 2).
5. Character data from the mystery engine (Part 4), and kept voices (Part 3).
6. Server-decided hearing and the whisper key (Part 5), after its spike.
7. Skill checks (Part 6), then actions (Part 7).
8. NPCs that speak first (Part 8). Whisper detection from audio (Part 5).

Parts 6 to 8 are intentions until step 3 has given real figures for the wait and for wrong replies.

## 3. Built so far

2026-12-01, in `NpcDirector/` and `UVaesenNpcSubsystem`. Tested in code and against the local voice server.
**Tried with real speech once** (step 1): one player, two NPCs, a line addressed by name; the first sound came
2.25 s after the line ended (Claude's first words at 1.7 s). The total-wait budget isn't measured beyond that.

- **Subtitles** (step 2, Part 2 section on NPC replies): each sentence shows as "Name: sentence" from when it begins
  to sound, to players within hearing distance. Not built: the setting to turn them off, the chat log, the
  recording indicator and consent.

- **The wait is measured** for every answer and logged: whom the line was for, Claude's first words and the first
  sound, each in milliseconds after the line was heard to have ended (Part 0, section 1).
- **One decision per line** (Part 1). The director now listens to each player once per instance, not once per NPC,
  decides whom the line is for, and gives it to every NPC in earshot as said to it or overheard.
  - Rules: `npc_director/addressing.py`. Hearing and delivery: `npc_director/instance.py`.
  - **The line triage call** (`Triage.assess` in `claude.py`, `NPC_TRIAGE_MODEL`, default Haiku) is the one fast
    call of Part 0: whom an unclear line was for, and whether a line said to an NPC is an attempt. Measured against
    the real model: 0.65 to 0.75 s, about 1.1 s on a cold start. That is over the 0.6 s pause, so an answer waits
    for it until 1.0 s after the line at most, then goes ahead without it. Its prompt is too short to be cached.
  - The NPC the rules pick turns to the speaker while they are still speaking (Part 1, section 5).
  - Every line is logged as one line of JSON on `npc-director.lines` (Part 1, section 7). `GET /stats` on the
    director gives the share of lines the model decided and its average time. Flagging by players is not built.
- **Gaze history from the game server** (Part 1, section 3): ten samples a second, the last three seconds in every
  report, taken from the player's camera.
- **Role and keywords** per NPC are in its character file (`role`, `keywords`).
- **A second test NPC**, the housekeeper Greta Lind, stands beside the caretaker, so two NPCs can be tried. Her
  ElevenLabs voice id is unverified.

Built 2026-12-01 from Parts 6 to 8, as far as they need nothing the game lacks. Tested in code, and each model call
tried once against the real model; **none of it has been played**.

- **Skill checks (Part 6).** `attempts.py`, `rules.py`.
  - The triage call says whether a line is an attempt, which kind, whether it starts one, adds something new or
    repeats, what is asked, how much, and how good the attempt is.
  - An attempt runs over several lines: checked once when the ask is clear, once more for each fresh argument;
    repeating is not checked and wears the NPC's patience. Several players arguing for one thing are one attempt.
  - The rule set is behind an interface (`RuleSet`). `VaesenRules` maps kinds to Manipulation or Inspiration with
    Empathy. What was said weighs most, then the size of the ask and the NPC's attitude; ability shifts the lines;
    chance is small (`NPC_CHECK_CHANCE`).
  - The result goes to the reply model as an outcome in words, never numbers. A failed threat or lie worsens the
    NPC's attitude to that speaker.
  - **Reading someone** is passive: when the NPC lies or hides a feeling, its reply carries a tell, and each
    listener who passes an Observation check sees it as a private line in italics. The others see nothing.
  - Every checked or repeated attempt is logged on `npc-director.attempts`.
  - **Not built:** characters have no abilities in the game, so everyone checks as an average investigator until
    the game server sends them (`abilities` in the report). Red lines and channel conditions come from Part 4;
    until then the reply model holds the NPC to its own secrets. Flagging a misread attempt.
- **Actions (Part 7), first step.** The reply model marks what the NPC does; the director proposes it; the game
  server checks and carries it out (`UVaesenNpcSubsystem::TakeAnswer`); a refusal goes back and the NPC covers for
  it. The action fires as the sentence before it ends.
  - **Give item:** built. The server reports what each NPC holds; it checks that the NPC still has it, that it is
    not a quest item, that the receiver is within reach and has room.
  - **Leave conversation** and **refuse to talk** (it still overhears): built, in the director.
  - **Not built:** point or show (nothing in the world is named yet), all "later" actions (they need NPC
    movement), and the checks against drives, channels and deeds (Part 4).
- **Speaking first (Part 8).** `NpcSession.opening`, `Instance._offer_openings`.
  - Built: a greeting when someone comes within earshot, recognition of someone spoken with before, and an errand
    the NPC gave being brought up when they return. The NPC's `forwardness` decides how readily; Claude decides
    whether and what, and may stay silent.
  - Built: at most one NPC speaks to an arrival, none while people near are talking, one unprompted line per
    person per two minutes, one greeting per scene.
  - **Not built:** errand done from world state, an NPC seeking players out, reactions to trespass, pre-voiced
    greetings. They need the mystery engine, NPC movement or game events.

Where the code differs from Part 1 as written:

- A name counts as an address when it stands alone between pauses ("Holm, where is the library?"), follows a
  greeting, or the line is three words or fewer. This leans on the transcript's punctuation.
- Looking near NPCs without a clear target is ambiguous, and so is a follow-on line when other players are near.
  Both go to the model.

# Part 1: Addressee resolution

How the NPC director decides which NPC, if any, a player's spoken line is meant for. Extends the addressing rules in
Talking-NPCs-Overview.md, section 3.

## 1. Goal

A player never has to say an NPC's name. The director concludes who is being spoken to the way a person standing
there would: from where the speaker looks, what they say, and who they were just talking to. This must work when two
or more NPCs are within earshot, and it must stay cheap.

## 2. Principles

- **One decision per line.** The director decides the addressee once for each finished line, centrally. NPCs never
  decide independently, so two NPCs never answer the same line. (As built, each NPC decides alone; this replaces it.)
- **Cheap first, AI only when unsure.** Plain code rules decide the addressee for most lines. A model decides it only
  when the rules are ambiguous.
- **When in doubt, stay silent.** A missed cue costs the player a repeat. An NPC butting in costs immersion.
- **Everyone in earshot remembers.** Every NPC in earshot records the line, marked as addressed to it or overheard,
  whatever the decision.

## 3. Signals

**[Changed]** The game server does not know when a line ends; the director does, from the transcription. Voice and
gaze also reach the director by different routes with different delays. So the server sends raw gaze with times, and
the director matches it to the line.

The game server reports about each player near an NPC, in every report:

| Signal | Meaning |
| --- | --- |
| Gaze history | The last 3 seconds of gaze samples (start: 10 per second), each with a server time, the NPC the view centre is on, if any, and the angle off centre |
| Distance | Distance from the player to each NPC in earshot |

The director works out from the gaze history, for the time the line was spoken and the second before it:

| Signal | Meaning |
| --- | --- |
| Gaze target | The NPC looked at for most of the line |
| Gaze dwell | How long each nearby NPC was looked at |
| Gaze change | Whether the gaze moved to another NPC, and when |

**[Changed]** Body facing is left out. It is added only if playtests show gaze alone gets it wrong.

The director holds:

| Signal | Meaning |
| --- | --- |
| Name match | The line contains an NPC's name or one of its handles ("undertaker", "baker") |
| Conversation partner | The NPC that last answered this speaker, and how long ago |
| NPC role summary | One line per NPC: occupation and what they would plausibly know about |
| Role keywords **[New]** | A short word list per NPC, from its role ("bread", "loaf", "oven" for the baker) |
| Recent turns | The last few lines near these NPCs |

## 4. Decision

### 4.1 Rules (code, every line)

Evaluated in order. The first rule that gives a single clear answer decides.

1. **Only one NPC in earshot:** use the existing rules (gaze, name, follow-on window).
2. **Name as address:** **[Changed]** the line uses exactly one NPC's name or handle to address it: at the start or
   end of the line, or in agreement with gaze. That NPC is addressed. A name that is only mentioned ("Anders told me
   so", said while looking at the baker) decides nothing, and the next rules apply.
3. **Content against gaze:** **[New]** the line contains role keywords of an NPC in earshot other than the one
   looked at, and none of the looked-at NPC's. The line is ambiguous. This rule only ever sends a line to the model;
   it never picks an addressee itself.
4. **Clear gaze:** the speaker's gaze was on one NPC for most of the line, within a tight angle, and no other NPC is
   within a confusable angle. That NPC is addressed.
5. **Gaze switched:** the gaze moved to a new NPC before or early in the line and stayed there. The new NPC is
   addressed. (Turning from the undertaker to the baker.)
6. **Follow-on:** no gaze target, the speaker's conversation partner answered within the follow-on window
   (start: 25 s), and no other NPC is a plausible target. The partner is addressed.
7. **No cue at all:** nobody is looked at, named or in conversation. Overheard by all.

If none of these gives a single answer, the line is **ambiguous** and goes to 4.2.

### 4.2 Ambiguous lines (fast model)

Cases that reach here include: two NPCs close together within the gaze angle; gaze on one NPC but content that fits
another (asking about bread while facing the undertaker); a follow-on line whose topic fits a different NPC better.

- **[Changed]** The addressee is decided by the line triage call (Part 0), the same call that detects social
  attempts (Part 6). It gets: the line, the speaker, each candidate NPC's role summary, gaze and dwell figures, the
  conversation partner, and the last few turns.
- For the addressee it returns one of: an NPC id, `none` (said to another player or to nobody), or `unsure`.
- `unsure` is treated as `none` (overheard).
- The prompt is small and fixed apart from the line, so its stable part is cached.

### 4.3 Final say

The addressed NPC's reply model may still answer with silence if the line needed no answer, as today.

## 5. Performance

- Rules: under 5 ms per line.
- **[Changed]** The triage call starts as soon as the end of the line is detected and must finish inside the
  existing short pause (0.6 s), so it adds nothing to the wait. Its real speed is unmeasured.
- The addressed NPC turns to face the speaker as soon as the decision is made. For lines decided by gaze rules, it
  may turn during the line, as now.

## 6. Cost

- **[Changed]** The triage call runs once for every line addressed to an NPC, because it also detects attempts
  (Part 6), and once for every ambiguous line. Lines the rules mark as overheard cost no call.
- The model decides the addressee only for ambiguous lines. Target: under 15% of lines in scenes with two or more
  NPCs, 0% with one.
- Each call is small (a few hundred input tokens, under 30 output tokens).
- Log every call, so the real share of ambiguous lines and its cost can be measured.

## 7. Logging

For every line: speaker, NPCs in earshot, the signals, which rule decided or that the model decided, the model's
answer and latency, and the final addressee. Players can flag a wrong addressee; flags are linked to the logged line.

## 8. Acceptance tests

1. Undertaker and baker 1.5 m apart. The player looks at the undertaker and asks about a funeral: the undertaker
   answers, by rule 4 or 5.
2. The player then turns to the baker and asks about bread: the baker answers, by rule 5; the model does not decide
   the addressee.
3. The player faces the undertaker but asks "and what does your bread cost?": rule 3 marks it ambiguous, and the
   model picks the baker.
4. The player looks at another player and says "let's come back tonight": no NPC answers; both record it as
   overheard.
5. Two NPCs stand so close that both are in the gaze angle and the line fits both: the model answers, or the line is
   overheard if it is unsure; never both NPCs answering.
6. **[Changed]** A single NPC in earshot: the model never decides the addressee.
7. **[New]** The player looks at the baker and says "Anders told me you bake for the manor": the baker answers;
   Anders, in earshot, records it as overheard.

## 9. Open questions

- Gaze angle and dwell thresholds: start values to be tuned in playtests.
- **[New]** How good the view centre is as a stand-in for gaze in third person, where the camera sweeps over NPCs
  and players frame their own character. If it is poor, the conversation partner must weigh more than gaze.
- Whether the model may also return "addressed to the group", where the most relevant NPC answers.
- Whether to pass the speaker's previous line for context, at a small cost in prompt size.
- Who writes the role keywords: the mystery engine, or the model once per character.

# Part 2: Typed text

A player who can't or won't speak can play the whole game by typing. Typed lines enter the same conversation as
spoken ones and are handled the same way. This is a requirement, not a later extra: no part of the game may depend on
having a voice.

## 1. Input

- A chat key opens a text field in the game. Enter sends the line; Escape cancels.
- Typing is possible while walking and looking around, so gaze still works as an addressing cue.
- **[Changed]** A setting lets a player use text only: their microphone is never sent. The text field still opens
  with the chat key, since a field that is always open would take the keys used for moving.

## 2. Same path as speech

- A sent line enters the director where a finished transcribed line would, with the speaker, a timestamp and the
  gaze signals taken **when the player started typing** and **when they sent**.
- Addressee resolution (Part 1) runs unchanged. For gaze, the rules use the start of typing or the moment of
  sending, whichever gives a single clear target; if they disagree, the line is ambiguous and goes to the model.
- Every NPC in earshot records the line, addressed or overheard, exactly as for speech. Typing is not a way to hide
  from NPCs.

## 3. Timing

- Typing is slower than speaking. The follow-on window (Part 1, rule 6) counts from when the player **started
  typing**, not when they sent, and is longer for typed lines (start: 60 s).
- While a player is typing near an NPC it is talking to, the NPC waits rather than ending the conversation, and may
  show it is waiting (looks at them, a small gesture).
- A typed line never interrupts an NPC mid-sentence by itself; the NPC finishes its sentence, then answers. The
  player may set the option "my typing interrupts" if they want it to.

## 4. Others must perceive it

- Nearby players see the line as a speech bubble above the typing player's character and in the subtitle and chat
  log, with the speaker's name.
- Optional, per player, and later: the line is read aloud in a voice the player chooses, positioned at their
  character like a spoken voice. Only players hear this voice; NPCs work from the text itself, so it is never
  transcribed again.
- Whisper applies to typed lines too: a whispered line is shown only to players within whisper range and heard only
  by NPCs within it.

## 5. NPC replies

- NPC replies are spoken as usual and shown as subtitles by default (a player setting to turn them off comes later),
  so a player who can't hear can follow too.
- The reply model is told the line was typed, only so it does not comment on someone's voice or tone.

## 6. Acceptance tests

1. A text-only player walks to the caretaker, looks at him, types a question: he answers by voice and subtitle.
2. With an undertaker and a baker side by side, a typed bread question while facing the baker goes to the baker; the
   model does not decide the addressee.
3. Two players plan by typing near a suspect: the suspect records both lines as overheard.
4. A player takes 40 s to type a follow-up after the NPC's last answer, with nobody else near: it is still taken as
   said to that NPC.
5. Other players nearby see the bubble; with read-aloud on, they hear it from the typing player's position.

## 7. Open questions

- Whether text-only players get any help to keep pace in fast group scenes, such as quick phrases.
- Whether typed lines may be longer than a spoken turn, and how the NPC handles a long paragraph.
- Which read-aloud voices to offer, and whether they cost an ElevenLabs call per line.

# Part 3: Voices and mood

Every NPC keeps one recognisable voice for as long as it exists, and speaks each reply in a mood the reply model
chooses from the conversation. Voices come from ElevenLabs.

## 1. A voice per character, kept

- Each character instance stores its voice: an ElevenLabs voice id plus its base settings (speed, stability, style).
- The voice is assigned once, when the character is created or first given a voice, and never changes afterwards.
  Later conversations, sessions and mysteries use the same voice.
- Voice assignment is part of the character record, so it persists with the Society's world like the rest of the
  character.

## 2. Many voices that feel unique

- **Voice library:** a curated set of base voices (start: 40 to 50), each tagged by gender, age band, build,
  temperament and register (rough, plain, refined). Generated with ElevenLabs voice design from period-fitting
  descriptions ("weathered old farmhand, slow, gravelly"), reviewed by the owner, stored as content.
- **Assignment:** **[Changed]** code picks a base voice whose tags match the character's identity, and gives the
  character its own base settings (pace, steadiness) within a narrow range. The settings give a character its manner.
  They do not make one base voice sound like two people, and mood (section 3) moves the same settings, so the range
  must leave room for it.
- **No clashes nearby:** **[Changed]** this rule is what makes voices feel unique. No two characters on the same
  level, or in the same scene, share a base voice. Canonical and core characters get a base voice no one else in the
  Society's world uses.
- **Growth:** if a level would need more voices of a kind than the library has, the library is extended through
  voice design, not by breaking the clash rule.

## 3. Mood

- **Who decides:** the reply model sets the mood, not a separate monitor. It writes the words, so words and tone stay
  consistent, and no extra call adds latency.
- **From the conversation, not stored:** mood is not saved between replies. Each reply's mood is judged afresh from
  the conversation so far and the character's state: what was said to them, insults, threats, kindness, what they
  fear is coming out. The reply prompt says so explicitly.
- **Mid-reply changes:** the mood may change from sentence to sentence; each sentence carries its own mood tag. (As
  built, a reply has one mood.)
- **Moods:** neutral, warm, amused, wary, afraid, angry, sad, hushed, urgent.
- **Voice effect:** each mood maps to changes of the character's base settings, never a different voice.
- **The character's deeper state** (attitude toward the Society, desperation tier) is owned by the orchestrator and
  given to the reply model as input; it shapes mood but is not mood.

## 4. Expressiveness versus speed

ElevenLabs' fast model keeps the wait short but changes mood only slightly. Its v3 models act moods out far better
but answer more slowly.

- Default: the fast model.
- Test v3 on the caretaker and measure the wait and the difference in feel before deciding.
- A possible mix to test: the fast model for ordinary lines, v3 for short, strongly emotional lines where the wait
  matters less.

## 5. Swedish names **[New]**

The game is in English, but names of people and places are Swedish (Gyllencreutz, Jönåker, Anders Holm).

- **Hearing them:** names from the case and the level are given to the transcription as expected words (Part 4).
- **Saying them:** an ElevenLabs pronunciation dictionary per case, so English voices say the names right. To be
  verified on the fast model: the models differ in which dictionary rules they accept.
- Subtitles always show the correct spelling.

## 6. Acceptance tests

1. Talk to the caretaker, end the session, return next session: same voice.
2. Five residents on one level: no two share a base voice.
3. Insult an NPC mid-conversation: its next reply is tagged angry or wary, and sounds it.
4. A reply that starts calm and ends frightened carries two moods and the voice changes within it.
5. **[New]** An NPC says "Gyllencreutz" in a way a Swedish speaker accepts.

## 7. Open questions

- Library size, and the cost of voice design versus licensed voices.
- Whether v3 is fast enough for live play.
- Whether a change of settings between two sentences is heard as a mood change or as a break in the voice.

# Part 4: Character data from the mystery engine

NPCs in the game speak from the mystery engine's character records, not from hand-written character files. The
engine already defines these records (DESIGN.md sections 4.4, 6.4, 8 and 11.3); the dialogue system reads them and
writes back to them.

## 1. What each character has

From the engine, kept as separate structures:

| Part | Holds | Where it lives |
| --- | --- | --- |
| Identity | Name, handles, age, occupation, rank, home, appearance, personality, how they speak, background, voice (Part 3) | Character instance (per Society) |
| Knows | Facts they know, each with how they learned it and when; world facts and case facts alike | Instance, plus the case cast entry |
| Remembers | What happened with the Society and other characters, past mysteries included | Instance |
| Thinks | Beliefs and suspicions, possibly wrong | Instance, plus the case cast entry |
| Wants | Drives, fears, guilt, belief about their own exposure, desperation tier, permitted actions | Case cast entry; drives also on the instance |
| Ties | Attitude toward the Society and each investigator, relationships with other characters, network | Instance |
| Case part | Plot role, secrets, lies, routine, the channels they hold and the conditions for revealing each | Case cast entry |

## 2. Replaces the character file

- The director's hand-written character file is replaced by a context built by the engine's
  `CharacterContextBuilder` from the records above.
- The old file's "what he keeps to himself, with conditions" becomes the engine's channels with access conditions,
  plus secrets and lies.
- Words the transcription should expect (names, places) are taken from the case and the level.
- The hand-written file stays as a fallback for test NPCs with no case.

## 3. Information boundaries

- The NPC's context holds only its own records: never the case truth, other characters' secrets, or what it did not
  witness.
- A reply that would reveal something the speaker does not know is checked by the runtime guard (DESIGN.md 11.6)
  before it is spoken. **[Changed]** The guard runs alongside the streamed reply and may hold back one sentence, not
  the whole reply (Part 0).
- A channel is revealed only when its access conditions are met (trust, a fact the players already know, a
  successful check, a time).

## 4. What conversations write back

**[Changed]** An open microphone hears mishearings, half sentences and real-life talk. Saving each heard line as a
fact would fill the NPC's knowledge with noise. So lines are logged as heard, and knowledge is drawn from them later.

- **During a conversation,** everything an NPC hears, addressed or overheard, goes into the conversation log with
  its source ("told by <investigator>" or "overheard from <investigator>"). The NPC has the whole log in mind while
  the conversation lasts.
- **When the conversation ends** (nobody in earshot for a set time), the off-topic filter (Part 9) runs first. The
  engine then draws knowledge entries, memory entries and attitude changes from what is left.
- **A live flag for overheard threats.** **[New]** A suspect who overhears the investigators' plan must be able to
  act on it before they arrive, so this cannot wait for the end.
  - It runs only for NPCs with something to hide in the current case (a secret, a lie, an exposure belief).
  - Once per pause in the overheard talk, a fast model is asked: does this threaten this character? It gets the
    overheard lines and the character's own secrets and fears, nothing else.
  - A yes is sent to the engine at once. The engine raises the character's exposure belief and tension, and may
    have it act (hide evidence, flee).
- What the players learn from an NPC goes into the discovered-facts ledger as soon as it is said.
- Attitude toward the Society and the speaker changes with how they are treated.

## 4b. Data flow

The NPC director (Python) never reads the database or the case packet itself. It asks the C# engine, through the
API, for a bounded context, and reports back what happened.

1. **Wake:** when the game server reports a player near an NPC, the director calls the API for that NPC's context
   (Society, instance, character). This happens before anyone speaks, so it adds nothing to the wait.
2. **Context:** the engine's `CharacterContextBuilder` returns the three layers:
   - **World:** the setting's world truths, the level's public facts, and this Society's world overlay.
   - **Mystery:** the character's own cast entry for the current case, if any: knows, thinks, wants, secrets, lies,
     routine, held channels with their conditions. Never the case truth.
   - **Players:** the character's attitude toward the Society and each present investigator, and its memories of
     them.
3. **Order:** **[New]** the context is laid out with what rarely changes first (identity, world, case part) and what
   changes during play last (attitude, tension, newly learned facts), so a refresh does not undo the prompt cache.
4. **Cache:** the director keeps the context for the conversation and refreshes it when the engine signals a change
   (a fact learned, an attitude changed, tension or desperation changed).
5. **Write-back:** after each exchange the director sends the API what was heard (addressed or overheard, by which
   character), what the NPC said, check results (Part 6) and actions taken (Part 7). The engine keeps the log, acts
   on live flags at once, and draws knowledge from the log when the conversation ends (section 4).
6. **Guard:** risky segments go to the engine's runtime guard (DESIGN.md 11.6) through the same API.

The engine stays the single owner of knowledge and spoiler rules; the director handles hearing, voice and timing
only.

## 5. Acceptance tests

1. An NPC from a generated case answers from its own knowledge and refuses, in character, what it does not know.
2. A gated clue is not given until its condition is met.
3. Something an investigator tells an NPC is known to that NPC next session.
4. A suspect who overhears the investigators plan to search its home acts on it before they arrive.
5. **[New]** Two players talk about their dinner near an NPC: next session the NPC knows nothing of it.
6. **[New]** An NPC with nothing to hide overhears a plan: no live flag call is made.

## 6. Open questions

- Where the engine runs for the game: the same C# engine behind the API, called by the director.
- How much everyday knowledge (neighbouring towns, other villagers beyond the NPC's own relationships) should come
  from data rather than the model's own period knowledge.
- What counts as "risky" for the guard, and who decides it without another model call.

# Part 5: Proximity voice and whispering

Players hear each other by distance, and NPCs hear players by the same rules. Whispering shortens how far a player's
voice carries, for players and NPCs alike. The server decides who hears whom, so a whisper is truly private, not just
quieter.

## 1. Proximity voice between players

- Players hear each other only within a hearing range (start: 20 m), louder when closer and positioned at the
  speaker's character.
- The game server decides, from positions, which players receive each player's voice. A client never receives a
  voice it should not hear. This replaces today's behaviour, where every client receives every voice in the instance
  and distance only lowers the volume.
- NPC earshot (start: 8 m) uses the same server-side decision.

## 2. Speaking modes

| Mode | Players hear within | NPCs hear words within | How |
| --- | --- | --- | --- |
| Normal | 20 m | 8 m | Default |
| Whisper | 2 m | 1.5 m | Hold the whisper key; or detected when the player whispers (section 3) |
| Shout (later) | 40 m | 20 m | Hold the shout key |

All ranges are configuration, tuned in playtests.

## 3. Whispering

**[Changed]** Two ways to whisper, with different promises.

- **The whisper key decides what is private.** While it is held, the player's voice is sent only to players within
  whisper range, and only NPCs within whisper range transcribe it. This is the only way to be sure. It applies from
  the first sound, since the key is held before speaking.
- **Whispering for real is a role-play bonus.** Players whisper as they would at a table. The client detects
  whispered speech from the audio (no voiced pitch, low energy), with a short per-player calibration of their
  microphone, and shortens the range to whisper range without the key.
  - Detection can only ever shrink how far a voice carries. It never widens it.
  - It is not a privacy promise. It can miss, and the first fraction of a second is sent at normal range before it
    reacts. The game says so where whispering is explained.
  - It stays in the requirements as wanted behaviour, built after the key (Part 0, build order).
- Whispered speech sounds whispered to listeners (a filter in the client, or the player actually whispers), so it is
  clear to everyone what they heard.
- A typed line sent in whisper mode follows the same ranges (Part 2).
- A whispered line to an NPC is answered by the NPC in a hushed mood, also carried only to players within whisper
  range.

## 4. Noticing whispering

- NPCs between whisper range and normal earshot notice that people are whispering, without hearing the words. This
  is recorded as an event ("saw the investigators whispering by the cellar door"), not as words.
- A suspicious or guilty NPC may react: raise its exposure belief, watch them, or ask what they are discussing.
- Players within normal range likewise see a whisper cue on the whisperer, but hear nothing.

## 5. Privacy cue

- The "an NPC can hear you" cue shows whether an NPC is within earshot for the player's current mode, so a player
  can tell whether a whisper will be heard. It is the same icon as the recording indicator (Part 9).
- **[Changed]** The cue shows a whisper as private only while the key is held.
- Transcription runs only for players within an NPC's earshot for their current mode; a whisper outside 1.5 m of any
  NPC is never transcribed.

## 6. Spike before building **[New]**

Changing who receives a voice from one utterance to the next is the riskiest technical item in this document. Before
this part is built, a spike must show:

- how fast the voice server applies a change of who receives a voice, measured;
- that nothing of a key-held whisper reaches a client outside whisper range;
- that the edge of hearing range does not make voices cut in and out (receive a little beyond the range heard).

## 7. Acceptance tests

1. Two players 10 m apart hear each other; at 25 m they do not, and their clients receive no audio from each other.
2. Two players whisper with the key 1 m apart; a third player 5 m away hears nothing and receives no audio.
3. Investigators whisper 4 m from a suspect: the suspect records that they whispered, not what they said.
4. A player whispers to an NPC from 1 m: it answers hushed, and only players within 2 m hear the answer.
5. **[New]** A player speaking normally is never widened or cut off by a wrong whisper detection for more than a
   moment, and the whisper cue shows when detection has shortened their range.

## 8. Open questions

- Whether walls and doors block or dampen voice.
- Whether a whisper filter is applied automatically or players are expected to whisper.
- Whether NPCs speak louder or softer by situation, using the same ranges.
- Whether the microphone's noise suppression removes the cues whisper detection listens for.

# Part 6: Automatic skill checks in conversation

Players never roll dice and never pick a skill from a menu. They just talk. When what they say is an attempt to
persuade, deceive, intimidate or charm someone, the system detects it, code checks the character's relevant ability,
and the NPC responds according to the result, taking everything else into account.

## 1. No dice, no dialogue options

- There is no dice roll, no dice animation and no prompt asking the player to roll.
- There are no dialogue options such as "[Persuade]" or "[Intimidate]". The player's own words are the attempt.
- The player is never shown a number or a success/failure label. They see and hear only how the NPC reacts.

## 2. Detecting an attempt

- **[Changed]** For every line addressed to an NPC, the line triage call (Part 0) classifies whether it is part of a
  social attempt, and which kind. It is the same call that decides ambiguous addressees (Part 1), so there is one
  fast call per line, inside the existing pause.
- Start set of kinds: persuade, deceive, intimidate, charm, bribe, calm. ("Read" is handled in section 6.)
- A line can be none of these (an ordinary question) or more than one; the strongest is used.
- It is given the line, the recent conversation, and the NPC's role summary; never the case truth.

## 3. An attempt spans several lines **[New]**

Persuasion builds over a conversation. Judging each line alone would check the same attempt again and again, and
punish ordinary talk.

- An **attempt** belongs to the conversation: one speaker or group, one NPC, one thing asked for.
- The triage call says whether a line starts an attempt, continues the current one, or is neither.
- The check is made once, when the ask is clear.
- A later line that adds something new (a fresh argument, evidence, an offer) allows one new check with a better
  modifier.
- Repeating the same argument is not a new check. It makes the attempt harder and may annoy the NPC.
- Several players arguing for the same thing are one attempt. The adapter decides whose ability is used and how the
  others help.

## 4. Rule set independent

- The dialogue system knows only the kinds of attempt, never a rule system.
- A **rule set adapter** maps each kind to the character's relevant abilities and makes the check. Today: the Vaesen
  tabletop rules (for example persuade and charm use the Manipulation skill with Empathy). A later game rule set
  replaces the adapter without changing the dialogue system.
- The adapter returns a result as a degree: **failed, partial, success, strong success**.
- Checks run in code on the server, never in a model.

## 5. Taking everything else into account

**[Changed]** The player cannot see a roll, so a result that does not follow from what they said feels arbitrary:
they cannot tell a bad roll from a weak argument or a misheard line. So what was said and the circumstances weigh
most. The character's ability shifts where the lines between the degrees fall. Chance plays a small part, set in
configuration.

The circumstances, passed to the adapter as modifiers:

- **What was said:** the fast model rates the attempt itself (weak, reasonable, strong). A good argument, real
  evidence or a fact the NPC cares about helps; a clumsy or insulting one hurts. This weighs most.
- **The NPC:** attitude toward the Society and the speaker, personality, drives, desperation tier, and how much they
  have to lose.
- **The ask:** asking for something small is easier than asking an NPC to betray a secret or act against its drives.
  Some things cannot be won by persuasion at all (an NPC's red lines, a channel whose conditions are not met).
- **Repetition:** see section 3.
- **Other modifiers** the rule set defines (conditions, talents, gear such as a bribe).

## 6. Reading someone **[Changed]**

A player does not say anything to read an NPC, so there is nothing to detect. Reading is a passive check.

- When an NPC lies, or hides a strong feeling, the adapter checks each present investigator's ability to notice
  (in Vaesen: Observation or Empathy).
- An investigator who succeeds gets an impression that only they perceive: a tell in the NPC's behaviour or voice,
  or a short private note. Never the NPC's hidden records.
- A player who says to the NPC "you're lying" makes an ordinary attempt (intimidate or persuade), not a read.

## 7. The result shapes the reply

- The result and the attempt's kind go to the NPC's reply model as an instruction, for example "the investigator's
  attempt to persuade you to open the cellar partly succeeded: you hesitate and offer something smaller".
- The NPC never sees the rules or the numbers; it only acts on the outcome, in character, and sets its mood from it
  (Part 3).
- A strong success may unlock a channel whose condition is a successful check; a failure never permanently closes a
  fact (DESIGN.md 4.6): the GM pushes another channel later.
- A failed intimidation or a detected lie can worsen the NPC's attitude and raise its exposure belief.

## 8. Logging

For every attempt: the lines, the detected kind and quality, the abilities used, the modifiers, the result, and how
the NPC replied. Players can flag an attempt that was misread.

## 9. Acceptance tests

1. A player argues the caretaker should open the cellar because a child's life is at stake: a persuade attempt is
   detected and checked; the reply follows the result.
2. An ordinary question ("how long have you worked here?") triggers no check.
3. The same words from a character with high Manipulation succeed more often than from one with low, over many
   trials.
4. Asking an NPC to reveal a secret its drives forbid fails even on a strong success, but gains a hint or softer
   attitude.
5. Replacing the Vaesen adapter with a test adapter changes results without any change to the dialogue system.
6. **[New]** A strong argument for a small favour from a friendly NPC succeeds nearly every time, whatever the
   character's ability.
7. **[New]** A player makes a case over four lines: one check is made, not four.
8. **[New]** An NPC lies with two investigators present: only the one whose check succeeds gets the impression.

## 10. Open questions

- Whether players get any subtle sign that an attempt was made and how it went, beyond the NPC's reaction.
- Whether the Vaesen "push" (try again at a cost) has a spoken equivalent.
- The exact mapping from kinds to abilities in the Vaesen adapter.
- How large the part of chance should be, and whether players should be told that it exists.

# Part 7: NPCs that act

NPCs can do things during a conversation, not only speak: give an item, open a door, walk off, end the conversation.
The reply model only proposes an action; the game server checks it and carries it out. The server owns the world, as
it does for interaction and inventory.

## 1. Proposed, then checked

- Alongside its spoken reply, the reply model may return one or more **proposed actions**, each from a fixed list
  with its parameters (which item, which door, to whom).
- **[New]** The NPC's context lists what it holds and what it can open or reach right now, so the model rarely
  proposes something impossible. The server check remains the rule; the list only makes rejections rare.
- The director sends proposals to the game server. The server validates each against the world and the rules, then
  carries it out or rejects it.
- A rejected action is never shown. The NPC's next reply is told what happened, so it can cover in character ("I
  thought I had the key... it must be at the house").
- The spoken line and the action are kept in step: speech that announces an action ("here, take it") is held back by
  a fraction of a second, or the action fires on the matching sentence. Only that sentence waits (Part 0).

## 2. Action list

**[Changed]** Built in two steps. The first step needs nothing the game lacks today; the second needs NPC movement.

| Step | Action | Parameters | Server checks |
| --- | --- | --- | --- |
| First | Give item | item, recipient | The NPC holds it (inventory component); it is not a quest-locked item the case forbids giving; the recipient is within reach and has room |
| First | Point or show | place, object | The target exists and is visible from here |
| First | Leave conversation | — | Always allowed |
| First | Refuse to talk | duration | Always allowed; the NPC ignores lines from that player or group for a time |
| Later | Take item | item, from whom | The player offered it (a give request from the player) |
| Later | Open or unlock | door or container | The NPC holds the key or the right to open it; within reach |
| Later | Lock or close | door or container | As above |
| Later | Walk to | place | A path exists; the place is within the level |
| Later | Follow | player | Within the level; the NPC's routine allows leaving its post |
| Later | Call for someone | NPC or role | That character exists and is nearby |

New actions are added to the list in code; the model cannot invent one.

## 3. What allows an action

The server also checks the action against the mystery engine:

- **Drives and permitted actions:** the NPC can only do what its drives and current desperation tier allow
  (DESIGN.md 11.7).
- **Skill checks:** an action the NPC would only take if persuaded or frightened needs the matching check result
  from Part 6 in this conversation.
- **Channel conditions:** handing over an item or opening a place that reveals a gated clue requires that channel's
  access conditions to be met.
- **Deeds:** an action that completes a resolution lever's required deed (FIXES 03 section 9) is recorded as that
  deed.

## 4. Movement

- Walk to, follow and leave use the game's navigation; the NPC turns and walks, and stops listening once out of
  earshot.
- An NPC that walks off returns to its routine afterwards.
- Full daily routines (going home at night, being at the inn at noon) are out of scope here and need their own spec;
  until then an NPC returns to its placed spot.

## 5. Acceptance tests

1. After a successful persuasion, the caretaker says "here" and the cellar key moves from his inventory to the
   player's.
2. The model proposes giving a key the NPC does not hold: the server rejects it and the NPC covers in character.
3. An insulted NPC refuses to talk: it ignores that player's lines for the set time, but still overhears.
4. A model reply naming an action not on the list is ignored and logged.
5. Opening a container holding a gated clue fails until the channel's condition is met.

## 6. Open questions

- Daily routines and where NPCs are at what time.
- Whether NPCs act when no player is talking to them (off-screen actions from the engine's intent selector).
- How a refusal ends: by time, by an apology, or by another player trying.

# Part 8: NPCs that speak first

NPCs can start talking without being addressed, whenever they have a reason to. Whether they speak, and what they
say, is decided by the AI playing the character, from its personality, mood, memory and purpose. There are no
scripted lines: the examples below only illustrate. An extrovert may greet a stranger unprompted; an introvert, or
someone avoiding attention, may say nothing at all.

This part is built last (Part 0). It depends on NPCs being placed in levels and on the earlier parts working.

## 1. Triggers

| Trigger | Example | Decided by |
| --- | --- | --- |
| Passing by | "Good day." A nod to a stranger, a warmer greeting to someone known | Game server (proximity) + director |
| Recognition | "Ah, you're the gentlemen from Uppsala again." First meeting this session with a known player | Director, from the NPC's memory |
| Errand pending | "Have you found it yet?" or "Back already?" when players who were sent on a task return | Director, from the NPC's open requests |
| Errand done | "You found it! Bless you." when the item or news arrives | Director, from world state |
| Something to tell | The maid seeks the players out about what she saw at the mill | Orchestrator (pushing a channel, DESIGN.md 11.9) |
| Reaction | "What are you doing in there?" when players enter a place they shouldn't, or are seen with something they shouldn't have | Game server event + director |

## 2. Open requests

- When an NPC asks the players to do something and they accept, the NPC records an **open request**: what, who
  accepted, when.
- The NPC brings it up when it next sees those players, in a way fitting the time passed ("back already?" versus
  "I'd given up on you").
- The request is closed when done, refused or abandoned; done and abandoned requests change the NPC's attitude.

## 3. Cheap greetings

- The triggers above only give the NPC an opportunity; the AI decides whether to use it and what to say. To save
  cost, a cheap first step (fast model, or rules from personality) may decide whether the NPC speaks at all before a
  full reply call. Pre-generated, pre-voiced short lines for passing remarks are a possible cost saving to test, not
  a requirement; if used, they are generated by the AI for that character, never written as fixed lines.
- A greeting only becomes a live conversation if the player answers.
- Recognition, errands and reactions use a live reply call, since they depend on memory and state.

## 4. Restraint

- An NPC never speaks first while players near it are talking to each other or to another NPC, except for an urgent
  reaction.
- Rate limits: no more than one unprompted line to the same player within a set time (start: 2 minutes); greetings
  at most once per player per scene.
- An NPC's personality and rank decide how forward it is: a gossip calls out, a shy farmhand only nods, a proud
  landowner waits to be greeted.
- A busy NPC (working, in a hurry) may skip greetings.

## 5. Acceptance tests

1. A player walks past the baker: the baker says good day once; walking past again a minute later gets nothing.
2. The caretaker asked the players to find his lantern; when they return without it, he asks whether they found it.
3. Two players talking to each other near an NPC are not interrupted by a greeting.
4. The orchestrator pushes a missed clue: the maid walks up to the players and starts the conversation.

## 6. Open questions

- How many pre-voiced greeting lines per character, and their cost.
- Whether NPCs greet each other within earshot of players, as colour.

# Part 9: Consent and stored speech

**[Changed]** Players must agree that what their character says near NPCs is transcribed and stored. Stored speech is
treated as personal data. Inside the game world it belongs to the character; the link to the person who said it is
kept apart, so that the person's rights can be honoured.

Nothing in this part is legal advice. The consent text, the retention period and the points in section 6 need a
lawyer's review before anyone outside the team plays.

## 1. Consent to play by voice

- Before a player's first time in the world, they accept that their voice is sent to a transcription service
  whenever their character is within an NPC's earshot, and that the transcribed text is stored as part of the game
  world.
- A player who does not accept can still play by typing (Part 2); typed lines are stored the same way, and the
  player is told so.

## 2. What is stored, and against what

- Audio is never stored; only the transcribed text.
- **[Changed]** In the game world (NPC memories, knowledge entries, conversation logs), each line is attributed to
  the **character** who said it. NPCs know characters, never accounts.
- **[Changed]** Which account spoke as that character at that time is recorded, in a separate store with its own
  access and a set retention period. Without it, a player's request to see or delete what they said could not be
  met, and abuse could not be acted on.
- The first draft reasoned that a line said "as a character" does not identify anyone, because any member of a
  Society may play any of its characters. That does not hold well enough to build on: a Society has few members,
  transcripts contain real-life talk, and sending a voice to a transcription service is processing personal data
  whatever is stored afterwards.

## 3. Recording indicator

- A small icon in a screen corner (like a game's saving indicator, for example a quill) shows whenever the player's
  speech is being transcribed and stored, that is, whenever an NPC is within earshot for their current speaking
  mode.
- It appears and disappears as NPCs come into and out of earshot; no menu or prompt.
- **[Changed]** This is the same icon as the "an NPC can hear you" cue in Part 5. There is one cue, not two.

## 4. Off-topic talk

- **[Changed]** An off-topic filter removes talk unrelated to the game (real-life conversation picked up near NPCs).
  It runs when a conversation ends, **before** the engine draws knowledge from the log (Part 4), so real-life talk
  never becomes something an NPC knows.
- It runs in batch on a small model, not live, so its cost is low (to be measured).
- Removed lines are deleted, not kept elsewhere.

## 5. Use for training

- **[Changed]** Using stored speech to improve or train the game's models is a separate choice from playing by
  voice. It is asked separately, is off until the player turns it on, and can be turned off again. Saying no changes
  nothing in the game.
- Only speech that has passed the off-topic filter is used.
- The consent text names what is trained and by whom.

## 6. The player's rights

- A player can see and delete what they said. Deleting removes the lines from logs; what happens to NPC knowledge
  drawn from them is an open question below.
- Deleting an account deletes its link records and its lines.

## 7. Open questions

- The retention period for stored lines and for the link between account and character.
- What deletion means for the game world: whether an NPC forgets what it learned from a deleted line, and what the
  other players of that Society then experience.
- Age limits, and whether minors may use voice at all.
- Other people in the player's room whose voices the microphone picks up.
- Where the transcription and voice services process data, and what agreements that needs.

# Part 10: Delays and poor connections

Nobody waits for the slowest player. Each client plays NPC speech as it arrives; subtitles, a connection indicator
and server-side timing keep a lagging player able to follow without holding up the group.

## 1. No synchronised playback

- NPC and player voices play on each client as soon as they arrive, as in ordinary voice chat. The group never waits
  for one player's connection.
- Typical lag is a few hundred milliseconds, which players do not notice as being out of sync.

## 2. Following despite lag

- Subtitles (on by default, Part 2) and the chat log let a player whose audio stuttered or dropped catch up on what
  an NPC said.
- If a player's audio drops out entirely, they still see the subtitles in real time.

## 3. Showing connection quality

- Each player's connection quality is taken from the voice server (LiveKit reports it per participant).
- A player with a poor connection gets a small indicator above their character and next to their name, visible to
  everyone, so others understand why that player seems slow.
- The player sees a warning themselves when their connection is poor.

## 4. Fair timing

- Interruptions (barge-in), "still in conversation" windows and addressee rules use timing measured on the server
  where the director hears the audio, not timings from each client.
- **[Changed]** The director cannot know when a lagging player actually began to speak without trusting the
  client's clock, which it must not. So there is a grace period instead: a line the director starts to hear within a
  short time after the NPC began speaking (start: 300 ms; longer for a player whose connection is reported poor) is
  treated as begun at the same moment, not as an interruption. The NPC finishes its sentence, then takes the line.
- If a player's line arrives badly broken (lost packets, garbled transcript), the NPC asks them to repeat in
  character rather than answering nonsense.

## 5. Covering the NPC's thinking time

- The NPC turns toward the speaker at once (as built).
- **[Changed]** If the reply takes clearly longer than usual (start: 2.5 s; the expected normal wait is 1.5 to 2 s,
  so a lower threshold would show on almost every reply), the NPC shows it is thinking: a gesture, a glance away, or
  a short filler sound generated for that character. Fillers are used sparingly so they do not become a tic.
- If the reply fails (a service is down), the NPC gives a short in-character deflection rather than silence, and the
  failure is logged.

## 6. Acceptance tests

1. With one player on a throttled connection, the other three hear the NPC with no added wait.
2. The throttled player sees the indicator on themselves; the others see it on that player.
3. The throttled player can follow the NPC's words through subtitles when audio drops.
4. A late-arriving line from the throttled player does not cut off the NPC wrongly.
5. A reply delayed past the threshold shows a thinking gesture; a reply in normal time does not.

## 7. Open questions

- Thresholds for "poor connection" and for showing the thinking cue, once the normal wait has been measured.
- Whether a player with a very bad connection should fall back to text automatically.
