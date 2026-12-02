"""An NPC's replies from Claude, through the Anthropic SDK.

Set up like the Gamemaster's (NexusTable/GmAgent/nexus_gm/claude.py): Claude Sonnet 5.5 by default, thinking off and
low effort so the first word comes quickly, streamed, and the persona (which never changes while the NPC stands
there) cached. NPC_MODEL=claude-haiku-5-5 trades depth for speed.
"""

from __future__ import annotations

import logging
import os
from collections.abc import AsyncIterator
from dataclasses import replace

import anthropic

from npc_director.attempts import QUALITIES, SIZES, UNCLEAR, Assessment
from npc_director.mind import Mind

logger = logging.getLogger("npc-director.claude")

MODEL = os.getenv("NPC_MODEL", "claude-sonnet-5-5")
# A spoken reply is a few sentences; this is room to spare, not a target.
MAX_TOKENS = 1024


def thinking_off(model: str) -> dict | None:
    """Thinking off, as each model takes it: Sonnet 5.5 refuses "disabled" and turns it off with "between_tools";
    Opus 5.5 cannot turn it off (None: leave the field out); Haiku and the rest take "disabled" at low effort."""
    if "sonnet-5-5" in model:
        return {"type": "between_tools"}
    if "opus-5-5" in model:
        return None
    return {"type": "disabled"}


class NpcModel:
    def __init__(self, client: anthropic.AsyncAnthropic | None = None) -> None:
        self._client = client or anthropic.AsyncAnthropic()

    async def stream_reply(self, mind: Mind) -> AsyncIterator[str]:
        """The NPC's answer to the conversation so far, as it is written. Mood tags are left in."""
        extra = {"thinking": thinking} if (thinking := thinking_off(MODEL)) is not None else {}
        async with self._client.messages.stream(
            model=MODEL,
            max_tokens=MAX_TOKENS,
            # Who the NPC is doesn't change between replies: cached.
            system=[{"type": "text", "text": mind.system_prompt(), "cache_control": {"type": "ephemeral"}}],
            messages=mind.messages(),
            output_config={"effort": "low"},
            **extra,
        ) as stream:
            async for text in stream.text_stream:
                yield text
            final = await stream.get_final_message()

        usage = final.usage
        logger.info(
            "%s reply: stop=%s in=%s cached=%s out=%s",
            mind.persona.id,
            final.stop_reason,
            usage.input_tokens,
            usage.cache_read_input_tokens,
            usage.output_tokens,
        )
        if final.stop_reason == "refusal":
            # Claude declined. The NPC turns the subject away in its own words instead of going quiet.
            yield " " + mind.persona.deflection


# The fast model behind the line triage call: whom an unclear line was meant for, and whether a line said to an NPC
# is an attempt to persuade, frighten, charm... it (Docs/NPC-Dialogue-Requirements.md, Parts 0, 1 and 6).
TRIAGE_MODEL = os.getenv("NPC_TRIAGE_MODEL", "claude-haiku-5-5")

_TRIAGE_SYSTEM = """You read one spoken line from a game in which players talk aloud near characters (NPCs) and near each other. You are told who spoke, what they said, which NPCs heard it and what each of them does, where the speaker was looking, the last few lines said nearby, and any attempt already under way. You answer two things.

1. Whom the line was said to. Speaking about an NPC is not speaking to it. A line that only makes sense as an answer to, or a question for, one of the NPCs is for that NPC. When the choice is between an NPC and no NPC and nothing favours the NPC, answer none. If you are told whom it was said to, repeat that.

2. Whether the line is part of a social attempt on that NPC: the speaker trying to get the NPC to do, give, allow or tell something it would not simply do for the asking. An ordinary question, a greeting, small talk or a thanks is not an attempt.

Answer in exactly these six lines and nothing else:
addressee: <an NPC id | none | unsure>
attempt: <none | persuade | deceive | intimidate | charm | bribe | calm>
step: <none | start | new | repeat>
ask: <what they want from the NPC, in a few words | unclear>
size: <small | medium | large>
quality: <weak | reasonable | strong>

- attempt: the strongest kind if several fit. deceive is a claim made to get one's way that the NPC cannot check; you cannot know whether it is true, so judge by how it is used. calm is soothing someone frightened or angry.
- step: start when a new thing is asked for. new when the line belongs to the attempt already under way and adds something that attempt has not had: a fresh argument, evidence, an offer. repeat when it says again what was already said. none when the line is no attempt.
- ask: unclear while the speaker is still working up to it.
- size: small for a favour that costs the NPC little. large for something that risks the NPC's position, breaks a promise or gives up a secret.
- quality: how good the attempt is in itself. strong for a real argument, evidence, or something this NPC plainly cares about. weak for a clumsy, empty or insulting one."""

_KINDS = ("persuade", "deceive", "intimidate", "charm", "bribe", "calm")


def parse_assessment(answer: str, npc_ids: set[str]) -> Assessment:
    """The six answer lines as an Assessment. Anything missing or odd falls back to the cautious reading."""
    fields: dict[str, str] = {}
    for line in answer.splitlines():
        key, colon, value = line.partition(":")
        if colon:
            fields[key.strip().lower()] = value.strip().strip(".").strip()

    addressee = fields.get("addressee", "").lower()
    kind = fields.get("attempt", "").lower()
    step = fields.get("step", "").lower()
    ask = fields.get("ask", "")
    size = fields.get("size", "").lower()
    quality = fields.get("quality", "").lower()
    is_attempt = kind in _KINDS and step in ("start", "new", "repeat")
    return Assessment(
        addressee=addressee if addressee in npc_ids or addressee == "none" else "unsure",
        kind=kind if is_attempt else None,
        step=step if is_attempt else "none",
        ask=ask if ask and ask.lower() != UNCLEAR else UNCLEAR,
        size=size if size in SIZES else "medium",
        quality=quality if quality in QUALITIES else "reasonable",
    )


class Triage:
    """One fast call per line said to an NPC, and per line the rules (addressing.py) cannot place."""

    def __init__(self, client: anthropic.AsyncAnthropic | None = None) -> None:
        self._client = client or anthropic.AsyncAnthropic()

    async def assess(
        self,
        *,
        speaker: str,
        line: str,
        npcs: list[tuple[str, str, str]],
        gaze: str,
        recent: list[str],
        said_to: str | None = None,
        under_way: str | None = None,
    ) -> Assessment:
        """
        `npcs` are (id, name, role) of those that heard the line. `said_to` is the NPC the rules already decided on,
        if they did. `under_way` describes the attempt already going on with that NPC, if any.
        """
        content = "\n\n".join(
            part
            for part in (
                "NPCs that heard it:\n" + "\n".join(f"- {npc_id}: {name}. {role}".rstrip() for npc_id, name, role in npcs),
                f"Where the speaker looked: {gaze}",
                f"Said to: {said_to} (already decided)" if said_to else "",
                f"Attempt under way: {under_way or 'none'}",
                "Said nearby just before:\n" + ("\n".join(recent) if recent else "(nothing)"),
                f"{speaker} says: {line}",
            )
            if part
        )
        extra = {"thinking": thinking} if (thinking := thinking_off(TRIAGE_MODEL)) is not None else {}
        message = await self._client.messages.create(
            model=TRIAGE_MODEL,
            max_tokens=80,
            system=_TRIAGE_SYSTEM,
            messages=[{"role": "user", "content": content}],
            output_config={"effort": "low"},
            **extra,
        )
        answer = "".join(block.text for block in message.content if block.type == "text")
        assessment = parse_assessment(answer, {npc_id for npc_id, _, _ in npcs})
        if said_to:
            assessment = replace(assessment, addressee=said_to)
        return assessment
