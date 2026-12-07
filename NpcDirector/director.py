"""
The NPC director: gives the game's NPCs ears, a mind and a voice.

  the game server reports who is near each NPC (npc_director/server.py)
  -> each NPC joins the instance's voice room and hears those players (Deepgram, npc_director/npc.py)
  -> Claude answers in character, with a mood (npc_director/mind.py, claude.py)
  -> ElevenLabs speaks it in the NPC's own voice, shaped by the mood (npc_director/voice.py)

Run it:  uv run director.py     (settings in .env.local, see .env.example; design in Docs/NPC-Dialogue.md)
"""

from __future__ import annotations

import logging
import sys

from aiohttp import web
from dotenv import load_dotenv

load_dotenv(".env.local")

from npc_director.config import load_config  # noqa: E402
from npc_director.server import Director  # noqa: E402


def main() -> int:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(name)s: %(message)s", datefmt="%H:%M:%S")
    logging.getLogger("livekit").setLevel(logging.WARNING)
    # Game servers report twice a second; one line each would bury everything else.
    logging.getLogger("aiohttp.access").setLevel(logging.WARNING)
    config = load_config()

    if missing := config.missing():
        print(f"Missing in .env.local: {', '.join(missing)}. See .env.example.", file=sys.stderr)
        return 1

    logging.getLogger("npc-director").info(
        "NPC director on http://%s:%s, voice server %s, NPCs from %s", config.host, config.port, config.livekit_url, config.npcs_folder
    )
    web.run_app(Director(config).app(), host=config.host, port=config.port, print=None)
    return 0


if __name__ == "__main__":
    sys.exit(main())
