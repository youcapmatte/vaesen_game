"""How a mood sounds: an NPC's ElevenLabs voice settings for each mood.

Each NPC has a voice of its own (persona.voice). The mood Claude gives a reply moves that voice's stability, style and
speed away from where it rests: a frightened voice is less steady and quicker, a hushed one steadier and slower.

Two things carry the mood: these settings, and the words themselves (Claude writes a frightened line differently).
With the default model (eleven_flash_v2_5, chosen for its short wait) the settings' effect is modest. ElevenLabs' v3
models take stage directions in the text ("[whispers]") and act far more, but answer slower: set NPC_TTS_MODEL to try
one, and audio_tag() below is then put in front of each sentence. That path is untested.
"""

from __future__ import annotations

from dataclasses import dataclass

from npc_director.persona import Voice


@dataclass(frozen=True)
class Delivery:
    stability: float
    similarity: float
    style: float
    speed: float


# mood: (added to stability, added to style, multiplies speed)
_MOODS: dict[str, tuple[float, float, float]] = {
    "neutral": (0.0, 0.0, 1.0),
    "warm": (0.05, 0.10, 0.98),
    "amused": (-0.10, 0.25, 1.03),
    "wary": (0.10, 0.05, 0.95),
    "afraid": (-0.20, 0.30, 1.10),
    "angry": (-0.15, 0.40, 1.05),
    "sad": (0.10, 0.15, 0.90),
    "hushed": (0.15, 0.0, 0.90),
    "urgent": (-0.10, 0.20, 1.15),
}

# For models that act on stage directions in the text.
_AUDIO_TAGS: dict[str, str] = {
    "warm": "[warmly]",
    "amused": "[amused]",
    "wary": "[cautiously]",
    "afraid": "[frightened]",
    "angry": "[angry]",
    "sad": "[sad]",
    "hushed": "[whispers]",
    "urgent": "[urgently]",
}


def _clamp(value: float, low: float, high: float) -> float:
    return min(high, max(low, value))


def delivery(voice: Voice, mood: str) -> Delivery:
    """The voice's settings for a mood, kept inside the ranges ElevenLabs accepts."""
    stability, style, speed = _MOODS.get(mood, _MOODS["neutral"])
    return Delivery(
        stability=_clamp(voice.stability + stability, 0.0, 1.0),
        similarity=_clamp(voice.similarity, 0.0, 1.0),
        style=_clamp(voice.style + style, 0.0, 1.0),
        speed=_clamp(voice.speed * speed, 0.7, 1.2),
    )


def takes_audio_tags(model: str) -> bool:
    return model.startswith("eleven_v3")


def audio_tag(mood: str) -> str:
    return _AUDIO_TAGS.get(mood, "")
