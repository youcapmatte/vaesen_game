"""One world instance: hears the players near its NPCs, and decides whom each line is for.

    players near any NPC -> Deepgram, one stream per player -> whom is it for? -> every NPC in earshot remembers it,
                                                                                  the one spoken to answers

Hearing sits here and not in each NPC so that a player is transcribed once however many NPCs stand near, and so that
one decision is made per line: two NPCs never answer the same line (Docs/NPC-Dialogue-Requirements.md, Part 1).
The instance is in the voice room as a hidden participant that only listens. Whom it listens to is the game server's
decision: players it reports within some NPC's earshot, and nobody else.
"""

from __future__ import annotations

import asyncio
import contextlib
import json
import logging
import random
import time
from collections import deque
from dataclasses import dataclass, field

import aiohttp
from livekit import api, rtc
from livekit.agents import stt as agents_stt
from livekit.plugins import deepgram

from npc_director import addressing
from npc_director.addressing import Candidate, Decision, Gaze, GazeSample
from npc_director.attempts import Assessment
from npc_director.claude import NpcModel, Triage
from npc_director.config import Config
from npc_director.npc import IDENTITY_PREFIX, NpcSession
from npc_director.persona import Persona

logger = logging.getLogger("npc-director.instance")
# One line of JSON for every line heard: who said it, who heard it, what decided whom it was for.
lines_log = logging.getLogger("npc-director.lines")

EARS_IDENTITY = "director-ears"

# Words that haven't been followed by "they stopped speaking" within this time are taken as a line anyway.
UTTERANCE_TIMEOUT_S = 1.5
# This many words into talking over an NPC, at it, and it stops and listens.
BARGE_IN_WORDS = 2
# How long the model that settles unclear lines gets. Its answer should come inside the reply pause (npc.py); a
# late one still counts, at the cost of a longer wait. Past this, the line is taken as overheard.
TRIAGE_TIMEOUT_S = 1.5
# Gaze older than this is forgotten.
GAZE_KEPT_S = 8.0
# An NPC doesn't speak first while people near it are talking: not until it has been quiet this long.
TALK_QUIET_S = 6.0
# Which reason to speak first wins when several NPCs have one for the same arrival.
_OPENINGS = {"errand": 2, "recognition": 1, "passing": 0}


@dataclass
class _Ear:
    """Listening to one player: their audio going to speech-to-text, and their words coming back."""

    task: asyncio.Task
    pending: list[str] = field(default_factory=list)
    flush_handle: asyncio.TimerHandle | None = None
    # When the line being said began, on our clock.
    started: float | None = None


class Instance:
    def __init__(self, room_name: str, config: Config, http: aiohttp.ClientSession, model: NpcModel, triage: Triage | None) -> None:
        self.room_name = room_name
        self.npcs: dict[str, NpcSession] = {}

        self._config = config
        self._http = http
        self._model = model
        self._triage = triage
        self._room: rtc.Room | None = None
        self._connecting = asyncio.Lock()
        self._stt: deepgram.STT | None = None
        self._ears: dict[str, _Ear] = {}
        self._gaze: dict[str, deque[GazeSample]] = {}
        # The latest sample taken from each player, on the game server's clock.
        self._gaze_seen: dict[str, float] = {}
        # Our clock minus the game server's, from the report that travelled fastest.
        self._clock_offset: float | None = None
        self._lines: set[asyncio.Task] = set()
        self._closed = False
        self._rng = random.Random()
        # When a player near an NPC last finished a line.
        self._last_line_at = float("-inf")
        # What has been decided how, for /stats: lines, by rule, by the model, and how long the model took.
        self.stats: dict[str, float] = {"lines": 0, "model_decided": 0, "assessed": 0, "assess_ms": 0, "assess_failed": 0}
        self.by_rule: dict[str, int] = {}

    # ---- NPCs coming and going

    async def add(self, persona: Persona) -> NpcSession:
        await self._connect()
        session = NpcSession(persona, self.room_name, self._config, self._http, self._model)
        await session.start()
        # On waking, before anyone speaks: the pack for a stranger, so the names of the case are expected in speech.
        await session.take_pack()
        self.npcs[persona.id] = session
        self._expect_words()
        return session

    async def remove(self, npc_id: str) -> None:
        session = self.npcs.pop(npc_id, None)
        if session:
            await session.close()
        self._apply_subscriptions()

    async def close(self) -> None:
        self._closed = True
        for task in self._lines:
            task.cancel()
        for identity in list(self._ears):
            self._stop_ear(identity)
        await asyncio.gather(*(session.close() for session in self.npcs.values()), return_exceptions=True)
        self.npcs.clear()
        if self._room:
            with contextlib.suppress(Exception):
                await self._room.disconnect()

    async def _connect(self) -> None:
        # NPCs arrive together when a player walks up to several: one at a time, or we'd join the room twice.
        async with self._connecting:
            await self._connect_once()

    async def _connect_once(self) -> None:
        if self._room is not None:
            return
        room = rtc.Room()
        token = (
            api.AccessToken(self._config.livekit_api_key, self._config.livekit_api_secret)
            .with_identity(EARS_IDENTITY)
            .with_grants(api.VideoGrants(room_join=True, room=self.room_name, can_publish=False, can_subscribe=True, hidden=True))
            .to_jwt()
        )
        room.on("track_published", self._on_track_published)
        room.on("track_subscribed", self._on_track_subscribed)
        room.on("track_unsubscribed", self._on_track_unsubscribed)
        room.on("participant_disconnected", self._on_participant_disconnected)
        # Nothing is heard unless the server says that player is near an NPC: no automatic subscriptions.
        await room.connect(self._config.livekit_url, token, rtc.RoomOptions(auto_subscribe=False))
        self._room = room
        logger.info("Listening in voice room '%s'", self.room_name)

    def _expect_words(self) -> None:
        """Speech-to-text is told the names and words of every NPC here. Applies to players heard from now on."""
        keyterms = list(dict.fromkeys(term for session in self.npcs.values() for term in session.keyterms()))
        self._stt = deepgram.STT(
            model="nova-3",
            language=self._config.language,
            keyterm=keyterms,
            # Deepgram says "they stopped" after this much silence; shorter cuts people off mid-thought.
            endpointing_ms=350,
            api_key=self._config.deepgram_api_key,
            http_session=self._http,
        )

    # ---- What the game server reports

    def take_earshot(self, arrivals: dict[str, list[tuple[str, float | None]]] | None = None) -> None:
        """
        Call after the NPCs' earshot has been updated: listens to exactly the players some NPC can hear. `arrivals`
        are the players who have just come within each NPC's earshot (NpcSession.update_earshot), which may give
        an NPC a reason to speak first.
        """
        self._apply_subscriptions()
        if arrivals:
            self._offer_openings(arrivals)

    def _name_of(self, identity: str) -> str:
        participant = self._room.remote_participants.get(identity) if self._room else None
        return (participant.name if participant and participant.name else "") or "Someone"

    def _offer_openings(self, arrivals: dict[str, list[tuple[str, float | None]]]) -> None:
        """
        Someone has come within earshot. At most one NPC speaks to them first: the one with the best reason, then
        the most forward, then the nearest. Never while people are talking near it.
        """
        now = time.monotonic()
        busy = now - self._last_line_at < TALK_QUIET_S or any(session.replying for session in self.npcs.values())
        by_player: dict[str, list[tuple[NpcSession, float | None]]] = {}
        for npc_id, arrived in arrivals.items():
            session = self.npcs.get(npc_id)
            for identity, away in arrived if session else ():
                by_player.setdefault(identity, []).append((session, away))

        for identity, sessions in by_player.items():
            name = self._name_of(identity)
            openings = []
            for session, away in sessions:
                # What it did while they were away, so that the time shows (Docs/NPC-Affordances.md, section 4).
                session.note_time_away(identity, name, away)
                opening = session.opening(identity, name, away)
                if opening:
                    kind, chance, told = opening
                    distance = session.listeners[identity].distance if identity in session.listeners else 0.0
                    openings.append((_OPENINGS[kind], chance, -distance, session, kind, told))
            if not openings:
                continue
            _, chance, _, session, kind, told = max(openings, key=lambda opening: opening[:3])
            if not busy and self._rng.random() < chance:
                session.speak_first(identity, name, kind, told)
                busy = True
            else:
                session.let_pass(identity)

    def take_gaze(self, server_now: float, players: dict[str, list[tuple[float, tuple[tuple[str, float], ...]]]]) -> None:
        """
        Where players have been looking, as the game server sampled it, on the server's clock. Each report repeats
        the last few seconds, so a lost report loses nothing; samples already known are skipped.
        """
        offset = time.monotonic() - server_now
        self._clock_offset = offset if self._clock_offset is None else min(self._clock_offset, offset)
        horizon = time.monotonic() - GAZE_KEPT_S
        for identity, samples in players.items():
            track = self._gaze.setdefault(identity, deque())
            latest = self._gaze_seen.get(identity, float("-inf"))
            for at, sees in samples:
                if at > latest:
                    track.append(GazeSample(at + self._clock_offset, sees))
                    latest = at
            self._gaze_seen[identity] = latest
            while track and track[0].at < horizon:
                track.popleft()
        for identity in [identity for identity, track in self._gaze.items() if not track]:
            del self._gaze[identity]
            self._gaze_seen.pop(identity, None)

    def _wanted(self) -> set[str]:
        return {identity for session in self.npcs.values() for identity in session.listeners}

    def _apply_subscriptions(self) -> None:
        if not self._room:
            return
        wanted = self._wanted()
        for participant in self._room.remote_participants.values():
            hear = participant.identity in wanted
            for publication in participant.track_publications.values():
                if publication.kind == rtc.TrackKind.KIND_AUDIO and publication.subscribed != hear:
                    publication.set_subscribed(hear)

    # ---- Hearing

    def _on_track_published(self, publication: rtc.RemoteTrackPublication, participant: rtc.RemoteParticipant) -> None:
        if publication.kind == rtc.TrackKind.KIND_AUDIO and participant.identity in self._wanted():
            publication.set_subscribed(True)

    def _on_track_subscribed(self, track: rtc.Track, publication: rtc.RemoteTrackPublication, participant: rtc.RemoteParticipant) -> None:
        if track.kind != rtc.TrackKind.KIND_AUDIO or self._closed or participant.identity.startswith(IDENTITY_PREFIX):
            return
        self._stop_ear(participant.identity)
        name = participant.name or participant.identity
        task = asyncio.create_task(self._listen(participant.identity, name, track), name=f"ear-{participant.identity}")
        self._ears[participant.identity] = _Ear(task)
        logger.info("Hearing %s in '%s'", name, self.room_name)

    def _on_track_unsubscribed(self, track: rtc.Track, publication: rtc.RemoteTrackPublication, participant: rtc.RemoteParticipant) -> None:
        if participant.identity in self._ears:
            logger.info("No longer hearing %s in '%s'", participant.name or participant.identity, self.room_name)
        self._stop_ear(participant.identity)

    def _on_participant_disconnected(self, participant: rtc.RemoteParticipant) -> None:
        self._stop_ear(participant.identity)

    def _stop_ear(self, identity: str) -> None:
        ear = self._ears.pop(identity, None)
        if ear:
            if ear.flush_handle:
                ear.flush_handle.cancel()
            ear.task.cancel()

    async def _listen(self, identity: str, name: str, track: rtc.Track) -> None:
        """One player's voice to speech-to-text, and what comes back to whoever it's for."""
        assert self._stt is not None
        audio = rtc.AudioStream(track, sample_rate=16000, num_channels=1)
        recognizer = self._stt.stream()

        async def feed() -> None:
            frames = 0
            try:
                async for event in audio:
                    recognizer.push_frame(event.frame)
                    frames += 1
                    if frames == 100:
                        # Being subscribed isn't hearing: say so once sound has really arrived.
                        logger.info("%s's voice is arriving", name)
                recognizer.end_input()
            except asyncio.CancelledError:
                raise
            except Exception:
                logger.exception("Could not pass %s's voice on to speech-to-text", name)

        feeding = asyncio.create_task(feed())
        try:
            async for event in recognizer:
                if event.type == agents_stt.SpeechEventType.START_OF_SPEECH:
                    self._on_speech_start(identity)
                elif event.type == agents_stt.SpeechEventType.INTERIM_TRANSCRIPT:
                    self._on_speech_start(identity)
                    self._on_interim(identity, event.alternatives[0].text if event.alternatives else "")
                elif event.type == agents_stt.SpeechEventType.FINAL_TRANSCRIPT:
                    text = event.alternatives[0].text.strip() if event.alternatives else ""
                    if text:
                        self._on_speech_start(identity)
                        self._on_words(identity, name, text)
                elif event.type == agents_stt.SpeechEventType.END_OF_SPEECH:
                    self._on_utterance_end(identity, name)
        except asyncio.CancelledError:
            raise
        except Exception:
            logger.exception("Stopped hearing %s in '%s'", name, self.room_name)
        finally:
            feeding.cancel()
            with contextlib.suppress(Exception):
                await recognizer.aclose()
            with contextlib.suppress(Exception):
                await audio.aclose()

    def _on_speech_start(self, identity: str) -> None:
        ear = self._ears.get(identity)
        if ear and ear.started is None:
            ear.started = time.monotonic()

    def _on_interim(self, identity: str, text: str) -> None:
        """
        Someone is mid-sentence. The NPC the rules say they are speaking to turns to them already; if it is
        talking, it stops (or holds its answer) and listens.
        """
        hearers = self._hearers(identity)
        if not hearers or not text.strip():
            return
        ear = self._ears.get(identity)
        now = time.monotonic()
        decision = self.decide(identity, text, ear.started if ear and ear.started else now - 1.0, now)
        session = self.npcs.get(decision.addressee) if decision.addressee else None
        if session is None:
            return
        echo = any(hearer.mind.is_echo(text) for hearer in hearers)
        if not echo:
            session.turn_to(identity)
        if session.replying and len(text.split()) >= BARGE_IN_WORDS and not echo:
            logger.info("%s is interrupted by %s", session.persona.name, identity)
            session.interrupt()

    def _on_words(self, identity: str, name: str, text: str) -> None:
        ear = self._ears.get(identity)
        if not ear:
            return
        ear.pending.append(text)
        # Normally "they stopped speaking" follows. If it doesn't, don't sit on the words forever.
        if ear.flush_handle:
            ear.flush_handle.cancel()
        ear.flush_handle = asyncio.get_running_loop().call_later(UTTERANCE_TIMEOUT_S, self._on_utterance_end, identity, name)

    def _on_utterance_end(self, identity: str, name: str) -> None:
        ear = self._ears.get(identity)
        if not ear or not ear.pending:
            if ear:
                ear.started = None
            return
        if ear.flush_handle:
            ear.flush_handle.cancel()
            ear.flush_handle = None
        text, ear.pending = " ".join(ear.pending), []
        ended = time.monotonic()
        started, ear.started = ear.started if ear.started is not None else ended - 1.0, None

        task = asyncio.create_task(self.take_line(identity, name, text, started, ended), name=f"line-{identity}")
        self._lines.add(task)
        task.add_done_callback(self._line_done)

    def _line_done(self, task: asyncio.Task) -> None:
        self._lines.discard(task)
        if not task.cancelled() and task.exception():
            logger.error("A line was lost", exc_info=task.exception())

    # ---- Whom a line is for

    def _hearers(self, identity: str) -> list[NpcSession]:
        return [session for session in self.npcs.values() if session.hears(identity)]

    def gaze_of(self, identity: str, started: float, ended: float) -> Gaze:
        """Where a player looked while saying a line that we heard from `started` to `ended`."""
        track = self._gaze.get(identity)
        if track:
            delay = addressing.HEARING_DELAY_S
            gaze = addressing.summarize(track, started - delay, ended - delay)
            if gaze.samples:
                return gaze
        # No history from this game server: what it last said about who is looked at.
        return addressing.gaze_from_flags(session.id for session in self._hearers(identity) if session.listeners[identity].looking)

    def decide(self, identity: str, text: str, started: float, ended: float) -> Decision:
        """Whom a line is for, by the rules alone."""
        candidates = [
            Candidate(
                npc_id=session.id,
                names=frozenset(session.persona.name_words()),
                keywords=session.persona.keyword_words(),
                alone=len(session.listeners) == 1,
                partner=session.mind.in_conversation_with(identity),
            )
            for session in self._hearers(identity)
        ]
        return addressing.decide(text, candidates, self.gaze_of(identity, started, ended))

    async def take_line(self, identity: str, name: str, text: str, started: float, ended: float) -> Decision | None:
        """A finished line from a player: decides whom it's for and gives it to every NPC that heard it."""
        hearers = self._hearers(identity)
        if not hearers:
            # Walked out of earshot mid-sentence: not heard.
            return None
        if any(session.mind.is_echo(text) for session in hearers):
            logger.info("Ignoring an NPC's own voice coming back through %s's microphone", name)
            return None

        gaze = self.gaze_of(identity, started, ended)
        decision = self.decide(identity, text, started, ended)
        record = {
            "room": self.room_name,
            "speaker": identity,
            "text": text,
            "heard_by": [session.id for session in hearers],
            "gaze": {"clear": _rounded(gaze.clear), "loose": _rounded(gaze.loose), "switched_to": gaze.switched_to, "samples": gaze.samples},
            "rule": decision.rule,
        }

        self._last_line_at = ended
        self.stats["lines"] += 1
        self.by_rule[decision.rule] = self.by_rule.get(decision.rule, 0) + 1

        # The fast model's word on the line: whom it was for, when the rules couldn't tell, and whether it is an
        # attempt to sway the NPC it was said to. One call does both (Part 0).
        assessment: asyncio.Future | None = None
        if decision.ambiguous:
            began = time.monotonic()
            assessed = await self._assess(name, text, hearers, gaze, said_to=None)
            answer = assessed.addressee if assessed else "unsure"
            record |= {"model": answer, "model_ms": round((time.monotonic() - began) * 1000)}
            self.stats["model_decided"] += 1
            decision = Decision(answer if answer in self.npcs else None, "model", between=decision.between)
            if assessed and decision.addressee:
                assessment = asyncio.ensure_future(_already(assessed))
        elif decision.addressee and self._triage:
            spoken_to = self.npcs.get(decision.addressee)
            if spoken_to and not spoken_to.mind.refuses(identity):
                # The NPC's pause before it answers is running already; this runs inside it.
                assessment = asyncio.ensure_future(self._assess(name, text, hearers, gaze, said_to=decision.addressee))
                self._lines.add(assessment)
                assessment.add_done_callback(self._lines.discard)

        record["addressee"] = decision.addressee
        lines_log.info(json.dumps(record, ensure_ascii=False))

        for session in hearers:
            if self.npcs.get(session.id) is session:
                if session.id == decision.addressee:
                    session.hear(identity, name, text, addressed=True, heard_at=ended, assessment=assessment)
                else:
                    session.hear(identity, name, text, addressed=False, heard_at=ended)
        return decision

    async def _assess(self, speaker: str, text: str, hearers: list[NpcSession], gaze: Gaze, *, said_to: str | None) -> Assessment | None:
        """The fast model's reading of a line. None when there is no such model, or it fails or is too slow."""
        if not self._triage:
            return None
        began = time.monotonic()
        # What was said nearby, from the NPC that has heard the most of it.
        recent = max((session.mind for session in hearers), key=lambda mind: len(mind.lines)).said_lines()[-6:]
        # The attempt already going on: with the NPC spoken to, or else with whichever NPC here has one.
        told = [self.npcs[said_to]] if said_to in self.npcs else hearers
        under_way = next((words for words in (session.under_way() for session in told) if words), None)
        try:
            assessed = await asyncio.wait_for(
                self._triage.assess(
                    speaker=speaker,
                    line=text,
                    npcs=[(session.id, session.persona.name, session.persona.role) for session in hearers],
                    gaze=_gaze_in_words(gaze, {session.id: session.persona.name for session in hearers}),
                    recent=[f"{line.speaker}: {line.text}" for line in recent],
                    said_to=said_to,
                    under_way=under_way,
                ),
                TRIAGE_TIMEOUT_S,
            )
        except asyncio.CancelledError:
            raise
        except Exception as error:
            self.stats["assess_failed"] += 1
            logger.warning("The fast model gave no word on a line (%s); it is taken as %s.", type(error).__name__, "ordinary" if said_to else "overheard")
            return None
        self.stats["assessed"] += 1
        self.stats["assess_ms"] += (time.monotonic() - began) * 1000
        return assessed


async def _already(value):
    return value


def _rounded(shares: dict[str, float]) -> dict[str, float]:
    return {npc: round(share, 2) for npc, share in shares.items()}


def _gaze_in_words(gaze: Gaze, names: dict[str, str]) -> str:
    if not gaze.loose:
        return "at none of the NPCs."
    parts = [
        f"{names.get(npc, npc)} ({npc}) was near the centre of their view {share:.0%} of the time"
        + (f", squarely {gaze.clear[npc]:.0%}" if gaze.clear.get(npc) else "")
        for npc, share in sorted(gaze.loose.items(), key=lambda item: -item[1])
    ]
    return "; ".join(parts) + "."
