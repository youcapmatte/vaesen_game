"""
Talk to an NPC by typing, without the game or any voice: for writing and tuning its character file.

    uv run talk.py caretaker

Needs only ANTHROPIC_API_KEY (.env.local). What you type is said to the NPC by a player called "You"; start a line
with "-" to say it to someone else instead, so the NPC only overhears it. The mood of each reply is shown in brackets.
"""

from __future__ import annotations

import asyncio
import sys

from dotenv import load_dotenv

load_dotenv(".env.local")

from npc_director.claude import NpcModel  # noqa: E402
from npc_director.config import load_config  # noqa: E402
from npc_director.mind import Mind, ReplyParser  # noqa: E402
from npc_director.persona import load_persona  # noqa: E402


async def main(npc_id: str) -> int:
    persona = load_persona(load_config().npcs_folder, npc_id)
    if persona is None:
        print(f"No NPC file for '{npc_id}'.", file=sys.stderr)
        return 1
    mind = Mind(persona)
    model = NpcModel()
    print(f"{persona.name} is listening. Empty line to leave.\n")

    while line := (await asyncio.to_thread(input, "You: ")).strip():
        overheard = line.startswith("-")
        addressed = mind.hear("you", "You", line.lstrip("- "), looking=not overheard, alone=not overheard)
        if not addressed:
            print("  (overheard)\n")
            continue

        parser = ReplyParser()
        said = ""
        mood = None
        async for chunk in model.stream_reply(mind):
            for piece in [*parser.feed(chunk)]:
                if piece.mood != mood:
                    mood = piece.mood
                    print(f"\n{persona.name} [{mood}]: ", end="")
                print(piece.text, end="", flush=True)
                said += piece.text
        for piece in parser.flush():
            print(piece.text, end="", flush=True)
            said += piece.text
        print("\n" if said.strip() else f"\n{persona.name} stays silent.\n")
        # What the NPC did besides speak. Here nothing carries it out; in the game the server does.
        for what, detail in parser.take_directives():
            print(f"  ({what}{': ' + detail if detail else ''})\n")
        mind.said(said, parser.mood, to="you")
    return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main(sys.argv[1] if len(sys.argv) > 1 else "caretaker")))
