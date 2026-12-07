"""An NPC of a case speaks from the mystery engine's context pack, and from nothing else."""

from __future__ import annotations

import asyncio
from pathlib import Path

from aiohttp import web
from aiohttp.test_utils import TestServer

from npc_director.knowledge import CaseRef, Knowledge, Pack, PlayState, trust_from_attitude
from npc_director.mind import Mind
from npc_director.persona import load_persona

NPCS = Path(__file__).resolve().parent.parent / "npcs"
PACK = Pack(prefix="# Who you are\nYou are Per Holm.", dynamic="# What you know of the trouble here\n- The mill wheel stops at night.", keywords=("Forsby Mill",))


def test_an_npc_of_a_case_names_its_cast_member():
    miller = load_persona(NPCS, "miller")
    assert miller.case == CaseRef("society-test", "mystery-00000000-0000-4000-8000-000000000001", "npc-case-miller")
    assert miller.persona == "" and not miller.knows and not miller.secrets
    assert load_persona(NPCS, "caretaker").case is None


def test_the_pack_replaces_the_character_file_in_the_prompt():
    caretaker = load_persona(NPCS, "caretaker")
    mind = Mind(caretaker)
    mind.pack = PACK

    stable, dynamic = mind.system_blocks()

    # What the file says he knows and hides is not written: only the engine says what an NPC of a case knows.
    assert caretaker.knows[0] not in mind.system_prompt()
    assert caretaker.secrets[0] not in mind.system_prompt()
    assert "What you keep to yourself" not in mind.system_prompt()
    assert stable["text"].endswith(PACK.prefix)
    assert "[silent]" in stable["text"] and "[give: thing]" in stable["text"]
    # Only the part that never changes is cached; what follows the state of play comes after it.
    assert stable["cache_control"] == {"type": "ephemeral"}
    assert dynamic == {"type": "text", "text": PACK.dynamic}


def test_without_a_pack_the_prompt_is_one_cached_block_as_before():
    blocks = Mind(load_persona(NPCS, "caretaker")).system_blocks()
    assert len(blocks) == 1 and "What you keep to yourself" in blocks[0]["text"]


def test_dislike_is_no_trust_and_trust_stops_at_three():
    assert [trust_from_attitude(a) for a in (-2, -1, 0, 1, 2, 5)] == [0, 0, 0, 1, 2, 3]


def test_the_pack_is_asked_for_by_state_of_play_and_kept():
    asked: list[dict] = []

    async def context(request: web.Request) -> web.Response:
        body = await request.json()
        asked.append(body | {"character": request.match_info["id"], "auth": request.headers.get("Authorization")})
        if body["mysteryId"] == "gone":
            return web.json_response({"success": False, "errorMessage": "There is no such case."}, status=404)
        return web.json_response(
            {
                "success": True,
                "result": {
                    "prefix": "P",
                    "dynamic": f"trust {body['trust']}",
                    "facts": [{"factId": "f5", "band": "open", "channelId": "c5", "text": "The dam."}],
                    "sttKeywords": ["Forsby Mill"],
                },
            }
        )

    async def run() -> None:
        import aiohttp

        app = web.Application()
        app.router.add_post("/api/npc/{id}/context", context)
        async with TestServer(app) as server, aiohttp.ClientSession() as http:
            knowledge = Knowledge(http, str(server.make_url("")), token="t0ken")
            ref = CaseRef("society-test", "m1", "npc-case-miller")

            stranger = await knowledge.pack(ref, PlayState())
            again = await knowledge.pack(ref, PlayState())
            trusted = await knowledge.pack(ref, PlayState(trust=1, rolls=frozenset({"manipulation"})))
            missing = await knowledge.pack(CaseRef("society-test", "gone", "npc-case-miller"), PlayState())

            assert stranger is again and stranger.dynamic == "trust 0"
            assert stranger.facts == (("f5", "open", "The dam."),) and stranger.keywords == ("Forsby Mill",)
            assert trusted.dynamic == "trust 1"
            assert missing is None

    asyncio.run(run())

    # One call per state of play; the second ask for the same state was answered from what was kept.
    assert [(a["mysteryId"], a["trust"], a["rolls"]) for a in asked] == [("m1", 0, []), ("m1", 1, ["manipulation"]), ("gone", 0, [])]
    assert asked[0]["character"] == "npc-case-miller" and asked[0]["societyId"] == "society-test"
    assert asked[0]["auth"] == "Bearer t0ken"


def test_a_pack_is_asked_for_again_after_a_while_and_an_old_one_serves_if_the_api_then_fails():
    """The time of day in the world moves what an NPC may tell, so a pack is not kept for ever."""
    calls: list[int] = []
    failing = {"now": False}

    async def context(request: web.Request) -> web.Response:
        calls.append(1)
        if failing["now"]:
            return web.json_response({"success": False, "errorMessage": "down"}, status=500)
        return web.json_response({"success": True, "result": {"prefix": "P", "dynamic": f"call {len(calls)}", "facts": [], "sttKeywords": []}})

    async def run() -> None:
        import aiohttp

        from npc_director.knowledge import MAX_AGE_S

        clock = {"t": 100.0}
        app = web.Application()
        app.router.add_post("/api/npc/{id}/context", context)
        async with TestServer(app) as server, aiohttp.ClientSession() as http:
            knowledge = Knowledge(http, str(server.make_url("")), now=lambda: clock["t"])
            ref = CaseRef("society-test", "m1", "npc-case-miller")

            first = await knowledge.pack(ref, PlayState())
            clock["t"] += MAX_AGE_S - 1
            assert await knowledge.pack(ref, PlayState()) is first
            clock["t"] += 2
            second = await knowledge.pack(ref, PlayState())
            assert second.dynamic == "call 2"

            # The API goes down: the pack it last gave still serves.
            failing["now"] = True
            clock["t"] += MAX_AGE_S + 1
            assert await knowledge.pack(ref, PlayState()) is second

    asyncio.run(run())
    assert len(calls) == 3


def test_the_reveal_check_reads_only_ids_it_was_asked_about():
    from npc_director.claude import parse_stated

    ids = {"f1", "f5", "f31"}
    assert parse_stated("stated: f5, f31", ids) == ["f5", "f31"]
    assert parse_stated("Stated: f5.", ids) == ["f5"]
    assert parse_stated("stated: none", ids) == []
    # An id that was never in the pack cannot be stated, and an answer that cannot be read states nothing.
    assert parse_stated("stated: f5, f99, f5", ids) == ["f5"]
    assert parse_stated("I think the character confirmed f5.", ids) == []


def test_reveals_are_reported_with_the_state_they_were_spoken_in_and_packs_are_then_asked_for_anew():
    asked: list[tuple[str, dict]] = []

    async def context(request: web.Request) -> web.Response:
        asked.append(("context", await request.json()))
        return web.json_response({"success": True, "result": {"prefix": "P", "dynamic": f"pack {len(asked)}", "facts": [], "sttKeywords": []}})

    async def reveals(request: web.Request) -> web.Response:
        body = await request.json()
        asked.append(("reveals", body))
        if body["mysteryId"] == "down":
            return web.json_response({"success": False, "errorMessage": "down"}, status=500)
        return web.json_response({"success": True, "result": {"recorded": [f for f in body["factIds"] if f == "f5"], "known": [], "rejected": [f for f in body["factIds"] if f != "f5"]}})

    async def run() -> None:
        import aiohttp

        app = web.Application()
        app.router.add_post("/api/npc/{id}/context", context)
        app.router.add_post("/api/npc/{id}/reveals", reveals)
        async with TestServer(app) as server, aiohttp.ClientSession() as http:
            knowledge = Knowledge(http, str(server.make_url("")))
            ref = CaseRef("society-test", "m1", "npc-case-miller")
            state = PlayState(trust=1, rolls=frozenset({"empathy"}))

            before = await knowledge.pack(ref, state)
            recorded = await knowledge.report_reveals(ref, state, ["f5", "f14"])
            after = await knowledge.pack(ref, state)

            assert recorded == ["f5"]
            # What the players know has changed, so the pack is compiled anew.
            assert before is not after and after.dynamic == "pack 3"
            # A failure records nothing and breaks nothing.
            assert await knowledge.report_reveals(CaseRef("society-test", "down", "npc-case-miller"), state, ["f5"]) == []

    asyncio.run(run())
    assert asked[1] == ("reveals", {"societyId": "society-test", "mysteryId": "m1", "trust": 1, "rolls": ["empathy"], "factIds": ["f5", "f14"]})


def test_how_an_npc_stands_with_people_is_read_from_the_engine_and_saved_to_it():
    asked: list[tuple[str, dict]] = []

    async def standing(request: web.Request) -> web.Response:
        asked.append(("get", dict(request.query)))
        if request.query["mysteryId"] == "down":
            return web.json_response({"success": False, "errorMessage": "down"}, status=500)
        return web.json_response({"success": True, "result": {"people": {"character-ylva": {"attitude": 1, "rolls": ["manipulation"]}}, "memories": []}})

    async def save(request: web.Request) -> web.Response:
        body = await request.json()
        asked.append(("post", body))
        # The engine lets trust rise one step a day: it keeps less than it was sent.
        return web.json_response({"success": True, "result": {"attitude": min(body["attitude"], 1), "rolls": body["rolls"]}})

    async def context(request: web.Request) -> web.Response:
        asked.append(("context", await request.json()))
        return web.json_response({"success": True, "result": {"prefix": "P", "dynamic": f"pack {len(asked)}", "facts": [], "sttKeywords": []}})

    async def memories(request: web.Request) -> web.Response:
        asked.append(("memories", await request.json()))
        return web.json_response({"success": True, "result": 1})

    async def run() -> None:
        import aiohttp

        app = web.Application()
        app.router.add_get("/api/npc/{id}/standing", standing)
        app.router.add_post("/api/npc/{id}/standing", save)
        app.router.add_post("/api/npc/{id}/context", context)
        app.router.add_post("/api/npc/{id}/memories", memories)
        async with TestServer(app) as server, aiohttp.ClientSession() as http:
            knowledge = Knowledge(http, str(server.make_url("")))
            ref = CaseRef("society-test", "m1", "npc-case-miller")

            assert await knowledge.standing(ref) == {"character-ylva": (1, frozenset({"manipulation"}))}
            # The API cannot say: the NPC goes on from what it has.
            assert await knowledge.standing(CaseRef("society-test", "down", "npc-case-miller")) is None

            before = await knowledge.pack(ref, PlayState(trust=1))
            assert await knowledge.save_standing(ref, "character-ylva", 2, frozenset({"manipulation", "empathy"})) == 1
            # What it may tell follows trust, so the pack is compiled anew.
            assert await knowledge.pack(ref, PlayState(trust=1)) is not before

            assert await knowledge.remember(ref, [("character-ylva", "Ylva Falk asked you about the wheel."), (None, "They left in a hurry.")])

    asyncio.run(run())
    assert asked[0] == ("get", {"societyId": "society-test", "mysteryId": "m1"})
    saved = next(body for kind, body in asked if kind == "post")
    assert saved == {"societyId": "society-test", "mysteryId": "m1", "investigatorId": "character-ylva", "attitude": 2, "rolls": ["empathy", "manipulation"]}
    kept = next(body for kind, body in asked if kind == "memories")
    assert kept["memories"] == [{"about": "character-ylva", "text": "Ylva Falk asked you about the wheel."}, {"about": None, "text": "They left in a hurry."}]


def test_a_memory_is_written_only_of_a_talk_the_npc_took_part_in():
    from npc_director.claude import parse_memories
    from npc_director.mind import Mind
    from npc_director.persona import Persona, Voice

    clock = {"t": 100.0}
    mind = Mind(Persona(id="miller", name="Per Holm", persona="", voice=Voice(voice_id="none")), now=lambda: clock["t"])

    # Overheard only: nothing to remember.
    mind.hear("character-ylva", "Ylva Falk", "Cold today.", addressed=False)
    assert mind.talk_since(0.0) == ([], {})

    clock["t"] = 110.0
    mind.hear("character-ylva", "Ylva Falk", "Why has the wheel stopped?", addressed=True)
    mind.note("Ylva Falk tried to persuade you and it worked.")
    mind.said("The race is choked. That is all.", "wary", to="character-ylva")
    talk, names = mind.talk_since(105.0)

    assert talk == ["Ylva Falk (to you): Why has the wheel stopped?", "(Ylva Falk tried to persuade you and it worked.)", "You: The race is choked. That is all."]
    assert names == {"ylva falk": "character-ylva"}
    # What was said before the last memory is not written down twice.
    assert mind.talk_since(120.0) == ([], {})

    answer = "memory: Ylva Falk | Ylva Falk asked you why the wheel had stopped, and you told her the race was choked.\nmemory: none | It was a short talk.\nsomething else\nmemory: Nobody Known | She was polite.\nmemory: | \nmemory: Ylva Falk | Four.\n"
    assert parse_memories(answer, names) == [
        ("character-ylva", "Ylva Falk asked you why the wheel had stopped, and you told her the race was choked."),
        (None, "It was a short talk."),
        (None, "She was polite."),
    ]


def test_an_npc_in_a_guilds_instance_plays_that_guilds_run():
    from npc_director.knowledge import CaseRef, for_room, guild_of_room

    ref = CaseRef("caselab", "mystery-1", "npc-miller")
    guild = "guild-1a2b3c4d-0000-4000-8000-000000000001"
    assert guild_of_room(f"gruvbo-{guild}") == guild
    assert guild_of_room(f"gyllencreutz-{guild}") == guild
    assert guild_of_room("gruvbo") is None
    assert guild_of_room("town-guild-") is None
    assert for_room(ref, f"gruvbo-{guild}") == CaseRef(guild, "mystery-1", "npc-miller")
    # A room that is nobody's keeps the Society the NPC's file names.
    assert for_room(ref, "gruvbo") == ref
