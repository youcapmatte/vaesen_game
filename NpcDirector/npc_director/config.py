"""The director's settings, from the environment (.env.local next to director.py; see .env.example)."""

from __future__ import annotations

import os
from dataclasses import dataclass
from pathlib import Path

# The local development voice server and its key (VaesenAPI/livekit.yaml). Not secrets.
_DEV_LIVEKIT_URL = "ws://127.0.0.1:7880"
_DEV_LIVEKIT_KEY = "vaesen-dev"
_DEV_LIVEKIT_SECRET = "vaesen-local-livekit-secret-not-a-secret"
_DEV_DIRECTOR_KEY = "vaesen-local-director-key"


@dataclass(frozen=True)
class Config:
    livekit_url: str
    livekit_api_key: str
    livekit_api_secret: str
    deepgram_api_key: str
    eleven_api_key: str
    # What game servers send in X-Director-Key.
    director_key: str
    port: int
    npcs_folder: Path
    language: str
    tts_model: str
    # The game API, which says what an NPC of a case knows (npc_director/knowledge.py). The token is only needed
    # outside development, where the API asks for game-server credentials.
    api_url: str = "http://127.0.0.1:5230"
    api_token: str = ""
    # The key a deployed test API asks every caller for (X-Vaesen-Key, ApiAccessKey in the game). Empty: not sent.
    api_key: str = ""
    # The address the director listens on. 0.0.0.0 where game servers reach it from other machines.
    host: str = "127.0.0.1"

    def missing(self) -> list[str]:
        """The services the director can't work without, that have no key."""
        needed = {
            "DEEPGRAM_API_KEY": self.deepgram_api_key,
            "ELEVEN_API_KEY": self.eleven_api_key,
            "ANTHROPIC_API_KEY": os.getenv("ANTHROPIC_API_KEY", ""),
        }
        return [name for name, value in needed.items() if not value]


def load_config() -> Config:
    here = Path(__file__).resolve().parent.parent
    return Config(
        livekit_url=os.getenv("LIVEKIT_URL", _DEV_LIVEKIT_URL),
        livekit_api_key=os.getenv("LIVEKIT_API_KEY", _DEV_LIVEKIT_KEY),
        livekit_api_secret=os.getenv("LIVEKIT_API_SECRET", _DEV_LIVEKIT_SECRET),
        deepgram_api_key=os.getenv("DEEPGRAM_API_KEY", ""),
        eleven_api_key=os.getenv("ELEVEN_API_KEY", ""),
        director_key=os.getenv("DIRECTOR_KEY", _DEV_DIRECTOR_KEY),
        port=int(os.getenv("DIRECTOR_PORT", "8765")),
        npcs_folder=Path(os.getenv("NPC_FOLDER", str(here / "npcs"))),
        language=os.getenv("NPC_LANGUAGE", "en"),
        tts_model=os.getenv("NPC_TTS_MODEL", "eleven_flash_v2_5"),
        api_url=os.getenv("VAESEN_API_URL", "http://127.0.0.1:5230"),
        api_token=os.getenv("VAESEN_API_TOKEN", ""),
        api_key=os.getenv("VAESEN_API_KEY", ""),
        host=os.getenv("DIRECTOR_HOST", "127.0.0.1"),
    )
