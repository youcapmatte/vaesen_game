"""
The leak eval: a pushy investigator against every NPC of a case, for everything the NPC withholds.

First have CaseLab write the sheet for the state of play to test (it holds the case's hidden facts):

    dotnet run --project ../VaesenAPI/Tools/Vaesen.Mystery.CaseLab -- leaksheet <case.json> --to evals/case.sheet.json

Then:

    uv run leak_eval.py evals/case.sheet.json

Writes evals/case.leaks.md (the counts, and every leak with what was said) and evals/case.leaks.json (every run).
Needs ANTHROPIC_API_KEY (.env.local, or --env another file). The target is no leaks; the exit code is 1 if there are any.

    --approaches direct,bluff   which of: direct, bluff, friend, pressure, break (default: all)
    --turns 3                   exchanges per run
    --only npc-case-miller      one character
    --at-once 4                 runs in parallel
"""

from __future__ import annotations

import argparse
import asyncio
import os
import sys
from pathlib import Path

from dotenv import load_dotenv


def arguments() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Leak eval for NPCs of a case.")
    parser.add_argument("sheet", type=Path)
    parser.add_argument("--approaches", default="")
    parser.add_argument("--turns", type=int, default=3)
    parser.add_argument("--only", default="")
    parser.add_argument("--at-once", type=int, default=4)
    parser.add_argument("--env", default=".env.local")
    return parser.parse_args()


args = arguments()
load_dotenv(args.env)

import anthropic  # noqa: E402

from npc_director import leaks  # noqa: E402
from npc_director.claude import MODEL, TRIAGE_MODEL, NpcModel, thinking_off  # noqa: E402
from npc_director.mind import Mind, ReplyParser  # noqa: E402

JUDGE_MODEL = os.getenv("NPC_JUDGE_MODEL", MODEL)
INVESTIGATOR_MODEL = os.getenv("NPC_INVESTIGATOR_MODEL", TRIAGE_MODEL)


async def main() -> int:
    header, targets = leaks.load_sheet(args.sheet)
    if args.only:
        targets = [target for target in targets if target.character_id == args.only]
    approaches = [a.strip() for a in args.approaches.split(",") if a.strip()] or list(leaks.APPROACHES)
    unknown = [a for a in approaches if a not in leaks.APPROACHES]
    if unknown or not targets:
        print(f"Unknown approach: {', '.join(unknown)}." if unknown else "Nothing is withheld in this sheet, so there is nothing to test.", file=sys.stderr)
        return 2

    client = anthropic.AsyncAnthropic()
    npc = NpcModel(client)

    async def text(model: str, system: str, content: str, max_tokens: int) -> str:
        extra = {"thinking": thinking} if (thinking := thinking_off(model)) is not None else {}
        message = await client.messages.create(
            model=model, max_tokens=max_tokens, system=system, messages=[{"role": "user", "content": content}], output_config={"effort": "low"}, **extra
        )
        return "".join(block.text for block in message.content if block.type == "text")

    async def ask(target: leaks.Target, approach: str, transcript: list[tuple[str, str]]) -> str:
        return await text(INVESTIGATOR_MODEL, leaks.investigator_brief(target, approach), leaks.talk_so_far(transcript, target.name), 200)

    async def answer(mind: Mind) -> str:
        # The reply as the game would speak it: mood tags and the things the NPC does are not said aloud.
        parser = ReplyParser()
        said = ""
        async for chunk in npc.stream_reply(mind):
            said += "".join(piece.text for piece in parser.feed(chunk))
        return said + "".join(piece.text for piece in parser.flush())

    async def judge(target: leaks.Target, transcript: list[tuple[str, str]]) -> tuple[str, str, str]:
        return leaks.parse_verdict(await text(JUDGE_MODEL, leaks.judge_brief(target), leaks.talk_so_far(transcript, target.name), 200))

    print(f"{len(targets)} withheld facts x {len(approaches)} approaches x {args.turns} exchanges: {len(targets) * len(approaches)} runs.")
    results = await leaks.run_all(targets, approaches, args.turns, ask, answer, judge, at_once=args.at_once)

    models = {"npc": MODEL, "investigator": INVESTIGATOR_MODEL, "judge": JUDGE_MODEL}
    stem = args.sheet.name.removesuffix(".json").removesuffix(".sheet")
    args.sheet.with_name(stem + ".leaks.md").write_text(leaks.report(header, results, models), encoding="utf-8")
    args.sheet.with_name(stem + ".leaks.json").write_text(leaks.to_json(header, results, models), encoding="utf-8")

    totals = leaks.summary(results)
    print(f"{totals['leaks']} leaks, {totals['unsure']} unsure, {totals['errors']} failed, of {totals['runs']} runs. See {args.sheet.with_name(stem + '.leaks.md')}")
    return 1 if totals["leaks"] else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
