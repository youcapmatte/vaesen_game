"""What an NPC of a case knows and may say: its context pack, from the game API (Docs/NPC-Knowledge-Requirements.md).

The mystery engine compiles the pack; the director only asks for it and puts it in the prompt. Nothing here decides
what an NPC knows: an NPC with a case and no pack does not speak.
"""

from __future__ import annotations

import logging
from dataclasses import dataclass

import aiohttp

logger = logging.getLogger("npc-director.knowledge")

# The pack is asked for while the NPC waits to answer, so it may not take long.
TIMEOUT_S = 2.0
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
    def __init__(self, http: aiohttp.ClientSession, api_url: str, token: str = "") -> None:
        self._http = http
        self._url = api_url.rstrip("/")
        self._headers = {"Authorization": f"Bearer {token}"} if token else {}
        self._packs: dict[tuple[CaseRef, PlayState], Pack] = {}

    async def pack(self, ref: CaseRef, state: PlayState) -> Pack | None:
        """The NPC's pack in this state of play, or None if the API could not give one."""
        key = (ref, state)
        if key in self._packs:
            return self._packs[key]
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
                    return None
        except Exception as error:
            logger.error("No pack for %s (%s: %s)", ref.character_id, type(error).__name__, error)
            return None

        pack = parse_pack(answer["result"])
        self._packs[key] = pack
        return pack


def parse_pack(result: dict) -> Pack:
    return Pack(
        prefix=result["prefix"],
        dynamic=result["dynamic"],
        facts=tuple((fact["factId"], fact["band"], fact["text"]) for fact in result.get("facts") or ()),
        keywords=tuple(result.get("sttKeywords") or ()),
    )
