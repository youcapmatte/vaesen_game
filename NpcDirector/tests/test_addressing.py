"""Whom a line is for (Docs/NPC-Dialogue-Requirements.md, Part 1), with an undertaker and a baker side by side."""

import asyncio

from npc_director.attempts import Assessment
from npc_director import addressing
from npc_director.addressing import Candidate, GazeSample, decide, gaze_from_flags, name_use, summarize
from npc_director.instance import Instance
from npc_director.mind import Mind
from npc_director.npc import Listener
from npc_director.persona import Persona, Voice

UNDERTAKER = Candidate("undertaker", frozenset({"undertaker", "nils", "berg"}), frozenset({"funeral", "coffin", "grave", "burial"}))
BAKER = Candidate("baker", frozenset({"baker", "maja", "strand"}), frozenset({"bread", "loaf", "oven", "flour"}))
BOTH = [UNDERTAKER, BAKER]


def looking(*spans: tuple[float, float, list[tuple[str, float]]]) -> list[GazeSample]:
    """Gaze samples ten times a second: (from, to, [(npc, angle), ...]) for each stretch."""
    samples = []
    for start, end, sees in spans:
        at = start
        while at < end - 1e-9:
            samples.append(GazeSample(round(at, 3), tuple(sees)))
            at += 0.1
    return samples


def gaze(*spans, start=1.0, end=3.0):
    return summarize(looking(*spans), start, end)


# ---- The acceptance tests of Part 1


def test_1_looking_at_the_undertaker_and_asking_about_a_funeral():
    decision = decide("When is the funeral to be held?", BOTH, gaze((0.0, 3.0, [("undertaker", 4.0), ("baker", 22.0)])))
    assert (decision.addressee, decision.rule) == ("undertaker", "gaze")


def test_2_turning_to_the_baker_and_asking_about_bread():
    # On the undertaker until just after the line begins, then on the baker to its end.
    turned = gaze((0.0, 1.6, [("undertaker", 5.0)]), (1.6, 3.0, [("baker", 3.0)]))
    decision = decide("And what does a loaf of bread cost?", BOTH, turned)
    assert (decision.addressee, decision.rule) == ("baker", "gaze-switched")
    assert not decision.ambiguous


def test_3_facing_the_undertaker_but_asking_about_bread_is_ambiguous():
    decision = decide("And what does your bread cost?", BOTH, gaze((0.0, 3.0, [("undertaker", 4.0)])))
    assert decision.ambiguous and decision.rule == "ambiguous:content"
    assert decision.between[0] == "baker" and decision.addressee is None


def test_4_said_to_another_player_is_overheard():
    decision = decide("Let's come back tonight.", BOTH, gaze((0.0, 3.0, [])))
    assert (decision.addressee, decision.rule, decision.ambiguous) == (None, "no-cue", False)


def test_5_two_npcs_within_the_gaze_angle_is_ambiguous():
    decision = decide("Good day to you.", BOTH, gaze((0.0, 3.0, [("undertaker", 5.0), ("baker", 8.0)])))
    assert decision.ambiguous and decision.rule == "ambiguous:gaze" and set(decision.between) == {"undertaker", "baker"}


def test_6_a_single_npc_is_never_ambiguous():
    for text, where in [
        ("What does bread cost?", gaze((0.0, 3.0, [("undertaker", 25.0)]))),
        ("Nils told me so.", gaze((0.0, 3.0, []))),
        ("Let's come back tonight.", gaze((0.0, 3.0, []))),
    ]:
        assert not decide(text, [UNDERTAKER], where).ambiguous
    assert decide("Nils told me so.", [UNDERTAKER], gaze((0.0, 3.0, []))).addressee == "undertaker"
    assert decide("Let's come back tonight.", [UNDERTAKER], gaze((0.0, 3.0, []))).addressee is None


def test_7_a_name_only_mentioned_is_not_an_address():
    at_the_baker = gaze((0.0, 3.0, [("baker", 4.0)]))
    decision = decide("Nils told me you bake for the manor", BOTH, at_the_baker)
    assert (decision.addressee, decision.rule) == ("baker", "gaze")


# ---- The rules, one at a time


def test_a_name_used_to_address_someone_decides_without_gaze():
    nowhere = gaze((0.0, 3.0, []))
    assert decide("Baker, is the oven hot?", BOTH, nowhere).addressee == "baker"
    assert decide("Is the grave dug yet, Nils?", BOTH, nowhere).addressee == "undertaker"
    assert decide("Excuse me, Mister Berg, a word.", BOTH, nowhere).rule == "name"


def test_a_name_used_to_address_beats_where_they_look():
    decision = decide("Baker, is the oven hot?", BOTH, gaze((0.0, 3.0, [("undertaker", 4.0)])))
    assert (decision.addressee, decision.rule) == ("baker", "name")


def test_how_a_name_is_used():
    names = frozenset({"anders", "holm", "caretaker"})
    assert name_use("Holm, where is the library?", names) == "address"
    assert name_use("Good evening, caretaker.", names) == "address"
    assert name_use("Holm?", names) == "address"
    assert name_use("Hey caretaker where is the library", names) == "address"
    assert name_use("Anders told me you bake for the manor", names) == "mention"
    assert name_use("We should ask the caretaker about it later", names) == "mention"
    assert name_use("Where is the library?", names) is None


def test_a_name_mentioned_while_looking_at_nobody_is_ambiguous():
    decision = decide("We should ask the baker about it later", BOTH, gaze((0.0, 3.0, [])))
    assert decision.ambiguous and decision.between == ("baker",)


def test_a_glance_is_not_a_clear_gaze():
    # On the baker for a fifth of the line only.
    decision = decide("It is cold today.", BOTH, gaze((0.0, 0.6, [("baker", 4.0)]), (0.6, 3.0, [])))
    assert decision.addressee is None and decision.rule == "no-cue"


def test_follow_on_goes_to_the_npc_that_just_answered_when_alone_with_it():
    partner = Candidate("baker", BAKER.names, BAKER.keywords, alone=True, partner=True)
    decision = decide("And how much for two?", [UNDERTAKER, partner], gaze((0.0, 3.0, [])))
    assert (decision.addressee, decision.rule) == ("baker", "follow-on")


def test_follow_on_with_other_players_near_is_ambiguous():
    partner = Candidate("baker", BAKER.names, BAKER.keywords, alone=False, partner=True)
    decision = decide("And how much for two?", [UNDERTAKER, partner], gaze((0.0, 3.0, [])))
    assert decision.ambiguous and decision.between == ("baker",)


def test_follow_on_whose_topic_fits_another_npc_is_ambiguous():
    partner = Candidate("baker", BAKER.names, BAKER.keywords, alone=True, partner=True)
    decision = decide("And who will dig the grave?", [UNDERTAKER, partner], gaze((0.0, 3.0, [])))
    assert decision.ambiguous and decision.between[0] == "undertaker"


def test_gaze_counts_from_a_moment_before_the_line():
    # They look at the undertaker, then look away as they finish speaking.
    summary = gaze((0.0, 2.5, [("undertaker", 3.0)]), (2.5, 3.0, []), start=1.0, end=3.0)
    assert summary.clear_target() == "undertaker"


def test_a_server_without_gaze_history_still_says_who_is_looked_at():
    assert decide("Good day.", BOTH, gaze_from_flags(["baker"])).addressee == "baker"
    assert decide("Good day.", BOTH, gaze_from_flags(["baker", "undertaker"])).ambiguous
    assert decide("Good day.", BOTH, gaze_from_flags([])).addressee is None


# ---- The instance: one decision for all the NPCs that heard a line


class FakeNpc:
    """An NPC as the instance sees it, without the voice room."""

    def __init__(self, npc_id: str, name: str, keywords: tuple[str, ...], hears: list[str]) -> None:
        self.persona = Persona(npc_id, name, "persona", Voice("voice"), keywords=keywords, role=f"The {npc_id}.", also_called=(npc_id,))
        self.mind = Mind(self.persona)
        self.listeners = {identity: Listener(identity) for identity in hears}
        self.heard: list[tuple[str, bool]] = []
        self.replying = False
        self.interrupted = False

    @property
    def id(self) -> str:
        return self.persona.id

    def hears(self, identity: str) -> bool:
        return identity in self.listeners

    def hear(self, identity, name, text, *, addressed, heard_at, assessment=None) -> None:
        self.heard.append((text, addressed))
        self.assessment = assessment
        self.mind.hear(identity, name, text, addressed=addressed)

    def under_way(self):
        return None

    def turn_to(self, identity) -> None:
        self.turned_to = identity

    def interrupt(self) -> None:
        self.interrupted = True


class FakeTriage:
    def __init__(self, answer: str = "unsure", delay: float = 0.0) -> None:
        self.answer, self.delay, self.asked = answer, delay, []

    async def assess(self, **question) -> Assessment:
        self.asked.append(question)
        await asyncio.sleep(self.delay)
        return Assessment(addressee=question.get("said_to") or self.answer)


def instance(triage=None, hears=("ylva",)) -> tuple[Instance, FakeNpc, FakeNpc]:
    undertaker = FakeNpc("undertaker", "Nils Berg", ("funeral", "coffin", "grave"), list(hears))
    baker = FakeNpc("baker", "Maja Strand", ("bread", "loaf", "oven"), list(hears))
    it = Instance("room", config=None, http=None, model=None, triage=triage)
    it.npcs = {"undertaker": undertaker, "baker": baker}
    return it, undertaker, baker


def report_gaze(it: Instance, identity: str, started: float, ended: float, sees: list[tuple[str, float]]) -> None:
    """The game server's samples for a line we heard from `started` to `ended` (its clock is ours, here)."""
    import time

    delay = addressing.HEARING_DELAY_S
    samples, at = [], started - delay - 1.0
    while at <= ended - delay:
        samples.append((at, tuple(sees)))
        at += 0.1
    it.take_gaze(time.monotonic(), {identity: samples})


async def test_only_the_npc_spoken_to_is_addressed_and_both_remember():
    import time

    it, undertaker, baker = instance()
    now = time.monotonic()
    report_gaze(it, "ylva", now - 2.0, now, [("undertaker", 4.0)])
    decision = await it.take_line("ylva", "Ylva", "When is the funeral?", now - 2.0, now)

    assert decision.addressee == "undertaker"
    assert undertaker.heard == [("When is the funeral?", True)]
    assert baker.heard == [("When is the funeral?", False)]


async def test_an_unclear_line_goes_to_the_model_and_its_choice_is_the_only_answer():
    import time

    triage = FakeTriage("baker")
    it, undertaker, baker = instance(triage)
    now = time.monotonic()
    report_gaze(it, "ylva", now - 2.0, now, [("undertaker", 4.0)])
    decision = await it.take_line("ylva", "Ylva", "And what does your bread cost?", now - 2.0, now)

    assert len(triage.asked) == 1 and decision.rule == "model" and decision.addressee == "baker"
    assert [addressed for _, addressed in undertaker.heard] == [False]
    assert [addressed for _, addressed in baker.heard] == [True]


async def test_the_model_being_unsure_or_slow_means_overheard(monkeypatch):
    import time

    from npc_director import instance as instance_module

    for triage in (FakeTriage("unsure"), FakeTriage("none"), FakeTriage("baker", delay=0.2)):
        monkeypatch.setattr(instance_module, "TRIAGE_TIMEOUT_S", 0.05)
        it, undertaker, baker = instance(triage)
        now = time.monotonic()
        report_gaze(it, "ylva", now - 2.0, now, [("undertaker", 5.0), ("baker", 8.0)])
        decision = await it.take_line("ylva", "Ylva", "Good day to you.", now - 2.0, now)
        assert decision.addressee is None
        assert not any(addressed for _, addressed in undertaker.heard + baker.heard)


async def test_a_clear_line_never_asks_the_model():
    import time

    triage = FakeTriage("baker")
    it, undertaker, baker = instance(triage)
    now = time.monotonic()
    report_gaze(it, "ylva", now - 2.0, now, [("baker", 3.0)])
    await it.take_line("ylva", "Ylva", "Is the bread fresh?", now - 2.0, now)
    report_gaze(it, "ylva", now, now + 0.1, [])
    await it.take_line("ylva", "Ylva", "Let's come back tonight.", now + 3.0, now + 5.0)
    assert triage.asked == []


async def test_only_npcs_in_earshot_hear_a_line():
    import time

    it, undertaker, baker = instance()
    del baker.listeners["ylva"]
    now = time.monotonic()
    decision = await it.take_line("ylva", "Ylva", "Undertaker, a word.", now - 1.0, now)
    assert decision.addressee == "undertaker" and baker.heard == []


async def test_an_npcs_own_voice_coming_back_is_not_a_line():
    import time

    it, undertaker, baker = instance()
    undertaker.mind.said("The funeral is on Thursday at noon.", "neutral", to="ylva")
    now = time.monotonic()
    assert await it.take_line("ylva", "Ylva", "the funeral is on Thursday at noon", now - 1.0, now) is None
    assert baker.heard == []


def test_gaze_reports_overlap_without_counting_twice():
    import time

    it, _, _ = instance()
    now = time.monotonic()
    first = [(now - 1.0 + step * 0.1, (("baker", 3.0),)) for step in range(10)]
    it.take_gaze(now, {"ylva": first})
    it.take_gaze(time.monotonic(), {"ylva": first + [(now + step * 0.1, (("baker", 3.0),)) for step in range(5)]})
    assert len(it._gaze["ylva"]) == 15


def test_talking_over_an_npc_at_it_interrupts_only_that_npc():
    import time

    it, undertaker, baker = instance()
    undertaker.replying = baker.replying = True
    now = time.monotonic()
    report_gaze(it, "ylva", now - 1.0, now, [("baker", 3.0)])
    it._on_interim("ylva", "No wait")
    assert baker.interrupted and not undertaker.interrupted


async def test_a_line_the_rules_place_is_still_read_for_an_attempt_and_an_overheard_one_is_not():
    import time

    triage = FakeTriage("unsure")
    it, undertaker, baker = instance(triage)
    now = time.monotonic()
    report_gaze(it, "ylva", now - 2.0, now, [("undertaker", 3.0)])
    decision = await it.take_line("ylva", "Ylva", "You must let us see the body tonight.", now - 2.0, now)
    assert decision.addressee == "undertaker" and decision.rule == "gaze"
    # The fast model's word on it is on its way to the NPC spoken to, who was already told whom it's for.
    assert (await undertaker.assessment).addressee == "undertaker"
    assert triage.asked[0]["said_to"] == "undertaker"
    assert baker.assessment is None

    # Nobody looked at, named or in conversation: overheard, and no call.
    it2, undertaker2, baker2 = instance(FakeTriage("unsure"))
    await it2.take_line("ylva", "Ylva", "Let's come back tonight.", time.monotonic() - 2.0, time.monotonic())
    assert it2._triage.asked == [] and it2.stats["lines"] == 1 and it2.by_rule == {"no-cue": 1}
