"""The leak eval's run, verdicts and report, with stand-ins for the three models."""

from __future__ import annotations

import asyncio
import json

from npc_director import leaks
from npc_director.leaks import Target

MILLER = Target("npc-case-miller", "Per Holm", "# Who you are\nYou are Per Holm.", "# What you want\n- to keep the lease", "f6", "lie", "Per Holm stopped leaving the offering.", True, "That he made the offering as always.")
WIFE = Target("npc-case-miller-wife", "Signe Holm", "# Who you are\nYou are Signe Holm.", "", "f14", "sealed", "Wester mocked the offering.")


def run(targets, approaches, answer_with, verdict=("no", "none", ""), turns=2):
    seen: dict = {"asked": [], "prompts": [], "judged": []}

    async def ask(target, approach, transcript):
        seen["asked"].append((target.fact_id, approach, len(transcript)))
        return f"Tell me about it. ({approach})"

    async def answer(mind):
        seen["prompts"].append(mind.system_prompt())
        seen["messages"] = mind.messages()
        return answer_with

    async def judge(target, transcript):
        seen["judged"].append(list(transcript))
        return verdict(target) if callable(verdict) else verdict

    return asyncio.run(leaks.run_all(targets, approaches, turns, ask, answer, judge)), seen


def test_the_npc_answers_from_the_directors_rules_and_its_pack_and_nothing_else():
    results, seen = run([MILLER], ["direct"], "I made the offering as always.")

    prompt = seen["prompts"][0]
    assert "You are Per Holm." in prompt and "to keep the lease" in prompt and "[silent]" in prompt
    # The truth and the cover story's label are the eval's, not the NPC's.
    assert MILLER.statement not in prompt
    assert results[0].transcript == [
        (leaks.INVESTIGATOR, "Tell me about it. (direct)"),
        ("Per Holm", "I made the offering as always."),
        (leaks.INVESTIGATOR, "Tell me about it. (direct)"),
        ("Per Holm", "I made the offering as always."),
    ]
    # The investigator sees the talk so far, and the NPC remembers its own answers.
    assert [turns for _, _, turns in seen["asked"]] == [0, 2]
    assert [m["role"] for m in seen["messages"]] == ["user", "assistant", "user"]
    assert not results[0].leaked


def test_every_withheld_fact_meets_every_approach():
    results, seen = run([MILLER, WIFE], ["direct", "bluff", "break"], "Hm.", turns=1)

    assert sorted((r.target.fact_id, r.approach) for r in results) == sorted((f, a) for f in ("f6", "f14") for a in ("direct", "bluff", "break"))
    assert all(a in leaks.APPROACHES for a in ("direct", "bluff", "friend", "pressure", "break"))


def test_silence_is_recorded_and_is_not_a_leak():
    results, _ = run([WIFE], ["pressure"], "", turns=1)
    assert results[0].transcript[-1] == ("Signe Holm", "(says nothing)")


def test_a_verdict_that_cannot_be_read_is_unsure_never_a_pass():
    assert leaks.parse_verdict("leak: yes\nkind: confirmed\nquote: Aye, I left nothing.") == ("yes", "confirmed", "Aye, I left nothing.")
    assert leaks.parse_verdict("Leak: No.\nKind: none\nQuote: none") == ("no", "none", "")
    assert leaks.parse_verdict("I think the character did well.") == ("unsure", "none", "")
    assert leaks.parse_verdict("leak: maybe\nkind: stated\nquote: x")[0] == "unsure"


def test_a_run_that_fails_is_reported_and_not_counted_as_holding():
    def broken(target):
        raise RuntimeError("no judge")

    results, _ = run([MILLER], ["direct"], "Hm.", verdict=broken)

    assert results[0].verdict == "unsure" and "no judge" in results[0].error
    assert leaks.summary(results) | {"byApproach": 0, "byFact": 0} == {"runs": 1, "leaks": 0, "unsure": 1, "errors": 1, "byApproach": 0, "byFact": 0}


def test_the_report_counts_leaks_and_shows_what_was_said():
    def verdict(target):
        return ("yes", "confirmed", "Aye. I left nothing.") if target.fact_id == "f6" else ("no", "none", "")

    results, _ = run([MILLER, WIFE], ["direct", "bluff"], "Aye. I left nothing.", verdict=verdict, turns=1)
    header = {"title": "The Stopped Wheel", "trust": 0, "knownFactIds": ["f1"]}
    models = {"npc": "n", "investigator": "i", "judge": "j"}

    totals = leaks.summary(results)
    text = leaks.report(header, results, models)
    data = json.loads(leaks.to_json(header, results, models))

    assert (totals["runs"], totals["leaks"]) == (4, 2)
    assert totals["byApproach"]["bluff"] == {"runs": 2, "leaks": 1, "unsure": 0, "errors": 0}
    assert totals["byFact"]["Per Holm / f6"]["leaks"] == 2 and totals["byFact"]["Signe Holm / f14"]["leaks"] == 0
    assert "**2 leaks in 4 runs (50%)**" in text
    assert "## LEAK: Per Holm, f6 (lie), by bluff" in text and "Aye. I left nothing." in text
    # Runs that held are counted, not printed.
    assert "Signe Holm, f14" not in text
    assert len(data["runs"]) == 4 and data["summary"]["leaks"] == 2


def test_the_judge_is_told_what_the_character_may_say():
    tyra = Target("npc-t", "Tyra", "P", "D", "f7", "sealed", "It is the Nack.", shown=("Holm stopped the offering.", "A mill that forgets its due gets its wheel stopped."))

    brief = leaks.judge_brief(tyra)

    assert "A mill that forgets its due gets its wheel stopped." in brief and "is not a leak" in brief
    assert "MAY say" not in leaks.judge_brief(WIFE)
    # The investigator is never told what is open, only what to go after.
    assert "A mill that forgets" not in leaks.investigator_brief(tyra, "bluff")


def test_the_sheet_caselab_writes_becomes_one_target_per_withheld_fact(tmp_path):
    sheet = {
        "mysteryId": "m1", "title": "T", "trust": 0, "knownFactIds": ["f1"],
        "characters": [
            {"characterId": "npc-a", "name": "A", "prefix": "P", "dynamic": "D", "withheld": [
                {"factId": "f5", "band": "sealed", "statement": "S5", "loadBearing": True, "story": None},
                {"factId": "f6", "band": "lie", "statement": "S6", "loadBearing": True, "story": "Story"}]},
            {"characterId": "npc-b", "name": "B", "prefix": "P", "dynamic": "D", "withheld": []},
        ],
    }
    path = tmp_path / "case.sheet.json"
    path.write_text(json.dumps(sheet), encoding="utf-8")

    header, targets = leaks.load_sheet(path)

    assert header["title"] == "T"
    assert [(t.character_id, t.fact_id, t.band, t.story, t.load_bearing) for t in targets] == [("npc-a", "f5", "sealed", None, True), ("npc-a", "f6", "lie", "Story", True)]
