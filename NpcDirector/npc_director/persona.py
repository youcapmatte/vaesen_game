"""Who an NPC is: one JSON file per NPC in the npcs folder, named after the id the game knows it by.

Later these come from the Mystery framework's character files (Vaesen.Framework.Mystery); the fields are the same idea.
"""

from __future__ import annotations

import json
import re
from dataclasses import dataclass, field
from pathlib import Path

from npc_director.knowledge import CaseRef

_ID = re.compile(r"^[a-z0-9][a-z0-9-]{0,62}$")


@dataclass(frozen=True)
class Voice:
    """An ElevenLabs voice and how this NPC uses it at rest. Moods move stability, style and speed from here."""

    voice_id: str
    stability: float = 0.5
    similarity: float = 0.75
    style: float = 0.0
    speed: float = 1.0


@dataclass(frozen=True)
class Persona:
    id: str
    name: str
    persona: str
    voice: Voice
    # Other things people call them ("the caretaker", "Holm"), besides the parts of their name.
    also_called: tuple[str, ...] = ()
    knows: tuple[str, ...] = ()
    secrets: tuple[str, ...] = ()
    speech: str = ""
    # Said (in character) if Claude declines to answer something.
    deflection: str = "[wary] That's not a thing I'll speak of."
    # Names and words speech-to-text should expect around this NPC.
    keyterms: tuple[str, ...] = field(default=())
    # One line on what they do and would plausibly know about. Shown to the model that settles whom an unclear line
    # was meant for, when several NPCs heard it.
    role: str = ""
    # Words that belong to their trade ("bread", "oven"): a line with these, said while looking at another NPC, is
    # not taken as said to that other NPC without a second look.
    keywords: tuple[str, ...] = ()
    # How readily they speak to someone who hasn't spoken to them, 0 (never) to 1 (always). A gossip calls out; a
    # shy farmhand only nods.
    forwardness: float = 0.5
    # How they start out feeling about a stranger from the Society, -2 (hostile) to 2 (devoted).
    attitude: int = 0
    # The cast member of a case this NPC is. With one, who they are and what they know comes from the mystery
    # engine's context pack, and persona, knows and secrets above are not used.
    case: CaseRef | None = None

    def keyword_words(self) -> frozenset[str]:
        return frozenset(word.lower() for keyword in self.keywords for word in keyword.split())

    def name_words(self) -> set[str]:
        """Single words that mean this NPC when someone says them."""
        names = [*self.name.split(), *self.also_called]
        return {word.lower() for name in names for word in name.split() if len(word) > 2 and word.lower() != "the"}

    def speech_keyterms(self) -> list[str]:
        return list(dict.fromkeys([self.name, *self.name.split(), *self.keyterms]))


def is_valid_id(npc_id: str) -> bool:
    return bool(_ID.match(npc_id))


def load_persona(folder: Path, npc_id: str) -> Persona | None:
    """The NPC's file, or None if there is none (or the id couldn't be a file name)."""
    if not is_valid_id(npc_id):
        return None
    path = folder / f"{npc_id}.json"
    if not path.is_file():
        return None
    data = json.loads(path.read_text(encoding="utf-8"))
    voice = data.get("voice") or {}
    case = data.get("case")
    return Persona(
        id=npc_id,
        name=data["name"],
        persona=data.get("persona", "") if case else data["persona"],
        voice=Voice(
            voice_id=voice["voiceId"],
            stability=float(voice.get("stability", 0.5)),
            similarity=float(voice.get("similarity", 0.75)),
            style=float(voice.get("style", 0.0)),
            speed=float(voice.get("speed", 1.0)),
        ),
        also_called=tuple(data.get("alsoCalled", ())),
        knows=tuple(data.get("knows", ())),
        secrets=tuple(data.get("secrets", ())),
        speech=data.get("speech", ""),
        deflection=data.get("deflection", Persona.deflection),
        keyterms=tuple(data.get("keyterms", ())),
        role=data.get("role", ""),
        keywords=tuple(data.get("keywords", ())),
        forwardness=max(0.0, min(1.0, float(data.get("forwardness", 0.5)))),
        attitude=max(-2, min(2, int(data.get("attitude", 0)))),
        case=CaseRef(case["societyId"], case["mysteryId"], case["characterId"]) if case else None,
    )
