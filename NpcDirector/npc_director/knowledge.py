"""What an NPC of a case knows and may say: its context pack, from the game API (Docs/NPC-Knowledge-Requirements.md).

The mystery engine compiles the pack; the director only asks for it and puts it in the prompt. Nothing here decides
what an NPC knows: an NPC with a case and no pack does not speak.
"""

from __future__ import annotations

import logging
import time
from collections.abc import Callable
from dataclasses import dataclass

import aiohttp

logger = logging.getLogger("npc-director.knowledge")

# The pack is asked for while the NPC waits to answer, so it may not take long.
TIMEOUT_S = 2.0
# How long a pack is used before it is asked for again (seconds): the time of day in the world moves on.
MAX_AGE_S = 60.0
# Trust as case channels count it.
MAX_TRUST = 3


@dataclass(frozen=True)
class CaseRef:
    """Which cast member of which case an NPC is."""

    society_id: str
    mystery_id: str
    character_id: str


@dataclass(frozen=True)
class PlayState:
    """What is true of the conversation as far as disclosure goes. Code fills it in; the model never does."""

    trust: int = 0
    # The skills a check has succeeded with in this conversation.
    rolls: frozenset[str] = frozenset()


@dataclass(frozen=True)
class Pack:
    # Who the NPC is and what it knows of the world: the same text whatever the state of play, so it is cached.
    prefix: str
    # What follows the state of play: what it will say of the case now, what it wants, whom it speaks with.
    dynamic: str
    # The facts whose content is in the pack, with ids: what a reveal check will compare a reply with.
    facts: tuple[tuple[str, str, str], ...] = ()
    keywords: tuple[str, ...] = ()


def trust_from_attitude(attitude: int) -> int:
    """How the director's attitude toward someone counts as trust: dislike is no trust."""
    return max(0, min(MAX_TRUST, attitude))


class Knowledge:
    def __init__(self, http: aiohttp.ClientSession, api_url: str, token: str = "", now: Callable[[], float] = time.monotonic) -> None:
        self._http = http
        self._url = api_url.rstrip("/")
        self._headers = {"Authorization": f"Bearer {token}"} if token else {}
        self._packs: dict[tuple[CaseRef, PlayState], tuple[Pack, float]] = {}
        self._now = now

    async def pack(self, ref: CaseRef, state: PlayState) -> Pack | None:
        """The NPC's pack in this state of play, or None if the API could not give one."""
        key = (ref, state)
        # A pack also follows the time of day in the world (what is told only at night), which the API reads from the
        # world's clock. So a pack is kept for a short while only; if the API then fails, the old one still serves.
        held = self._packs.get(key)
        if held is not None and self._now() - held[1] < MAX_AGE_S:
            return held[0]
        stale = held[0] if held is not None else None
        body = {"societyId": ref.society_id, "mysteryId": ref.mystery_id, "trust": state.trust, "rolls": sorted(state.rolls)}
        try:
            async with self._http.post(
                f"{self._url}/api/npc/{ref.character_id}/context",
                json=body,
                headers=self._headers,
                timeout=aiohttp.ClientTimeout(total=TIMEOUT_S),
            ) as response:
                answer = await response.json(content_type=None)
                if response.status != 200 or not answer.get("success"):
                    logger.error("No pack for %s: %s %s", ref.character_id, response.status, (answer or {}).get("errorMessage", ""))
                    return stale
        except Exception as error:
            logger.error("No pack for %s (%s: %s)", ref.character_id, type(error).__name__, error)
            return stale

        pack = parse_pack(answer["result"])
        self._packs[key] = (pack, self._now())
        return pack


    async def report_reveals(self, ref: CaseRef, state: PlayState, fact_ids: list[str]) -> list[str]:
        """
        Tells the engine which facts a spoken reply stated, in the state of play it was spoken in. Returns those the
        engine newly recorded as discovered by the players; it refuses what was not the NPC's to tell. Packs for this
        NPC are then asked for anew, since what the players know has changed.
        """
        body = {"societyId": ref.society_id, "mysteryId": ref.mystery_id, "trust": state.trust, "rolls": sorted(state.rolls), "factIds": fact_ids}
        try:
            async with self._http.post(
                f"{self._url}/api/npc/{ref.character_id}/reveals",
                json=body,
                headers=self._headers,
                timeout=aiohttp.ClientTimeout(total=TIMEOUT_S),
            ) as response:
                answer = await response.json(content_type=None)
                if response.status != 200 or not answer.get("success"):
                    logger.error("Reveals of %s not recorded: %s %s", ref.character_id, response.status, (answer or {}).get("errorMessage", ""))
                    return []
        except Exception as error:
            logger.error("Reveals of %s not recorded (%s: %s)", ref.character_id, type(error).__name__, error)
            return []

        result = answer.get("result") or {}
        if result.get("rejected"):
            logger.warning("Possible leak: %s stated %s, which was not theirs to tell", ref.character_id, ", ".join(result["rejected"]))
        recorded = list(result.get("recorded") or ())
        if recorded:
            self.forget(ref)
        return recorded

    def forget(self, ref: CaseRef) -> None:
        """Drops the packs kept for this NPC, so the next one asked for is compiled anew."""
        for key in [key for key in self._packs if key[0] == ref]:
            del self._packs[key]


def parse_pack(result: dict) -> Pack:
    return Pack(
        prefix=result["prefix"],
        dynamic=result["dynamic"],
        facts=tuple((fact["factId"], fact["band"], fact["text"]) for fact in result.get("facts") or ()),
        keywords=tuple(result.get("sttKeywords") or ()),
    )
