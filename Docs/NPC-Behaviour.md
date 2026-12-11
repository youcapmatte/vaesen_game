# NPC behaviour: exactly what is built

State of the branch `feature/npc-knowledge` on 5 December 2026, measured against `Docs/NPC-Behaviour-Requirements.md` (v2.0). It covers one level, Gruvbo, and one case on it. How to start and play it is in `Docs/Playing-Gruvbo.md`.

Each section says what the thing does, where the code is, and how it was checked. Sections 9 and 10 list every requirement of the specification with its status, and what is hardcoded. Section 11 is what is saved for a Society's run of the case, built after the rest on 5 December.

## 1. In one paragraph

The eleven people of the Gruvbo case live a week in the game world. Each has a schedule made of blocks (a time window, an activity, a place, optionally a spot at the place). The game server reads the world's clock and everyone's schedule from the API and walks each person to where their current block puts them, along waypoints in the map. A person who is being talked to stands still and goes on afterwards. The sun follows the same clock. Players find the case's physical clues by lingering where they are, and can open a notebook of what they have learned.

## 2. Schedules

**What.** A schedule is a list of blocks per person: days it holds on (empty for every day), from and to as `HH:mm`, an activity (`sleep`, `work`, `household`, `meal`, `worship`, `errand`, `leisure`, `watch`, `meeting`), a place id, an optional affordance id, a commitment flag, a reason for the gamemaster, and the layer that wrote it. A block never crosses midnight. Where two blocks overlap, the later one in the list holds.

**How a week is built**, in four layers, each over the one before:

1. **The round of the trade** (`Rounds`). Chosen from the words of the occupation: household (wife, maid, widow), farm (bergsman, farmer, farmhand, crofter), mine (overseer, miner), watchman, or trade (everyone else, at their workplace by the place's template). Everyone but the watchman is in church from 10 to 12 on Sunday. Men of the farm, mine and trade rounds spend some evenings at the inn, chosen by a seed per person.
2. **Their own habits**: non-commitment blocks from a draft.
3. **What a channel asks for**: a channel told at a place, at a time of day where it names one, needs its source awake there then. If the week so far does not have them there on any day, a 90-minute block is added.
4. **The case's commitments**: commitment blocks from a draft, last, so nothing cuts them short.

**The draft** (`ScheduleDrafter`) is one model call per case. It is given the whole case and writes each person's own habits and commitments, plus the weekday and time the Society arrives. Code then cleans it: unknown places are dropped, a spot that is not at the place is cleared, a block over midnight becomes two, and everything it wrote counts as the people's own whatever the model put in the `source` field.

**The check** (`ScheduleValidator`): nobody has a hole in any day, every block is at a place of the level, no commitment is cut short by another block, every channel has its source awake at its place when it can be told, and everyone sleeps at home unless a commitment keeps them out (a warning).

**Where.** `Models/Schedule.cs`, `Behaviour/DayPlan.cs`, `Behaviour/ScheduleBuilder.cs`, `Behaviour/ScheduleDrafter.cs`, `Behaviour/ScheduleValidator.cs` in `Vaesen.Framework.Mystery`. A case packet carries its schedules in `schedules`; a case without them gets layers 1 and 3 built when the game server asks.

**CaseLab.** `schedule <case.json>` prints every person's week (spoilers), `--draft` writes it with the model, `--save` stores it in the file, `--day thursday` prints one day. `generate` drafts schedules as its last step unless `--no-schedule` is given.

**Checked.** Nine unit tests. All four stored cases and the sample case build with no issues. The Gruvbo case's draft cost one call (about 14,000 tokens in, 5,300 out) and gave 29 blocks of the people's own, 19 of them commitments, such as the hunt on Thursday night.

## 3. The world's clock

**What.** One clock per Society's run of a case: days since arrival, weekday, minute of the day, rate (in-world minutes per real second, default 0.5), mode (running or paused), and a skip counter. A new clock starts at the case's arrival day and time. Nothing depends on a fixed rate.

**Time words.** A case speaks of `dawn`, `morning`, `midday`, `day`, `dusk`, `evening`, `night`, `sunday` and `weekday`. `DayTimes` maps them to hours (night is 21:00 to 05:00). When a pack is compiled and the caller gives no times, the API takes them from the clock, so what is only told at night is told at night. The director asks for a pack again after 60 seconds.

**Where.** `Behaviour/BehaviourService.cs`, `Api/BehaviourController.cs`. `GET` and `POST api/behaviour/{society}/clock` read it or change it: `mode`, `rate`, `skipTo`, `skipMinutes`, `reset`. Kept in the case run (section 11). `Scripts/WorldClock.bat` wraps the calls.

**Checked.** A unit test for running, pausing, skipping and changing rate. Live: reset, pause and skip through the API.

## 4. Walking

How it looks (turning in place, setting off, stopping, looking at people) is in [NPC movement](NPC-Movement.md).

**What.** `UVaesenNpcBehaviourSubsystem` runs on the game server. It fetches `GET api/behaviour/{society}/cases/{mystery}` (the clock, every person's week resolved day by day, and the clues), reads the clock again every 5 seconds and carries it forward in between. Once a second it looks at each NPC:

- **Target.** The current block's affordance, or its place, as an actor in the map tagged `place:<id>`. Each NPC stands at its own offset from the marker so two people do not share a spot.
- **Route.** People walk by waypoints, not by a navigation mesh: actors tagged `way:<id>` with a `to:<id>` tag for each neighbour, laid along the paths and in and out of every door. A marker's `at:<id>` tag names the waypoint it is entered from. The server finds the shortest way and steers the character along it at 206 cm/s.
- **Presence.** At its place it takes a few steps about the spot every 10 to 30 seconds, except when asleep.
- **Conversation.** While the talking side says the NPC is attending to someone, it stands still; five seconds after, it walks on.
- **Stuck.** No headway for 25 seconds: it is put at its place and the server logs it.
- **Skip.** When the clock's skip counter changes, or when schedules first arrive, everyone is placed where they belong without walking.

**Where.** `Npc/VaesenNpcBehaviourSubsystem.h/.cpp`. The map side is `Scripts/Editor/CreateGruvboGreybox.py`: a marker for every affordance of the level (128 of them), 39 waypoints. Console command `Vaesen.Npc.Schedule` logs the time and each person's task.

**Checked.** On a test server the night watchman walked from the inn to the mine over eight waypoints; after a skip to Thursday 23:10 the hunt's people were at Hyttbacken and the rest in bed. In play inside the editor, with a server beside the client: all eleven present, some walking, four in the kitchen at Östansjö at the evening meal, the old soldier in the taproom at one o'clock. Across those sessions one person was put at his place after getting stuck.

## 5. Day and night

**What.** `AVaesenWorldTime` is a replicated actor the server sets from the clock each time it reads it. On every client it carries the time forward and turns the map's movable sun: up in the south-east at 07:00, 34 degrees high at midday, down in the south-west at 17:30, forty minutes of twilight either side, and a dim blue light through the night. `L_Gruvbo` has a fixed exposure, because automatic exposure brightens a dark scene back into day. Every house has a weak lamp.

**Where.** `World/VaesenWorldTime.h/.cpp`; the exposure volume and lamps are in the map script. A map without a case keeps the real time of day in the server's region instead (Docs/Uppsala-Map.md).

**Checked.** Screenshots in play at 13:00, 15:30 and 22:30.

## 6. Clues at places

**What.** The case's channels that no person tells are its clues to find (17 in the Gruvbo case). A player who stays within 3.5 m of a clue's marker has looked: three seconds for what is plainly there, ten where the channel asks for a roll. The server then posts to `api/behaviour/{society}/cases/{mystery}/found`. The engine checks the channel's conditions against the clock, the ledger and the rolls the server passes; if they hold it records the fact in the ledger and answers with what the finder sees, which the server shows that player as a notice. If they do not hold, the player may look again 30 seconds later.

**The stand-in.** There are no dice. Searching for longer counts as the roll succeeding. This is in the game server; the engine only accepts a roll the server says was passed.

**Where.** `KnowledgeWriter.RecordFoundAsync` in `Knowledge/Ledger.cs`, `BehaviourService.FoundAsync`, and `LookForClues` in the subsystem.

**Checked.** A unit test. In play: a player at the Hyttbacken cowshed found both clues there; the line was on screen and both facts were in the ledger.

## 7. Case notes

**What.** `GET api/behaviour/{society}/cases/{mystery}/notes` gives what the players have learned: the hook's facts, then every ledger entry, each with how it reached them. A found clue is shown as it was seen. The list is headed by the place, not the case's title. In the game, J or the console command `Notes` asks the server, which fetches the notes and sends them to that player; `SVaesenNotes` draws them down the left of the screen. On a map without a case it says so.

**Where.** `BehaviourService.NotesAsync`, `AVaesenPlayerController::Notes`, `UI/Notes/SVaesenNotes`.

**Checked.** A unit test. In play: nine entries after finding two clues.

## 8. Travel

**What.** `AVaesenTravelPoint` takes a player who stands within 2.6 m of it for four seconds to the world it names, through `POST api/sessions/worlds/{id}/travel`, which records the world as where the character is. There is one by the carriage at the castle gate (to `gruvbo`) and one by the carriage at Gruvbo's station (to `gyllencreutz`). A game server now names its own instance when it reports that a character left, so a character that travelled on is not marked as gone.

**Where.** `World/VaesenTravelPoint`, `WorldSessionService.TravelAsync`.

**Checked.** An API test covers travel, the late leave report and the way home. In play the countdown showed; the travel itself needs a logged-in character and was not tried.

## 9. Status of every requirement

| Id | Requirement | Status |
| --- | --- | --- |
| BH-001 | Server-side C++ with State Tree | Partly: plain C++, no State Tree |
| BH-002 | Persistence in DynamoDB through the API | Yes in code: the case run is a DynamoDB record. Only the file store has been run (section 11) |
| BH-003 | No model calls in the behaviour layer | Yes. The one call is the schedule draft, in the engine |
| BH-010 | No secret in a prompt the behaviour layer influences | Yes: it builds no prompts |
| BH-011 | Slips are channels with a state predicate | No: there are no states |
| BH-012 | The case is law | Partly: commitments are written last and validated; nothing stops a conversation holding someone past one |
| BH-013 | Every clue is a channel, written to the ledger | Yes, for told facts and found clues |
| BH-014 | Never idle | Yes: every week is covered, checked by test |
| BH-015 | Reproducible from a seed | Partly: schedules are; steps taken at a place are not |
| BH-020 | A schedule per NPC | Yes, for the case's cast |
| BH-021 | Generated with the case | Yes in CaseLab; not in `MysteryGenerator` itself |
| BH-022 | Residents not in the case | No |
| BH-023 | Targets are affordances | Yes |
| BH-024 | Seeded variation | Partly: inn evenings only |
| BH-025 | Home to sleep | Yes |
| BH-026 | Schedules visible in CaseLab | Yes |
| BH-030 | Commitments emitted per cast member | Yes, by the draft and from channels |
| BH-031 | Priority order | Partly: commitment over duty over free time, by block order. No emergencies, meetings or needs |
| BH-032 | A broken commitment reported | No |
| BH-033 | States change how, never whether | No states |
| BH-034 | Validator checks reachability | Partly: place, overlap, channel reachability. No travel time or opening hours |
| BH-035, BH-102, BH-103 | Skips respect commitments | Partly: people are placed by schedule after a skip; a beat whose time was skipped over does not fire until its time comes round again |
| BH-040 to BH-043 | Next task, variety, never idle | Partly: the next block is the next task; no weighted choice in free time |
| BH-060 to BH-064 | States and mood | No |
| BH-070 to BH-073 | Encounters and barks | No |
| BH-080 | Stops and holds when addressed | Yes; turning is done by the talking side |
| BH-081 | Leaves with a leave line | No |
| BH-082 | Resumes after | Yes |
| BH-090 to BH-097 | Intentions | No |
| BH-100, BH-101, BH-104 | One clock, pause, in-world rates | Yes |
| BH-110 | Earshot follows movement | Yes: the server reports who is near each NPC twice a second |
| BH-111 to BH-114 | Walking while talking, barks | No |
| BH-120 | Every NPC a full actor | Yes |
| BH-121, BH-122 | Crowds | No |

Outside the specification, built because playing needed them: clues at places, case notes, day and night, travel.

## 10. What is hardcoded

- **Which case a map plays**: `Cases` in `VaesenGame/Config/DefaultGame.ini`, for `L_Gruvbo`.
- **Who is in the map**: `DevNpcs` in the same file, one line per person, with the marker they first stand at and the sex of their look.
- **The Society**: `caselab`, the generation lab's, in that config and in each person's file in `NpcDirector/npcs`.
- **The level**: the map script holds Gruvbo's layout by hand; only the markers come from the level definition.

## 12. The ending, and whose run it is

Built on 5 December 2026.

### The ending

A case packet already names its **resolution levers**: the ways the trouble can be ended, the facts the players must hold to see each, the deeds each takes (where, at what time of day, by whom and before whom) and what each does to the world. The ending plays those.

- `GET api/behaviour/{society}/cases/{mystery}/ending` gives the deeds of every lever whose facts the players hold (opening facts count), each with whether it is done and whether its turn has come. It never gives what a lever leads to. Once the case has ended it gives the outcome and no deeds.
- `POST .../deeds` with `{deedId, placeId, characterId}` carries one out. The engine refuses, in words for the player, when the case is closed, the lever is not seen, the deed is done, it is not its turn (levers whose deeds are in listed order), the player is not at its place, or the time word does not hold on the run's clock. Otherwise it is recorded in the run (`doneDeeds`), and the answer names the cast members the deed is done by or before.
- When every deed of one lever is done the run has **ended**: `ending` holds the lever, its depth and when; the clock is paused; each attitude change of the lever is added to that person's standing with every investigator they have met (kept within -2 to 2); beats no longer fire. The answer carries the outcome: the lever's description, what it did to the world, and who died or left.
- Deeds of different levers may be mixed; the first lever to have all its deeds done is the ending.

In the game (`UVaesenNpcBehaviourSubsystem::FetchNotes`, `DoDeed`, `BringTo`; `SVaesenNotes`; `AVaesenPlayerController::Deed`, `ServerDoDeed`): the notes put "What could end it" first, with a button for each deed whose turn it is; the cursor comes out while they are open with buttons. The server sends the deed with the place the player stands at. Done, every player is told, and the cast the answer names are put side by side at the deed's spot and kept there two minutes (`CalledSeconds`). At the end every player gets the outcome as a panel.

The people of the case know it is over. Once a run has ended, every cast member's context pack (`NpcContextService.Ended`) closes with "How it ended": when, what the Society did, what came of it, who died or left, and, for someone whose attitude the ending moves, how it left them. It goes in the part of the pack that follows the state of play, so the cached part is unchanged, and the director picks it up within a minute, when its pack is next fetched. It opens nothing a person keeps to themselves. Word is taken to have reached everyone, Blom at the castle included. Read for two people of Gruvbo against the real case on 5 December 2026; not heard in a voiced talk.

Not built: acting any of it out, persuading people to come, removing those who die or leave, and anything that checks for the wolf or the weekday (a deed's time is one word: "night").

### Whose run it is

- **The run is the guild's.** The `{society}` in every route is the id of the guild that plays. A guild's instance of a world is named `{world}-{guild id}`; the game server reads its guild from that name (`UVaesenNpcSubsystem::GetGuildId`, or `-Guild=` on the command line) and the director does the same for the voice room (`knowledge.for_room`), so the NPC files' `societyId` only counts in a room that is nobody's. Where there is no guild the run is the one named in `DefaultGame.ini` ("caselab").
- **A mystery is found by its id.** The packet store looks under the asking Society's folder first and then anywhere, so a guild plays a mystery that was written for the catalogue.
- **The level of a mystery is the guild's own instance.** A world of kind `GuildCase` (Gruvbo, in `appsettings.json`) has a `MysteryId` and one game session per guild, like the hub.
- **Every player must own the mystery.** `Account.ownedMysteryIds`; `POST api/sessions/worlds/{world}/travel` answers 403 `mystery_required` for a player who does not own the world's mystery. Each player is asked as they travel, so everyone who is there owns it. `PUT api/accounts/{id}/mysteries/{mysteryId}` (admin) gives one; that is what a shop would call. `Scripts\GrantMystery.bat` does it by username.
- **Playing it again.** The same player with another guild comes to that guild's run, which starts from the beginning. A guild's own run stays ended; `Scripts\WorldClock.bat restart <guild id>` deletes it, for development.

Checked in play on 5 December 2026 with a server named as a test guild's Gruvbo and a stand-in for the character table: the guild got its own run of the catalogue's mystery; with the facts of two levers put in its ledger the notes listed both ways; the first deed was refused at the inn and done at Hyttbacken; each deed brought its people; the third closed the case, showed the outcome, and stopped the clock (`VaesenGame/Saved/GreyboxShots/ending_notes.png`, `ending_closed.png`). Not checked: clicking a button with the mouse (the console command was used, which calls the same function), the carriage refusing a player who does not own the mystery in a running game (covered by an API test), DynamoDB, and the director in a guild's room (covered by a unit test).

## 11. The case run: what is saved

Built on 5 December 2026. Everything that changes while a Society plays a case is in one record, the **case run**, one per guild and case (section 12). Restarting the API, the director or a game server loses none of it.

### What a run holds

| What | How it gets there |
| --- | --- |
| The clock | Day, weekday, minute, rate, mode, skips (section 3) |
| The ledger | Every fact the Society has learned, with who told it, which clue showed it or which beat it was seen in |
| Fired beats | Each beat that has happened, when, and whether anyone saw it |
| Per NPC, per investigator: attitude | -2 (hostile) to 2 (devoted), as the director's rules moved it |
| Per NPC, per investigator: rolls | Every skill that investigator has passed a roll with on that NPC |
| Per NPC: memories | Up to 20 sentences of what the NPC remembers of talks, each stamped with the in-world day and time |

Tension is not stored. It is worked out when asked for: the case's starting tension plus the weight of every fact in the ledger. In the Gruvbo case it starts at 0.10, all 51 facts together add 1.86, the first beat is at 0.20 and the climax at 0.80.

**Where.** `Models/CaseRun.cs`, `Data/CaseRunStore.cs`. `CaseRuns.ChangeAsync` is the only way to change a run: it reads, changes and saves under a lock, and tries again if another server saved in between. `CaseRunRepository` keeps runs in DynamoDB (the default in the API); `FileCaseRunStore` keeps them in `.data/runs/{society}/{mystery}.json` when `Mystery:RunStore` is `File`.

### Trust

The director still decides how an NPC feels about an investigator, from the persona's rules and the rolls. What is new is that it is saved and that the engine caps how fast it rises.

- When an NPC joins the voice room the director reads its standing with everyone (`GET api/npc/{id}/standing`), so an NPC that warmed to you yesterday is warm today.
- After each reply the director reports the attitude and rolls it now has (`POST api/npc/{id}/standing`).
- A fall is saved at once. A rise is one step per in-world day (KB-054): a second rise on the same day is not saved, and the director is told the saved value.
- The first meeting is saved as reported.

### Memories

- When a talk has been quiet for 75 seconds, or the NPC leaves the room, the director has a fast model write one to three sentences of what the NPC will remember, each about one investigator by name, from what was actually said (`claude.py` `MemoryWriter`). It runs beside the conversation with a 12 second limit; a failure saves nothing.
- The engine stamps them with the run's clock and keeps the last 20 per NPC (`POST api/npc/{id}/memories`).
- The last 8 go into the NPC's pack under "What you remember of them", with the day and time, and the instruction not to greet the Society as strangers.

### Beats and the climax

- Every 10 seconds the game server tells the API which places have a player within 30 metres (`POST api/behaviour/{society}/cases/{mystery}/beats`).
- A beat fires when the clock is running, tension has reached its threshold, and its time word holds. It fires once. The climax is the same with its own threshold and conditions.
- If a player is at the beat's place it is witnessed: its facts go into the ledger, the players there see its description as a line on screen, and the case notes say "You saw it happen at ...". If nobody is there it still happens and is recorded, but no facts are learned.
- An NPC's pack is told which beats have fired, so channels that open `afterBeat:` open.

Not built: nobody walks to a beat or acts it out. The description is text, and the people named in it stay on their schedules.

### Inventory

A character's belongings are saved on the character, not in the run: they are the character's in every case.

- The record holds the stacks carried in order (a pouch with its contents), what is worn or held by slot, and the kind of item on each quick key. Items are named by their class path; the API does not know what they are.
- On join the game server reads the record (the same call that gets the look). A character that has been saved gets exactly what was saved in place of the starting items. One that has never been saved keeps the starting items.
- Three seconds after anything changes, and when the character leaves, the server saves (`PUT api/sessions/server/characters/{id}/inventory`).
- If the API could not be asked on join, nothing is saved for that character in that session, so a failed read can never overwrite what the API holds.
- Not kept: gaps between stacks, and an item whose class no longer exists (logged and left out).

### Starting a case over

`Scripts\WorldClock.bat restart` deletes the run (`DELETE api/behaviour/{society}/cases/{mystery}/run`): clock, ledger, beats, trust and memories. Inventories are not touched. Restart the director as well: it holds each NPC's trust in memory while it runs and would report it into the new run.

The files the first version wrote (`.data/ledgers`, `.data/clocks`) are no longer read.

### Checked

- Unit tests: 8 for the run (trust cap, falls, rolls, memories in the pack, tension, beats seen and unseen, restart), one API test for the inventory round trip. Engine 222, API 142, director 99, all passing.
- Live against an API on the file store: a first standing saved; two rises on one day gave one step; a memory saved and present in the old soldier's pack with "wednesday, 15:00"; tension rose from 0.10 to 0.13 with the two clues that can be found on arrival; no beat fired below its threshold; restart emptied the run.
- In play, with a dedicated Gruvbo server and a game client as a test character. The AWS sign-in was expired, so a small stand-in answered for the character table and passed everything else to the real API:
  - A never-saved character kept what a new one is given. Bread, a herb pouch, five yarrow (which went into the pouch) and lamp oil were given on the server; each change was saved within seconds, the pouch with its contents.
  - The client left and joined again: the server put back exactly the bread, the pouch with its yarrow, and the oil, and saved nothing in doing so.
  - Boots and a cloak were put on and saved by slot; on the next join they were worn again. Gloves put on mid-play were saved too.
  - With the player at the inn of an evening and tension at 0.25, beat b1 fired as seen, once, and its description was sent to the players there. With nobody there it fired as unseen, and b2 and b3 later the same way.

### A crash found on the way

A game client (not play inside the editor) crashed about a minute after joining, every time, with or without anything worn. The retargeter that poses the MetaHuman body from the mannequin was only referenced from a place the garbage collector does not look, so the first collection freed it and the animation thread read freed memory. The editor keeps assets loaded, which is why play in the editor never showed it. `UVaesenRetargetAnimInstance` now holds the retargeter. After the fix the client stayed up for the rest of the tests. It would have hit your Standalone play test.

### Not checked

- **DynamoDB.** `CaseRunRepository` has not saved a run to the real table, and the inventory has not been saved to a real character record. Everything live was on the file store and the stand-in.
- **The beat's line on screen.** The server sent it; nobody looked at the client's screen. It uses the same notice as a found clue, which was seen during the night.
- **A beat's facts reaching the ledger in play.** The beat seen in play emits two facts the Society already had from Blom. The unit test covers new ones.
- **Quick keys.** Saved and restored as empty; no item was put on a key.
- **Memory writing by the model.** The parser and the saving are tested; the model call itself has not been run.

### Still open

- A run belongs to a Society id and a case id, both still taken from config (`caselab` and the Gruvbo case). Guilds do not own or start cases yet.
- A character who dies or gets a new body in the same session would get the inventory it joined with. Nothing in the game respawns a character today.
- A character that changes something and travels within three seconds can arrive before the save does.
