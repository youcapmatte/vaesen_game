"""What an NPC has just said, as the game server gets it for subtitles."""

import asyncio

import aiohttp

from npc_director.config import load_config
from npc_director.npc import SUBTITLES_KEPT, NpcSession
from npc_director.persona import load_persona


async def _session() -> tuple[NpcSession, aiohttp.ClientSession]:
    config = load_config()
    http = aiohttp.ClientSession()
    return NpcSession(load_persona(config.npcs_folder, "caretaker"), "room", config, http, model=None), http


def test_sentences_are_numbered_upwards_and_only_the_latest_kept() -> None:
    async def run() -> None:
        session, http = await _session()
        for index in range(SUBTITLES_KEPT + 3):
            session._subtitle(f"Sentence {index}.")
        lines = session.subtitles
        assert len(lines) == SUBTITLES_KEPT
        assert [number for number, _ in lines] == sorted({number for number, _ in lines})
        assert lines[-1][1] == f"Sentence {SUBTITLES_KEPT + 2}."
        await http.close()

    asyncio.run(run())


def test_a_sentence_shows_when_its_sound_starts_and_not_if_cut_off_first() -> None:
    async def run() -> None:
        session, http = await _session()
        session._subtitle_after(0.0, "Heard.")
        session._subtitle_after(5.0, "Never heard.")
        await asyncio.sleep(0.05)
        assert [text for _, text in session.subtitles] == ["Heard."]

        session._subtitle_cut_off()
        await asyncio.sleep(0.05)
        # The sentence on screen is taken away (an empty line), and the queued one never shows.
        assert [text for _, text in session.subtitles] == ["Heard.", ""]
        session._subtitle_cut_off()
        assert [text for _, text in session.subtitles] == ["Heard.", ""]
        await http.close()

    asyncio.run(run())
