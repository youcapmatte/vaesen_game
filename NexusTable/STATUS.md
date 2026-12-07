# Nexus Table: status

What is built on branch `feature/nexus-table` as of 2026-10-22, what has been verified, and what hasn't.
Design: [DESIGN.md](DESIGN.md). How to run: [README.md](README.md).

## Summary

| Area | Built | Verified |
|---|---|---|
| API (.NET 10) | Yes | 19 automated tests pass; used from the browser |
| Web app (Next.js) | Yes | 10 unit tests pass, typecheck clean, production build succeeds, clicked through in the browser |
| Voice call (LiveKit) in the web app | Yes | Only without keys (shows "the call isn't set up yet") |
| Gamemaster agent (Python) | Yes | 7 tests pass; imports and every LiveKit call checked against livekit-agents 1.8.8; **never run in a real room** |
| Discord sign-in (Auth0) | Wired | **Not tested**: no Auth0 tenant yet; the dev login is used instead |
| DynamoDB storage | Written | **Not tested**: no AWS table yet; development stores JSON files |
| Docker images (API, web app, agent) | Yes | API published and web app built with the same steps as the images; **no image built yet** (no Docker on this machine) |
| Mystery engine (`VaesenAPI/Framework/Vaesen.Framework.Mystery`) | Yes: content pack, assignment, generation pipeline, validator, critic, CaseLab, ContentTool, host API | 42 engine tests and 2 API tests pass; **never run against the real Anthropic API** (no key); content is draft, not reviewed |
| AWS infrastructure (CDK, `Infra/`) | Yes | Templates synthesize; **never deployed** |
| Session log, runtime GM in .NET | No | - |

## Commits (oldest first)

1. `05c7455` API: accounts, the Society, Vaesen characters and server-side dice
2. `ec3778b` Web: Next.js app with the rulebook look, sign-in and API plumbing
3. `02f78ce` Society hall, character sheet and the twelve-step character wizard
4. `f56930b` The table: camera seats, scene stage, animated dice, roll log, push-to-talk
5. `80b0db8` README, design sketch, phone layouts
6. `4cccd15` Call API: LiveKit join tokens, host dispatch of the Gamemaster, agent-only table
7. `4d55997` Voice Gamemaster: LiveKit call at the table and a Python GM agent
8. `314e232` GM agent: pin Python 3.12, lock dependencies, document the uv workaround

## Done in detail

### API: `Api/`

- **Projects.** A host project (`Nexus.Table.Api`), a domain library (`Nexus.Table`), tests (`Nexus.Table.Tests`) and `NexusTable.sln`. They reuse `VaesenAPI/Framework/Vaesen.Framework.Core` for the DynamoDB `BaseRepository`, Auth0 JWT, the result envelope and the error middleware.
- **Storage.**
  - DynamoDB repositories write to their own table, `nexus-table-{env}`.
  - A LocalFile store (JSON files in `.data/`) is the default in Development. It has the same rules: version checks, soft delete and unique logins.
- **Accounts.** An account is created on the first call to `/api/me` and seated in the Society. The host role comes from `Nexus:HostSubjects`. `PUT /api/me/profile` stores the Discord name and avatar.
- **The Society.** There is one, from `Nexus:SocietyId`. `GET /api/society` returns its members and their characters; `PATCH` is host only.
- **Characters** (`/api/characters`). Validated against the rulebook rules (`Services/CharacterRules.cs`):
  - attribute and skill points by age: 15/10, 14/12 or 13/14
  - attributes 2–4, with the main attribute up to 5
  - skills up to 2, with the main skill up to 3
  - skill points can buy Resources, within the archetype's range
  - one of the archetype's three talents
  - one item per equipment pick
  - one character per archetype in the Society
- **Conditions.** `PUT /api/characters/{id}/conditions` marks or clears one; a fourth Condition of a type means Broken.
- **The rules file** (`Rules/vaesen-rules.json`, served at `GET /api/rules`):
  - 10 archetypes, 54 talents, 12 skills, 6 Conditions and a 36-entry d66 memento table
  - the mechanics are as in the book
  - descriptions are paraphrased, and the motivation, trauma, secret and relationship suggestions are original
- **Dark secret privacy.** Only the owner and the host can read it, in reads and in hub broadcasts.
- **Dice** (`/api/rolls`). Rolled on the server with a cryptographic RNG.
  - The pool is attribute + skill + difficulty + gear/help + Advantage, minus 1 per Condition of the matching type, with at least one die.
  - Sixes are successes.
  - A failed roll can be pushed once. The sixes stay, the rest are rethrown, and the player takes a Condition of the roll's type (or becomes Broken).
- **The SignalR hub** (`/hubs/table`). Broadcasts Society, character, roll and presence changes, and who is holding push-to-talk.
- **The call** (`/api/call`).
  - LiveKit join tokens for the Society's room. The participant metadata (account, role, character) is set by the API, so the agent can trust it.
  - Host-only dispatch of the `nexus-gm` agent through LiveKit's AgentDispatchService.
- **Agent-only endpoints** (`/api/agent/table` and `/api/agent/rolls/{id}`, using an `X-Agent-Key` header). The full table with dark secrets, and rolls as the server threw them.
- **Dev login** (`/api/dev`, Development only). Seed players Mattias (host), Ingrid, Johan, Astrid and Erik.
- **Docs.** OpenAPI with Scalar at `/docs`.

### Web: `Web/`

- **Stack.** Next.js 16 App Router, React 19, Mantine 8 and SWR, laid out like Redkeep (`app/`, `modules/<feature>`, `common/api`, `common/client`).
- **Look.** Like the rulebook: umber pages, parchment cards, IM Fell and EB Garamond type, ornaments drawn in SVG, nothing copied from the book.
- **Sign-in.** Discord through `@auth0/nextjs-auth0` once the `AUTH0_*` settings are in place. Otherwise a dev seat picker; each browser tab keeps its own seat, so one browser can be several players.
- **Society hall.** Members, their characters and empty chairs. The host can edit the Society.
- **The lobby, call-only seats and approval** (2026-10-26). The Table page is a lobby until a case is on the table, and the host brings one in from there. Seats show only who is on the call, at most five (the API checks LiveKit's participant list before giving a join token). New Discord sign-ins wait for the host on the Admin page; accounts from before read as approved. Tests: 3 API, 3 web. **Not clicked through in the browser** (it needs the new API running).
- **Character wizard.** The 12 rulebook steps on 9 pages:
  - live point budgets
  - suggestions per archetype
  - a d66 memento rolled on the server
  - a draft that survives a reload
  - a final review on the sheet
- **Character sheet.** Laid out on parchment like the book's. Conditions, notes and the Advantage can be edited by the owner and the host.
- **The table, Roll20-style.**
  - Seats down the side with camera video, mic state, a speaking glow and a red glow while holding push-to-talk.
  - A Gamemaster seat with its state, the latency of the last answer, and the host's controls: bring in, pause, resume, repeat, recap and send away.
  - A scene stage, a clue shelf (empty for now), and the log with rolls and the Gamemaster conversation.
  - The dice tray with a live pool preview.
  - The sheet one click away in a drawer.
- **Dice.** 3D bone dice for everyone, with a red Sight star on the six.
- **Push-to-talk.** A configurable key or mouse side button, held or toggled. It works only while the tab has focus.
- **Phone width.** The pages fit without sideways scrolling.

### Gamemaster agent: `GmAgent/`

- **What it is.** A Python LiveKit Agents worker named `nexus-gm` (`agent.py`, `nexus_gm/`), pinned to Python 3.12 with dependencies locked in `uv.lock`.
- **Push-to-talk turns.** The `start_turn` and `end_turn` RPCs, sent from the web app, decide what it hears. The rest of the time its audio input is off, so table talk never reaches Claude.
- **Speech to text.** Deepgram nova-3, with the character names boosted. Each turn is prefixed with who is speaking.
- **Claude.** Through the Anthropic SDK: `claude-sonnet-5-5` since 2026-10-25 (was Haiku), streaming, thinking off and low effort. The rules, the table brief and the session's state are prompt-cached. A refusal is answered with a line in the fiction.
- **Voices.** The reply streams to ElevenLabs (`eleven_flash_v2_5`) in two voices: the narrator, and a shared NPC voice for `<npc name="...">` lines. The narrator speaks at 0.85 speed and tells the tale rather than reading it (2026-11-30: a slower, looser voice, and speaking rules for a told tale; not yet heard at the table).
- **Rolls.** The agent reads each roll back from the API before narrating it.
- **Host controls.** Pause, resume, repeat the last reply, recap, leave.
- **Latency.** It publishes the time from releasing the talk key to its first audio.

## Mystery engine (added 2026-10-22)

Built to the build spec, [SPEC.md](SPEC.md), milestones 3 and 4. The engine is a framework library, `VaesenAPI/Framework/Vaesen.Framework.Mystery`, so the game's backend can use the same code later. Its [README](../VaesenAPI/Framework/Vaesen.Framework.Mystery/README.md) describes how it works and how to run it.

- **Content pack** (`Content/vaesen/`). Written by Claude into the content schemas and checked by the ContentValidator; all of it is draft:
  - the setting and an affordance vocabulary of 113 tags
  - 4 creatures: Näck, nisse, skogsrå, werewolf
  - 14 place templates and 8 text levels (3 in October)
  - 10 conflict archetypes
  - 6 canonical characters
- **Assignment.** Deterministic, with no model: creature cooldown, level and affordance fit, the reason kind and origin, whether there is a hidden hand, and the focus. Hook channel and hook-giver type are kept off the last ones used.
- **Generation.** Typed steps run in order: conflict, escalation, humans, clues, then the critic. Each step uses Opus 5.5 with structured outputs, streaming, prompt caching and server-side fallbacks, and is re-rolled with its issues fed back. The whole case is re-rolled when a step gives up, and every call is logged.
- **Structural validator.** Reachability by walking the fact graph, redundancy, single-channel loss, entry styles, provenance, decoys and fair play, affordance fit, vocabulary, cast coherence, giveaways, opening convergence, resolution, beats and tension.
- **CaseLab and ContentTool.** Command-line tools in `VaesenAPI/Tools/`.
- **Host-only API** (`/api/mysteries`): generate in the background and poll the job (`jobs/current` picks up a running one), list cases, read a case file and its Markdown report. Players get 403. Case files are stored under `LocalData:Directory/cases`; a failed case that got as far as a title is kept too, marked failed. Nothing reaches the voice Gamemaster yet: spec milestone 4 says to wait until you are happy with the generated cases.
- **Case Files page** (`/mysteries`, host only, in the header as "Case Files"):
  - "Write a new mystery" with live progress through the steps; it keeps the creature hidden, since the host may be playing.
  - The shelf of written cases, showing only the title, place and month.
  - Each case file behind a spoiler gate, in tabs: the truth, hook and opening, clues with every channel and its gates, people, beats and endings, and review (the checks' findings, the generation log and a Markdown download).
  - Checked in the browser with the sample case, with a failed run (no key on that machine) and with a faked running job; players see a locked page.
- **The Society's world** (spec 9, added 2026-10-23):
  - **Seeding.** The world is seeded before the first mystery, or from the World page: the 6 canonical characters, plus a core cast of 10 and a background cast of 14 written by the model and checked.
  - **Cases.** Cases draw on it: persistent characters come with their attitude, memories and ties; the dead or departed are kept out; past changes to the world are told to the model.
  - **Closing.** The host closes a mystery from its case page (solved or not, and which ending). The engine then writes it back: memories, knowledge, attitude changes, fates, world changes, and the case's people join the persistent cast.
  - **The World page** (`/world`, host only) shows everyone by tier: attitude, importance, ties, hooks, memories, plus what the Society has changed. Both the world and each case can be downloaded as JSON for review; a case's JSON carries its prompts and every step's instruction and raw answer.
  - **Tests.** Seeding, re-rolling a bad seed, offering the world to cases, blocking the dead, the write-back and the stored prompts are tested with the scripted model. The pages were checked in the browser with a hand-made world: closing the sample case added its 8 people, Anna Lind's attitude and the world change. The close dialog itself wasn't opened (the browser pane was hidden), but the same request was sent through the API.
- **The case at the table** (added 2026-10-23):
  - **Bring to the table** on a case file (also from the spoiler gate, to play a case unread) puts it on the Society. A lab case moves into the Society's own cases first. Closing a case takes it off the table.
  - **Players** see only its title and hook letter: the scene shows the title, and the letter lies first on the clue shelf, readable in full.
  - **The Gamemaster** gets the whole case file (the report without the generation log) from `/api/agent/table`, with rules for running a prepared case, and opens by presenting the hook. The case's names go to Deepgram as keyterms. It reads the case when it joins, so changing cases means sending it away and bringing it in again.
- **The Mystery Lab** (`/mysteries/lab`, host only, linked from the Case Files page, added 2026-10-23):
  - Writes 1, 3, 5 or 10 cases one after another, each from the Society's real history, stored apart (`{society}-lab`) so they never count as played or steer one another. The run can be stopped after the current case.
  - Lists lab cases (or the Society's), with checkboxes, and exports the chosen ones as one Markdown review document (contents, then each full report) or as JSON, with a ready request for Claude to assess them.
- **Tests for the table and lab:** 5 API tests (who may do what, what players and the Gamemaster see, refusing a failed case, both exports, a lab run) and 3 agent tests (the prompt with and without a case, keyterms). Checked in the browser with the sample case: the lab shelf, bringing it to the table, the scene and the letter. A real lab run needs the Anthropic key in the API.
- **Not done:**
  - a real run against the API (seeding included)
  - your review and approval of the content
  - tracking which clues the players have found (the shelf shows only the hook)
  - DynamoDB/S3 storage for case packets and worlds (files only for now)
  - seasons (spec 10), and influence at a distance through institutions

## Sessions (added 2026-10-25)

What it does is in the [README](README.md#sessions-the-play-log-and-resuming).

- **API.** `PlaySession` and `SessionEvent` (LocalFile and DynamoDB stores), `SessionService`, `/api/sessions`, and the agent's `events`, `sessions/{id}/state` and `tests` endpoints. Rolls carry `successesNeeded` and `testId`. 3 tests:
  - two sessions resuming from one another's state, with notes, the log and the export;
  - a test asked for and rolled;
  - no case at the table means no session.
- **Agent.** The session log, the scribe, the resume openings, tabletop rules, the `<test/>` tag, notes typed or dictated, and narrating rolls once the dice land. 7 new tests.
- **Web.** The session bar (start, end, a note to the Gamemaster), test cards with dice and sixes, "Sixes needed" on the roll form, the outcome against the sixes needed, the stored log, and the Sessions tab on the case file. Type-checked; **not clicked through in the browser** (it needs the new API running).
- **The session clock** (2026-10-26). One clock for the table, counted from the session's start by the API; every log line and every line in the Gamemaster's conversation carries it, and notes are placed where they were begun, with what was being said then. Tests: 1 API, 4 agent, 2 web.
- **Never run for real.** No call, scribe or test tag has run against the live services yet.
- **Not built:**
  - logging table talk (the Gamemaster hears only push-to-talk; recording everyone needs consent and a second transcription stream);
  - clues on the shelf from the play state;
  - the routing step and per-NPC contexts of SPEC 11.

## Not done yet

- **Never run with real services.** That means the LiveKit call, the agent in a room, Deepgram, ElevenLabs and Claude. Latency against the ~1 s target is unmeasured, and the first real run will likely need fixes.
- **Not set up** (all your accounts): Auth0 with Discord, the DynamoDB table, LiveKit Cloud, and the Deepgram, ElevenLabs and Anthropic keys.
- **The default voices.** The two ElevenLabs voice ids are premade voices I didn't check; set your own.
- **Not built yet:**
  - persistent NPCs
  - clues on the shelf
  - the session log for replay and evaluation
  - logging of table talk
  - the routing step (NPC speech, question, rules question or action)
  - per-NPC voices
  - Advantage tracking per session

## Working on another computer

Prerequisites: git, the .NET 10 SDK, Node 20.9 or later, and [uv](https://docs.astral.sh/uv/) (it installs Python 3.12 itself).

```bash
git clone https://github.com/youcapmatte/vaesen_game.git && cd vaesen_game && git checkout feature/nexus-table
```

Then follow [README.md](README.md) → *Running it locally* and *The voice Gamemaster → Setting it up*.

These are not in git, so set them up again on each machine:

- `Web/.env.local`: copy `Web/.env.example`.
- `GmAgent/.env.local`: copy `GmAgent/.env.example`, then add the keys.
- The API's LiveKit and Auth0 secrets: `dotnet user-secrets` in `Api/Nexus.Table.Api`.
- `Api/Nexus.Table.Api/.data/`: the local development data (dev characters and rolls). It starts empty on a new machine.

On the first computer the branch is checked out as a separate worktree at `C:\Projects\vaesen_game_nexus`, because Unreal Editor locks files in `C:\Projects\vaesen_game`. On a computer without Unreal open, a normal checkout is fine.
