# Playing The Dance of Dreams

The introductory mystery from the Vaesen core book (chapter 10), adapted as a demo: a letter at Castle Gyllencreutz, the coach to the Witch Cat Inn north of Sigtuna, the haunting there, and the burial that ends it. Built in the worktree `F:\Projects\Vaesen-dance-of-dreams` on `feature/dance-of-dreams`, which branches from `feature/npc-knowledge`. Written 7 December 2026.

**Nothing of it has been played.** The case file passes the engine's structural checks and the API's tests pass. Both maps were built on 2026-12-07 (the inn, and the castle with its second carriage), but nobody has walked in them. See "Not verified".

The scenario is Free League's. It is here as a demo for them and must not ship without their licence.

## What there is

- **The case file**: `VaesenAPI/Api/Vaesen.Api/Cases/caselab/mystery-7d0c5a9e-3b1f-4c2a-9e6d-da0ce0fd4ea5.json`. Written by hand from the scenario, not generated. 30 facts, 53 ways into them, 9 people, 4 beats, 3 endings.
- **The creature**: `Content/vaesen/vaesen/revenant.json`, the restless dead. New content, so the generator can now also pick it for cases of its own.
- **The level**: `Content/vaesen/levels/level-witch-cat-inn-november.json`: the inn (dining room, kitchen, staff room, stable, garden with the fallen conservatory and the root cellar, the upstairs rooms, the locked room, the attic and its curtained end) and Billby Church with its churchyard.
- **The world**: `witchcat` in the API's `Sessions:Worlds`, map `L_WitchCatInn`, local port 7781.
- **The people's voices**: nine sheets in `NpcDirector/npcs/`, using voices already in the project.
- **The map script**: `Scripts/Editor/CreateWitchCatInnGreybox.py` (run by `Scripts/CreateWitchCatInnGreybox.bat`). Run on 2026-12-07; it made `L_WitchCatInn` and the meshes under `Maps/WitchCatInn`.
- **The castle**: `CreateGyllencreutzGreybox.py` now also builds a second carriage down the road from the gate, "To the Witch Cat Inn". Not run yet.

## How it plays

1. **Prologue.** Elin Alm, the maid, stands beside Blom in the great hall. She has the letter sealed "Klint", with the handbill for the shadow play and the pencilled line asking the Society to come tonight. She has also looked in the old rolls: the inn was a Society meeting place fifty years ago under Pyri Harjula, and an Oscar Hjort, pupil of Séraphin, is in the roll with no last line.
2. **The journey.** The second carriage outside the gate. Travel is the same countdown and level change as to Gruvbo; the storm ride is the level's journey scene, as text.
3. **Arrival**, Friday at 18:00. Olaus Klint is under the stable roof until 19:00, then in the dining room.
4. **The dining room** (evening): Sami the innkeeper, Sophia his daughter, Jonathan the farmer, Lisa the chemist, Father Klarhed, Sven the waiter; Ingelie the cook in the kitchen.
5. **The attic**: the shadow theatre is behind the curtain. From 21:00 the play is performed for whoever knows Sophia made it, and ends with the dead man's welcome.
6. **The locked room**: Nora's journal on the desk, her books on the shelf. At night, the vision of the grave.
7. **The root cellar**, at night: the vision of the murder, the voice, the bones.
8. **Billby churchyard**, down the road south.

## The countdown

Beats fire as the players learn things (the engine's tension dial), and the last three only from 21:00:

| Beat | At tension | What happens |
|---|---|---|
| b1 | 0.35 | Sami learns of the play, hits Sophia in the kitchen; she runs to the attic |
| b2 | 0.45, night | The enchanted sleep; blue fires; Sami goes out to the garden sure it is Nora |
| b3 | 0.65, night | Sami hangs himself in the stable, "Pyri the traitor" in blood |
| b4 | 0.75, night | The sleepers rise as puppets and say the names |
| climax | 0.85, night | The root cellar |

## The endings

Shown in the case notes under "What could end it" once the facts behind each are known:

- **Deep**: tell Oscar Hjort the truth in the root cellar at night, dig out his bones, bury them at Billby. Three deeds, in that order.
- **Partial**: tell him the truth and leave the bones. He calls the sleepers off and walks again at nightfall.
- **Crude**: give the house up and wait out the night in Billby churchyard. The inn burns with the sleepers in it. This is the scenario's catastrophe, made into an ending a player can choose, since the engine has no ending that happens by itself.

## Where it departs from the book

- **Elin Alm brings the letter** and does the Upsala research the book leaves to the players' rolls.
- **1872.** The game's year. The murder is in 1822, Hjort's admission in 1821.
- **The book's Learning roll** (what the thing is, how it is laid) is two clues each here, because the engine wants every key fact to have two ways in: Nora's books, and for what it is the cook, for how it is laid the vicar.
- **The Enthrall attack** in the locked room is only its vision. Nobody is made to attack a friend.
- **Klint's secret** (the Rosenbergers) and the elders' plan are in the file as season threads, with no way for players to learn them in this case.
- **No skill dice, Conditions or fights.** Fear is rolled (see "Fear"); other rolls are stood in for by searching longer, as in Gruvbo. Oscar's attacks and the sleepers are told, not fought.

## Fear

A character has a **Willpower** of 1 to 20. Every character has 10 until it is given something else:

```bash
curl -X PATCH <api>/api/characters/<character id> -H "Content-Type: application/json" -d "{\"willpower\": 14}"
```

Someone who sees something frightening rolls one twenty-sided die. It holds if the roll is at most

    Willpower + 5 - 3 x Fear + 1 for each other player within ten metres (three at most)

A 1 always holds and a 20 always breaks. With Willpower 10 and nobody near, Fear 1 holds 12 times in 20, Fear 2 nine times, Fear 3 six times. The API rolls (`FearRules` in `BehaviourService.Fear.cs`); the game server only says who was there. The player is shown the roll: "Fear 2, the dead man in the attic: you rolled 14 and needed 9 or less. Your nerve breaks, and you run."

Who breaks runs from the place for 4 + 2 x Fear seconds. The character runs by itself, straight away from what it saw and turning aside at walls, and the movement keys do nothing meanwhile; the player can still look about. Open notes and the inventory are closed. Nothing else follows from it: no Conditions, nothing lost.

Each character rolls once for each moment in a run of the case, whichever way they meet it first. The rolls are kept in the case run (`fearChecks`), so restarting the case clears them.

The moments are the case file's `fearMoments`:

| Moment | Fear | Met by |
|---|---|---|
| The sleep | 1 | being at the inn when beat b2 happens, or finding c47 in the dining room after |
| The body | 1 | finding c48 in the stable |
| The sleepers | 1 | being at the inn when beat b4 happens, or finding c49 after |
| The dead man in the attic | 2 | finding c40 behind the attic curtain |
| The murder in the cellar | 2, or 1 for one who has faced the dead man in the attic | finding c29 in the root cellar at night |

Sami's death (b3) frightens nobody as it happens: he hides to do it. It is the body, found in the stable, that does.

To try the running alone, type `TestFlee` in the game's console: the character runs for six seconds from a point in front of it.

## To make it playable

1. **The map is built.** To build it again after changing the script (starts the editor headless; close the editor first):

```bash
Scripts\CreateWitchCatInnGreybox.bat
```

2. **The castle is rebuilt** with its second carriage, to `witchcat`. Again: `Scripts\CreateGyllencreutzGreybox.bat`.
3. **The map is in the cook list** (`MapsToCook` in `DefaultGame.ini`).
4. **The API's own copy of the cases.** Locally the API reads `VaesenAPI/Api/Vaesen.Api/.data/cases/caselab/`, which is not in git. Both cases were copied there in this worktree. After changing the case file, copy it again.
5. **Start it** as in `Docs/Playing-Gruvbo.md` (AWS sign-in, API, NPC director, voice server), then:

```bash
Scripts\GrantMystery.bat <your username> mystery-7d0c5a9e-3b1f-4c2a-9e6d-da0ce0fd4ea5
```

```bash
Scripts\RunDanceOfDreams.bat guild-<your guild's id>
```

The clock for this case, for example to go straight to night:

```bash
Scripts\WorldClock.bat skip 21:00 caselab mystery-7d0c5a9e-3b1f-4c2a-9e6d-da0ce0fd4ea5
```

## Checking the case after an edit

```bash
dotnet run --project VaesenAPI/Tools/Vaesen.Mystery.CaseLab -- validate VaesenAPI/Api/Vaesen.Api/Cases/caselab/mystery-7d0c5a9e-3b1f-4c2a-9e6d-da0ce0fd4ea5.json
```

It passes with two warnings that are left as they are: nobody in the cast fills the conflict's "killer" role (he is fifty years dead), and "Nora" is also the name of a Swedish town.

## The map as it is built

The inn is one storey and one room. The rooms of both floors and the attic are markers along its walls with their names over them, at least five metres apart, so a clue at one is not found from the next. The locked room is not locked and the attic has no ladder. The church is some 150 metres south of the inn, not two kilometres.

## Not verified

- **The maps were built but not looked at.** Both scripts ran without errors, the inn map holds a marker for every place in the level and the castle holds the `witchcat` travel point. Nobody has opened either in the editor or walked in them, so walls, doors and where things stand were not seen.
- **Fear in play.** The roll and its rules are tested in the API and the game compiles with the running in it, but no character has yet been frightened in a running game: whether the run looks right, and how it behaves in a corner, was not seen.
- **Everything in play**: Elin in the hall, travel to `witchcat`, the people at their places, the beats on the clock, the clues, the deeds. Gruvbo's own journey was also never tried by a logged-in player (`Docs/Playing-Gruvbo.md`).
- **Elin's place.** She is put 1.8 m beside Blom's marker; whether that is clear of the furniture was not seen.
- **Sleepers.** After the sleep the engine still lets people be talked to and walk their schedules; nothing puts them to sleep or raises them. Sami is not taken out of the inn when he dies.
- **The voice room** the inn's server is started with (`witchcat-<guild>`) follows the Gruvbo script's pattern and was not checked against the API.
