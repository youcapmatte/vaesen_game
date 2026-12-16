"""One NPC in one world instance: in the voice room as a participant of its own, with a mind and a voice.

    a line the instance heard near the NPC -> the NPC's mind -> Claude -> ElevenLabs -> the room

The game plays the NPC's voice from the NPC's character, like any player's (identity "npc-{id}"). The NPC doesn't
listen to the room itself: the instance (instance.py) hears each player once, decides whom each line is for, and gives
it to every NPC that was in earshot, as said to it or as overheard.

Besides speaking, an NPC can act (hand something over, leave, refuse to talk), give itself away to a sharp-eyed
listener, and speak first (Docs/NPC-Dialogue-Requirements.md, Parts 6 to 8). What it does in the world is only
proposed here: the game server checks it and carries it out.
"""

from __future__ import annotations

import asyncio
import contextlib
import dataclasses
import json
import logging
import random
import time
from collections import deque
from collections.abc import Awaitable, Callable
from dataclasses import dataclass, field

import aiohttp
from livekit import api, rtc
from livekit.plugins import elevenlabs

from npc_director import attempts, rules, voice
from npc_director.attempts import Assessment, Attempts
from npc_director.claude import MemoryWriter, NpcModel, RevealCheck
from npc_director.config import Config
from npc_director.knowledge import Knowledge, PlayState, trust_from_attitude
from npc_director.mind import CONVERSATION_SECONDS, REFUSE_SECONDS, Activity, Holding, Mind, ReplyParser, SentenceBuffer
from npc_director.persona import Persona
from npc_director.rules import Modifiers, RuleSet, VaesenRules

logger = logging.getLogger("npc-director.npc")
# One line of JSON for every attempt that was checked or repeated, and for everything an NPC did.
attempts_log = logging.getLogger("npc-director.attempts")
actions_log = logging.getLogger("npc-director.actions")

IDENTITY_PREFIX = "npc-"

# After the end of a line said to the NPC, it waits this long before answering, so it answers the whole of what was
# said. Deciding whom the line was for, and whether it is an attempt, happens inside this pause.
REPLY_PAUSE_S = 0.6
# How long the answer waits for the fast model's word on the line, from when the line ended. Past it, the line is
# answered as an ordinary one. Measured 2026-12-01: the fast model takes 0.65 to 0.75 s, so it usually costs a
# tenth of a second beyond the pause; this keeps a slow call from costing more than 0.4 s.
ASSESS_TIMEOUT_S = 1.0
# How long the check of what a reply revealed may take before it is given up (seconds). It is off the speaking path.
REVEAL_CHECK_TIMEOUT_S = 8.0
# How long nothing must have been said before an NPC of a case writes down what it remembers of the talk (seconds).
MEMORY_IDLE_S = 75.0
# How long writing a memory may take before it is given up (seconds).
MEMORY_TIMEOUT_S = 12.0
# How many of the NPC's latest sentences each answer to the game server repeats, for subtitles. Reports come twice a
# second, so a few is plenty; repeating them means a lost report loses no subtitle.
SUBTITLES_KEPT = 6
# The same for what it does and for what listeners notice.
ACTIONS_KEPT = 8
# For this long the NPC stays turned to someone the rules say is speaking to it, before their line has ended.
TURN_SECONDS = 4.0

# Speaking first (Part 8). No more than one unprompted line to the same person within this time.
UNPROMPTED_GAP_S = 120.0
# Someone back within this time hasn't been away: no new greeting.
SCENE_GAP_S = 300.0
# Stepping out of earshot and back in within this time is not arriving.
EDGE_SECONDS = 30.0


@dataclass
class Listener:
    """A player the game server says is within the NPC's earshot."""

    identity: str
    looking: bool = False
    distance: float = 0.0
    # The character's abilities, as the rule set names them ("empathy", "manipulation"). Empty: an average person.
    abilities: dict[str, int] = field(default_factory=dict)


@dataclass
class Wait:
    """
    How long a player waited for an answer, in seconds from when their line was heard to have ended (speech-to-text
    says so about a third of a second after they actually stop).
    """

    decided: float  # whom the line was for
    assessed: float | None = None  # the fast model's word on the line
    first_words: float | None = None  # Claude's first words
    first_sound: float | None = None  # the first sound into the room


class NpcSession:
    def __init__(
        self,
        persona: Persona,
        room_name: str,
        config: Config,
        http: aiohttp.ClientSession,
        model: NpcModel,
        rules: RuleSet | None = None,
        rng: random.Random | None = None,
        reveal_check: RevealCheck | None = None,
        memory_writer: MemoryWriter | None = None,
    ) -> None:
        self.persona = persona
        self.room_name = room_name
        self.mind = Mind(persona)
        self.attempts = Attempts()
        self.state = "idle"  # idle | thinking | speaking
        self.mood = "neutral"
        self.last_report = time.monotonic()
        # The wait before the NPC's latest answer.
        self.last_wait: Wait | None = None

        self._config = config
        self._model = model
        self._rules: RuleSet = rules or VaesenRules()
        self._rng = rng or random.Random()
        # For an NPC of a case: where its context pack comes from, and the checks each person has passed with it.
        self._knowledge = Knowledge(http, config.api_url, config.api_token, key=config.api_key) if persona.case is not None else None
        self._rolls: dict[str, set[str]] = {}
        # Reads what the NPC said for the facts it stated, after it has spoken (KB-121). Made when first needed.
        self._reveal_check = reveal_check
        self._reveal_tasks: set[asyncio.Task] = set()
        # For an NPC of a case: how it stood with each investigator when the engine last heard (attitude, rolls), so
        # only changes are sent; and up to when its talk has been turned into memories.
        self._saved_standing: dict[str, tuple[int, frozenset[str]]] = {}
        self._memory_writer = memory_writer
        self._remembered_until = self.mind.now()
        self._room = rtc.Room()
        self._tts = elevenlabs.TTS(
            voice_id=persona.voice.voice_id,
            model=config.tts_model,
            api_key=config.eleven_api_key,
            http_session=http,
        )
        self._source = rtc.AudioSource(self._tts.sample_rate, 1, queue_size_ms=2000)
        self._listeners: dict[str, Listener] = {}
        self._names: dict[str, str] = {}
        self._reply: asyncio.Task | None = None
        # What the NPC has just said, a sentence at a time, each numbered: the game shows them as subtitles. Numbers
        # start at the clock so they keep rising when the director is restarted. An empty sentence: it was cut off.
        self._subtitles: deque[tuple[int, str]] = deque(maxlen=SUBTITLES_KEPT)
        # What it does in the world, for the game server to check and carry out, and what single listeners notice.
        self._actions: deque[dict] = deque(maxlen=ACTIONS_KEPT)
        self._notices: deque[dict] = deque(maxlen=ACTIONS_KEPT)
        self._number = int(time.time() * 1000)
        # Actions the game server hasn't answered yet: number to (thing, to whom).
        self._awaiting: dict[int, tuple[str, str]] = {}
        # Things timed to the NPC's speech that haven't happened yet (subtitles, actions).
        self._due: set[asyncio.TimerHandle] = set()
        self._turned: tuple[str, float] | None = None
        self._left = False
        # When the NPC last spoke unprompted to each person, and when it last greeted them.
        self._unprompted: dict[str, float] = {}
        self._greeted: dict[str, float] = {}

    @property
    def id(self) -> str:
        return self.persona.id

    @property
    def identity(self) -> str:
        return IDENTITY_PREFIX + self.persona.id

    @property
    def listeners(self) -> dict[str, Listener]:
        return self._listeners

    @property
    def subtitles(self) -> list[tuple[int, str]]:
        """The NPC's latest sentences as (number, text), oldest first, from the moment each begins to sound."""
        return list(self._subtitles)

    @property
    def actions(self) -> list[dict]:
        """What the NPC has just done that the game server must check and carry out, numbered like the subtitles."""
        return list(self._actions)

    @property
    def notices(self) -> list[dict]:
        """What single listeners have just noticed about the NPC: {"n", "to", "text"}. For that player alone."""
        return list(self._notices)

    @property
    def replying(self) -> bool:
        return self._reply is not None and not self._reply.done()

    @property
    def attending(self) -> str | None:
        """
        Whom the NPC is turned to: whoever is speaking to it or last did, while they're still near and the talk is
        alive. The game pauses the NPC's work for as long as this is someone (Docs/NPC-Affordances.md, step 3), so a
        talk that has gone quiet for CONVERSATION_SECONDS is over, even with them still standing there.
        """
        if self._turned and time.monotonic() <= self._turned[1] and self._turned[0] in self._listeners:
            return self._turned[0]
        if self._left:
            return None
        speaker = self.mind.last_addressed_by()
        if speaker not in self._listeners:
            return None
        last = self.mind.last_talk_with(speaker)
        if self.replying or (last is not None and self.mind.now() - last <= CONVERSATION_SECONDS):
            return speaker
        return None

    async def start(self) -> None:
        token = (
            api.AccessToken(self._config.livekit_api_key, self._config.livekit_api_secret)
            .with_identity(self.identity)
            .with_name(self.persona.name)
            .with_grants(api.VideoGrants(room_join=True, room=self.room_name, can_publish=True, can_subscribe=False))
            .to_jwt()
        )
        # The NPC only speaks into the room. Hearing is the instance's.
        await self._room.connect(self._config.livekit_url, token, rtc.RoomOptions(auto_subscribe=False))
        track = rtc.LocalAudioTrack.create_audio_track("voice", self._source)
        await self._room.local_participant.publish_track(track, rtc.TrackPublishOptions(source=rtc.TrackSource.SOURCE_MICROPHONE))
        logger.info("%s (%s) is in voice room '%s'", self.persona.name, self.identity, self.room_name)
        await self.load_standing()

    async def load_standing(self) -> None:
        """
        For an NPC of a case: takes up how it stood with everyone when this Society last played, so that nobody it
        has met is a stranger again because the director was restarted.
        """
        if self._knowledge is None or self.persona.case is None:
            return
        standing = await self._knowledge.standing(self.persona.case)
        for identity, (attitude, rolls) in (standing or {}).items():
            self.mind.attitudes[identity] = max(-2, min(2, attitude))
            self._rolls[identity] = set(rolls)
            self._saved_standing[identity] = (self.mind.attitudes[identity], frozenset(rolls))
        if standing:
            logger.info("%s remembers how it stands with %d people", self.persona.name, len(standing))

    def _note_standing(self, identity: str | None) -> None:
        """Sends the engine how the NPC now stands with this person, if that has changed. Never holds a reply up."""
        if identity is None or self._knowledge is None or self.persona.case is None:
            return
        now = (self.mind.attitude_to(identity), frozenset(self._rolls.get(identity, ())))
        if self._saved_standing.get(identity) == now:
            return
        task = asyncio.create_task(self.save_standing(identity), name=f"standing-{self.persona.id}")
        self._reveal_tasks.add(task)
        task.add_done_callback(self._reveal_tasks.discard)

    async def save_standing(self, identity: str) -> None:
        if self._knowledge is None or self.persona.case is None:
            return
        attitude, rolls = self.mind.attitude_to(identity), frozenset(self._rolls.get(identity, ()))
        try:
            kept = await self._knowledge.save_standing(self.persona.case, identity, attitude, rolls)
        except Exception as error:  # Never the conversation's problem.
            logger.error("Standing of %s not saved (%s: %s)", self.persona.name, type(error).__name__, error)
            return
        if kept is None:
            return
        # The engine's word is the truth: it lets trust rise one step an in-world day at most.
        self.mind.attitudes[identity] = max(-2, min(2, kept))
        self._saved_standing[identity] = (self.mind.attitudes[identity], rolls)

    def _note_memories(self) -> None:
        """Starts writing down what the NPC remembers of a talk that has gone quiet. Runs beside everything else."""
        if self._knowledge is None or self.persona.case is None or self.replying:
            return
        last = self.mind.lines[-1].at if self.mind.lines else 0.0
        if last <= self._remembered_until or self.mind.now() - last < MEMORY_IDLE_S:
            return
        since, self._remembered_until = self._remembered_until, self.mind.now()
        task = asyncio.create_task(self.write_memories(since), name=f"memories-{self.persona.id}")
        self._reveal_tasks.add(task)
        task.add_done_callback(self._reveal_tasks.discard)

    async def write_memories(self, since: float) -> int:
        """
        Turns what has been said since `since` into one to three memories and saves them in the Society's run of the
        case. Returns how many were saved. A failure saves nothing and is only logged.
        """
        if self._knowledge is None or self.persona.case is None:
            return 0
        talk, names = self.mind.talk_since(since)
        if not talk:
            return 0
        try:
            if self._memory_writer is None:
                self._memory_writer = MemoryWriter()
            memories = await asyncio.wait_for(self._memory_writer.recall(self.persona.name, talk, names), timeout=MEMORY_TIMEOUT_S)
            if memories and await self._knowledge.remember(self.persona.case, memories):
                logger.info("%s will remember: %s", self.persona.name, " / ".join(text for _, text in memories))
                return len(memories)
        except Exception as error:
            logger.error("Memories of %s not written (%s: %s)", self.persona.name, type(error).__name__, error)
        return 0

    async def close(self) -> None:
        self.interrupt()
        # What has not been written down yet is, before the NPC goes: the director may be stopping for the night.
        with contextlib.suppress(Exception):
            since, self._remembered_until = self._remembered_until, self.mind.now()
            await self.write_memories(since)
        with contextlib.suppress(Exception):
            await self._room.disconnect()
        with contextlib.suppress(Exception):
            await self._source.aclose()
        logger.info("%s left voice room '%s'", self.persona.name, self.room_name)

    # ---- What the game server reports

    def update_earshot(self, listeners: list[Listener]) -> list[tuple[str, float | None]]:
        """
        The game server's word on who is within earshot right now. Returns who has just arrived, with how long they
        were away (None: never seen before).
        """
        now = time.monotonic()
        self.last_report = now
        before = self._listeners
        self._listeners = {listener.identity: listener for listener in listeners if not listener.identity.startswith(IDENTITY_PREFIX)}
        self._note_memories()

        arrived: list[tuple[str, float | None]] = []
        for identity in self._listeners:
            if identity not in before:
                seen = self.mind.seen.get(identity)
                away = None if seen is None else now - seen
                if away is None or away >= EDGE_SECONDS:
                    arrived.append((identity, away))
            self.mind.seen[identity] = now
        return arrived

    def take_holdings(self, holds: list[Holding]) -> None:
        """What the NPC has with it, as the game server sees it."""
        self.mind.holds = tuple(holds)

    def take_activity(self, activity: Activity, server_now: float | None) -> None:
        """
        What the NPC is doing, as the game server sees it. Its record is on the server's clock (`server_now` is that
        clock now) and is put on the mind's. A report without a record keeps the last one: the server only sends it
        while someone can hear the NPC.
        """
        offset = self.mind.now() - server_now if server_now is not None else 0.0
        if activity.record is None:
            record = self.mind.activity.record if self.mind.activity else ()
        else:
            record = tuple((at + offset, what) for at, what in activity.record)
        self.mind.activity = dataclasses.replace(activity, record=record)

    def note_time_away(self, identity: str, name: str, away: float | None) -> None:
        """Someone has come back (or for the first time): the NPC is told what it did meanwhile. No AI call."""
        done = self.mind.done_since(name, None if away is None else self.mind.now() - away)
        if done:
            self.mind.note(done)

    def take_results(self, results: list[tuple[int, bool, str]]) -> None:
        """What became of the things the NPC did: the game server carried each out, or refused it and says why."""
        for number, done, why in results:
            waiting = self._awaiting.pop(number, None)
            if waiting is None:
                continue
            thing, name = waiting
            actions_log.info(json.dumps({"npc": self.id, "n": number, "done": done, "why": why}, ensure_ascii=False))
            if done:
                self.mind.note(f"You handed {thing} to {name}.")
            else:
                # Never shown to anyone. The NPC covers for it in its own words when it next speaks.
                self.mind.note(f"You meant to hand {thing} to {name}, but couldn't: {why or 'it wasn’t possible'}. If it comes up, cover for it as yourself.")

    def hears(self, identity: str) -> bool:
        return identity in self._listeners

    def turn_to(self, identity: str) -> None:
        """Someone is, by the rules, speaking to the NPC right now: it turns to them before they have finished."""
        if identity in self._listeners and not self.mind.refuses(identity):
            self._turned = (identity, time.monotonic() + TURN_SECONDS)

    # ---- What players say

    def hear(
        self,
        identity: str,
        name: str,
        text: str,
        *,
        addressed: bool,
        heard_at: float,
        assessment: Awaitable[Assessment | None] | None = None,
    ) -> None:
        """
        Something a player said in earshot, already decided to be for this NPC or not. Said to it, the NPC answers;
        otherwise it only remembers. `heard_at` is when the line was heard to have ended. `assessment` is the fast
        model's word on the line, still on its way: whether it is an attempt to sway the NPC.
        """
        self._names[identity] = name
        if addressed and self.mind.refuses(identity):
            self.mind.hear(identity, name, text, addressed=True, ignored=True)
            logger.info("%s ignores %s: %s", self.persona.name, name, text)
            return
        self.mind.hear(identity, name, text, addressed=addressed)
        logger.info("%s hears %s (%s): %s", self.persona.name, name, "to it" if addressed else "overheard", text)
        if addressed:
            self._left = False
            self.interrupt()
            self._reply = asyncio.create_task(self._answer(identity, name, text, heard_at, assessment), name=f"reply-{self.persona.id}")

    def interrupt(self) -> None:
        """Stops the NPC mid-answer (or before it has begun). It remembers only what it got out."""
        if self._reply and not self._reply.done():
            self._reply.cancel()
        self._reply = None

    # ---- Speaking first

    def opening(self, identity: str, name: str, away: float | None) -> tuple[str, float, str] | None:
        """
        Whether someone arriving gives the NPC a reason to speak first: what kind (errand, recognition or passing),
        how likely this NPC is to take it, and what its mind is told. None when it must hold its tongue.
        """
        now = time.monotonic()
        if self.replying or self.mind.refuses(identity) or now - self._unprompted.get(identity, float("-inf")) < UNPROMPTED_GAP_S:
            return None
        who = f"{name} comes within earshot"
        ending = "They have not said anything to you. If you, being who you are, would say something to them unprompted, say it, briefly; otherwise reply [silent]."

        pending = self.mind.open_requests(identity)
        if pending:
            minutes = max(1, round((now - pending[-1].at) / 60))
            return "errand", 1.0, f"{who} again. About {minutes} min ago they agreed to: {pending[-1].what}. You don't know yet whether it's done. {ending}"

        # A greeting at most once a scene: someone who was just here isn't greeted again.
        greeted = self._greeted.get(identity)
        if greeted is not None and now - greeted < SCENE_GAP_S:
            return None
        if self.mind.spoke_with(identity):
            minutes = max(1, round((away or 0.0) / 60))
            return "recognition", min(1.0, self.persona.forwardness + 0.25), f"{who} again; you spoke with them about {minutes} min ago. {ending}"
        return "passing", self.persona.forwardness, f"{who}. You have not spoken with them before. {ending}"

    def let_pass(self, identity: str) -> None:
        """An opening the NPC didn't take: it doesn't greet that person later in the same scene either."""
        self._greeted[identity] = time.monotonic()

    def speak_first(self, identity: str, name: str, kind: str, told: str) -> None:
        """Takes an opening (see `opening`). Claude still decides whether anything is said, and what."""
        now = time.monotonic()
        self._names[identity] = name
        self._unprompted[identity] = now
        self._greeted[identity] = now
        self.mind.note(told)
        logger.info("%s may speak first to %s (%s)", self.persona.name, name, kind)
        self._reply = asyncio.create_task(self._answer(identity, name, "", now, None, unprompted=True), name=f"first-{self.persona.id}")

    # ---- Attempts on the NPC

    def under_way(self) -> str | None:
        """The attempt going on with this NPC, in words, for the fast model."""
        attempt = self.attempts.current
        if attempt is None or time.monotonic() - attempt.at > attempts.ATTEMPT_SECONDS:
            return None
        said = " / ".join(attempt.lines[-4:])
        return f"{attempt.kind}, wanting: {attempt.ask}. Said for it so far: {said}"

    def _take_assessment(self, identity: str, name: str, text: str, assessment: Assessment) -> None:
        """Follows the attempt this line belongs to, makes the check if one is due, and tells the mind the outcome."""
        due = self.attempts.take(identity, text, assessment, time.monotonic())
        if due is None:
            return
        attempt = due.attempt
        record: dict = {"npc": self.id, "speaker": identity, "kind": attempt.kind, "ask": attempt.ask, "lines": attempt.lines[-6:], "quality": assessment.quality}

        if due.repeat:
            self.mind.note(attempts.repeated(name, attempt.repetitions))
            attempts_log.info(json.dumps(record | {"repeat": attempt.repetitions}, ensure_ascii=False))
            return
        if not due.check:
            # Still working up to it: nothing to check yet.
            return

        modifiers = Modifiers(
            quality=assessment.quality,
            size=attempt.size,
            attitude=self.mind.attitude_to(identity),
            new_argument=due.new_argument,
            repetitions=attempt.repetitions,
        )
        # The speaker first, then everyone else who argued for it and is still here.
        arguing = [identity, *[other for other in attempt.speakers if other != identity and other in self._listeners]]
        abilities = [self._listeners[one].abilities if one in self._listeners else {} for one in arguing]
        check = self._rules.attempt(attempt.kind, abilities, modifiers)
        attempt.result = check.degree
        if check.degree in (rules.SUCCESS, rules.STRONG):
            # A passed check is a fact of the conversation: the engine may open what was waiting for it.
            skill = getattr(self._rules, "SKILLS", {}).get(attempt.kind, ("manipulation",))[0]
            self._rolls.setdefault(identity, set()).add(skill)
        self.mind.note(attempts.instruction(name, attempt.kind, attempt.ask, check.degree))
        self.mind.shift_attitude(identity, attempts.attitude_change(attempt.kind, check.degree))
        attempts_log.info(
            json.dumps(
                record | {"check": attempt.checks, "size": attempt.size, "used": check.used, "parts": check.parts, "score": check.score, "result": check.degree},
                ensure_ascii=False,
            )
        )

    # ---- What it knows

    def play_state(self, identity: str | None) -> PlayState:
        """The state of play with this person, as the engine reads it."""
        if identity is None:
            return PlayState()
        return PlayState(trust=trust_from_attitude(self.mind.attitude_to(identity)), rolls=frozenset(self._rolls.get(identity, ())))

    async def take_pack(self, identity: str | None = None) -> bool:
        """
        Gets the pack for speaking with this person and gives it to the mind. True if the NPC may speak: it has a
        pack, or it is not an NPC of a case. A pack already fetched for the same state of play is reused.
        """
        if self._knowledge is None or self.persona.case is None:
            return True
        pack = await self._knowledge.pack(self.persona.case, self.play_state(identity))
        if pack is None:
            return False
        self.mind.pack = pack
        return True

    def _note_reveals(self, said: str, identity: str | None) -> None:
        """Starts the reveal check for what was just said. It runs beside the conversation and never holds it up."""
        pack = self.mind.pack
        if self._knowledge is None or self.persona.case is None or pack is None or not pack.facts:
            return
        task = asyncio.create_task(self.check_reveals(said, self.play_state(identity)), name=f"reveals-{self.persona.id}")
        self._reveal_tasks.add(task)
        task.add_done_callback(self._reveal_tasks.discard)

    async def check_reveals(self, said: str, state: PlayState) -> list[str]:
        """
        Which facts of its pack the NPC stated, as a fast model reads the words, reported to the engine. Returns those
        newly recorded as discovered. A check that fails or is late records nothing and is only logged (KB-122).
        """
        pack = self.mind.pack
        if self._knowledge is None or self.persona.case is None or pack is None:
            return []
        try:
            if self._reveal_check is None:
                self._reveal_check = RevealCheck()
            stated = await asyncio.wait_for(self._reveal_check.stated(said, [(fact_id, text) for fact_id, _, text in pack.facts]), timeout=REVEAL_CHECK_TIMEOUT_S)
            if not stated:
                return []
            recorded = await self._knowledge.report_reveals(self.persona.case, state, stated)
            if recorded:
                logger.info("%s told %s: now in the players' ledger", self.persona.name, ", ".join(recorded))
            return recorded
        except Exception as error:  # Never the conversation's problem.
            logger.error("Reveal check for %s failed (%s: %s)", self.persona.name, type(error).__name__, error)
            return []

    def keyterms(self) -> list[str]:
        """Names and words speech-to-text should expect around this NPC."""
        return list(dict.fromkeys([*self.persona.speech_keyterms(), *(self.mind.pack.keywords if self.mind.pack else ())]))

    # ---- Doing things

    def _holding(self, wanted: str) -> Holding | None:
        wanted = wanted.strip().lower()
        if not wanted:
            return None
        for thing in self.mind.holds:
            if wanted in (thing.name.lower(), thing.id.lower()):
                return thing
        for thing in self.mind.holds:
            if wanted in thing.name.lower() or thing.name.lower() in wanted:
                return thing
        return None

    def _do(self, what: str, detail: str, to: str, name: str) -> None:
        """Something the NPC does, as its reply said it. The model can only pick from this list."""
        record = {"npc": self.id, "do": what, "detail": detail, "to": to}
        if what == "give":
            thing = self._holding(detail)
            if thing is None or thing.quest:
                why = "you don't have it with you" if thing is None else "it isn't yours to give away"
                self.mind.note(f"You meant to hand over {detail or 'something'}, but {why}. Cover for it as yourself.")
                actions_log.info(json.dumps(record | {"done": False, "why": why}, ensure_ascii=False))
                return
            self._number += 1
            self._actions.append({"n": self._number, "do": "give", "item": thing.id, "to": to})
            self._awaiting[self._number] = (thing.name, name)
            record |= {"n": self._number, "item": thing.id}
        elif what == "leave":
            self.mind.leave()
            self._left = True
            self._turned = None
        elif what == "refuse":
            try:
                seconds = float(detail) if detail else REFUSE_SECONDS
            except ValueError:
                seconds = REFUSE_SECONDS
            self.mind.refuse(to, seconds)
            self._left = True
            self._turned = None
        elif what == "tell":
            # Reading someone is passive: each listener's own ability decides whether they catch it.
            if not detail:
                return
            caught = [identity for identity, listener in self._listeners.items() if self._rules.notices(listener.abilities)]
            for identity in caught:
                self._number += 1
                self._notices.append({"n": self._number, "to": identity, "text": detail})
            record |= {"caught_by": caught, "missed_by": [identity for identity in self._listeners if identity not in caught]}
        elif what == "errand":
            if not detail:
                return
            self.mind.add_request(detail, to, name)
        elif what == "settled":
            settled = self.mind.settle(to, detail.lower())
            record |= {"errand": settled.what if settled else None}
        else:
            return
        actions_log.info(json.dumps(record, ensure_ascii=False))

    # ---- Speaking

    async def _answer(
        self,
        to: str,
        name: str,
        text: str,
        heard_at: float,
        assessment: Awaitable[Assessment | None] | None = None,
        *,
        unprompted: bool = False,
    ) -> None:
        """Waits a moment (more may be coming), asks Claude, and speaks the answer a sentence at a time."""
        spoken: list[str] = []
        current = ""
        parser = ReplyParser()
        wait = Wait(decided=time.monotonic() - heard_at)
        try:
            if not unprompted:
                # What deciding took comes out of the pause, not on top of it.
                await asyncio.sleep(max(0.0, REPLY_PAUSE_S - wait.decided))
            if assessment is not None:
                # The fast model's word on the line normally arrives within the pause. Late, the line is answered
                # as an ordinary one.
                left = ASSESS_TIMEOUT_S - (time.monotonic() - heard_at)
                assessed = None
                try:
                    assessed = await asyncio.wait_for(asyncio.shield(asyncio.ensure_future(assessment)), max(0.0, left))
                    wait.assessed = time.monotonic() - heard_at
                except asyncio.TimeoutError:
                    pass
                except asyncio.CancelledError:
                    raise
                except Exception as error:
                    logger.warning("No word on whether %s's line was an attempt (%s)", name, type(error).__name__)
                if assessed is not None:
                    self._take_assessment(to, name, text, assessed)
            if not self._listeners:
                # Nobody can hear it any more, so nothing is said and nothing is paid for (Docs/NPC-Affordances.md,
                # section 4). The line is remembered all the same.
                logger.info("%s doesn't answer %s: nobody is in earshot now", self.persona.name, name)
                return
            self.state = "thinking"
            if not await self.take_pack(to):
                # An NPC of a case says only what the engine has given it. With nothing given, it says nothing.
                logger.error("%s has no context pack and stays silent", self.persona.name)
                return
            sentences = SentenceBuffer()
            # What the NPC does, in the order its reply said it, waiting for the sentence it belongs to.
            doing: list[tuple[str, str]] = []

            def act() -> None:
                # Each thing happens as the sentence before it ends: "Here, take it." and the thing changes hands.
                for what, detail in doing:
                    self._after(max(0.0, self._source.queued_duration - 0.3), lambda what=what, detail=detail: self._do(what, detail, to, name))
                doing.clear()

            async def say(sentence: str, mood: str) -> None:
                nonlocal current
                current = sentence
                self.mood = mood
                self.state = "speaking"
                shown = False
                async for frame in self._synthesize(sentence, mood):
                    if wait.first_sound is None:
                        wait.first_sound = time.monotonic() - heard_at
                    if not shown:
                        # The sentence's sound starts once what's already queued has played.
                        shown = True
                        self._subtitle_after(self._source.queued_duration, sentence)
                    await self._source.capture_frame(frame)
                spoken.append(sentence)
                current = ""

            async def take(pieces: list) -> None:
                for piece in pieces:
                    for sentence in sentences.feed(piece.text):
                        await say(sentence, piece.mood)
                doing.extend(parser.take_directives())
                if doing and not sentences.unsaid:
                    act()

            async for chunk in self._model.stream_reply(self.mind):
                if wait.first_words is None:
                    wait.first_words = time.monotonic() - heard_at
                await take(parser.feed(chunk))
            await take(parser.flush())
            for sentence in sentences.flush():
                await say(sentence, parser.mood)
            act()

            # Everything is handed to the room; "said" is when it has been heard.
            await self._source.wait_for_playout()
            if spoken:
                self.mind.said(" ".join(spoken), parser.mood, to=None if self._left else to)
                self._note_reveals(" ".join(spoken), to)
                self._note_standing(to)
                logger.info("%s says [%s]: %s", self.persona.name, parser.mood, " ".join(spoken))
                if not unprompted:
                    self.last_wait = wait
                    logger.info(
                        "%s wait: decided %.0f ms, line assessed %s, first words %.0f ms, first sound %.0f ms after the line ended",
                        self.persona.name,
                        wait.decided * 1000,
                        f"{wait.assessed * 1000:.0f} ms" if wait.assessed is not None else "not in time" if assessment is not None else "no",
                        (wait.first_words or 0.0) * 1000,
                        (wait.first_sound or 0.0) * 1000,
                    )
            else:
                logger.info("%s stays silent", self.persona.name)
        except asyncio.CancelledError:
            # Cut off: what's queued isn't played, and the NPC remembers only what it got out.
            self._source.clear_queue()
            self._subtitle_cut_off()
            said = " ".join([*spoken, current]).strip()
            if said:
                self.mind.said(said, parser.mood, to=to, interrupted=True)
            raise
        except Exception:
            logger.exception("%s could not answer", self.persona.name)
        finally:
            self.state = "idle"

    def _after(self, delay: float, what: Callable[[], None]) -> None:
        """Does something once the speech queued so far has played that long. Cancelled if the NPC is cut off."""

        def run() -> None:
            self._due.discard(handle)
            what()

        handle = asyncio.get_running_loop().call_later(max(0.0, delay), run)
        self._due.add(handle)

    def _subtitle(self, text: str) -> None:
        self._number += 1
        self._subtitles.append((self._number, text))

    def _subtitle_after(self, delay: float, text: str) -> None:
        self._after(delay, lambda: self._subtitle(text))

    def _subtitle_cut_off(self) -> None:
        """Sentences not yet heard are never shown, what the NPC hadn't got to isn't done, and the line on screen goes."""
        for handle in self._due:
            handle.cancel()
        self._due.clear()
        if self._subtitles and self._subtitles[-1][1]:
            self._subtitle("")

    async def _synthesize(self, text: str, mood: str):
        how = voice.delivery(self.persona.voice, mood)
        self._tts.update_options(
            voice_settings=elevenlabs.VoiceSettings(stability=how.stability, similarity_boost=how.similarity, style=how.style, speed=how.speed)
        )
        if voice.takes_audio_tags(self._config.tts_model) and (tag := voice.audio_tag(mood)):
            text = f"{tag} {text}"
        async with self._tts.synthesize(text) as stream:
            async for audio in stream:
                yield audio.frame
