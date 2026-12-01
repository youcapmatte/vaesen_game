from pathlib import Path

from aiohttp.test_utils import TestClient, TestServer

from npc_director import voice
from npc_director.config import Config
from npc_director.persona import Voice
from npc_director.server import Director


def test_moods_move_the_voice_from_where_it_rests():
    rest = Voice("voice-1", stability=0.5, style=0.1, speed=1.0)
    neutral = voice.delivery(rest, "neutral")
    afraid = voice.delivery(rest, "afraid")
    hushed = voice.delivery(rest, "hushed")

    assert (neutral.stability, neutral.style, neutral.speed) == (0.5, 0.1, 1.0)
    assert afraid.stability < neutral.stability and afraid.speed > neutral.speed and afraid.style > neutral.style
    assert hushed.stability > neutral.stability and hushed.speed < neutral.speed


def test_settings_stay_inside_what_the_voice_service_accepts():
    extreme = voice.delivery(Voice("voice-1", stability=0.05, style=0.9, speed=1.2), "angry")
    assert 0.0 <= extreme.stability <= 1.0 and 0.0 <= extreme.style <= 1.0 and 0.7 <= extreme.speed <= 1.2


def test_an_unknown_mood_is_spoken_plainly():
    rest = Voice("voice-1")
    assert voice.delivery(rest, "bewildered") == voice.delivery(rest, "neutral")


def test_only_v3_models_get_stage_directions():
    assert not voice.takes_audio_tags("eleven_flash_v2_5")
    assert voice.takes_audio_tags("eleven_v3")
    assert voice.audio_tag("hushed") == "[whispers]" and voice.audio_tag("neutral") == ""


def config(tmp_path: Path) -> Config:
    return Config(
        livekit_url="ws://127.0.0.1:1",
        livekit_api_key="key",
        livekit_api_secret="secret-secret-secret-secret-secret",
        deepgram_api_key="dg",
        eleven_api_key="el",
        director_key="test-key",
        port=0,
        npcs_folder=tmp_path,
        language="en",
        tts_model="eleven_flash_v2_5",
    )


async def test_a_report_without_the_key_is_refused(tmp_path, monkeypatch):
    monkeypatch.setenv("ANTHROPIC_API_KEY", "test")
    async with TestClient(TestServer(Director(config(tmp_path)).app())) as client:
        response = await client.post("/instances/hub-1/report", json={"npcs": []})
        assert response.status == 403


async def test_an_npc_nobody_is_near_stays_out_of_the_room(tmp_path, monkeypatch):
    monkeypatch.setenv("ANTHROPIC_API_KEY", "test")
    async with TestClient(TestServer(Director(config(tmp_path)).app())) as client:
        response = await client.post(
            "/instances/hub-1/report", json={"npcs": [{"id": "caretaker", "hears": []}]}, headers={"X-Director-Key": "test-key"}
        )
        assert response.status == 200
        assert await response.json() == {"npcs": [{"id": "caretaker", "state": "idle", "mood": "neutral", "attending": None}]}
        assert (await (await client.get("/health")).json())["npcs"] == []


async def test_an_npc_without_a_file_stays_mute(tmp_path, monkeypatch):
    monkeypatch.setenv("ANTHROPIC_API_KEY", "test")
    async with TestClient(TestServer(Director(config(tmp_path)).app())) as client:
        body = {"npcs": [{"id": "stranger", "hears": [{"identity": "character-1", "looking": True, "distance": 100}]}]}
        for _ in range(2):
            response = await client.post("/instances/hub-1/report", json=body, headers={"X-Director-Key": "test-key"})
            assert response.status == 200
        assert (await (await client.get("/health")).json())["npcs"] == []


async def test_a_malformed_report_is_refused(tmp_path, monkeypatch):
    monkeypatch.setenv("ANTHROPIC_API_KEY", "test")
    async with TestClient(TestServer(Director(config(tmp_path)).app())) as client:
        response = await client.post(
            "/instances/hub-1/report", json={"npcs": [{"hears": []}]}, headers={"X-Director-Key": "test-key"}
        )
        assert response.status == 400
