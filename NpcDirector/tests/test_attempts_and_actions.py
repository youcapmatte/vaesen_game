"""Skill checks, what an NPC does besides speak, and NPCs speaking first (requirements, Parts 6 to 8)."""

import asyncio
import random

import aiohttp

from npc_director import attempts, rules
from npc_director.attempts import UNCLEAR, Assessment, Attempts
from npc_director.claude import parse_assessment
from npc_director.config import load_config
from npc_director.instance import Instance
from npc_director.mind import Holding, Mind, ReplyParser
from npc_director.npc import Listener, NpcSession
from npc_director.persona import Persona, Voice, load_persona
from npc_director.rules import FixedRules, Modifiers, VaesenRules

YLVA, ARVID = "character-ylva", "character-arvid"


def persuade(step: str = "start", ask: str = "open the cellar", quality: str = "reasonable", size: str = "large") -> Assessment:
    return Assessment(addressee="caretaker", kind="persuade", step=step, ask=ask, size=size, quality=quality)


# ---- The fast model's answer


def test_the_six_lines_are_read_and_anything_odd_is_taken_cautiously() -> None:
    read = parse_assessment(
        "addressee: caretaker\nattempt: persuade\nstep: start\nask: open the cellar\nsize: large\nquality: strong", {"caretaker"}
    )
    assert read == Assessment("caretaker", "persuade", "start", "open the cellar", "large", "strong")

    ordinary = parse_assessment("addressee: none\nattempt: none\nstep: none\nask: unclear\nsize: small\nquality: weak", {"caretaker"})
    assert ordinary.addressee == "none" and not ordinary.is_attempt

    # An NPC that wasn't there, a kind that doesn't exist, no step: unsure, and no attempt.
    odd = parse_assessment("addressee: baker\nattempt: seduce\nsize: huge", {"caretaker"})
    assert odd.addressee == "unsure" and not odd.is_attempt and odd.size == "medium" and odd.quality == "reasonable"
    assert not parse_assessment("", {"caretaker"}).is_attempt


# ---- Attempts over several lines


def test_an_ordinary_question_is_no_attempt() -> None:
    assert Attempts().take(YLVA, "How long have you worked here?", Assessment(addressee="caretaker"), 0.0) is None


def test_a_case_made_over_four_lines_is_checked_once() -> None:
    book = Attempts()
    said = [
        ("I need to ask something of you.", persuade(ask=UNCLEAR)),
        ("There's a child missing.", persuade("new", ask=UNCLEAR)),
        ("We think she went down to the cellar. Open it for us.", persuade("new")),
        ("Please, open it.", persuade("repeat")),
    ]
    dues = [book.take(YLVA, text, read, float(index)) for index, (text, read) in enumerate(said)]
    assert [due.check for due in dues] == [False, False, True, False]
    assert dues[3].repeat and book.current.repetitions == 1
    assert book.current.checks == 1 and book.current.ask == "open the cellar"


def test_a_fresh_argument_earns_one_more_check_and_someone_else_joining_is_the_same_attempt() -> None:
    book = Attempts()
    assert book.take(YLVA, "Open the cellar.", persuade(), 0.0).check
    again = book.take(ARVID, "The master himself would have wanted it opened.", persuade("new"), 5.0)
    assert again.check and again.new_argument
    assert book.current.speakers == [YLVA, ARVID] and book.current.checks == 2


def test_an_attempt_left_alone_is_over() -> None:
    book = Attempts()
    book.take(YLVA, "Open the cellar.", persuade(), 0.0)
    later = book.take(YLVA, "Open the cellar, I said.", persuade("repeat"), attempts.ATTEMPT_SECONDS + 1)
    # Long after, it starts afresh, and so it is checked.
    assert later.check and not later.repeat


# ---- The rule set


def degrees(rule_set: VaesenRules, abilities: dict, modifiers: Modifiers, trials: int = 400) -> list[str]:
    return [rule_set.attempt("persuade", [abilities], modifiers).degree for _ in range(trials)]


def test_the_same_words_succeed_more_often_from_an_able_character() -> None:
    rule_set = VaesenRules(random.Random(1))
    able = degrees(rule_set, {"empathy": 5, "manipulation": 4}, Modifiers())
    clumsy = degrees(rule_set, {"empathy": 2, "manipulation": 0}, Modifiers())
    won = lambda results: sum(result in (rules.SUCCESS, rules.STRONG) for result in results)
    assert won(able) > won(clumsy)


def test_a_strong_argument_for_a_small_favour_from_a_friend_nearly_always_works() -> None:
    rule_set = VaesenRules(random.Random(2))
    results = degrees(rule_set, {"empathy": 1, "manipulation": 0}, Modifiers(quality="strong", size="small", attitude=1))
    assert all(result in (rules.SUCCESS, rules.STRONG) for result in results)


def test_what_was_said_weighs_more_than_ability() -> None:
    rule_set = VaesenRules(random.Random(3), chance=0.0)
    weak_but_able = rule_set.attempt("persuade", [{"empathy": 5, "manipulation": 5}], Modifiers(quality="weak"))
    strong_but_clumsy = rule_set.attempt("persuade", [{"empathy": 1, "manipulation": 0}], Modifiers(quality="strong"))
    assert rules.DEGREES.index(strong_but_clumsy.degree) > rules.DEGREES.index(weak_but_able.degree)


def test_repeating_makes_it_harder_and_help_makes_it_easier() -> None:
    rule_set = VaesenRules(random.Random(4), chance=0.0)
    once = rule_set.attempt("persuade", [{}], Modifiers()).score
    assert rule_set.attempt("persuade", [{}], Modifiers(repetitions=2)).score < once
    assert rule_set.attempt("persuade", [{}, {}], Modifiers()).score > once
    assert rule_set.attempt("persuade", [{}], Modifiers(new_argument=True)).score > once


# ---- The reply's markings


def test_what_an_npc_does_is_taken_out_of_what_it_says() -> None:
    parser = ReplyParser()
    pieces = parser.feed("[wary] Here, take it. [give: lamp oil] And leave me be. [refu")
    pieces += parser.feed("se: 300][leave]")
    pieces += parser.flush()
    assert "".join(piece.text for piece in pieces).split() == "Here, take it. And leave me be.".split()
    assert parser.take_directives() == [("give", "lamp oil"), ("refuse", "300"), ("leave", "")]
    assert parser.take_directives() == []


def test_a_tell_is_never_spoken_even_when_it_arrives_in_pieces() -> None:
    parser = ReplyParser()
    text = ""
    for chunk in ("[neutral] There is no such room. [tell: His hand ", "tightens on the broom.] ", "Good day."):
        text += "".join(piece.text for piece in parser.feed(chunk))
    text += "".join(piece.text for piece in parser.flush())
    assert "hand" not in text and "broom" not in text and text.split() == "There is no such room. Good day.".split()
    assert parser.take_directives() == [("tell", "His hand tightens on the broom.")]


# ---- The mind


def mind() -> Mind:
    clock = [0.0]
    it = Mind(Persona("caretaker", "Anders Holm", "persona", Voice("voice")), now=lambda: clock[0])
    it.clock = clock
    return it


def test_someone_the_npc_refuses_is_heard_but_not_answered_until_the_time_is_up() -> None:
    it = mind()
    it.refuse(YLVA, 120)
    assert it.refuses(YLVA) and not it.refuses(ARVID)
    assert it.hear(YLVA, "Ylva", "Old fool, answer me!", addressed=True, ignored=True) is False
    assert "you are not speaking to them" in it.messages()[-1]["content"]
    it.clock[0] = 121.0
    assert not it.refuses(YLVA)


def test_the_npc_knows_what_it_holds_and_what_it_is_waiting_for() -> None:
    it = mind()
    assert "nothing with you" in it.situation()
    it.holds = (Holding("BP_Item_LampOil", "Lamp oil", 2),)
    it.add_request("find the lantern in the stable", YLVA, "Ylva")
    it.clock[0] = 300.0
    assert "Lamp oil x2" in it.situation() and "Ylva agreed 5 min ago to: find the lantern in the stable" in it.situation()

    assert it.settle(YLVA, "done").what == "find the lantern in the stable"
    assert it.attitude_to(YLVA) == 1 and not it.open_requests()


def test_notes_are_for_the_npc_alone_and_never_count_as_said() -> None:
    it = mind()
    it.hear(YLVA, "Ylva", "Open the cellar.", addressed=True)
    it.note("For you alone, not spoken: it works.")
    assert it.messages()[-1]["content"].startswith("Ylva (to you): Open the cellar.\n(For you alone, not spoken: it works.)")
    assert [line.text for line in it.said_lines()] == ["Open the cellar."]
    assert it.last_addressed_by() == YLVA


# ---- An NPC in a room (without the room)


async def session(degree: str = rules.SUCCESS, notices: bool = True, forwardness: float | None = None) -> tuple[NpcSession, aiohttp.ClientSession, FixedRules]:
    config = load_config()
    http = aiohttp.ClientSession()
    persona = load_persona(config.npcs_folder, "caretaker")
    if forwardness is not None:
        from dataclasses import replace

        persona = replace(persona, forwardness=forwardness)
    fixed = FixedRules(degree, notices)
    it = NpcSession(persona, "room", config, http, model=None, rules=fixed, rng=random.Random(5))
    it.update_earshot([Listener(YLVA, distance=200.0), Listener(ARVID, distance=400.0)])
    return it, http, fixed


def test_a_checked_attempt_reaches_the_npc_as_an_outcome_without_numbers() -> None:
    async def run() -> None:
        it, http, fixed = await session(rules.PARTIAL)
        it._take_assessment(YLVA, "Ylva", "A child's life is at stake. Open the cellar.", persuade(quality="strong"))
        told = it.mind.lines[-1]
        assert told.kind == "note" and "Ylva is trying to persuade you" in told.text and "open the cellar" in told.text
        assert "partly works" in told.text and not any(char.isdigit() for char in told.text)
        assert fixed.checks[0][1].quality == "strong" and fixed.checks[0][1].size == "large"

        # An ordinary question: no check, nothing told.
        before = len(it.mind.lines)
        it._take_assessment(YLVA, "Ylva", "How long have you worked here?", Assessment(addressee="caretaker"))
        assert len(it.mind.lines) == before and len(fixed.checks) == 1
        await http.close()

    asyncio.run(run())


def test_a_failed_threat_sours_the_npc_and_repeating_wears_its_patience() -> None:
    async def run() -> None:
        it, http, fixed = await session(rules.FAILED)
        threat = Assessment("caretaker", "intimidate", "start", "open the cellar", "large", "weak")
        it._take_assessment(YLVA, "Ylva", "Open it or you'll regret it.", threat)
        assert it.mind.attitude_to(YLVA) == -1 and "resent the threat" in it.mind.lines[-1].text

        it._take_assessment(YLVA, "Ylva", "I said you'll regret it.", Assessment("caretaker", "intimidate", "repeat", "open the cellar"))
        assert "repeating the same argument" in it.mind.lines[-1].text and len(fixed.checks) == 1
        await http.close()

    asyncio.run(run())


def test_giving_something_is_proposed_to_the_game_server_and_its_refusal_is_covered_for() -> None:
    async def run() -> None:
        it, http, _ = await session()
        it.take_holdings([Holding("BP_Item_LampOil", "Lamp oil", 1), Holding("BP_Item_CellarKey", "Cellar key", 1, quest=True)])

        it._do("give", "lamp oil", YLVA, "Ylva")
        assert [(action["do"], action["item"], action["to"]) for action in it.actions] == [("give", "BP_Item_LampOil", YLVA)]

        # Something it doesn't have, and something it may not part with: never sent, and the NPC is told.
        it._do("give", "a pistol", YLVA, "Ylva")
        it._do("give", "cellar key", YLVA, "Ylva")
        assert len(it.actions) == 1
        assert "you don't have it with you" in it.mind.lines[-2].text and "isn't yours to give away" in it.mind.lines[-1].text

        number = it.actions[0]["n"]
        it.take_results([(number, False, "they are too far away")])
        assert "couldn't: they are too far away" in it.mind.lines[-1].text and "cover for it" in it.mind.lines[-1].text
        # The same answer again changes nothing.
        before = len(it.mind.lines)
        it.take_results([(number, False, "they are too far away")])
        assert len(it.mind.lines) == before
        await http.close()

    asyncio.run(run())


def test_only_those_who_notice_are_told_what_gives_the_npc_away() -> None:
    async def run() -> None:
        sharp, http, _ = await session(notices=True)
        sharp._do("tell", "His hand tightens on the broom.", YLVA, "Ylva")
        assert {notice["to"] for notice in sharp.notices} == {YLVA, ARVID}
        assert all(notice["text"] == "His hand tightens on the broom." for notice in sharp.notices)
        await http.close()

        dull, http, _ = await session(notices=False)
        dull._do("tell", "His hand tightens on the broom.", YLVA, "Ylva")
        assert dull.notices == []
        await http.close()

    asyncio.run(run())


def test_leaving_ends_the_conversation_and_refusing_shuts_one_person_out() -> None:
    async def run() -> None:
        it, http, _ = await session()
        it.mind.hear(YLVA, "Ylva", "Caretaker?", addressed=True)
        it.mind.said("Hm.", "wary", to=YLVA)
        assert it.attending == YLVA and it.mind.in_conversation_with(YLVA)

        it._do("leave", "", YLVA, "Ylva")
        assert it.attending is None and not it.mind.in_conversation_with(YLVA)

        it._do("refuse", "300", YLVA, "Ylva")
        it.hear(YLVA, "Ylva", "Caretaker, I'm talking to you!", addressed=True, heard_at=0.0)
        assert not it.replying and it.mind.lines[-1].ignored
        # Someone else is still answered (the reply is started; here it has no model to finish with).
        it.hear(ARVID, "Arvid", "Caretaker, a word?", addressed=True, heard_at=0.0)
        assert it.replying
        it.interrupt()
        await http.close()

    asyncio.run(run())


def test_an_errand_is_remembered_and_brought_up_when_they_return() -> None:
    async def run() -> None:
        it, http, _ = await session()
        it._do("errand", "find the lantern in the stable", YLVA, "Ylva")
        kind, chance, told = it.opening(YLVA, "Ylva", away=400.0)
        assert kind == "errand" and chance == 1.0 and "find the lantern in the stable" in told
        it._do("settled", "done", YLVA, "Ylva")
        assert it.opening(YLVA, "Ylva", away=400.0)[0] == "passing"
        await http.close()

    asyncio.run(run())


def test_a_stranger_is_greeted_at_most_once_a_scene_and_never_twice_in_two_minutes() -> None:
    async def run() -> None:
        it, http, _ = await session(forwardness=1.0)
        kind, chance, told = it.opening(YLVA, "Ylva", away=None)
        assert kind == "passing" and chance == 1.0 and "[silent]" in told

        it.speak_first(YLVA, "Ylva", kind, told)
        it.interrupt()
        assert it.opening(YLVA, "Ylva", away=60.0) is None
        # An opening it let pass isn't taken later in the same scene either.
        it.let_pass(ARVID)
        assert it.opening(ARVID, "Arvid", away=60.0) is None
        await http.close()

    asyncio.run(run())


def test_coming_within_earshot_is_arriving_but_stepping_out_and_back_is_not() -> None:
    async def run() -> None:
        it, http, _ = await session()
        assert it.update_earshot([Listener(YLVA), Listener(ARVID)]) == []
        it.update_earshot([Listener(YLVA)])
        # Arvid stepped out a moment ago: back in is not an arrival.
        assert it.update_earshot([Listener(YLVA), Listener(ARVID)]) == []
        arrived = it.update_earshot([Listener(YLVA), Listener(ARVID), Listener("character-new")])
        assert arrived == [("character-new", None)]
        await http.close()

    asyncio.run(run())


# ---- Several NPCs


def test_only_one_npc_speaks_first_to_someone_arriving_and_none_while_people_are_talking() -> None:
    async def run() -> None:
        import time

        config = load_config()
        http = aiohttp.ClientSession()
        from dataclasses import replace

        instance = Instance("room", config, http, model=None, triage=None)
        instance._rng = random.Random(6)
        for npc_id, forwardness in (("caretaker", 1.0), ("housekeeper", 1.0)):
            persona = replace(load_persona(config.npcs_folder, npc_id), forwardness=forwardness)
            instance.npcs[npc_id] = NpcSession(persona, "room", config, http, model=None, rules=FixedRules())

        def arrive(identity: str) -> dict:
            return {npc_id: it.update_earshot([Listener(identity, distance=200.0)]) for npc_id, it in instance.npcs.items()}

        # People are talking near the NPCs: nobody is greeted, and the opening is let pass.
        instance._last_line_at = time.monotonic()
        instance.take_earshot(arrive(YLVA))
        assert not any(it.replying for it in instance.npcs.values())

        instance._last_line_at = float("-inf")
        instance.take_earshot(arrive(ARVID))
        speaking = [it for it in instance.npcs.values() if it.replying]
        assert len(speaking) == 1
        for it in instance.npcs.values():
            it.interrupt()
        await http.close()

    asyncio.run(run())
