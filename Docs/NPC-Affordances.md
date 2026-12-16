# NPC affordances

**Status: step 1 of the build order is built** (see "What is built"); the rest is a plan. Written 2026-12-12 on branch
`affordances` (from `release/0.9.0`).

**Decided 2026-12-13:** objects offer actions through our own `UVaesenAffordanceComponent` (1B); code runs the routine
and Claude can ask for a change (2E); it is to work for almost all NPCs, with the librarian as the first; players can use the same objects as NPCs; the
mystery engine's `affordanceId` stays a separate thing.

## What we want

A librarian in the library of Castle Gyllencreutz who uses objects placed in the room, for instance stacking and
shelving books. The AI that speaks for the librarian knows what they are doing and what they will do next.

"Affordance" here means an action an object offers. The mystery engine uses the same word for something else, a spot at
a place (`affordanceId` in schedules, [NPC-Behaviour-Requirements.md](NPC-Behaviour-Requirements.md) BH-023). The two
stay separate: code and documents say "object affordance" where they could be confused.

## What exists today

- **Castle NPCs stand still.** `UVaesenNpcBehaviourSubsystem` does schedules and walking, but only in maps with a
  case, and the castle has none.
- **The AI is not told what its NPC is doing.** The report to the NPC director has who is near (`hears`), what the NPC
  has with it (`holds`) and what came of its actions (`results`), but no activity.
- **The AI can already act.** It writes `[give: thing]`, the server checks it against the world and carries it out,
  and the result goes back in a later report.
- **Animation** covers standing, turning, walking and looking. Nothing plays a pick-up or a put-down.
- **The library** is a grey-box with bookcases, a reading table and the marker `place:hub-library`.

## 1. How objects offer actions

| Option | Good | Bad |
|---|---|---|
| A. Map tags, like the `place:` markers | Very quick | Only a location: no state, such as how many books are left |
| **B. Our own `UVaesenAffordanceComponent`** (chosen) | Matches `UVaesenInteractionComponent`; holds state, reservations and a description for the AI | We write the reservation logic |
| C. Unreal's Smart Objects | Slots and reservations built in; works with State Tree | More editor assets and setup; AI descriptions still ours |

With B, a book pile offers "pick up a book" and a shelf "put a book away", each with a standing spot, a duration, an
animation, conditions and an effect.

## 2. Who picks the next action

| Option | Good | Bad |
|---|---|---|
| A. Fixed routine | Predictable; "next" is always known | Repetitive |
| B. Scored choice (needs, distance, what was done lately) | Varied, free to run | "Next" must be planned ahead, or the AI can't know it |
| C. State Tree | What the specification names (BH-001); visual debugging | Built in the editor; hard to review or merge in Git |
| D. Claude plans everything | Most flexible | Slow, costs money while idle, unpredictable; deferred by BH-044 |
| **E. Hybrid** (chosen): code runs the routine, Claude can ask for a change | Reliable, but responds to players; no AI cost while nobody is near | Two sources of actions to coordinate |

## 3. How the AI finds out

Whatever picks the actions keeps a short plan, and the server adds it to the report it already sends:

```json
"activity": {
  "now": "putting a book in its place in the bookcase",
  "walking": false,
  "next": "taking a returned book from the pile on the reading table",
  "around": [ { "name": "Returned books", "count": 3, "capacity": 12 } ],
  "record": [ { "t": 790.2, "done": "took a returned book from the pile on the reading table" } ]
}
```

The director adds it to `situation()` in `NpcDirector/npc_director/mind.py`, beside what the NPC is holding. The server
owns these facts, so the AI never claims to have done something it hasn't. `around` is how the piles near the NPC stand
right now, so it doesn't claim the pile is full when a player has just emptied it. `record` is what it did lately (see
"While the player was away").

Requests from players: something like `[do: fetch-book]`, limited to what is available at that moment, with the same
check and report as `[give]`.

## 4. No AI calls when nobody is near

To save cost, **the librarian makes no AI calls while no player is in range**. In range means within the NPC's
`HearingRadius` (800 cm by default), which is what already decides who is in `hears`. With `hears` empty:

- **The work goes on.** The routine is plain code on the game server, so it costs nothing in AI.
- **The activity is only stored.** The server keeps reporting it and the director keeps the latest, but a new activity
  or a finished task never starts an AI call by itself, whether or not players are near.
- **What happened meanwhile is kept, and told when a player comes back.** See "While the player was away" below. It is
  put together by code from what really happened, so it costs no AI call and nothing is made up.

With a player in range, calls start as they do today: the player speaks, or their arrival gives the NPC a reason to
speak first.

Most of this already held: the director calls Claude for speech and arrivals, not for reports. Added in step 2:

1. **A check just before the reply call** (`_answer()` in `NpcDirector/npc_director/npc.py`): if `hears` is empty by
   then, skip it. Before, a reply still started if the player walked off during the short pause before it.
2. **A limit on greetings caused by the NPC moving.** A librarian who walks past a player standing still counts as that
   player arriving. The existing limits (one unprompted line per person in 2 minutes, one greeting in 5) apply, and were
   found enough (see "What is built").
3. **Tests**: with `hears` empty, changes of activity and results of actions make no AI calls.

### While the player was away

A player who leaves and comes back should find that time has passed: the books have moved, and the librarian knows
what they have been doing. The first holds already (the routine runs on the server whoever is near, and the piles are
the same for everyone). For the second:

- **The server keeps a short record per NPC** of the last 40 finished actions, each with its time and its words in the
  past tense (`Done` on the affordance; `TakeDone` and `PutDone` on a pile). It is sent in the report as
  `activity.record`, only while someone can hear the NPC, which is when the director may need it. How the piles stand
  now (`around`) says the rest: "Returned books: 0 of 12" tells that the pile has run out.
- **The director keeps, per player, when that player last heard the NPC** (from `hears`, which it already gets).
- **When a player comes back into range**, the director takes the entries since then and adds them to the
  conversation as a note only the NPC sees: "Since Ylva was last near you, about 10 min ago, you have: put a book back
  in its place in the bookcase (4 times)." Repeats are counted. Someone back within 30 seconds has not been away, and
  gets no note. The next AI call, a greeting or a reply, gets it, so the librarian can say "I have shelved the whole
  pile since you were here", or answer "what have you been doing?" truthfully.
- **No AI call is made for it.** It is plain text from the record, only read when a call happens anyway.
- **A player who has never been near** gets the same "since" as anyone, from the start of the record, so the NPC does
  not seem to have just appeared.

What the AI says about it must match the world: the record comes from the server, the same place the pile counts do.

**Exception outside this plan:** NPCs of a case write down their memories with one AI call after a talk has been quiet
for 75 seconds, often when the player has left. The librarian belongs to no case, so this does not apply to them.

## 5. Making it work for almost all NPCs

The rule: **no code knows what a librarian is.** Code knows a few kinds of step; everything else is data.

| Part | Shared by all NPCs (code) | Differs (data) |
|---|---|---|
| Objects | `UVaesenAffordanceComponent`: standing spot, reservation, conditions, effect | What each object offers: "pick up a book", "stir the pot" |
| Steps | Walk to, use, pick up, carry, put down, wait | - |
| Routines | Running, pausing, resuming and replacing a routine | One per occupation: which affordances, in what order, how long |
| The AI | `activity` in the report, `[do: ...]` | The words that describe each action |

A routine asks for **a kind of affordance, not a certain object**: "pick up something tagged `book` nearby". The same
routine then works in any room that has the objects. A new NPC with a known occupation needs only its objects placed; a
new occupation needs a new routine, and code only if it needs a new kind of step or effect.

| NPC | Routine | New code |
|---|---|---|
| Librarian | Take a book from the pile, carry it, shelve it | The first: builds the shared parts |
| Housekeeper | Take a plate, carry it, set the table | None |
| Farmhand | Take firewood, carry it, stack it | None |
| Innkeeper | Wipe the counter, fill a mug, wait | Perhaps one effect (filling) |

**NPCs of a case already have a schedule**, which says where they are and the kind of activity (`work`, `meal`,
`worship`...). It keeps deciding that; affordances fill in **what they do once there**, where today they only move about
a little. An NPC without a schedule, such as the librarian, runs its routine all the time. In order of weight:
commitments of the case, the rest of the schedule, requests from players, the routine. A request may never make an NPC
miss a commitment (BH-012, BH-031).

### Limits

- **Walking must be shared first.** It is inside `UVaesenNpcBehaviourSubsystem`, which only works in maps with a case,
  and it needs waypoints (`way:` markers) in the map. It has to be usable without a case.
- **Two things at once.** Only one system may move an NPC at a time. The routine runs inside the behaviour code's "stay
  at the place" step, not beside it.
- **Secrets.** An NPC may be on a secret errand. The activity sent to the AI uses only the affordance's own neutral
  words, never the schedule's `reason` (BH-010).
- **Animation is the real cost.** The logic is shared, but each new kind of movement needs an animation. A few general
  ones (pick up, put down, work at a table, work standing) cover most occupations.
- **Not covered:** actions by several NPCs together, animals and vaesen, fights, and anything that needs its own rules.

## How it is built

Steps are plain C++ tasks. BH-001 names State Tree, but nothing in the game uses one: the schedules and walking are
plain C++, and [NPC-Behaviour.md](NPC-Behaviour.md) lists BH-001 as partly met for that reason. Following the code that
exists keeps one system, and the steps can move into a State Tree together with the rest if the team makes that change.

**Players use the same objects.** The state (how many books, who is using it) belongs to the object and is changed only
on the server, through the same functions for both. Players reach it through the existing `UVaesenInteractionComponent`,
NPCs through `UVaesenAffordanceComponent`. An NPC checks again when it arrives: if a player has taken the last book, it
goes on to the next step and the AI is told what really happened.

Stacking is **state, not physics**: the server replicates "7 books here" and each client shows seven.

## What is built

Step 1, 2026-12-13. The librarian takes the returned books from the reading table and shelves them one by one.

| Part | Where |
|---|---|
| What an object offers, and who has reserved it | `Npc/VaesenAffordanceComponent` |
| A pile or shelf of one kind of item, for players and NPCs | `World/VaesenItemPile` |
| The book, an ordinary item that both carry in their inventory | `Items/VaesenLibraryBook` |
| Running the routines | `Npc/VaesenNpcRoutineSubsystem` |
| Markers, waypoints and walking, shared with the NPCs of a case | `Npc/VaesenNpcPaths` |
| The librarian's routine, and where the piles are | `Config/DefaultGame.ini` |

Piles are spawned from the config, as `DevNpcs` are, so the map is unchanged. The castle has no waypoints: the librarian
walks in straight lines, which does within the library. `Vaesen.Npc.Routine` in the server's console says what everyone
is doing and what comes next. Tests: `Automation RunTests Vaesen.Npc`.

Seen on a dedicated server without graphics: all books shelved, nobody stuck. **Not seen yet:** how it looks, and a
player using the piles in play.

Step 2, 2026-12-16. The AI is told what the NPC is doing, and what it did while someone was away; no AI call is made
for either.

| Part | Where |
|---|---|
| `activity` in the report; `record` only while someone hears the NPC | `Npc/VaesenNpcRoutineSubsystem::Activity`, `Npc/VaesenNpcSubsystem::SendReport` |
| Reading it; the record put on the director's clock | `_activity` in `server.py`, `NpcSession.take_activity` |
| What the NPC is told: work, next, the piles around it | `Mind.situation` |
| "Since Ylva was last near you...", made by code | `Mind.done_since`, noted on arrival in `Instance._offer_openings` |
| No reply once nobody is in earshot | `NpcSession._answer` |
| The librarian, Elsa Sundin | `NpcDirector/npcs/librarian.json` |

Tests: `NpcDirector/tests/test_activity.py` (`ELEVEN_API_KEY` must be set to anything for the director's tests). Seen on
a dedicated server without graphics, with a stand-in for the director: every report carries the librarian's work, what
comes next and the book counts, and no record while nobody is near (reports at most 0.8 KB). **Not seen yet:** a real
conversation with her, and the record reaching the director with a player present.

Step 3, 2026-12-16. A conversation pauses the work, which goes on after it.

- **The game** stops the NPC while the director says it is attending someone, keeps it stopped 5 seconds after
  (`LingerSeconds`), turns it back to its task and carries on with the same step. A book only changes hands when a
  step finishes, so nothing is left half done. The report says `"paused": true` meanwhile. The log says "stops for a
  conversation" and "goes back to".
- **The director** ends a talk that has gone quiet for 25 seconds (`CONVERSATION_SECONDS`), or that the NPC ended with
  `[leave]`, even with the player still standing there (`NpcSession.attending`). Before, an NPC stayed turned to the
  last person who spoke to it until they walked out of earshot, and with it the work stayed stopped.
- **The AI** is told, while paused, that the NPC stopped its work to talk and may say so and `[leave]` if it would
  rather get on with it.

This also changes the NPCs of a case: they too go back to their schedules once a talk has been quiet for 25 seconds.

Seen on a dedicated server without graphics, with a stand-in director that talked to the librarian for 20 seconds:
she stopped on the way to the bookcase, went back to the same book 25 seconds later and shelved it. **Not seen yet:**
turning to a real player mid-walk, and a real conversation.

**Greetings caused by the NPC moving.** The limits were enough: someone back within 30 seconds has not arrived, an NPC
greets someone at most once in 5 minutes and speaks unprompted to them at most once in 2. The librarian's
`forwardness` is 0.35, so most of those chances pass in silence and cost nothing.

## Build order

1. **Built.** Walking that works without a case, then a librarian, a book pile and a shelf that players can use too, with the
   routine running and no animations.
2. **Built.** The activity sent to the AI, with no AI calls while nobody is in range, and what happened while a player
   was away (section 4).
3. **Built.** A conversation pauses the work, which resumes after it.
4. Players' requests through `[do: ...]`.
5. **A second NPC with another occupation**, such as the housekeeper setting a table. If that takes more than data, the
   shared parts are fixed before going on.
6. Affordances for the NPCs of a case, inside their schedules.
7. Animations, and a visible book in hand.

Steps 1 to 3 make a first demo.

## Open questions

- **When the server has not been running.** Pile counts and the record start again from `DefaultGame.ini` each time the
  castle's server starts, so a return after a restart looks as if nothing happened. If that matters, the server could
  save the piles and the record, or on start run the routine forward by the time that has passed (no AI involved).

None that stop step 1. Tell the team that this follows the plain C++ of the behaviour code and not BH-001's State Tree.
