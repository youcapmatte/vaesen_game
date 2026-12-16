"""What an NPC with a routine is doing, what it did while someone was away, and no AI calls with nobody near
(Docs/NPC-Affordances.md, sections 3 and 4)."""

import asyncio
import time

import aiohttp

from npc_director.config import load_config
from npc_director.instance import Instance
from npc_director.mind import Activity, Mind
from npc_director.npc import Listener, NpcSession
from npc_director.persona import load_persona
from npc_director.server import _activity
from test_mind import caretaker, Clock

YLVA = "character-ylva"
TAKE, SHELVE = "took a returned book from the pile", "put a book back in its place in the bookcase"


def working_mind() -> tuple[Mind, Clock]:
    clock = Clock()
    clock.time = 10_000.0
    mind = Mind(caretaker(), now=clock)
    record = tuple((9_000.0 + 60.0 * i, TAKE if i % 2 == 0 else SHELVE) for i in range(10))
    mind.activity = Activity(now="putting a book in the bookcase", next="looking over the shelves", around=(("Returned books", 0, 12), ("Bookcase", 11, 20)), record=record)
    return mind, clock


def test_the_npc_is_told_what_it_is_doing_what_comes_next_and_how_the_room_stands() -> None:
    mind, _ = working_mind()
    told = mind.situation()
    assert "Your work at the moment: putting a book in the bookcase." in told
    assert "After that: looking over the shelves." in told
    assert "Returned books: 0 of 12; Bookcase: 11 of 20" in told
    # And it reaches the model with the conversation.
    assert "Bookcase: 11 of 20" in mind.messages()[-1]["content"]


def test_an_npc_without_a_routine_is_told_nothing_of_one() -> None:
    mind = Mind(caretaker())
    assert "work at the moment" not in mind.situation() and mind.done_since("Ylva", None) is None


def test_only_what_was_done_since_someone_left_is_told_counted_and_without_numbers_of_its_own() -> None:
    mind, _ = working_mind()
    # Ylva left just before the seventh thing (at 9,360).
    told = mind.done_since("Ylva", 9_330.0)
    assert told.startswith("Since Ylva was last near you, about 11 min ago")
    assert f"{TAKE} (2 times)" in told and f"{SHELVE} (2 times)" in told
    # Someone who has never been near hears of all of it.
    first = mind.done_since("Arvid", None)
    assert first.startswith("Before Arvid came near you, over the last 17 min") and f"{TAKE} (5 times)" in first
    # Nothing done since: nothing to tell.
    assert mind.done_since("Ylva", 9_999.0) is None


def test_a_report_without_a_record_keeps_the_last_and_the_record_is_put_on_the_directors_clock() -> None:
    async def run() -> None:
        config = load_config()
        http = aiohttp.ClientSession()
        it = NpcSession(load_persona(config.npcs_folder, "librarian"), "room", config, http, model=None)
        report = {"now": "taking a book", "next": "shelving it", "record": [{"t": 500.0, "done": TAKE}], "around": [{"name": "Bookcase", "count": 3, "capacity": 20}]}
        it.take_activity(_activity(report), server_now=800.0)
        (at, what), = it.mind.activity.record
        # Five minutes before the report, on the director's clock.
        assert what == TAKE and abs((it.mind.now() - at) - 300.0) < 1.0
        it.take_activity(_activity({"now": "shelving it", "next": "taking a book"}), server_now=801.0)
        assert it.mind.activity.now == "shelving it" and it.mind.activity.record[0][1] == TAKE
        await http.close()

    asyncio.run(run())


def test_someone_coming_back_is_noted_with_what_happened_meanwhile_and_no_call_is_made() -> None:
    async def run() -> None:
        config = load_config()
        http = aiohttp.ClientSession()
        instance = Instance("room", config, http, model=None, triage=None)
        it = NpcSession(load_persona(config.npcs_folder, "librarian"), "room", config, http, model=None)
        instance.npcs["librarian"] = it
        # Ylva was here ten minutes ago; four books were shelved since, two before.
        now = time.monotonic()
        it.mind.seen[YLVA] = now - 600.0
        record = [{"t": 1_000.0 - 900.0 + 60.0 * i, "done": SHELVE} for i in range(2)] + [{"t": 1_000.0 - 400.0 + 60.0 * i, "done": SHELVE} for i in range(4)]
        it.take_activity(_activity({"now": "shelving", "record": record}), server_now=1_000.0)

        instance._last_line_at = time.monotonic()  # People talking: nobody is greeted, so no call either way.
        instance.take_earshot({"librarian": it.update_earshot([Listener(YLVA, distance=300.0)])})
        notes = [line.text for line in it.mind.lines if line.kind == "note"]
        assert len(notes) == 1 and "about 10 min ago" in notes[0] and f"{SHELVE} (4 times)" in notes[0]
        assert not it.replying
        await http.close()

    asyncio.run(run())


class CountingModel:
    def __init__(self) -> None:
        self.calls = 0

    async def stream_reply(self, mind):
        self.calls += 1
        yield "[neutral] Yes?"


def test_nobody_in_earshot_by_the_time_of_the_answer_means_no_call() -> None:
    async def run() -> None:
        config = load_config()
        http = aiohttp.ClientSession()
        model = CountingModel()
        it = NpcSession(load_persona(config.npcs_folder, "librarian"), "room", config, http, model=model)
        it.update_earshot([Listener(YLVA, looking=True, distance=200.0)])
        it.hear(YLVA, "Ylva", "What are you doing?", addressed=True, heard_at=time.monotonic())
        # Ylva walks off during the pause before the answer.
        it.update_earshot([])
        await asyncio.wait_for(it._reply, 3.0)
        assert model.calls == 0 and it.mind.lines[-1].text == "What are you doing?"

        # Nor does a change of activity, or a record, ever start one.
        it.take_activity(_activity({"now": "shelving", "record": [{"t": 1.0, "done": SHELVE}]}), server_now=2.0)
        await asyncio.sleep(0)
        assert model.calls == 0 and not it.replying
        await http.close()

    asyncio.run(run())


# ---- A conversation pauses the work (step 3)


def test_a_paused_npc_knows_it_has_stopped_and_may_go_back_to_its_work() -> None:
    mind, _ = working_mind()
    mind.activity = Activity(now="putting a book in the bookcase", paused=True)
    told = mind.situation()
    assert "You have stopped it to talk and will go back to it" in told and "[leave]" in told
    assert "stopped it to talk" not in working_mind()[0].situation()


def test_a_talk_that_has_gone_quiet_is_over_though_the_player_still_stands_there() -> None:
    async def run() -> None:
        config = load_config()
        http = aiohttp.ClientSession()
        clock = Clock()
        it = NpcSession(load_persona(config.npcs_folder, "librarian"), "room", config, http, model=None)
        it.mind.now = clock
        it.update_earshot([Listener(YLVA, looking=True, distance=200.0)])
        it.mind.hear(YLVA, "Ylva", "What are you reading?", addressed=True)
        clock.time += 3.0
        it.mind.said("Parish records, from the sixties.", "neutral", to=YLVA)
        assert it.attending == YLVA

        # Quiet, a little under the conversation's window after the NPC's answer: still talking.
        clock.time += 20.0
        assert it.attending == YLVA
        # Past it: the talk is over and the work may go on, though Ylva hasn't moved.
        clock.time += 10.0
        assert it.attending is None and it.hears(YLVA)

        # Spoken to again: a new talk.
        it.mind.hear(YLVA, "Ylva", "One more thing.", addressed=True)
        assert it.attending == YLVA
        # The NPC ending it ends it at once.
        it._do("leave", "", YLVA, "Ylva")
        assert it.attending is None
        await http.close()

    asyncio.run(run())
