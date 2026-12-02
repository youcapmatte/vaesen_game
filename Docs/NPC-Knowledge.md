# NPC knowledge: what is built

The requirements are in [NPC-Knowledge-Requirements.md](NPC-Knowledge-Requirements.md). This page says what exists in code, how to try it, and what the first results show.

## Where it is

`VaesenAPI/Framework/Vaesen.Framework.Mystery/Knowledge/`:

| File | Holds |
| --- | --- |
| `EpistemicProfile.cs` | The fixed traits that decide what a character could know (KB-040), and a profile worked out from the case and the roster until content writes one |
| `AudienceRule.cs` | Who could know a world or local fact (KB-043, KB-044). Refuses conditions that change in play |
| `Disclosure.cs` | The state of play, the four bands and the decision for each thing a cast member knows (KB-090 to KB-095) |
| `Models/CasePacket.cs` (`CastMember.GivesAway`), `Generation/Prompts/minds.md`, `Validation/CaseValidator.cs` | The tie between a person's prose and the facts it gives away (KB-092d) |
| `ContextPack.cs`, `ContextCompiler.cs` | The pack an NPC speaks from (KB-110): a part that never changes for the character in the case, and a part that follows the state of play |

Tests: `VaesenAPI/Tests/Vaesen.Framework.Mystery.Tests/KnowledgeTests.cs`.

The dialogue side:

| File | Holds |
| --- | --- |
| `Knowledge/NpcContextService.cs`, `Api/NpcController.cs` (engine) | `POST /api/npc/{characterId}/context`: the pack of one cast member of a stored case, in a given state of play. Game-server policy |
| `NpcDirector/npc_director/knowledge.py` | The director's client for that endpoint, and the state of play it sends |
| `NpcDirector/npc_director/mind.py`, `npc.py` | An NPC whose file has a `case` entry speaks from the pack: the file's own persona, knows and secrets are not written into the prompt |
| `NpcDirector/npcs/miller.json` | A test NPC: the miller of the sample case |

Tests: `VaesenAPI/Tests/Vaesen.Framework.Tests/NpcContextTests.cs`, `NpcDirector/tests/test_knowledge.py`.

These are steps 1 and 2 of the build order (section 15): the thin slice. Nothing is written back yet: no knowledge writer, no ledger, no reveal check.

## How the director uses a pack

- **Which NPC.** An NPC file with `"case": { "societyId", "mysteryId", "characterId" }` is a cast member of that case. Voice, the names people call it and its forwardness still come from the file.
- **When.** One pack is fetched when the NPC wakes (for a stranger, so the case's names are expected in speech), and one before each reply for the person spoken to. A pack already fetched for the same state of play is reused, so most replies make no call.
- **State of play.** Trust is the director's attitude toward the speaker, where dislike counts as none and it stops at 3. A passed social check adds its skill to the rolls. The players' known facts are only what the hook told them, until the ledger exists.
- **The prompt.** The director's own rules and the pack's unchanging part form one cached block. The part that follows the state of play is a second block, not cached.
- **No pack, no speech.** If the API gives no pack, the NPC stays silent and the director logs an error. It never falls back to the character file.

Not done on this side: trust still moves by the director's own rules, not capped per in-world day (KB-054). The director still uses its attitude scale of -2 to 2 (KB-108). Outside Development the API asks for game-server credentials, and the director only has a place for a token (`VAESEN_API_TOKEN`), not a way to get one.

## Trying it

All the bands of a case's cast on arrival, with what the case left each character without:

```bash
dotnet run --project VaesenAPI/Tools/Vaesen.Mystery.CaseLab -- pack VaesenAPI/Tests/Vaesen.Framework.Mystery.Tests/Fixtures/sample-case-forsby.json
```

One character's whole pack, at a chosen state of play:

```bash
dotnet run --project VaesenAPI/Tools/Vaesen.Mystery.CaseLab -- pack VaesenAPI/Tests/Vaesen.Framework.Mystery.Tests/Fixtures/sample-case-forsby.json npc-case-miller --trust 1 --knows f6
```

Other switches: `--rolls`, `--time`, `--place`, `--beats`, `--items`, `--tension`.

Talking to the miller by typing, through the API and the pack. Put the sample case where the game API reads cases, start the API, then talk (the number is how far he trusts you):

```bash
dotnet run --project VaesenAPI/Tools/Vaesen.Mystery.CaseLab -- store VaesenAPI/Tests/Vaesen.Framework.Mystery.Tests/Fixtures/sample-case-forsby.json --out VaesenAPI/Api/Vaesen.Api/.data/cases
```

```bash
dotnet run --project VaesenAPI/Api/Vaesen.Api
```

```bash
cd NpcDirector && uv run talk.py miller 1
```

`talk.py` needs `ANTHROPIC_API_KEY` in `NpcDirector/.env.local`. This last step has not been run: the endpoint and the director's client are each tested, against a test host and a stand-in server, but not together with a live model.

## How a band is decided

For each fact a cast member knows, in this order:

1. They lie about it:
   - the players already know the fact: **Guarded**, with the truth, the story and the fact that the players know (KB-092c);
   - a channel they hold for it is open: **Open**;
   - otherwise **Lie**: the story is in the pack, the truth is not.
2. A channel they hold for it has every condition met: **Open**, with the channel's reveal.
3. The players already know it: **Open**.
4. They hold a channel for it, and it is closed: **Sealed**.
5. They hold no channel for it: **Sealed** if it bears on the answer (load-bearing, a giveaway, deep lore, or pointing at the answer or a decoy), otherwise **Guarded**. Telling it would be a way in that the validator never checked.

A condition the engine cannot read opens nothing.

## What is held back to be safe

The case writes a character's secrets, fears, drives, guilt, beliefs and routine as prose. Some of it restates a fact in other words ("that Johan's death is on him"), and code cannot tell which.

- **The case says which** (`givesAway`, KB-092d). The minds step lists each piece of a person's prose that gives a fact away, with the fact ids. The pack leaves such a piece out until every fact it gives away is one the character may speak of or one the players hold. Prose tied to nothing is always in the pack. A routine tied to any fact is never in it, because the unchanging part may not follow the state of play.
- **A stale tie is not trusted.** The tie is by the prose, word for word. If the prose was reworded afterwards, the validator rejects the case, and the pack treats that character as untied.
- **A case without ties** (written before `givesAway`) gets the cautious rule: no secrets or guilt while anything is withheld, and no belief or routine that shares a distinctive word with something withheld.
- **Lore the case rests on** reaches a lore-keeper only when every case fact resting on that lore item is one they may speak of, or one the players hold (KB-097).
- **Public facts against the cast.** A resident is told that where village talk differs from what they know of themselves and their household, they are right. The roster and the critic's world-consistency check keep generated cases from differing; the hand-written sample does differ (its miller has a wife, the level's is a widower).

What is left out is reported in the pack's warnings.

## What the sample case shows

Only the hand-written sample case (Forsby) has been run. No complete generated case was on this machine: the one stored case has a cast and no facts.

- A pack is about 2,800 to 3,300 tokens at four characters a token, nearly all of it the unchanging part. This is an estimate, not a count from the API.
- **Sealed with nothing to say** is the common case, not the rare one: 9 of the 26 things the cast knows, across 6 of 8 characters. The case generator writes a cover story only for outright lies. KB-092b needs a generator change.
- **Four channels open a load-bearing fact on trust alone** (c5, c7, c21, c22). KB-092a needs a generator change too.
- The miller's secret, his guilt, one fear and one belief all restate the fact he lies about, in other words. A word-overlap check catches none of the first three, which is why the case now says which prose gives which fact away.
- The minds prompt and schema now ask for `givesAway`. No case has been generated with it: whether the model fills it in well, and whether the larger schema still compiles for structured output, is not verified.

## Known soft spots

- A lore-keeper's tier is worked out from holding old knowledge of the case's creature, so they know more of that creature's family than of others. In a case where naming the creature is the puzzle, that is a hint. Authored profiles (KB-202) remove it.
- Offstage people are listed to residents by name and relation. A relation that is itself a secret would leak.
- Weaknesses and protections of creatures are not given to anyone: they have no ids, so a case cannot gate them.
- World truths in `setting.json` are written for the author and are not in the pack. NPC-facing world facts with audiences are content work (KB-200).

## Next

Step 3 of the build order: the leak eval, a scripted investigator trying to get each Sealed fact out of each NPC of a case, with the leak rate reported. It needs the Anthropic key and a complete generated case. Its results decide how much runtime guard to build.
