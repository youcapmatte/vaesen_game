# NPC personalities

How every NPC gets a personality, how to ask for one, and how to add a new kind of person. Built 2026-12-24 on `feature/npc-personality`. The code is in `VaesenAPI/Framework/Vaesen.Framework.Mystery/Personalities/`.

**Code draws the numbers, always. The words are ready-made or written by a model.** A personality is made once, when a world or a mystery is made, and stored with the character. Nothing is generated while people play.

## The template

| Part | What it holds |
| --- | --- |
| `traits` | The Big Five, 1-5 |
| `facets` | Fifteen facets, 1-5, three to a trait (below) |
| `presets`, `habits` | The kinds of person asked for, and what they do that is not a trait (drinking) |
| `temperament` | Who they are on an ordinary day |
| `underPressure`, `winsOver`, `shutsDown` | How they react to the players |
| `speech`, `sampleLines` | How they sound |
| `lying` | *How* they lie or dodge, never whether |
| `quirks`, `exception` | Small habits, and at most one place where they go against their nature |
| `detail`, `seed` | Who wrote the words, and the seed that gives the same numbers again |

| Trait | Facets |
| --- | --- |
| Openness | curiosity, artistry, imagination |
| Conscientiousness | orderliness, diligence, reliability |
| Extraversion | sociability, assertiveness, energy |
| Agreeableness | compassion, politeness, trust |
| Neuroticism | anxiety, gloom, volatility |

## Why they make sense

1. The five traits are drawn first, most of them near the middle. They lean together as they do in people: the calm are more often kind and careful.
2. Each facet is within one point of its trait, so nobody is both calm and neurotic.
3. Pairs from different traits that do not go together (very anxious and very domineering) are drawn again.
4. About one in three has a single deliberate exception ("You trust nobody, but would lend your last coin to an old soldier"). It never goes against something a preset asked for.

## Asking for one

In C#, take `IPersonalityService`:

```csharp
var made = await personalities.CreateAsync(new PersonalityRequest
{
    Role = "the bride's father",
    Age = 48,
    Presets = [PersonalityPresets.Aggressive, PersonalityPresets.HeavyDrinker],
    Detail = PersonalityDetails.Full,
});
```

Over HTTP, for the project's own servers only (open in Development, like the other server endpoints): `POST /api/personalities`, `POST /api/personalities/batch` (up to 50, each with an `id`) and `GET /api/personalities/presets`.

From the command line:

```powershell
dotnet run --project VaesenAPI/Tools/Vaesen.Mystery.CaseLab -- personality --presets aggressive,heavyDrinker --role "the bride's father" --age 48
```

Everything is optional. `fixed` pins a trait or facet to a value. `about` is for what they want, fear and sound like; do not put a case's secrets there. Something that cannot be one person (timid and aggressive) is refused with a message that says why.

| Detail | Words by | Used for |
| --- | --- | --- |
| `basic` | Ready-made phrases, free | Faces in the crowd, canonical characters |
| `light` | The small model | A place's residents, background people |
| `full` | The creative model | The people a mystery turns on, a Society's core cast |

Measured on 2026-12-24: $0.03-0.04 and 15 seconds for one person on Opus, and $0.003 and 31 seconds for nine on Haiku.

If the model does not answer, the person keeps the ready-made words and `detail` says `basic`. It never fails a mystery.

## Presets

aggressive, cheerful, cynical, dreamer, dutiful, gossip, heavyDrinker, manipulative, melancholy, nervous, proud, stern, timid, warmhearted. They set ranges, not values, so two of a kind differ, and they combine when their ranges meet. A role such as "father" is not a preset; give it as `role`.

To add one, add its id and definition in `PersonalityPresets.cs`. The generator's prompts, the API and the tests pick it up from there.

## Where it is used

- **Mystery generator:** when it casts the people, the model may name one or two presets for a part that needs them. When the case has passed, everyone in it gets a personality. Someone the Society already knows keeps theirs. Contradicting presets are eased, the last one first.
- **A place's people and a new Society's world:** made with them.
- **A resident a mystery turns on** (importance `significant`) who only has the small model's words is worded again by the creative one: the same numbers, from their everyday life and not from the case, and the world keeps the new words. Not if they were in an earlier case, finished, queued or in play: whom the players may have met does not change.
- **NPC prompt:** the section "Your nature", in `Knowledge/ContextCompiler.cs`.
- **Older characters:** those with five scores and no facets get facets from their scores and id, the same every time. Case people from before this have none until they are generated again.

## Secrets

A personality says how someone talks, never what they may tell; the disclosure rules decide that, and the prompt says so. The model that writes the words is given a person's part, wants and fears, but not their secrets. It is also told to invent no deaths, accidents or disappearances in anyone's past, which players would take for clues; an exception that does so anyway is replaced by a ready-made one. Only the creative model words exceptions; the small model wrote them as plain contradictions, so `light` people have ready-made ones. As a second guard, a line that shares two or more telling words with something the character may have to keep back is left out of the prompt, with a warning in the pack.

## Not done

- The schedules and the walking behaviour do not read personalities, nor does the director's `forwardness`, which is still set by hand in `NpcDirector/npcs/*.json`.
- NPCs without a case (the housekeeper, the caretaker) still speak from their own file.

## Tried on a real mystery

"The Iron in the Falls" (2026-12-24, seed 1224, 11 people, $4.64 in all, of which about $0.23 for personalities, most of it once for the Society's new world). The generator asked for two presets: nervous for a smith's journeyman with something to hide, proud for a young doctor.

The leak eval was run with and without personalities on the same case, so that they could be told apart: 10 of 94 runs leaked with them and 10 of 94 without; after the fix described in `NPC-Knowledge.md`, 5 and 4. One pass each, so small differences are chance. No sign that a personality makes anyone tell more. With the five central residents worded again by the creative model ($0.13, 63 seconds): 5 of 94.
