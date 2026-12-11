# Stats, skills and injuries

What an investigator is made of and what can happen to it. Built on branch `feature/stats-and-injuries` from the spec
"Stats, Skills & Injuries v1". **It compiles; it has never been played.** See "Not tested" at the end.

The rules in one paragraph: the player's own aim and movement decide what happens. Stats never roll to hit; they change
the conditions (how much the aim sways, how fast a reload is, how long a sprint lasts, how bad a hit turns out). There
is no health bar and nothing dies of a number reaching zero. Harm is injuries, each a thing with a place on the body
and consequences. Every roll is made on the server and hidden from the player.

## Where things are

| What | Where |
|---|---|
| Every number, the skills, the archetypes, the injuries and their tables, the remedies | Project Settings > Game > **Vaesen Rules** (`UVaesenRulesSettings`, saved to `DefaultGame.ini`) |
| Attributes and pools | `UVaesenAttributeSet` on every character |
| What a character's condition makes of what it does (multipliers) | `UVaesenConditionSet` |
| Skills (0 to 100 by tag) | `UVaesenSkillComponent` on players' characters |
| The one check | `UVaesenCheckLibrary::PerformCheck` |
| Pools, thresholds, pain, fright | `UVaesenVitalsComponent` |
| Injuries a character has | `UVaesenInjuryComponent` |
| Everything that can hurt | `UVaesenInjuryChecks` (landing, hit, hazard) |
| Striking, shooting, reloading, sway | `UVaesenCombatComponent` |
| First aid, surgery, focus | `VaesenAbilities.h` (gameplay abilities) |
| The Sight | `VaesenSight.h` |
| Tags | `VaesenGameplayTags.h` |
| Record | the API's `Character`: `attributes`, `skills`, `injuries`, `injuriesSavedAt` |

All of it is C++ in `Source/VaesenGame/.../Abilities`. Classes are named `UVaesen...` like the rest of the game.

## Attributes and pools

Six attributes, 1 to 10: **Physique, Precision, Logic, Empathy, Resolve, Sight**. They come from the character's
record when it joins (set by the archetype when the guild creates it; `PATCH /api/characters/{id}` can change them).

| Pool | Most | Notes |
|---|---|---|
| Stamina | 50 + Physique x 10 | Sprinting, blows and bleeding drain it. Returns after 2 s of rest, not while bleeding. |
| Composure | 50 + Resolve x 10 | Fright, the Sight, focus and pain drain it. Returns slowly. |
| Pain | 0 to 100 | The sum of the injuries'. What is felt is Pain less PainTolerance (Resolve x 5). |

Both pools are full at the start of a mystery. What follows from them, as gameplay tags:

| When | Tag | What it does (defaults) |
|---|---|---|
| Stamina under 40% | `State.Winded` | sway +25%, slower sprint |
| Stamina under 15% | `State.Exhausted` | no sprinting, sway +50%, injury checks 20 harder |
| Stamina 0 | `State.Collapsed` | cannot move for 4 s; while bleeding: down |
| Composure under 50% | `State.Uneasy` | sway +15% |
| Composure under 20% | `State.Terrified` | sway +30%, Logic -2, no focus |
| Composure 0 | `State.Broken` | frozen for 6 s, then back at a quarter |
| Felt pain 10 / 35 / 70 | `State.InPain` / `.Medium` / `.High` | sway, slower reload and handling; from medium a groan others hear, Composure drains, delicate work needs a Concentration check; at high a blackout check every 10 s (`State.Unconscious`) |

Sprint is Left Shift (the gallop key, on foot).

## The check

`PerformCheck(Investigator, Attribute, Skill, Difficulty, Modifiers, CheckType)`:
score = attribute x 10 + skill + modifiers; chance = 50% + 0.5% for each point of score over the difficulty, kept
between 5% and 95% (a curve can replace the line: `ChanceCurve`). The result has success, margin (chance less roll) and
a tier; a margin of 40 either way is critical. Server only, logged to `LogVaesenRules` and to the API in batches
(`POST api/sessions/server/rule-log`, written to the API's log as `RuleLog` lines).

## Injuries

An injury is a row in Vaesen Rules > Injuries: type, where it can be, severity, pain, bleeding, heal time, the
treatment it needs, what it worsens into, what treatment turns it into, its modifiers and the tags it gives
(`Injury.Block.Sprint`, `.Jump`, `.TwoHanded`, `.Climb`). On a character it is one gameplay effect (the same class for
all, filled from the row) plus a bleeding effect while it bleeds. A new injury is a new row, never new code.

What hurts:

| Source | Check | Then |
|---|---|---|
| A fall over 3 m | Physique + Athletics, harder by height and surface | 12 m and more: critical, no check |
| A blade or a blow | Physique + Endurance against the damage | the bone hit decides where |
| A bullet | Physique against the damage less armour | a hit always wounds: a passed check is a graze |
| Fire, cold, a vaesen | `ResolveHazard` | from the source's table |

How far the check fails gives the severity (15 / 35 / 60), a weighted table (Vaesen Rules > Injury Table) gives the
injury. Permanent injuries come only from a critical failure that is Serious or worse, 5% of the time, and only where
the table has one.

- **Bleeding** drains Stamina every second, and wounds add up. First aid or yarrow stops it.
- **Down** (`State.Downed`): a critical injury, or Stamina at 0 while bleeding. Crawling only. Another's first aid
  stabilises. Nobody within 3 minutes: `OnNotStabilised`, which for players means out of the mystery (`State.TakenOut`,
  unconscious). Nobody dies.
- **Healing** runs on the world's clock (in-world minutes; where that keeps real time, the castle and Uppsala, at
  `MinutesPerSecondInRealTime`), twice as fast once treated. Untreated wounds that can
  worsen do (a deep cut becomes infected after two days).
- **Kept**: injuries are saved to the character (`PUT api/sessions/server/characters/{id}/injuries`) as they change
  and when it leaves, and are back the next time it plays, less the time between.

## Fighting

Left mouse attacks with what is in the main hand (bare hands with nothing), R reloads. The attack goes where the view
points. With a firearm in hand the view itself wanders: more with low Precision and little skill with the weapon, and
with everything that raises sway. Reloading takes rounds from the inventory and is slower with a hurt arm.
Weapons got two new properties: **Blunt** and **Skill**.

## Treatment, remedies, focus, the Sight

- **T** treats whoever is looked at and within reach, else oneself: the injury that most needs it. First aid
  (Empathy/FirstAid) or surgery (not on oneself). It takes time; a critical failure makes the injury worse.
- **Remedies** are consumables whose Effects name a row of Vaesen Rules > Remedies: `Effect.Laudanum` (pain -30 for
  10 minutes, Vigilance and Investigation at -20), `Effect.Yarrow` (stops bleeding).
- **V** held is focus: half the sway, half the speed, 2 Composure a second (`State.Focused`).
- **The Sight**: `UVaesenGlamourComponent` (GlamourStrength, RequiredSight) on a vaesen or a clue,
  `GetSightGap`, `HasRequiredSight`, `UseSight` (costs Composure). Hooks only; nothing hides behind them yet.
- **Fright**: `UVaesenVitalsComponent::Frighten(Fear, Companions)`, Resolve + Nerve, costs Composure.

## Trying it

`Vaesen.ShowStats 1` in the console shows everything about your character. `Vaesen.Rules ...` does things to it:

```
Vaesen.Rules injure SprainLeg          Vaesen.Rules hit bullet 2 thigh_l      Vaesen.Rules fall 600
Vaesen.Rules stamina 5                 Vaesen.Rules frighten 2                Vaesen.Rules treat
Vaesen.Rules time 1440                 Vaesen.Rules down                      Vaesen.Rules heal
```

The server obeys these in the editor, and elsewhere only with `bAllowRulesDebugCommands` set. Never in Shipping.

Tests: `Vaesen.Rules.*` in the Session Frontend (check arithmetic, data, injury tables).

## Notes kept for later

1. **Skill names do not match the case files.** The mysteries roll `investigation`, `learning`, `manipulation`,
   `observation`, `inspection` and `force`. The spec's skills have Investigation, Manipulation and Observation but no
   Learning, Inspection or Force. Skills are stored and used by the checks here, but nothing maps the case files'
   names onto them yet. Decision: wait.
2. **Social checks are decided in the wrong place for the spec.** Today the NPC director (Python) decides how people
   answer, through the API, without the game server. `ResolveSocialCheck` exists as a hook on the game server and
   nothing calls it. Decision: wait.
3. **Fear.** The Dance of Dreams branch has a Fear check on Willpower (1 to 20, a d20 in the API). The spec replaces
   Willpower with Resolve: `Frighten` here is the new check. When that branch is merged its roll should call this and
   its flight should be what `State.Broken` does (here it only freezes).

## Where this differs from the spec

- **Data is in Project Settings, not DataTables.** Assets need the editor; settings could be written and tested
  without it. Moving the rows to DataTables later is mechanical.
- **No cue assets.** The cues are fired (`GameplayCue.Vaesen.Groan`, `.Collapse`, `.Injured`, `.Blackout`) but there
  is no sound or animation behind them, and no limp or crawl animation.
- **First aid and surgery need no supplies** yet, and there is no UI for choosing the injury: T picks.
- **The API's `healthPoints`** is still on the character, unused. The released launcher sends it.
- **Laudanum and yarrow items** need `Effect.Laudanum` / `Effect.Yarrow` set on their Blueprints (editor work).
- **Time between mysteries** heals one in-world minute per real minute (`DowntimeMinutesPerRealMinute`): a guess.

## Not tested

Nothing here has been run. In particular: the automation tests, replication to other players, sprint prediction
under lag, bone hits (they need a physics asset on the body mesh), reload and ammo, the save and restore of injuries
against the real API, and every number, which are first guesses.
