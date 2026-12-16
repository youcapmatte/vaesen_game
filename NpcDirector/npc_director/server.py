"""What game servers talk to: they report who is near each of their NPCs, and learn what each NPC is doing.

    POST /instances/{room}/report        X-Director-Key: ...
    {
      "now": 812.4,
      "npcs": [ { "id": "caretaker", "hears": [ { "identity": "character-...", "looking": true, "distance": 240 } ] } ],
      "players": [ { "identity": "character-...", "gaze": [ { "t": 812.3, "sees": [ ["caretaker", 4.5] ] } ] } ]
    }
    ->
    { "npcs": [ { "id": "caretaker", "state": "speaking", "mood": "wary", "attending": "character-...",
                  "name": "Anders Holm", "lines": [ { "n": 1764590000123, "text": "Aye, I hear you." } ] } ] }

"lines" is what the NPC has just said, for subtitles: its latest few sentences, each from the moment it begins to
sound, numbered so the game server shows each once ("n" only rises). An empty text means the NPC was cut off.

What an NPC does, besides speak (Docs/NPC-Dialogue-Requirements.md, Parts 6 and 7). All of it is optional:

- A report may say what an NPC has with it: "holds": [ { "id": "BP_Item_LampOil", "name": "Lamp oil", "count": 2,
  "quest": false } ]. The NPC can only offer what is listed.
- The answer may carry "actions": [ { "n": 1764590000200, "do": "give", "item": "BP_Item_LampOil",
  "to": "character-..." } ], numbered like the lines. The game server checks each against the world and carries it
  out or not, and says which in a later report: "results": [ { "n": 1764590000200, "done": false,
  "why": "too far away" } ]. A refusal is never shown to players; the NPC covers for it when it next speaks.
- The answer may carry "notices": [ { "n": ..., "to": "character-...", "text": "His hand tightens on the broom." } ]:
  what one player noticed about the NPC and the others did not. For that player alone.
- A report may say what an NPC with a routine is doing (Docs/NPC-Affordances.md): "activity": { "now": "putting a
  book in the bookcase", "walking": false, "paused": false, "next": "taking a returned book from the pile", "around":
  [ { "name": "Returned books", "count": 3, "capacity": 12 } ], "record": [ { "t": 790.2, "done": "took a returned book
  from the pile" } ] }. "paused": put down for a conversation. "record" (on the clock of "now") is what it did lately,
  oldest first; it may be left out, and is sent while someone hears the NPC. None of it starts an AI call: it is read
  when the NPC speaks anyway.
- A listener may carry "abilities": { "empathy": 4, "manipulation": 2 }, the character's abilities as the rule set
  names them (rules.py). Left out, the character is an average person.

GET /stats (same key) says how lines have been decided in each instance, and how long the fast model took.

{room} is the instance's voice room (its GameLift game session name), the same one the API gives players. An NPC joins
the room the first time it's reported with someone near, and leaves when the reports stop: a game server that goes
away takes its NPCs with it. The reports are also how the director knows whom it may listen to.

"players" is where each player near an NPC has been looking over the last few seconds: at each moment "t" (the game
server's clock, as is "now"), the NPCs near their view centre with the angle off it in degrees, nearest first. From
that the director works out whom a line was said to (addressing.py). "now" and "players" may be left out; then
"looking" is all there is to go on.
"""

from __future__ import annotations

import asyncio
import dataclasses
import hmac
import logging
import time

import aiohttp
from aiohttp import web

from npc_director.claude import NpcModel, Triage
from npc_director.config import Config
from npc_director.instance import Instance
from npc_director.knowledge import for_room
from npc_director.mind import Activity, Holding
from npc_director.npc import Listener
from npc_director.persona import load_persona

logger = logging.getLogger("npc-director.server")

# An NPC whose game server hasn't reported for this long leaves the room.
REPORT_TIMEOUT_S = 15.0


class Director:
    def __init__(self, config: Config) -> None:
        self._config = config
        self._http: aiohttp.ClientSession | None = None
        self._model = NpcModel()
        self._triage = Triage()
        self._instances: dict[str, Instance] = {}
        self._starting: dict[tuple[str, str], asyncio.Task] = {}
        self._unknown: set[str] = set()
        # Who each NPC was last reported to hear, to log it when it changes.
        self._heard: dict[tuple[str, str], frozenset[str]] = {}
        self._reaper: asyncio.Task | None = None

    def app(self) -> web.Application:
        app = web.Application()
        app.router.add_get("/health", self._health)
        app.router.add_get("/stats", self._stats)
        app.router.add_post("/instances/{room}/report", self._report)
        app.on_startup.append(self._on_startup)
        app.on_cleanup.append(self._on_cleanup)
        return app

    async def _on_startup(self, app: web.Application) -> None:
        self._http = aiohttp.ClientSession()
        self._reaper = asyncio.create_task(self._reap())

    async def _on_cleanup(self, app: web.Application) -> None:
        if self._reaper:
            self._reaper.cancel()
        for task in self._starting.values():
            task.cancel()
        await asyncio.gather(*(instance.close() for instance in self._instances.values()), return_exceptions=True)
        if self._http:
            await self._http.close()

    async def _health(self, request: web.Request) -> web.Response:
        npcs = [f"{room}/{npc}" for room, instance in self._instances.items() for npc in instance.npcs]
        return web.json_response({"status": "ok", "npcs": npcs})

    async def _stats(self, request: web.Request) -> web.Response:
        if not hmac.compare_digest(request.headers.get("X-Director-Key", ""), self._config.director_key):
            return web.json_response({"error": "forbidden"}, status=403)
        rooms = {}
        for room, instance in self._instances.items():
            stats = instance.stats
            rooms[room] = {
                "lines": int(stats["lines"]),
                "byRule": dict(sorted(instance.by_rule.items())),
                # The requirement: under 15% of lines where several NPCs stand together (Part 1, section 6).
                "decidedByModel": int(stats["model_decided"]),
                "decidedByModelShare": round(stats["model_decided"] / stats["lines"], 3) if stats["lines"] else None,
                "fastModelCalls": int(stats["assessed"]),
                "fastModelFailed": int(stats["assess_failed"]),
                "fastModelMsAverage": round(stats["assess_ms"] / stats["assessed"]) if stats["assessed"] else None,
            }
        return web.json_response({"instances": rooms})

    async def _report(self, request: web.Request) -> web.Response:
        if not hmac.compare_digest(request.headers.get("X-Director-Key", ""), self._config.director_key):
            return web.json_response({"error": "forbidden"}, status=403)
        room = request.match_info["room"]
        try:
            body = await request.json()
            reported = [(str(npc["id"]), [_listener(heard) for heard in npc.get("hears", [])]) for npc in body.get("npcs", [])]
            # What each NPC has with it (None: the game server doesn't say), and what became of what it did.
            holds = {str(npc["id"]): [_holding(thing) for thing in npc["holds"]] for npc in body.get("npcs", []) if "holds" in npc}
            results = {
                str(npc["id"]): [(int(result["n"]), bool(result.get("done", False)), str(result.get("why", ""))) for result in npc.get("results", [])]
                for npc in body.get("npcs", [])
            }
            activities = {str(npc["id"]): _activity(npc["activity"]) for npc in body.get("npcs", []) if npc.get("activity") is not None}
            server_now = float(body["now"]) if "now" in body else None
            gaze = {str(player["identity"]): [_gaze_sample(sample) for sample in player.get("gaze", [])] for player in body.get("players", [])}
        except (ValueError, KeyError, TypeError, AttributeError):
            return web.json_response({"error": "invalid"}, status=400)

        for npc_id, listeners in reported:
            heard = frozenset(listener.identity for listener in listeners)
            if self._heard.get((room, npc_id), frozenset()) != heard:
                self._heard[(room, npc_id)] = heard
                logger.info("'%s' in '%s' is in earshot of: %s", npc_id, room, ", ".join(sorted(heard)) or "nobody")

        instance = self._instances.get(room)
        answer = []
        arrivals: dict[str, list[tuple[str, float | None]]] = {}
        for npc_id, listeners in reported:
            session = instance.npcs.get(npc_id) if instance else None
            if session:
                # Before earshot: whoever has just arrived is told about against the latest record.
                if npc_id in activities:
                    session.take_activity(activities[npc_id], server_now)
                arrivals[npc_id] = session.update_earshot(listeners)
                if npc_id in holds:
                    session.take_holdings(holds[npc_id])
                session.take_results(results.get(npc_id, []))
                answer.append(
                    {
                        "id": npc_id,
                        "state": session.state,
                        "mood": session.mood,
                        "attending": session.attending,
                        "name": session.persona.name,
                        "lines": [{"n": number, "text": text} for number, text in session.subtitles],
                        "actions": session.actions,
                        "notices": session.notices,
                    }
                )
                continue

            # Not in the room yet. It joins once someone is near; until then there's nothing to hear.
            key = (room, npc_id)
            if listeners and key not in self._starting:
                self._starting[key] = asyncio.create_task(self._start(key, listeners, holds.get(npc_id), activities.get(npc_id), server_now))
            answer.append({"id": npc_id, "state": "idle", "mood": "neutral", "attending": None})

        if instance:
            instance.take_earshot(arrivals)
            if server_now is not None:
                instance.take_gaze(server_now, gaze)
        return web.json_response({"npcs": answer})

    async def _start(
        self,
        key: tuple[str, str],
        listeners: list[Listener],
        holds: list[Holding] | None = None,
        activity: Activity | None = None,
        server_now: float | None = None,
    ) -> None:
        room, npc_id = key
        try:
            persona = load_persona(self._config.npcs_folder, npc_id)
            if persona is None:
                if npc_id not in self._unknown:
                    self._unknown.add(npc_id)
                    logger.warning("No NPC file for '%s' in %s; it stays mute.", npc_id, self._config.npcs_folder)
                return
            if persona.case is not None:
                # The run of a case is the guild's whose instance this is.
                persona = dataclasses.replace(persona, case=for_room(persona.case, room))
            assert self._http is not None
            instance = self._instances.get(room)
            if instance is None:
                instance = self._instances[room] = Instance(room, self._config, self._http, self._model, self._triage)
            session = await instance.add(persona)
            if holds is not None:
                session.take_holdings(holds)
            if activity is not None:
                # The clock has moved on while it joined: near enough for minutes.
                session.take_activity(activity, server_now)
            # Whoever was near when it joined has just arrived, as far as the NPC is concerned.
            instance.take_earshot({npc_id: session.update_earshot(listeners)})
        except Exception:
            logger.exception("Could not bring NPC '%s' into room '%s'", npc_id, room)
        finally:
            self._starting.pop(key, None)

    async def _reap(self) -> None:
        while True:
            await asyncio.sleep(5.0)
            now = time.monotonic()
            for room, instance in list(self._instances.items()):
                for npc_id, session in list(instance.npcs.items()):
                    if now - session.last_report > REPORT_TIMEOUT_S:
                        await instance.remove(npc_id)
                if not instance.npcs and not any(starting_room == room for starting_room, _ in self._starting):
                    del self._instances[room]
                    await instance.close()


def _listener(heard: dict) -> Listener:
    return Listener(
        identity=str(heard["identity"]),
        looking=bool(heard.get("looking", False)),
        distance=float(heard.get("distance", 0.0)),
        abilities={str(name).lower(): int(value) for name, value in (heard.get("abilities") or {}).items()},
    )


def _holding(thing: dict) -> Holding:
    return Holding(id=str(thing["id"]), name=str(thing.get("name") or thing["id"]), count=int(thing.get("count", 1)), quest=bool(thing.get("quest", False)))


def _activity(activity: dict) -> Activity:
    """The record is None when it is left out: the NPC keeps the one it had."""
    record = activity.get("record")
    return Activity(
        now=str(activity.get("now") or ""),
        walking=bool(activity.get("walking", False)),
        paused=bool(activity.get("paused", False)),
        next=str(activity.get("next") or ""),
        around=tuple((str(pile["name"]), int(pile.get("count", 0)), int(pile.get("capacity", 0))) for pile in activity.get("around") or ()),
        record=None if record is None else tuple((float(entry["t"]), str(entry["done"])) for entry in record),
    )


def _gaze_sample(sample: dict) -> tuple[float, tuple[tuple[str, float], ...]]:
    return float(sample["t"]), tuple((str(npc), float(angle)) for npc, angle in sample.get("sees", []))
