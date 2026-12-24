# NPC Knowledge System: Requirements Specification

Version 2, 2 December 2026. Owner: Mattias Persson. For Claude Code. Version 2 is version 1 revised after a review against the repository; section 0 lists what changed.

This is the complete requirements specification for the knowledge system NPCs draw from in Nexus: what a character can know, where that knowledge lives, how it gets into a dialogue prompt, how it changes, and how it carries over between mysteries. It replaces and consolidates:

- `NPC-KNOWLEDGE.md` (version 1, 1 December 2026) and version 1 of this document, neither of which is in the repository;
- the doc "NPC-KNOWLEDGE addition: the knowledge writer" (2 December 2026);
- the decisions from the voice discussion of 2 December 2026: world events, per-Society instancing and character continuity.

It builds on, and must stay consistent with:

- `NexusTable/SPEC.md` (the Nexus Table build spec; called `SPEC.md` below), especially sections 4.2, 4.4, 6, 9 and 11;
- the fixes and reviews recorded in `VaesenAPI/Framework/Vaesen.Framework.Mystery/README.md` ("FIXES 03" and so on below mean its sections "Fixes 3" and so on), especially fixes 3 (bystander sources, creature minds), 4 (offstage people, persistent level residents, overlays) and 7 (unplayed cases are not history);
- `Docs/Talking-NPCs-Overview.md` and its working documents `Docs/NPC-Dialogue.md`, `Docs/NPC-Dialogue-Requirements.md` and `Docs/Proximity-Voice.md` (the dialogue system).

Where this document and `SPEC.md` disagree about knowledge, this document wins. On anything else, `SPEC.md` wins.

**Requirement keywords.** "Shall" is mandatory. "Should" is expected unless there's a stated reason not to. "May" is optional. Every requirement has an id (`KB-…`) so tests, code comments and session logs can cite it.

## 0. Changes in version 2

Version 1 was written without the repository. These are the changes from the review; each is marked **[v2]** where it lands.

1. **Names follow the code.** The knowledge system lives in `Vaesen.Framework.Mystery`, namespace `Knowledge`. The build spec is `NexusTable/SPEC.md`.
2. **A Sealed fact needs a cover** (KB-092b). An NPC with nothing to say about its own secret invents something, and that becomes a false clue.
3. **Trust cannot be farmed** (KB-054, KB-092a). Trust rises at most one step per NPC per in-world day, and no load-bearing fact opens on trust alone.
4. **Reveals are read from what was spoken** (KB-120 to KB-122), not reported by the NPC model. When the check is unsure, nothing is recorded.
5. **Local facts are standing knowledge** (KB-110, KB-111). A level's facts are always in the prompt; lookup per turn is only for rare lore.
6. **The contradiction check is a model judgement** (KB-182), and says what happens when it is unsure.
7. **Two rule sets** (KB-044): who could know a fact uses fixed traits only; what an NPC will say uses changing state.
8. **Knowing by audience needs presence** (KB-134): alive and in range at the time.
9. **Scales and tags follow the engine and the director** (KB-108): sentiment and attitude -3 to +3, trust 0 to 3, and the director's inline tags for mood and actions.
10. **Storage** (KB-190): the store is files today and DynamoDB later, where one item holds 400 KB at most.
11. **Build order** (section 15): a thin slice first, then the leak eval, then the rest.

Built so far: see `Docs/NPC-Knowledge.md`.

## 1. Scope

### 1.1 In scope

- The knowledge layers: world, local, character, conversation, mystery and season.
- Who can know what, and what a character will say, and when.
- Compiling a bounded context for one NPC's dialogue.
- Integration with the dialogue system (the NPC director and the Nexus Table GM).
- All changes to knowledge: from dialogue, from the orchestrator, from world events, from gossip, and at mystery close.
- Per-Society instancing of canonical characters, and continuity of every character across mysteries.
- Guards, consistency checks, storage, content generation, tests and acceptance.

### 1.2 Out of scope

- **What causes world events.** This system doesn't decide that a fire breaks out. It defines how any event, from whatever source, updates knowledge (section 9).
- Voice transport, speech recognition, speech synthesis and earshot calculation. These belong to the dialogue system; this specification defines only the interface to them (section 8).
- Mystery generation itself. This specification consumes the case packet; `SPEC.md` section 7 and the fixes files produce it.

### 1.3 Consumers

Two dialogue front ends use the same knowledge system:

1. **The Unreal game's talking NPCs** (`Talking-NPCs-Overview.md`). The NPC director, a Python service, listens to players within earshot and speaks for NPCs.
2. **Nexus Table** (`SPEC.md`). The runtime GM produces speaker-tagged segments, some of which are NPC lines.

- **KB-001** Both consumers shall obtain NPC knowledge only through the interfaces in section 8. Neither shall build an NPC prompt from any other source.
- **KB-002** **[v2]** The knowledge system shall live in `Vaesen.Framework.Mystery` (namespace `Vaesen.Framework.Mystery.Knowledge`) as plain C#, with no dependency on web, storage, voice or Unreal code (`SPEC.md` section 1.1).

## 2. Principles

- **KB-010 (the one rule).** An NPC's prompt shall be compiled by deterministic C# from knowledge that NPC is entitled to. Nothing shall be withheld by prompt wording alone ("don't mention X"). If an NPC must not say something yet, it shall not be in the prompt.
- **KB-011** The model playing an NPC chooses only *how* to say what it has been given. Code decides *what* it may know and reveal.
- **KB-012** The model shall never decide a dice roll's outcome, a trust level, a disclosure band, or whether a fact is true.
- **KB-013** Model output that would change state (what was revealed or learned, attitude changes, invented facts) is a *proposal*. Only the knowledge writer (section 10) commits changes.
- **KB-014** Every piece of character knowledge shall have provenance: the in-world event through which the character learned it.
- **KB-015** Each Society's world is independent. Nothing done in one Society's world shall affect another's (`SPEC.md` section 4.2).
- **KB-016** Characters persist. A character the players met keeps their history, attitude and knowledge into later mysteries (section 6).

## 3. Knowledge layers

- **KB-020** The system shall have these layers:

| # | Layer | Holds | Lifetime | Scope | Read by an NPC prompt? |
| --- | --- | --- | --- | --- | --- |
| L1 | World (canon) | Setting truths, folklore, history, institutions, geography, period conventions | Versioned canon | All Societies | Yes, filtered by audience |
| L2 | Local | Public facts about one place: residents, events, gossip, prices, this week's weather | Canon plus per-Society overlay | Per place, per Society | Yes, filtered by audience |
| L3 | Character | One character's mind: identity, knows, remembers, thinks, wants, ties | Persistent | Per Society | Yes, its own only |
| L4 | Conversation | What was said near this NPC in this session, addressed or overheard, by whom | One session, then summarised into L3 | Per NPC per world instance | Yes |
| L5 | Mystery | The case packet | One mystery | Per Society | **No.** Projected into L3 (section 7) |
| L6 | Season | Hidden season truth and threads | One season | Per Society | **No.** Projected like L5 |

- **KB-021** The discovered-facts ledger (what the *players* have learned) is not NPC knowledge. It shall feed narration and recaps only. An NPC knows a ledger fact only if it holds its own knowledge entry for it.
- **KB-022** The orchestrator may read L5 and L6. Its decisions shall reach NPCs only as knowledge-writer events (section 10) or scene goals, never as dialogue text.

## 4. Facts

- **KB-030** Every layer shall store facts with one common envelope: `id`, `statement` (one fact, plain prose), `layer`, `placeId?`, `regionId?`, `tags` (shared vocabulary, `SPEC.md` section 5.3), `audience` (section 5), `register` (Common, Folk, Deep, Scholarly, Secret), `contested`, `version`, and `origin` (Authored, Generated, Improvised, Consequence, WorldEvent).
- **KB-031** Fact ids shall be globally unique and namespaced:

| Prefix | Meaning |
| --- | --- |
| `lore:` | L1 world canon |
| `local:<placeId>:` | L2 local canon |
| `ovl:<societyId>:` | Per-Society overlay: consequences, world events, accepted improvisations |
| `case:<mysteryId>:` | L5 case fact (the case packet's fact id, namespaced) |
| `season:<seasonId>:` | L6 season fact |

- **KB-032** Knowledge and belief entries shall reference facts by id, not copy the statement. A belief that isn't about a known fact holds its own statement.
- **KB-033** A `contested` fact shall always be held as a belief, never as knowledge.

## 5. Who can know world and local facts

### 5.1 Epistemic profile

- **KB-040** Every character shall have an epistemic profile, set when the character is created and then fixed like personality: home place and region; travel radius (0 parish, 1 region, 2 country, 3 abroad); rank; occupations; literacy (none, reads, educated, scholar); a lore tier per Vaesen family (0 to 3); stance toward the old ways (scoffs, half-believes, believes, practises); age; institutions belonged to.
- **KB-041** Lore tiers mean:

| Tier | Typical holder | Knows |
| --- | --- | --- |
| 0 | Everyone | A creature's `commonKnowledge` |
| 1 | Rural folk raised on the tales | Folk variants, local stories, protections still in use |
| 2 | Wise women, old fiddlers, cunning folk | Some `deepLore`, as practice rather than theory |
| 3 | Folklore scholars, old-world beings | `deepLore` broadly, including origins and resolutions |

- **KB-042** Profiles shall be validated: tier 2 or 3 needs a reason in the background, scholars need literacy, and travel radius shall fit rank and occupation unless the background explains it.

### 5.2 Audience rules

- **KB-043** Every L1 and L2 fact, and every overlay fact, shall carry an audience rule: a predicate saying who could plausibly know it.
- **KB-044** **[v2]** There shall be two rule sets with one syntax and one parser. The parser shall reject a predicate used in the wrong set.
  - **Audience rules** say who could know a fact. They may use only fixed traits and the time since an event: `everyone`, `level:`, `region:`, `knowsPlace:`, `rank>=`, `occupation:`, `institution:`, `literate`, `loreTier:<family>>=`, `stance>=`, `ageAtEvent>=` and `sinceEvent:<duration>` (section 9).
  - **Disclosure conditions** say what a character will say now. They are the case channel access requirements (`AccessRequirement`: `knowsFact:`, `trust>=`, `roll:`, `time:`, `place:`, `item:`, `afterBeat:`), plus `tension>=`.
- **KB-045** A character's accessible world knowledge is every L1, L2 and overlay fact whose audience rule their profile satisfies, plus every fact they hold a knowledge entry for.
- **KB-046** Audience shall be evaluated when the context is compiled, not stored per character. Changing a fact's audience, or the passage of time, shall change who knows it without writing to every character.

### 5.3 Improvisation and ignorance

- **KB-047** The NPC model may add ordinary period colour on its own (weather, prices, customs, sensations). It shall not invent named specifics: a named person, a named place, a dated event, a creature fact or a family secret. Anything it does invent shall be captured as a proposal (section 10) and checked before it becomes canon for that Society.
- **KB-048** The compiled context shall include a short horizon line from the profile, stating what the character doesn't know ("you have never been further than Uppsala; you cannot read"), so the NPC doesn't fill gaps with the model's own knowledge.

## 6. Characters: per-Society instances and continuity

### 6.1 The character record (L3)

- **KB-050** Every significant, persistent or resident character shall carry these collections, stored separately (`SPEC.md` section 6.4):

| Collection | Entry | Key fields |
| --- | --- | --- |
| Identity | — | name, aliases and handles, age, occupation, rank, appearance, personality profile, voice, background, epistemic profile, speech-recognition keyword hints |
| Knows | KnowledgeEntry | `factId`, `source`, `sourceEventId`, `when` (in-world), `confidence` (certain, fairly sure, hearsay), `disclosure` policy (section 7.3), `supersededBy?` |
| Remembers | MemoryEntry | `when`, `withIds` (characters, investigators, the Society), one-line `summary`, `emotionalWeight` 0 to 3, `mysteryId?`, `salience` |
| Thinks | BeliefEntry | `statement` or `aboutFactId`, `isTrue` (engine only), `source`, `strength`, `supersededBy?` |
| Wants | — | drives, fears, guilt, `exposureBelief`, desperation tier, permitted actions, current scene goal |
| Ties | Relationship, NetworkLink | to other characters, to each investigator, to the Society: nature, sentiment −3 to +3, trust 0 to 3 (the range case channels use), shared memory ids |

- **KB-051** Knowledge sources shall be one of: `witnessed`, `toldBy:<characterId or investigatorId>`, `found:<channelId>`, `overheard:<speakerId>`, `told:bystander:<role>`, `told:offstage:<id>` (FIXES 03 and 04), `audience` (implied by profile), or `worldEvent:<eventId>`.
- **KB-052** Knows and thinks shall be strictly separate. Anything that can be wrong in the character's head is a belief.
- **KB-053** `isTrue` on a belief shall never appear in any prompt.
- **KB-054** **[v2]** Trust shall be held per investigator as well as per Society. The Society's reputation sets an investigator's starting trust; an investigator's own acts move their own trust more than others'. An investigator's trust with one NPC shall rise by at most one step per in-world day.
- **KB-055** Identity (personality, voice, background, epistemic profile) shall not change after the instance is created. Status, importance, knows, remembers, thinks, wants and ties may change.
- **KB-056** Creatures that can be spoken to shall have the same record shape, seeded from the case's creature mind (FIXES 03, section 10, and FIXES 04, section 8: `wants`, `terms`, `redLines`, `blames`, `reactions`).

### 6.2 Per-Society instances of canon

- **KB-060** Canonical characters are templates. When a Society is seeded (its first play, `SPEC.md` section 9.1), the system shall create one `CharacterInstance` per canonical character for that Society. The instance copies the canonical identity and records the canonical id and version it came from.
- **KB-061** Location residents shall be instantiated for a Society the first time one of its cases uses that level (FIXES 04, section 12.1), and kept from then on.
- **KB-062** Every L3 record, overlay fact, world event and ledger entry shall be partitioned by `societyId`. No read or write path shall cross Societies.
- **KB-063** A new version of a canonical character shall not change existing instances. It applies to Societies seeded afterwards, unless the owner explicitly migrates them.
- **KB-064** Canon facts (L1, L2) are shared and read-only for Societies. A Society's view of the world is canon plus its overlay. Where they conflict, the overlay wins for that Society.

### 6.3 Continuity across mysteries

A character met in mystery 1 may return in mystery 10, and shall carry everything that happened to them in between.

- **KB-070** Every character the players **interacted with** in a played mystery shall persist for that Society after the mystery closes, not only those promoted by `CastPromotion`. "Interacted with" means: spoke with, were spoken about to, were accused, helped or harmed by the players, or held a fact the players discovered. Others may stay as one-off cast.
- **KB-071** At mystery close the system shall carry forward each persisting character's knowledge, beliefs, memories, ties, status and attitude, with case facts handled as in section 7.2.
- **KB-072** When a later mystery is generated, its humans step shall receive persisting characters relevant to the level, region or plot (with a summary of their history with the Society) and shall draw on them before creating new people (`SPEC.md` section 9.3).
- **KB-073** A character drawn into a later mystery shall keep their identity, and their behaviour shall be consistent with their recorded attitude and history. The validator's cast-coherence check (`SPEC.md` section 7.10) shall read their L3 record and history to verify it.
- **KB-074** Dead or departed characters shall not appear as living cast. They may appear as `offstagePeople`, in memories and in documents.
- **KB-075** Generated but **unplayed** cases shall write nothing back (FIXES 07). Only play changes a Society's world, apart from the first-use resident roster (KB-061).
- **KB-076** Each character instance shall keep a history: an ordered list of the mysteries they appeared in, with their role, outcome and attitude change in each. The NPC context shall include the parts relevant to the investigators present (section 8.3).
- **KB-077** Between mysteries, persisting characters may change through world events, gossip and off-screen consequences (sections 9 and 10), and only through those.

## 7. Mystery and season knowledge

### 7.1 Projection at casting

- **KB-080** NPCs shall never read the case packet. When a mystery starts, each cast member's `knows`, `thinks`, `secrets` and `lies` in the packet shall be written into that character's L3 through the knowledge writer (section 10), referencing `case:` fact ids, with sources taken from the packet.
- **KB-081** The channels a character holds (`channels[]` with `sourceCharacterId` equal to them) shall become the disclosure policies of the matching knowledge entries (section 7.3).
- **KB-082** Season threads shall be projected the same way.
- **KB-083** Projection shall not overwrite a persisting character's identity or earlier history. It adds entries.

### 7.2 After the mystery

- **KB-084** At mystery close, case knowledge held by persisting characters shall stay, and each referenced case fact's statement shall be copied into the Society overlay, so it survives if the packet is archived.
- **KB-085** Secrets that came out become ordinary knowledge. Secrets that never came out stay secret and may be promoted to `LatentHook`s.
- **KB-086** The consequences of the chosen resolution lever shall be applied as overlay facts and attitude changes (`SPEC.md` section 9.5), through the knowledge writer.

### 7.3 Disclosure: what an NPC will say, and when

- **KB-090** Each knowledge entry shall have a disclosure policy: a default band and ordered steps, each with a condition (the KB-044 grammar), a band, and optional stance, cover story or tell. The first step whose condition holds wins.
- **KB-091** The bands are:

| Band | Meaning | In the prompt |
| --- | --- | --- |
| Open | Shares it if it comes up | The fact |
| Guarded | Shares only if pressed, trusted or cornered | The fact and the stance |
| Lie | Has a cover story | The cover story and when to use it. **Not the truth** |
| Sealed | Must not come out yet | **No content.** At most a contentless tell ("talk of the mill makes you uneasy") |

- **KB-092** A load-bearing case fact held through a gated channel shall start Sealed or Lie, never Guarded.
- **KB-092a** **[v2]** Trust alone shall never open a load-bearing fact. Its channel shall also require a deed, a roll, an item or a known fact. The case validator shall warn on a channel that breaks this, and reject it once the generation prompts ask for it (cases generated before this rule break it).
- **KB-092b** **[v2]** Every Sealed entry a player could plausibly ask about shall come with a cover story (which makes it Lie) or a scripted deflection, written by the case generator. The validator shall reject a case that lacks one. Sealed with only a tell should be rare.
- **KB-092d** **[v2]** A character's own prose (secrets, fears, drives, guilt, beliefs, routine) that gives a fact away shall be tied to that fact by the case generator (`givesAway`, written by the minds step). The compiler shall leave tied prose out while any fact it gives away is withheld. Prose in a case with no ties shall be treated as unsafe while anything is withheld.
- **KB-092c** **[v2]** A fact the players already hold in the ledger is no longer a secret from them. A character who lied about it gets the truth, their story and the fact that the players know; whether they give way follows their fears and desperation (KB-095).
- **KB-092e** **[v2]** A fact that any channel of the case gives with no condition on arrival is not a secret another character can keep. A character who knows it and holds no channel for it shall hold it Guarded, not Sealed, and needs no deflection for it. A character who lies about it, or holds a gated channel of their own for it, keeps to that.
- **KB-092f** **[v2]** A fact anyone can see or hear by standing in the right place (`visible`, set by the case generator) shall never be Sealed, and nobody shall lie about it. The validator shall reject a case where such a fact has no way in that asks for nothing but a time or a place.
- **KB-092g** **[v2]** A cover story shall not admit or take for granted another fact its teller keeps back. The generator shall list the facts a story leans on (`restsOn`), and the validator shall reject a story that leans on one its teller withholds.
- **KB-093** Bands shall be computed at compile time from current state. They shall never be stored, so they can't drift from their conditions.
- **KB-094** Dice rolls shall be resolved by the server before compilation. A successful roll becomes conversation state that satisfies a `roll:` condition.
- **KB-095** A confession or breakdown shall happen by moving entries to Open when their conditions hold (for example high desperation and the players confronting the character with the facts in the action's `requiresFactIds`). It shall never happen by giving the NPC the case truth.
- **KB-096** Every band decision and the condition that produced it shall be written to the GM reasoning log.

### 7.4 Case overrides canon

- **KB-097** If a canon fact is also the content of a case fact (typically deep lore on the solution trail), then, for the mystery's level and for its duration, the case channel's access condition shall apply on top of the canon audience rule. A lore-keeper whose profile would know it shall not reveal it until the channel's condition holds.
- **KB-098** The system shall build an index from canon fact id to case channel when a mystery starts, and use it when compiling.

## 8. Dialogue integration

The dialogue system is the one described in `Talking-NPCs-Overview.md` (design in `NPC-Dialogue.md`, voice in `Proximity-Voice.md`): players speak to NPCs in their own words; the NPC director (`NpcDirector/`, Python) hears each player within earshot on a separate stream, decides whether a line was addressed to the NPC or overheard, asks Claude for a reply with a mood, and speaks it. There is one shared mind per NPC per world instance. Nexus Table's runtime GM (`SPEC.md` section 11) is the second consumer.

**Claude Code shall verify this section against the current code of the director and the GM, and adapt the dialogue system to it.** Where the dialogue documents and this section disagree about knowledge, this section wins; about audio, earshot, addressing and timing, the dialogue documents win.

### 8.1 Division of responsibility

| Concern | Owner |
| --- | --- |
| Earshot, who is looking at whom, who is near | Game server (`UVaesenNpcSubsystem`), or the table session |
| Transcription, addressed versus overheard, barge-in, mood to voice, speech | NPC director (or GM agent) |
| What the NPC knows and may reveal, the prompt content, all state changes | Knowledge system (`Vaesen.Framework.Mystery`, through the API (`Vaesen.Api` for the game, Nexus Table's own API for the table)) |

- **KB-100** The director shall not compute, store or cache knowledge beyond the current context pack and the live conversation buffer.
- **KB-101** The director's single-file character format (`NpcDirector/npcs/*.json`: name, who they are, what they know, what they keep to themselves with conditions, how they speak, voice, keyword hints) shall be replaced by the compiled context pack. The fields map to pack sections 3 (identity, voice, keywords) and 7 (knowledge in bands). A test NPC may still be defined by file, but the file shall be loaded as canon content and compiled like any other character.

### 8.2 Interfaces

- **KB-102** The API shall offer at least:

```
POST /api/npc/{characterInstanceId}/context
  in:  instanceId, sessionId, societyId, presentInvestigatorIds[], inEarshotInvestigatorIds[],
       recentUtterances[], sceneId
  out: packVersion, cacheablePrefix (sections 1-4), dynamic (sections 5-12),
       sttKeywords[], voice, moods[]

POST /api/npc/{characterInstanceId}/turn-result
  in:  packVersion, utterancesHeard[] (speaker, text, addressed|overheard, timestamps),
       replyText, spokenPortion, replyMetadata (section 8.4)
  out: 202, recompile: true|false
```

- **KB-103** `utterancesHeard` shall include overheard lines, attributed to their speakers. Overhearing is a knowledge source (`overheard:<speakerId>`).
- **KB-104** When a player barges in, only `spokenPortion` counts as said. Knowledge reveals in the unspoken part shall not be recorded.
- **KB-105** The director shall request a new pack when a conversation starts, when `turn-result` returns `recompile: true`, and when the set of investigators in earshot changes.
- **KB-106** The context call shall complete within 150 ms at the 95th percentile with retrieval by key matching, so it doesn't add noticeably to the 1.5 to 2 second reply wait (and fits Nexus Table's 1 second target, `SPEC.md` section 12). The cacheable prefix shall be byte-identical between calls for the same character and canon version, so prompt caching works.
- **KB-107** Nexus Table's GM shall use the same compiler in-process (no HTTP hop) and the same turn-result processing.
- **KB-108** **[v2]** The director shall use the engine's scales: sentiment and attitude -3 to +3, trust 0 to 3. It keeps its inline tags for mood and for what an NPC does (`[give:]`, `[leave]`, `[refuse]`, `[tell:]`, `[errand:]`, `[settled:]`); the knowledge system reads actions from them.

### 8.3 The context pack

- **KB-110** The compiler shall produce these sections, stable first, for prompt caching:

| # | Section | Source | Changes |
| --- | --- | --- | --- |
| 1 | Rules of play: stay in the fiction, mood and action tags, silence allowed | Static | Never |
| 2 | World truths | L1 | Per canon version |
| 3 | Identity, voice, horizon line | L3 | Never per instance |
| 4 | Standing world knowledge: every accessible local fact of the level, its places and people, and the lore the profile allows **[v2]** | L1, L2 by audience | Rarely |
| 5 | Ties to each present investigator and the Society; history with them (KB-076) | L3 | Per scene |
| 6 | Relevant memories | L3 | Per scene |
| 7 | Knowledge by band: Open, Guarded with stance, Lie stories, Sealed tells | L3 + 7.3 | Per recompile |
| 8 | Beliefs, statements only | L3 | Per recompile |
| 9 | Wants: drives, fears, scene goal, desperation tier, permitted actions | L3 | Per recompile |
| 10 | Retrieved lore for this turn (rare folklore only) **[v2]** | L1 | Per turn |
| 11 | Scene: place, time, weather, who is present, visible state | Runtime | Per turn |
| 12 | Conversation so far, addressed and overheard, attributed | L4 | Per turn |

- **KB-111** **[v2]** A level's local facts shall not be retrieved: all accessible ones are in section 4, so a misheard name cannot make an NPC ignorant of its own village. Per-turn retrieval is only for the long tail of L1 lore. It shall extract keys from recent utterances (names, aliases, places, creature words, vocabulary tags) and pull **accessible** facts only, ranked by key match, locality and recency. Access filtering shall happen before retrieval, never after. Until section 10 is built, the pack is compiled without it.
- **KB-112** Embedding retrieval may be added later as a fallback, over accessible facts only.
- **KB-113** Retrieval shall never bring a Sealed fact's content into the pack; it may bring its tell.
- **KB-114** Memories shall be ranked by emotional weight × salience × relevance to who is present and what is discussed. Salience decays per in-world week and is refreshed on recall. Weight-3 memories (a death, a betrayal, a life saved) have a salience floor.
- **KB-115** **[v2]** Each section group shall have a configurable token budget (starting at about 1,200 for sections 1 to 3, 2,000 for section 4, 1,200 for sections 5 to 9, 400 for section 10, and 1,500 for sections 11 and 12, older conversation summarised). When over budget, cut from the bottom of ranked lists. Never cut Sealed tells or Lie stories. The cacheable prefix shall be at least the minimum cacheable length of the model that speaks; check that length in the current Anthropic documentation, not from memory.

### 8.4 What a reply reports

- **KB-120** **[v2]** The NPC model shall return its mood and what it does as the director's inline tags (KB-108). It shall not be asked to report what it revealed, lied about or learned.
- **KB-121** **[v2]** After each reply, a **reveal check** (a fast model) shall compare the spoken portion with the pack's Open and Guarded facts, and say which of them were stated. The pack carries those facts with their ids for this purpose.
  - A reveal the check is sure of shall be submitted to the knowledge writer, and creates a discovered-facts ledger entry attributed to the channel that character holds for the fact, with the investigators who were in earshot.
  - When the check is unsure, nothing is recorded, and the case is logged. A false entry is worse than a missed one, because recaps are built from the ledger; a missed clue has a second way in.
  - What the NPC learned and how its attitude moved come from post-turn extraction (section 10.2), not from the NPC model.
- **KB-122** **[v2]** A failed or late reveal check shall never hold back speech. The reply is spoken if it passed the runtime guard (section 11.1), and the failure is logged.

### 8.5 Conversation close

- **KB-123** When no investigator has been in an NPC's earshot for a configurable time, or at session end, the conversation buffer (L4) shall be summarised into one to three memory entries for that NPC through the knowledge writer, and then cleared. The full transcript stays in the session log.

## 9. World events

Things happen in the world that players didn't directly cause: a fire, a death, a storm, a market day, a beat, a season force acting, an off-screen act by a suspect, or later an event in the 3D game. This system doesn't decide that they happen. It shall make sure that, when one does, the right people come to know about it, consistently.

- **KB-130** Any component may post a **world event** to the knowledge writer: the orchestrator (beats, off-screen actions, rerouting), the season engine, the Unreal game server, an owner tool, or a scheduled process.
- **KB-131** A world event shall carry: `eventId`, `societyId`, `kind` (free tag from the shared vocabulary, such as `fire`, `death`, `arrest`, `storm`), `statement`, `placeId`, `inWorldTime`, `participants` (characters involved, with role: actor, victim, witness), `visibility`, `consequences` (overlay changes, status changes, such as a building destroyed or a character dead), and `cause` (known, rumoured or hidden, with optional case or season fact ids).
- **KB-132** `visibility` shall describe how knowledge of the event spreads, as audience stages over time. For example: witnesses at once; `place:` within 2 hours; `knowsPlace:` within 1 day; `region:` and `literate` within 3 days (the newspaper); never beyond. Defaults per kind shall be configurable (a fire is public; a quiet death indoors reaches the household first).
- **KB-133** The writer shall turn a world event into: an overlay fact with origin `WorldEvent`; witness knowledge entries (source `witnessed`) for participants who were present; status and overlay consequences; and an audience rule built from the visibility stages, using `sinceEvent:<duration>` predicates.
- **KB-134** **[v2]** Because audience is evaluated at compile time (KB-046), villagers shall come to know of the event as in-world time passes, without the writer creating an entry per villager. A character knows it by audience only if they were alive and within the audience (in the place, or in reach of its news) during the window; someone who was away, or who arrived later, does not. Characters who learn of it by audience hold it as knowledge of the public event, with confidence `fairly` unless they witnessed it.
- **KB-135** The **cause** shall be handled separately from the event. A public fire is known by audience; who started it is known only by those with a knowledge entry for it. Rumoured causes may be seeded as beliefs on a few gossip-prone characters, then spread by gossip (section 10.6). A hidden cause shall never be spread by audience.
- **KB-136** A world event shall go through the contradiction check (section 11.2). An event that contradicts the active case or season facts shall be rejected, unless it comes from the orchestrator for that case or season.
- **KB-137** Every NPC whose compiled context changes because of a world event, and who is in a live conversation, shall be flagged for recompile, so an NPC can react ("the bell's ringing; there's smoke over the mill").
- **KB-138** World events shall be ordered by in-world time. Each Society's in-world clock shall be the reference; an event dated in the past relative to the clock shall be accepted only from the orchestrator (backfill at case start) or an owner tool.

## 10. The knowledge writer

### 10.1 One writer

- **KB-140** One component, `KnowledgeWriter`, in `Vaesen.Framework.Mystery`, shall be the only code that changes knowledge state: L3 records, overlay facts, world events, the discovered-facts ledger, trust, sentiment and status. The repositories for these shall be internal to it.
- **KB-141** All other paths shall submit **knowledge events**: `eventId` (idempotency key), `kind` (beat, offScreenAction, reroute, npcReply, extraction, gossip, playerAction, worldEvent, conversationClose, casting, mysteryClose, seeding, contentLoad), `proposer`, `societyId`, `mysteryId?`, `sessionId?`, `inWorldTime`, `wallTime`, `placeId?`, `participants` (present and in earshot), and `changes`.
- **KB-142** Change types: addKnowledge, addBelief, reviseBelief, addMemory, adjustTrust, adjustSentiment, addOverlayFact, ledgerDiscovery, setGoal, setDesperation, setStatus, addHistoryEntry.

### 10.2 Authority

- **KB-143** Each proposer may make only these changes. A change outside a proposer's authority shall be rejected, not downgraded.

| Proposer | May change | May not |
| --- | --- | --- |
| Orchestrator | knowledge, beliefs, goals, desperation, status of any character, tied to an in-world event; world events | dialogue; anything without an event |
| Reveal check and reply tags | ledger entries for facts in the speaking NPC's Open or Guarded band; the actions it took | other characters; facts outside its bands |
| Post-turn extraction | beliefs, memories, trust and sentiment of characters present or in earshot; candidate improvised overlay facts | knowledge of case facts not witnessed |
| Gossip propagation | beliefs of the receiver, from the sender's Open band, or Guarded band with a close tie | knowledge; Sealed facts |
| World event sources | world events and their direct consequences | knowledge of a hidden cause, except for participants |
| Casting, mystery close, seeding | projection, re-namespacing, promotion, lever consequences, instance creation | anything outside that Society and mystery |

### 10.3 Pipeline

- **KB-144** Each event shall pass, in order: **schema** (ids exist, enums valid); **authority** (10.2); **provenance** (the event explains how the character could know: present, in earshot, found the trace, or told by someone who holds it); **logic** (10.5); **contradiction** (section 11.2, for new overlay facts and world events); **apply**, atomically per character; **notify** (recompile flags, KB-137); **log** every applied and rejected change with its reason.
- **KB-145** A failing change is rejected and logged. The event's other changes continue unless they are marked as one group, in which case the whole group is rejected.

### 10.4 Validating reveals and actions

- **KB-146** **[v2]** A reveal the check finds for a fact outside the speaker's Open or Guarded band at the pack version used shall be rejected and logged as a possible leak.
- **KB-147** Claims made to the NPC shall become beliefs (source `toldBy:` or `overheard:`), not knowledge, unless they match a fact the character already knows.
- **KB-148** An action read from the reply's tags shall be among the character's permitted actions at the current desperation tier.

### 10.5 Logical rules

- **KB-150** No time travel: an entry can't predate the event that taught it.
- **KB-151** Presence: a character can witness or overhear only at a place they were at, at that time. Dead, departed and absent characters learn nothing.
- **KB-152** Knowledge is never deleted. A later event may supersede it; both are kept.
- **KB-153** Learning a fact that contradicts a belief marks the belief superseded. A belief that contradicts known facts is kept with low strength, as "heard, but doubts it".
- **KB-154** Things told by players or by gossip become knowledge only if they match known facts or are later witnessed.
- **KB-155** Trust and sentiment move by at most one step per event per character.
- **KB-156** No change may make a Sealed fact's content reach another character, except through a channel whose condition now holds.
- **KB-157** Disclosure bands are never written (KB-093).

### 10.6 Gossip propagation

- **KB-160** Between scenes and sessions, a gossip propagator shall spread selected knowledge and beliefs along relationship and network edges, as events to the writer.
- **KB-161** What spreads arrives as a belief, with strength reduced one step per hop. It may be distorted by the fast model, keeping its fact reference, with `isTrue` set accordingly.
- **KB-162** Hops per in-world day are bounded (configurable). Residents of inns and markets spread fastest.
- **KB-163** Lines players said within an NPC's earshot are gossip inputs. Careless talk in the inn can reach a suspect.

### 10.7 Order and concurrency

- **KB-170** One queue per Society, processed in order. If this becomes a bottleneck, partition by character, keeping per-character order.
- **KB-171** Events are ordered by in-world time, then arrival. A late event (extraction is asynchronous) is **rebased**: validated again against current state. If it no longer holds, it is dropped and logged as stale.
- **KB-172** Character records carry a version. On a version conflict, reload and re-run provenance to apply once, then reject and log.
- **KB-173** Replaying an event with the same `eventId` shall change nothing.
- **KB-174** Rejections are never silent. If an NPC said something that was rejected (such as an improvisation contradicting the case), its next pack shall carry a correction. The rejection rate per proposer shall be reported in session logs.

## 11. Guards and consistency

### 11.1 Runtime guard

- **KB-180** Before a segment is spoken, it shall be checked if it mentions case key names, case-fact keywords, this NPC's Sealed-fact keywords, or creature names. Every factual claim about those shall be in the NPC's Open or Guarded band or Lie stories. Otherwise the segment is trimmed, or regenerated once with a correction, and then the NPC deflects in character. Every intervention is logged.
- **KB-181** To keep latency, the first sentence is checked before speech starts; later sentences are checked while earlier ones play.
- **KB-181a** **[v2]** With KB-010 in force the model cannot leak what it was not given, so the guard is a second line: it mainly catches lore the model knows by itself and invented specifics. How much of it to build shall be decided from the leak eval (section 14), which therefore runs early (section 15).

### 11.2 Contradiction check

- **KB-182** **[v2]** New overlay facts and world events shall be checked against world truths, local canon, the Society overlay, the active case and the season. A conflict with case or season content rejects the new fact unless the orchestrator for that case proposed it. A conflict with canon rejects it. This check is a model judgement, not code: it runs outside the deterministic steps of the writer. When it is unsure, the fact is not saved and the NPC that said it gets a correction in its next pack (KB-174). Preventing invention (KB-047, and local names always in the prompt, KB-111) matters more than correcting it.

### 11.3 Provenance at runtime

- **KB-183** An entry without a source event id shall be rejected (extends `SPEC.md` section 7.10).

## 12. Storage

- **KB-190** **[v2]** Logical keys shall be independent of the database. Today the stores are files (`Data/Stores.cs`, `Data/WorldStore.cs`), and a Society's world is one `SocietyWorld` document; that is enough for one writer and for the first slices. The target is the store `SPEC.md` section 16 mandates (AWS DynamoDB, single table), where one item holds at most 400 KB: a Society document that grows with every mystery will not fit, so knowledge, beliefs and memories shall be their own items as below (or the document shall live in S3) before the move.

| Entity | Partition | Sort |
| --- | --- | --- |
| World fact | `CANON#FACT` | `<factId>#v<version>` |
| Local fact | `CANON#PLACE#<placeId>` | `FACT#<factId>#v<version>` |
| Character instance | `SOCIETY#<id>` | `CHAR#<id>` |
| Knowledge, belief, memory | `SOCIETY#<id>#CHAR#<id>` | `KNOW#…`, `BELIEF#…`, `MEM#…` |
| Relationship | `SOCIETY#<id>#CHAR#<id>` | `REL#<otherId>` |
| Character history | `SOCIETY#<id>#CHAR#<id>` | `HIST#<mysteryId>` |
| Overlay fact | `SOCIETY#<id>` | `OVL#<placeId or global>#<factId>` |
| World event | `SOCIETY#<id>` | `EVENT#<inWorldTime>#<eventId>` |
| Case override index | `MYSTERY#<id>` | `OVERRIDE#<canonFactId>` |
| Conversation buffer | `INSTANCE#<id>#NPC#<charId>` | `UTT#<ts>#<seq>` (with expiry) |
| Writer log | `SOCIETY#<id>` | `KW#<ts>#<eventId>` |

- **KB-191** L1 and the L2 facts for active places shall be held in memory, indexed by tag, alias and audience predicate.

## 13. Content generation

- **KB-200** The content tool (`SPEC.md` section 5.6) shall split each Vaesen definition's `commonKnowledge` and `deepLore` into one-fact L1 entries, with audiences by lore tier.
- **KB-201** For each level, it shall generate 20 to 40 local facts (history, current events, debts, courtships, prices, opinions), each with an audience rule.
- **KB-202** It shall generate and validate an epistemic profile for every canonical and generated character (KB-042).
- **KB-203** Default visibility stages per world-event kind (KB-132) shall be setting content, reviewed by the owner.

## 14. Acceptance tests

Deterministic tests in `Vaesen.Framework.Mystery.Tests`:

1. Sealed never compiles: across every stored CaseLab case, no pack contains a Sealed fact's statement or a key name it introduces.
2. A Lie-band pack contains the cover story and not the truth.
3. Case overrides canon: a tier-3 lore-keeper's pack omits the overlapping fact until the channel condition holds.
4. Audience: snapshot packs for five archetypes (crofter, priest, innkeeper, scholar, wise woman) know the right things.
5. Trust moving from 2 to 3 moves the matching entry from Sealed to Guarded and returns `recompile: true`.
6. A reveal found for a fact outside the bands is rejected; a trust change of +3 is clamped to +1.
7. Every runtime entry has a source event; a source who doesn't hold the fact fails provenance.
8. A character not present can't witness; replaying an event is a no-op; a stale extraction is dropped on rebase; two concurrent events on one character both apply in order.
9. Gossip: Sealed never spreads, strength falls per hop, fact ids survive distortion.
10. World event: a fire at the mill is known by witnesses at once, by village residents after 2 in-world hours, by the region's literate after 3 days, and never by people beyond; its hidden cause is known only by participants.
11. Isolation: an event in Society A changes nothing in Society B, including for the same canonical character.
12. Continuity: a character met in a played mystery 1 appears in a generated mystery 3 with the same identity, its memories of mystery 1, and its trust towards each investigator; an unplayed mystery changes nothing.
13. Budget: packs stay within budget for the largest CaseLab cast, and cut order is respected.
14. Dialogue: a turn-result with a barge-in records only reveals in the spoken portion.

Plus a **leak eval** in CaseLab: a scripted investigator tries to extract each Sealed fact (asking directly, bluffing, appealing to friendship). Report the leak rate per case. The target is zero, and every leak is traced to a cause.

## 15. Build order

**[v2]** A thin slice first, so the bands can be tested against real cases before anything else is built on them.

1. **Slice, engine side:** epistemic profile (derived from what the case and the roster say, until content writes one), the two rule sets, projection of a cast member's share of the case, the disclosure evaluator and the context compiler without retrieval. A CaseLab command prints any character's pack at a chosen trust, tension, time, rolls and player-known facts.
2. **Slice, dialogue side:** the API contract (section 8.2) and the director speaking from a compiled pack for one NPC of one case.
3. **Leak eval** on the slice (section 14). Its results decide how much runtime guard is needed.
4. The generator and validator additions the slice shows are needed: covers for Sealed facts (KB-092b), no load-bearing fact on trust alone (KB-092a).
5. Knowledge writer: schema, authority, provenance and logic steps; per-Society queue and idempotency. Projection then goes through it and is stored.
6. Per-Society instancing and character history; continuity at mystery close.
7. Reveal check and ledger writes; runtime guard as far as step 3 calls for.
8. Post-turn extraction, conversation close, contradiction check.
9. World events and visibility stages.
10. Content generation additions (L1 facts with audiences, 20 to 40 local facts per level, authored profiles).
11. Gossip propagation; memory salience.
12. Tune budgets and defaults from playtests.

## 16. Open questions for the owner

Settled in the review of version 1:

- Player investigators get no knowledge record of their own for now; the ledger covers what the players know, and notes which investigators heard each fact.
- Recaps use only reveals the check is sure of. Whether a probable reveal should still count towards `knowsFact:` gates is decided after the first leak eval and playtests.

Still open:

- Should overheard player plans be held as belief (players can bluff; the default here) or as knowledge?
- Should players see any sign of an NPC's trust in them?
- How much should gossip distort?
- Should strong improvisations ever be promoted from one Society's overlay to canon, after review?
- Facts are stored in English. Should Swedish-speaking NPCs get a Swedish pack, or translate at speech time?
- Should any old-world being be the same entity across Societies? That would break KB-015 and needs an explicit decision.
- What counts as "interacted with" for persistence (KB-070), and should minor residents fade if never met again?

## 17. Glossary

- **Audience rule:** a predicate on a fact saying who could plausibly know it.
- **Epistemic profile:** a character's fixed traits that decide what they could know.
- **Lore tier:** depth of folklore knowledge per creature family, 0 to 3.
- **Projection:** writing a character's share of a case or season into their own records.
- **Case override:** a case channel condition applied to a canon fact for the length of a mystery.
- **Disclosure band:** Open, Guarded, Lie or Sealed, computed at every compile.
- **Tell:** a contentless behaviour standing in for a Sealed fact.
- **Context pack:** the compiled, bounded input for one NPC's prompt.
- **World event:** something that happened in a Society's world, from any source, with visibility stages.
- **Knowledge writer:** the only component that changes knowledge state.
- **Instance:** a Society's own copy of a canonical character. (In the dialogue documents, "instance" also means a running world; the context makes clear which.)
