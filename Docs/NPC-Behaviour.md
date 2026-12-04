# NPC behaviour: what is built

Built on 4 December 2026 against `Docs/NPC-Behaviour-Requirements.md` (v2.0), for one level: Gruvbo. This is the v1 slice of that specification, with the gaps listed at the end. Playing it is described in `Docs/Playing-Gruvbo.md`.

## What it does

The people of a case walk their week in the game world. Each has a schedule: the ordinary day of their trade, their own habits, and what the case depends on (where they are on the night of the hunt, where they must be for something to be told). The game server reads the world's clock and the schedules from the API and walks everyone to where they belong. A conversation stops them; they go on afterwards.

## Where it is

| Part | What |
| --- | --- |
| `Models/Schedule.cs` (engine) | `CaseSchedules` in the case packet (`schedules`): arrival day and time, and per person a list of blocks (days, from, to, activity, place, affordance, commitment, reason, source). `WorldClock`. |
| `Behaviour/DayPlan.cs` | The times of day a case speaks of as hours (`time:night` is 21:00 to 05:00). `DayPlan.Resolve`: a person's blocks laid over each other for one weekday. Later blocks in the list hold over earlier ones. |
| `Behaviour/ScheduleBuilder.cs` | Builds the week in three layers: `Rounds` (the everyday round of a trade: household, farm, mine, watchman, trade), the person's own blocks from a draft, and blocks that put a channel's source at its place when it can be told. Deterministic from the case and its seed. |
| `Behaviour/ScheduleDrafter.cs` | One model call per case: reads the finished case and writes each person's own habits and the case's commitments. The draft is cleaned and validated by code. |
| `Behaviour/ScheduleValidator.cs` | No hole in anyone's week, every block at a place of the level, no commitment cut short, every channel reachable, everyone sleeps at home unless the case keeps them out. |
| `Behaviour/BehaviourService.cs`, `Api/BehaviourController.cs` | `GET api/behaviour/{society}/cases/{mystery}`: the clock and everyone's week resolved day by day. `GET` and `POST api/behaviour/{society}/clock`: read, pause, run, change the rate, skip, reset. Game-server policy. |
| CaseLab `schedule` | Shows a case's schedules (spoilers), `--draft` writes them with the model, `--save` stores them in the case file. `generate` now drafts schedules as its last step (`--no-schedule` to skip). |
| `VaesenNpcBehaviourSubsystem` (game server) | Reads the clock and the schedules, walks each NPC to the marker of its current block, moves it about a little there, holds it while it is in a conversation, and places everyone anew after a skip. `Vaesen.Npc.Schedule` in the server console logs where everyone is bound. |
| `Scripts/Editor/CreateGruvboGreybox.py` | The map: a marker for every affordance of the level (`place:<id>`), and the waypoints people walk by (`way:<id>`, `to:<id>`, and `at:<id>` on each marker). |
| `Scripts/WorldClock.bat` | Read or change the world's clock from a console. |

## Clues at places

A case's channels that no person tells (a trace in the byre, a book on a shelf) are its clues to find. The API lists them with the schedules (`clues`: channel, place, affordance, the skills a roll would take). The game server watches for a player who stays within 3.5 m of a clue's marker: three seconds for what is plainly there, ten where it takes a roll. It then asks `POST api/behaviour/{society}/cases/{mystery}/found`. The engine checks the channel's conditions against the world's clock and the ledger, records the fact as discovered, and answers with what the finder sees, which the server shows that player as a notice. A clue whose conditions do not hold yet can be looked for again half a minute later.

There are no dice yet, so searching the spot for longer stands in for the roll succeeding. That is a stand-in in the game server, not in the engine: the engine still only accepts a roll the server says was passed (KB-012).

## Case notes

`GET api/behaviour/{society}/cases/{mystery}/notes` gives the players' notebook: what the hook told them, then every ledger entry, each with how it reached them ("Kristina Olsdotter told you", "Found at Hyttbacken Bergsmansgård"). A found clue is shown as it was seen (the channel's reveal), not as the gamemaster's statement of the fact, which can say more. The list is headed by the place, never by the case's title. In the game, J or the console command `Notes` asks the server, which fetches the notes and sends them to that player; `SVaesenNotes` shows them down the left of the screen.

## How a schedule is decided

1. **The round of the trade.** From the occupation's words: a farm wife milks at five, keeps house, and is in bed by half past nine; a watchman sleeps in the morning and walks the mine at night. Everyone but the watchman is in church on Sunday morning. Some evenings at the inn, decided by a seed per person.
2. **Their own habits.** From the model's draft: a meeting on Tuesday evenings, an afternoon at the mine office.
3. **What a channel asks for.** A channel told at a place, at a time where it names one, needs its source awake there then. Where the week so far does not have them there, a block is added.
4. **The case's commitments.** From the model's draft, marked `commitment`: the hunt on Thursday night, the denunciation after Sunday service. These are written last, so nothing pushes them aside.

For the Gruvbo case ("The Wolf at the Bridal Threshold") the draft cost one call (14,130 tokens in, 5,334 out) and gave 29 blocks of the people's own, 19 of them commitments. The validator reports no issues.

## The clock

One clock per Society's world, owned by the engine and kept in `.data/clocks`. It has a day count, a weekday, the minute of the day, a rate (in-world minutes per real second) and a mode. Nothing depends on a fixed rate. A skip moves the clock and nothing else; the game server sees the skip count change and places everyone for the new time without walking them. A new world starts when the case's Society arrives.

When a pack is compiled and the caller does not say what time it is, the API takes the time words from the clock, so a channel that is told only at night is told at night. The director asks for a pack again after a minute.

## Day and night

`AVaesenWorldTime` is a small replicated actor the server sets from the engine's clock each time it reads it. On every client it carries the time forward and turns the map's sun: up in the south-east at seven, 34 degrees high at midday, down in the south-west at half past five, with forty minutes of twilight either side and a dim blue light through the night. `L_Gruvbo` has a fixed exposure (an unbound post-process volume), because automatic exposure brightens a dark scene until it looks like day. Only a map with a case has a clock, so the castle's light does not change.

## Walking

People walk by waypoints the map script lays along the paths and in and out of every door, not by a navigation mesh. A navigation mesh was tried first and did not build on the script-made map; the waypoint network was quicker to get right than finding out why. Each marker names the waypoint it is entered from, and the server finds the shortest way over them.

An NPC that makes no headway for 25 seconds is put at its place and the server logs it. The case depends on where people are, so being there comes before how they got there.

## Checked

- 9 tests in `BehaviourTests.cs`: no hole in any week, channels reachable, a night channel puts its source there at night, commitments hold over rounds, building twice changes nothing, broken schedules are reported, the clock runs, pauses, skips and changes rate.
- On a test server with the Gruvbo case: 11 people got their targets from the API; the night watchman walked from the inn to the mine over eight waypoints; after a skip to Thursday 23:10 the hunt's people were placed at Hyttbacken and the rest in bed.
- In play inside the editor, with a server beside the client: all eleven people present, some walking, four standing in the kitchen at Östansjö for the evening meal. Indoors was nearly black, so every house got a lamp.
- Not checked: a logged-in player's journey, and voice. The API's AWS sign-in had expired during the night, so no character could log in.

## Not built, against the specification's v1

- **Model drafts in the generator proper.** CaseLab drafts schedules after generating a case; `MysteryGenerator` itself does not, so a case generated another way gets the rounds and its channels' blocks only, built when the game server asks.
- **State Tree** (BH-001). The tasks are plain C++ in the subsystem: walk to, stay, next block.
- **Residents who are not in the case** (BH-022). Only the case's cast has schedules and bodies.
- **Travel time in the validator** (BH-034). The engine has no distances between places.
- **The leave line** (BH-081). An NPC with a commitment due does not yet close a conversation and go; it stays while the director says it is attending to someone.
- **Seeded moving about** (BH-015). Where someone is and when is deterministic; the few steps they take at a place are not.
- **A debug overlay** (build order 6). There is the server log and the console command.
- **Beats during a skip** (BH-103). The clock skips; the orchestrator that would resolve beats in the gap does not exist yet.
- States, mood, encounters, barks (v1.1) and intentions (v1.2) are untouched.
