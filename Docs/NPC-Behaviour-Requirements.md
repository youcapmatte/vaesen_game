# NPC Behaviour: Requirements Specification (v2.0)

Version 2.0, 4 December 2026. Owner: Mattias Persson. For Claude Code. Also stored in the project as `mystery-engine/spec/NPC-BEHAVIOUR-REQUIREMENTS.md`.

This specification covers what NPCs **do** in the world between and around conversations: where they go, when, why, and how they give way to the players. It replaces version 1.0, which was written without knowledge of the mystery engine and conflicted with it.

It builds on, and must stay consistent with: `mystery-engine/spec/DESIGN.md`; `mystery-engine/spec/NPC-KNOWLEDGE-REQUIREMENTS.md` (`KB-…` ids); the fixes files `FIXES-01` to `FIXES-08`; and `Talking-NPCs-Overview.md`, `NPC-Dialogue.md` and `Proximity-Voice.md`.

**Precedence.** On knowledge, what an NPC may say, case content, channels, the ledger and trust, `NPC-KNOWLEDGE-REQUIREMENTS.md` wins. On anything else that `DESIGN.md` already defines, `DESIGN.md` wins. This document only adds what is new: schedules, movement, physical states, mood, encounter behaviour, intentions and simulation levels.

**Requirement keywords.** "Shall" is mandatory, "should" is expected unless there is a stated reason not to, "may" is optional. Ids are `BH-…`.

## 1. Stack

- **BH-001** Unreal Engine 5.8, game server authoritative. NPC behaviour runs on the server in C++ with State Tree; data in data assets or JSON.
- **BH-002** Persistence is AWS DynamoDB through the existing API and `Nexus.Engine` (`DESIGN.md` section 16). No Azure or Cosmos DB in this specification.
- **BH-003** Model calls follow the existing paths: dialogue through the Python NPC director, generation and orchestration through `Nexus.Engine`. The behaviour layer makes **no model calls of its own** in v1.

## 2. Ownership

One side owns each concept. The behaviour layer reads the engine's data and never keeps a second copy as a source of truth.

| Concept | Owner | Behaviour layer |
| --- | --- | --- |
| Places, place templates, affordances, level definition | Engine | Navigates to them; Unreal markers generated from the level definition |
| Identity, personality profile, drives, fears, background, voice | Engine | Reads personality and drives as scoring inputs |
| Home location, status, cast tier | Engine (`CharacterInstance`) | Uses home as the night anchor |
| Routine of a cast member | Engine (`cast[].routine`) | Turns it into a schedule (section 4) |
| Relationships, sentiment, trust | Engine | Reads them for encounters; writes nothing directly |
| Knowledge, beliefs, secrets, disclosure | Engine | **Never reads secret content** (BH-010) |
| Channels, discovered-facts ledger | Engine | Delivers channels that exist; never creates clue content |
| World events | Engine | Posts physical events it observes; reacts to events |
| In-world clock | Engine, one per world instance | Reads it; never runs its own |
| Schedule, current task, movement | **This spec** | Owns |
| Physical states and mood | **This spec** | Owns; exposes read-only values to the engine (BH-061) |
| Encounter behaviour | **This spec** | Owns |
| Intentions | **This spec**, triggered by the engine | Owns execution only (section 8) |
| Simulation levels and budgets | **This spec** | Owns |

## 3. Principles

- **BH-010 (the one rule, applied to behaviour).** No prompt the behaviour layer influences shall contain a secret or a Sealed fact (KB-010). Secrets drive behaviour **through code**: a secret or drive maps to schedule entries and scoring modifiers in data. The model never decides whether to reveal anything.
- **BH-011 (slips are channels).** A slip of the tongue, such as a drunk man saying too much, shall be a case channel whose access condition the engine evaluates, using a state predicate the behaviour layer exposes (BH-061), for example `state:drunk>=70`. Never the model's judgement.
- **BH-012 (the case is law).** Where a case commits a person to a place and time, behaviour shall keep that commitment (section 5). Behaviour may never make a channel unreachable or falsify an alibi.
- **BH-013 (every clue is a channel).** Anything that reveals a case fact through behaviour (overheard talk, a note, an urgent approach) shall be an existing channel or one added by the orchestrator or `ChannelRouter`, and its discovery shall be written to the ledger through the knowledge writer (KB-121, KB-140).
- **BH-014 (never idle).** A full-simulation NPC always has a current task (section 6).
- **BH-015 (cheap and deterministic).** Moment-to-moment behaviour is code. Choices are reproducible from a seed per world instance.

## 4. Schedules

- **BH-020** Every NPC on a level shall have a schedule for the in-world day: ordered blocks, each with a time window, activity tag, place id, optional affordance id, and a commitment flag.
- **BH-021** For cast members, the schedule shall be generated **with the case**, from `cast[].routine`, the places and affordances the case uses, and the times of channels, beats and alibis. Deterministic C# where possible; any model expansion goes through the case validator.
- **BH-022** Location residents not in the case get a schedule from an occupation archetype (baker, priest, innkeeper, farmhand, maid…) plus seeded variation, at level load.
- **BH-023** Targets are affordances where the level defines them (`farm-kitchen`, `parsonage-archive`), the place otherwise. In v1, being at the affordance point is enough; no activity animations required.
- **BH-024** Non-committed blocks may shift by a seeded amount within archetype limits; free-time blocks pick among options by weighted choice (section 6), weighted by personality and drives.
- **BH-025** Every NPC returns to their home location to sleep unless a commitment or event says otherwise. Homeless characters have a sleeping place as their home location.
- **BH-026** Schedules shall be visible in CaseLab next to the GM file.

## 5. Case commitments

- **BH-030** The case generator shall emit, per cast member, **commitments**: place (and affordance where relevant), time window, and reason (alibi, channel access such as `time:night` at a place, the hidden hand's Thursday walk, beat or climax conditions, an offstage meeting).
- **BH-031** Commitments are hard constraints. Priority order:
  1. emergency (physical danger);
  2. **case commitments**;
  3. arranged meetings from intentions (section 8);
  4. duties from the schedule;
  5. needs from physical states;
  6. free time.
- **BH-032** An emergency that breaks a commitment shall be reported to the orchestrator as a world event, so the engine can reroute affected channels. Behaviour never silently drops a commitment.
- **BH-033** States and personality may change **how** a commitment is kept (late within its window, drunk, irritable), never **whether**.
- **BH-034** The case validator shall check commitments are reachable: travel time fits, places are open and accessible to that person, no overlaps.
- **BH-035** Time skips respect commitments (section 9).

## 6. Choosing the next task

- **BH-040** When a block or task ends, the next comes from the schedule. In free time, a weighted choice scores options from personality, drives, states, mood, distance and recent history.
- **BH-041** The same free-time activity shall not repeat back to back unless a drive or state calls for it.
- **BH-042** On any interruption (task end, conversation end, skip, promotion, event), a valid task is chosen within one server tick. Unreachable, closed or full targets trigger the next best option within one decision cycle.
- **BH-043** No full-simulation NPC is without a task for more than 5 seconds of game time.
- **BH-044 LATER** Model-assisted task choice. The weighted choice already covers it; revisit only if playtests show repetitive behaviour.

## 7. Physical states, mood and encounters

### 7.1 States and mood (v1.1)

- **BH-060** Physical states 0–100 with rise and decay rules in data: tiredness, hunger, drunkenness, sickness, injury, fear.
- **BH-061** States are readable by the engine as predicates (`state:drunk>=70`), so channels and audience rules can use them. The behaviour layer is the only writer.
- **BH-062** Mood (content, cheerful, irritable, sad, anxious, angry) is computed from personality, states, today's activities and recent world events, drifting to a personality baseline.
- **BH-063** States and mood go to the context compiler as part of the scene (KB-110 section 11). They carry no case content.
- **BH-064** States and mood show in movement where animation exists.

### 7.2 Encounters

- **BH-070** Perception notices players and NPCs within a few metres.
- **BH-071** The encounter decision is code: ignore, nod, greet in passing, or stop. Inputs: extraversion and agreeableness, the engine's relationship and trust, mood, states, task urgency, greeting cooldown.
- **BH-072** Greetings are **barks**: short content-free lines from templates per personality and period, in the NPC's own synthetic voice (section 10).
- **BH-073 LATER** NPC-to-NPC lines: only with a player in earshot, through the director, with the same compiler and guard; any case content is an `overheard` channel. Out of earshot nothing is generated; gossip is the engine's propagator (KB-160).

### 7.3 Giving way to conversation (v1)

- **BH-080** When addressed, the NPC stops, turns to the speaker, and holds position while the director reports the conversation as active.
- **BH-081** If it has a reason to leave (a commitment, an emergency, or its own reason from personality, mood or states: offended, frightened, exhausted late at night), it asks the director to close with a leave line ("I must get back to the bakery"), then goes. It never walks out of earshot while speaking.
- **BH-082** Afterwards it resumes its schedule within its commitment windows.

## 8. Intentions (v1.2)

An intention is an NPC's pending wish to tell, warn, ask or meet. It handles the players missing a signal without a quest log.

- **BH-090** Intentions are created only by the engine: an orchestrator scene goal (KB-022), `ChannelRouter` pushing a channel, or a character's wants and permitted actions (`IntentSelector`). Behaviour never invents an intention about the case.
- **BH-091** An intention holds: id, owner, target, the **channel id** if it carries case content, conditions (private, place, deadline), urgency, attempts, and status (`Pending`, `Attempting`, `Engaged`, `Fulfilled`, `Postponed`, `Abandoned`, `Expired`, `Superseded`).
- **BH-092** Executing it is behaviour: seeking the target, signalling, waiting where they're likely to be, choosing a private moment. Urgency never lifts it above commitments.
- **BH-093** A missed attempt is recorded and reported to the engine. The next step (try again, escalate, another channel, give up) is decided by the engine's routing and the character's wants, with personality as an input, not by a model.
- **BH-094** Private intentions proceed only with nobody else in earshot. If someone approaches, the NPC breaks off and may arrange a meeting, which becomes a priority-3 block (BH-031).
- **BH-095** **Relays.** An intention may be handed to another character, such as the maid asking the innkeeper to give the players a note. A note is a `document` channel, in the case or added by `ChannelRouter`, as a readable item in the existing inventory system. Its text comes from the channel's `reveal`, not a new model call. The innkeeper gets a delivery intention and hands it over by inventory transfer.
- **BH-096** The ledger entry is written when a player **reads** the note, attributed to that channel.
- **BH-097** Intentions persist through skips and sessions in the engine's store.

## 9. The clock and time skips

The clock is shared with the knowledge system (trust capped per in-world day; `sinceEvent:` predicates), so the engine defines it once. Section 12 lists the decisions to make for both specs.

- **BH-100** One in-world clock per world instance, owned by the engine. Modes: running, paused, skip.
- **BH-101** While paused, NPCs keep presence behaviour and no block changes.
- **BH-102** On a skip, NPCs are not simulated through the gap; each is resolved to the target time: schedule position, states advanced, mood recalculated, intentions re-evaluated.
- **BH-103** The engine first resolves commitments and beats inside the skipped window; behaviour then places NPCs consistently. A skip never contradicts a committed alibi.
- **BH-104** All rates are in in-world time.

## 10. Voice

- **BH-110** Earshot is recomputed when an NPC moves. The game server (`UVaesenNpcSubsystem`) tells the director when the investigators in an NPC's earshot change because the NPC moved (KB-105).
- **BH-111** Walking while talking only if a player follows and stays in earshot (SHOULD; LATER if it complicates the director).
- **BH-112** Barks use the NPC's own synthetic voice, pre-generated as audio per NPC at level load or case start and cached. No model or speech call at bark time.
- **BH-113** Barks carry no case content and are not channels.
- **BH-114** No bark during a conversation; a player replying to a bark starts a conversation.

## 11. Scale and simulation levels

- **BH-120 v1** Gruvbo-sized levels (around a dozen people): every NPC is a full actor with State Tree. No Mass.
- **BH-121 LATER** Towns such as Uppsala: full, crowd (Mass) and abstract levels; promotion keeps task and states; budgets per player.
- **BH-122 LATER** Crowd seed profiles from templates, enriched in the background, instantiated as location residents when first met (KB-061).

## 12. Owner decisions

Decided 4 December 2026. These also apply to the knowledge spec and shall be written into `DESIGN.md`.

1. **No fixed time scale.** How long an in-world hour lasts in real time is not fixed and may change during play (per level, per scene, or paused). Nothing in behaviour or knowledge shall depend on a real-time ratio: all rates, schedules, cooldowns and decays are in in-world time only.
2. **Skips don't affect trust.** Trust only moves through play. A skip moves the clock and nothing else about trust.
3. **Leaving a conversation.** An NPC may leave mid-conversation when it has a reason: a commitment, an emergency, or its own reason from personality, mood or states (BH-081). It always closes with a leave line and never walks out of earshot while speaking.
4. **English only.** Barks, greetings and all NPC speech are in English, always.
5. **Open: beats during a skip.** A beat is a scripted story event in the case packet that fires when tension passes a threshold, sometimes only at a given place and time (for example, the barn burns at night). If players skip from evening to morning while a night beat is due: does it happen during the skip, so they wake to the news, or does it wait for a night they play through? Proposal: it happens during the skip, resolved by the orchestrator before NPCs are placed (BH-103), and becomes a world event the players hear about.

## 13. Build order

**v1, Gruvbo**

1. Schedule data model and archetypes; schedules and commitments generated with the case; shown in CaseLab.
2. Commitment validator checks.
3. State Tree: walk to place or affordance, stay, next block; never idle.
4. Read the engine's clock; pause and skip resolution.
5. Giving way to conversation, with earshot updates to the director.
6. Debug overlay: current block, commitment flag, next block, why it won.

**v1.1** States, mood, state predicates, encounters and barks.

**v1.2** Intentions, relays, notes as document channels.

**LATER** Mass crowds, NPC-to-NPC lines, activity animations, model-assisted task choice.

## 14. Acceptance tests

v1:

1. **Alibi holds.** For every stored CaseLab case, a simulated day places each cast member at every commitment within its window.
2. **Channels reachable.** Every channel with a place and time condition has its source character there on at least one simulated day.
3. **Never idle.** Over a simulated in-world week on Gruvbo, no NPC lacks a task for more than 5 seconds.
4. **Closed place.** An NPC finding its target closed picks another task within one decision cycle.
5. **Variety.** Over three in-world days, no resident repeats a free-time activity back to back without a driving reason.
6. **Skip.** 22:00 to 08:00 places everyone per schedule and commitments, states advanced, window beats resolved first.
7. **Conversation.** An addressed NPC stops and faces the speaker, resumes after, and with a commitment due closes with a leave line without walking out of earshot while speaking.
8. **Earshot on movement.** When an NPC walks away, the director stops listening to that player for that NPC.
9. **Determinism.** Same seed and inputs give the same day.

v1.1 and v1.2:

10. **Secret drives behaviour, not words.** A character with a secret Thursday meeting goes there; the secret is in no compiled pack.
11. **Drunken slip.** A channel with `state:drunk>=70` opens only at that state, and its reveal reaches the ledger.
12. **Missed signal.** An ignored private intention is reported; the engine routes the next step; nothing leaks outside a channel.
13. **Note via the innkeeper.** The relay creates a delivery intention and a note item from a document channel; the ledger entry appears only when a player reads it.
14. **Barks.** Every bark plays in its NPC's own voice from cache, with no model or speech call.

## 15. Glossary

- **Schedule:** an NPC's blocks for the in-world day.
- **Commitment:** a schedule block the case depends on; a hard constraint.
- **Archetype:** a schedule template for an occupation.
- **Bark:** a short, pre-generated, content-free spoken line.
- **Intention:** a pending social action, created by the engine, carried out by behaviour.
- **Relay:** an intention handed from one character to another.
