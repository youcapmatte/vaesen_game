"""An NPC's mind: what it has heard, who is talking to it, and what Claude is asked.

Nothing in here talks to a service, so all of it can be tested as it is. The rules it holds (Docs/NPC-Dialogue.md):

- Hearing is not being addressed. Everything said in earshot is remembered; only what's said *to* the NPC is answered.
- When in doubt, stay silent. Claude gets the last word on that too: it may answer [silent].
- What the NPC says carries a mood, which shapes the voice.
"""

from __future__ import annotations

import re
import time
from collections.abc import Callable
from dataclasses import dataclass, field

from npc_director.knowledge import Pack
from npc_director.persona import Persona

# The moods a reply can be spoken in. Claude picks one per reply (or changes within it); voice.py turns it into how
# the voice sounds, and the game gets it too.
MOODS = ("neutral", "warm", "amused", "wary", "afraid", "angry", "sad", "hushed", "urgent")
SILENT = "silent"

# After the NPC answers someone, what they say next is taken as said to it for this long, if nobody else is near.
CONVERSATION_SECONDS = 25.0
# How far back the NPC's own words are compared with what a microphone picked up (see is_echo).
ECHO_SECONDS = 12.0
# How much of the conversation Claude is shown.
MAX_LINES = 60
# How long an NPC that refuses to talk to someone keeps it up, unless it says otherwise (seconds), and at most.
REFUSE_SECONDS = 120.0
MAX_REFUSE_SECONDS = 900.0

# [mood], or something the NPC does: [leave], [give: lamp oil]. Never spoken.
_TAG = re.compile(r"\[([a-zA-Z]{2,12})(?::[ \t]*([^\]\n]{0,200}))?\]")
# A tag still being written is held back; this is as long as one can get.
_TAG_HOLD = 220
# What an NPC can do besides speak (Docs/NPC-Dialogue-Requirements.md, Parts 6 to 8). New ones are added here and
# in NpcSession; the model cannot invent one.
DIRECTIVES = ("give", "leave", "refuse", "tell", "errand", "settled")
_WORD = re.compile(r"[\w']+", re.UNICODE)


def words(text: str) -> list[str]:
    return [word.lower() for word in _WORD.findall(text)]


@dataclass
class Line:
    """One thing in the conversation, as the NPC knows it."""

    speaker_id: str | None  # None: the NPC itself
    speaker: str
    text: str
    addressed: bool = False
    mood: str = "neutral"
    interrupted: bool = False
    at: float = 0.0
    # "say": something said aloud. "note": something only the NPC knows (what came of an attempt, what it did).
    kind: str = "say"
    # Said to the NPC while it was refusing to talk to the speaker.
    ignored: bool = False


@dataclass(frozen=True)
class Holding:
    """Something the NPC has with it, as the game server reports it."""

    id: str
    name: str
    count: int = 1
    # The case forbids giving it away.
    quest: bool = False


@dataclass(frozen=True)
class Activity:
    """
    What an NPC with a routine is doing, as the game server reports it (Docs/NPC-Affordances.md, sections 3 and 4).
    The server owns these facts: the NPC is never told it did something it didn't.
    """

    now: str = ""
    walking: bool = False
    # Put down for a conversation.
    paused: bool = False
    next: str = ""
    # The piles around it: (name, how many, room for how many).
    around: tuple[tuple[str, int, int], ...] = ()
    # What it did lately, oldest first: (when, on the mind's clock; what, "took a book from the pile"). None only as
    # read from a report that left it out.
    record: tuple[tuple[float, str], ...] | None = ()


# How many kinds of thing done one "while you were away" names, the most frequent first.
AWAY_KINDS = 6


@dataclass
class Request:
    """Something the NPC asked for and someone agreed to do."""

    what: str
    who: str
    name: str
    at: float
    # open, done, refused or abandoned.
    state: str = "open"


@dataclass
class Mind:
    persona: Persona
    now: Callable[[], float] = time.monotonic
    lines: list[Line] = field(default_factory=list)
    # Whoever the NPC last answered, and until when what they say is taken as a continuation.
    partner_id: str | None = None
    partner_until: float = 0.0
    # How the NPC feels about each person it has dealt with, -2 to 2; the persona's attitude for anyone else.
    attitudes: dict[str, int] = field(default_factory=dict)
    # Whom the NPC is refusing to talk to, and until when.
    refusing: dict[str, float] = field(default_factory=dict)
    # What it has with it.
    holds: tuple[Holding, ...] = ()
    requests: list[Request] = field(default_factory=list)
    # When each person was last within earshot.
    seen: dict[str, float] = field(default_factory=dict)
    # For an NPC of a case: what it knows and may say now, from the mystery engine.
    pack: Pack | None = None
    # For an NPC with a routine: what it is doing. None: the game server doesn't say.
    activity: Activity | None = None

    def is_addressed(self, speaker_id: str, text: str, *, looking: bool, alone: bool) -> bool:
        """Whether a line was said to the NPC. Cheap signals only; Claude can still decline with [silent]."""
        if looking:
            return True
        said = set(words(text))
        if any(name in said for name in self.persona.name_words()):
            return True
        # Mid-conversation, with nobody else to talk to: they needn't keep staring at the NPC.
        return alone and speaker_id == self.partner_id and self.now() <= self.partner_until

    # ---- How the NPC stands to people

    def attitude_to(self, speaker_id: str) -> int:
        return self.attitudes.get(speaker_id, self.persona.attitude)

    def shift_attitude(self, speaker_id: str, by: int) -> None:
        if by:
            self.attitudes[speaker_id] = max(-2, min(2, self.attitude_to(speaker_id) + by))

    def refuse(self, speaker_id: str, seconds: float = REFUSE_SECONDS) -> None:
        """Stops talking to someone for a while. It still hears them."""
        self.refusing[speaker_id] = self.now() + max(10.0, min(seconds, MAX_REFUSE_SECONDS))
        if self.partner_id == speaker_id:
            self.partner_id = None

    def refuses(self, speaker_id: str) -> bool:
        until = self.refusing.get(speaker_id)
        if until is None:
            return False
        if self.now() >= until:
            del self.refusing[speaker_id]
            return False
        return True

    def leave(self) -> None:
        """Ends the conversation: what its partner says next is no longer taken as said to it."""
        self.partner_id = None
        self.partner_until = 0.0

    def last_talk_with(self, speaker_id: str) -> float | None:
        """When this person last spoke to the NPC, or the NPC to anyone after that: when their talk was last alive."""
        for index in range(len(self.lines) - 1, -1, -1):
            line = self.lines[index]
            if line.speaker_id == speaker_id and line.addressed:
                later = [other.at for other in self.lines[index:] if other.speaker_id is None and other.kind == "say"]
                return max([line.at, *later])
        return None

    def spoke_with(self, speaker_id: str) -> bool:
        return any(line.speaker_id == speaker_id and line.addressed for line in self.lines)

    def note(self, text: str) -> None:
        """Something only the NPC knows: what came of an attempt on it, what it did, who walked up."""
        self.lines.append(Line("", "", text, at=self.now(), kind="note"))
        del self.lines[:-MAX_LINES * 2]

    def done_since(self, name: str, since: float | None) -> str | None:
        """
        What the NPC has done since someone was last near it (`since`, on the mind's clock; None: they never were),
        in words, from the game server's record. None if nothing was done. Made by code, not by a model: no AI call,
        and nothing in it that didn't happen.
        """
        if self.activity is None:
            return None
        done = [(at, what) for at, what in self.activity.record or () if since is None or at > since]
        if not done:
            return None
        counts: dict[str, int] = {}
        for _, what in done:
            counts[what] = counts.get(what, 0) + 1
        kinds = sorted(counts, key=lambda what: -counts[what])[:AWAY_KINDS]
        things = "; ".join(what + (f" ({counts[what]} times)" if counts[what] > 1 else "") for what in kinds)
        if since is None:
            minutes = max(1, round((self.now() - done[0][0]) / 60))
            return f"Before {name} came near you, over the last {minutes} min, you had: {things}."
        minutes = max(1, round((self.now() - since) / 60))
        return f"Since {name} was last near you, about {minutes} min ago, you have: {things}. Time has passed; you may show it."

    def add_request(self, what: str, who: str, name: str) -> Request:
        request = Request(what.strip(), who, name, self.now())
        self.requests.append(request)
        return request

    def open_requests(self, who: str | None = None) -> list[Request]:
        return [request for request in self.requests if request.state == "open" and (who is None or request.who == who)]

    def settle(self, who: str, state: str) -> Request | None:
        """Closes the latest open request that person took on. Done pleases the NPC; abandoned does the opposite."""
        mine = self.open_requests(who) or self.open_requests()
        if not mine or state not in ("done", "refused", "abandoned"):
            return None
        request = mine[-1]
        request.state = state
        self.shift_attitude(request.who, {"done": 1, "abandoned": -1}.get(state, 0))
        return request

    def situation(self) -> str:
        """What is true right now that the NPC would know without being told: what it has, what it's waiting for."""
        parts = []
        if self.holds:
            things = ", ".join(f"{thing.name}" + (f" x{thing.count}" if thing.count > 1 else "") for thing in self.holds)
            parts.append(f"You have with you: {things}.")
        else:
            parts.append("You have nothing with you to give.")
        for request in self.open_requests():
            minutes = max(0, round((self.now() - request.at) / 60))
            parts.append(f"{request.name} agreed {minutes} min ago to: {request.what}. You don't know whether it's done.")
        if self.activity is not None:
            activity = self.activity
            if activity.now and activity.paused:
                parts.append(
                    f"Your work at the moment: {activity.now}. You have stopped it to talk and will go back to it when the "
                    "talk is over. If you, being who you are, would rather get on with it, you may say so and [leave]."
                )
            elif activity.now:
                parts.append(f"Your work at the moment: {activity.now}" + (" (on your way to it)" if activity.walking else "") + ".")
            if activity.next:
                parts.append(f"After that: {activity.next}.")
            if activity.around:
                piles = "; ".join(f"{name}: {count} of {capacity}" for name, count, capacity in activity.around)
                parts.append(f"Around you now: {piles}.")
        return " ".join(parts)

    # ---- What it hears and says

    def hear(
        self,
        speaker_id: str,
        speaker: str,
        text: str,
        *,
        looking: bool = False,
        alone: bool = False,
        addressed: bool | None = None,
        ignored: bool = False,
    ) -> bool:
        """
        Takes in something a player said within earshot. Returns whether it was said to the NPC. In the game that
        is decided for all NPCs at once (addressing.py) and given here as `addressed`; without it, the NPC's own
        cheap signals decide.
        """
        text = text.strip()
        if not text:
            return False
        if addressed is None:
            addressed = self.is_addressed(speaker_id, text, looking=looking, alone=alone)
        self.lines.append(Line(speaker_id, speaker, text, addressed=addressed and not ignored, at=self.now(), ignored=ignored))
        del self.lines[:-MAX_LINES * 2]
        return addressed and not ignored

    def said(self, text: str, mood: str, *, to: str | None, interrupted: bool = False) -> None:
        """Records what the NPC actually got to say (less than Claude wrote, if it was cut off)."""
        text = text.strip()
        if not text:
            return
        self.lines.append(Line(None, self.persona.name, text, mood=mood, interrupted=interrupted, at=self.now()))
        if to:
            self.partner_id = to
            self.partner_until = self.now() + CONVERSATION_SECONDS

    def in_conversation_with(self, speaker_id: str) -> bool:
        """Whether the NPC answered this speaker a moment ago, so that what they say next may be a follow-on."""
        return speaker_id == self.partner_id and self.now() <= self.partner_until

    def is_echo(self, text: str) -> bool:
        """
        Whether a "player's" line is really the NPC's own voice, picked up by a microphone next to speakers. Until
        the game cancels echo, this keeps an NPC from answering itself.
        """
        heard = words(text)
        if len(heard) < 3:
            return False
        recent = [line for line in self.lines if line.speaker_id is None and self.now() - line.at <= ECHO_SECONDS]
        spoken = {word for line in recent for word in words(line.text)}
        if not spoken:
            return False
        return sum(word in spoken for word in heard) / len(heard) >= 0.8

    def last_addressed_by(self) -> str | None:
        for line in reversed(self.lines):
            if line.speaker_id and line.addressed:
                return line.speaker_id
        return None

    def talk_since(self, since: float) -> tuple[list[str], dict[str, str]]:
        """
        What has passed since `since`, for writing a memory of it: the lines as text, and the investigators who
        spoke to the NPC, by lowercased name. Empty unless the NPC itself said something to someone in that time: a
        talk it only overheard is nothing to remember.
        """
        lines = [line for line in self.lines if line.at > since]
        if not any(line.speaker_id is None and line.kind == "say" for line in lines):
            return [], {}
        talk: list[str] = []
        names: dict[str, str] = {}
        for line in lines:
            if line.kind == "note":
                talk.append(f"({line.text})")
            elif line.speaker_id is None:
                talk.append(f"You: {line.text}")
            else:
                talk.append(f"{line.speaker} ({'to you' if line.addressed or line.ignored else 'to someone else'}): {line.text}")
                if line.addressed and line.speaker_id:
                    names[line.speaker.strip().lower()] = line.speaker_id
        return talk, names

    def said_lines(self) -> list[Line]:
        """What was said aloud, by anyone: the conversation as someone standing there heard it."""
        return [line for line in self.lines if line.kind == "say"]

    def system_prompt(self) -> str:
        return "\n\n".join(block["text"] for block in self.system_blocks())

    def system_blocks(self) -> list[dict]:
        """
        The system prompt as Messages API blocks. What never changes while the NPC stands there is one cached block;
        for an NPC of a case, what follows the state of play comes after it, uncached.
        """
        if self.pack is None:
            return [{"type": "text", "text": build_system_prompt(self.persona), "cache_control": {"type": "ephemeral"}}]
        return [
            {"type": "text", "text": build_system_prompt(self.persona, self.pack), "cache_control": {"type": "ephemeral"}},
            {"type": "text", "text": self.pack.dynamic.strip()},
        ]

    def messages(self) -> list[dict]:
        """
        The conversation as Messages API messages: what players said as user turns, what the NPC said as assistant
        turns. Roles alternate and it ends on a user turn, which is what Claude answers.
        """
        messages: list[dict] = []

        def add(role: str, text: str) -> None:
            if messages and messages[-1]["role"] == role:
                messages[-1]["content"] += "\n" + text
            else:
                messages.append({"role": role, "content": text})

        for line in self.lines[-MAX_LINES:]:
            if line.kind == "note":
                add("user", f"({line.text})")
            elif line.speaker_id is None:
                add("assistant", f"[{line.mood}] {line.text}" + (" —" if line.interrupted else ""))
                if line.interrupted:
                    add("user", "(You were interrupted before you finished.)")
            else:
                how = "to you" if line.addressed else "to someone else; you overhear it"
                if line.ignored:
                    how = "to you, but you are not speaking to them"
                add("user", f"{line.speaker} ({how}): {line.text}")

        if not messages or messages[0]["role"] != "user":
            messages.insert(0, {"role": "user", "content": "(Someone comes within earshot.)"})
        if messages[-1]["role"] != "user":
            messages.append({"role": "user", "content": "(They wait for you to go on.)"})
        messages[-1]["content"] += f"\n({self.situation()})"
        return messages


def build_system_prompt(persona: Persona, pack: Pack | None = None) -> str:
    """
    The part of the prompt that does not change between replies. With a pack, who the NPC is and what it knows comes
    from the pack alone: the character file's own persona, knows and secrets are not written.
    """
    parts = [
        f"You are {persona.name}, a person in the Mythic North: Scandinavia in the 19th century, where the old "
        "creatures of folklore, the vaesen, are real but seen by few. You are speaking aloud with people standing "
        "near you. Everything you write is spoken by a voice actor, word for word.",
    ]
    if pack is None:
        parts += ["", "# Who you are", persona.persona.strip()]
    if pack is None and persona.knows:
        parts += ["", "# What you know", *[f"- {item}" for item in persona.knows]]
    if pack is None and persona.secrets:
        parts += [
            "",
            "# What you keep to yourself",
            "You don't volunteer these. You may let one slip only if the reason given with it is met.",
            *[f"- {item}" for item in persona.secrets],
        ]
    parts += [
        "",
        "# How this works",
        '- Lines marked "(to you)" were said to you. Lines marked "(to someone else; you overhear it)" were not: '
        "don't answer them, but you heard them and may use what you learned, now or later.",
        "- If the last line turns out not to be meant for you after all, or needs no answer, reply with exactly "
        "[silent] and nothing else. Staying quiet is better than butting in.",
        f"- Begin every reply with your mood in square brackets, one of: {', '.join('[' + mood + ']' for mood in MOODS)}. "
        "You may put another mood tag later in the reply if your mood shifts. The tag is never spoken; it tells the "
        "voice actor how to say what follows.",
        "- Speak as people speak: usually one to three short sentences. No narration, no stage directions, no "
        "asterisks, no lists, no quotation marks around your own speech.",
        "- People are named before their lines. Use a name only as someone who has heard it would.",
        "- You know only what someone in your place and time would know. Stay who you are; you are not an assistant "
        "and you have never heard of such a thing. If someone speaks nonsense to you, react as you would to a "
        "stranger speaking nonsense.",
    ]
    parts += [
        "",
        "# What you can do besides speak",
        "Put these in square brackets inside your reply, where they happen. They are never spoken. Use them only "
        "when you, being who you are, really would do the thing.",
        "- [give: thing] hands one of the things you have with you to the person you are speaking with. Only what "
        "is listed as with you. Say something as you hand it over.",
        "- [leave] ends the conversation: you turn back to what you were doing.",
        "- [refuse] stops you speaking to that person for a couple of minutes, when they have insulted or "
        "threatened you. [refuse: 300] for longer, in seconds.",
        "- [tell: what shows] whenever you lie, or hide a strong feeling: one short sentence, in the third "
        "person, on what a sharp-eyed onlooker might notice. [tell: His hand tightens on the broom.] Most people "
        "will miss it.",
        "- [errand: what] when someone agrees to do something you asked of them. [errand: find the lantern in "
        "the stable]",
        "- [settled: done], [settled: refused] or [settled: abandoned] when that errand is finished or given up.",
        "- Lines in round brackets are not said by anyone: they tell you what you notice, what came of something, "
        "or how you are swayed. Act on them as your own feelings. Never mention them.",
    ]
    if persona.speech:
        parts += ["", "# How you speak", persona.speech.strip()]
    if pack is not None:
        # Last, so the rules above are the same text for every NPC and the pack follows them.
        parts += ["", pack.prefix.strip()]
    return "\n".join(parts)


@dataclass(frozen=True)
class Piece:
    """Some of the reply, in the mood it is to be spoken in."""

    mood: str
    text: str


class ReplyParser:
    """
    Feed it the reply as it streams; it returns the text that is certain so far, with mood tags taken out and
    applied. A tag can arrive split across chunks, so a trailing "[" is held back until it's clear what it is.
    """

    def __init__(self) -> None:
        self.mood = "neutral"
        self.silent = False
        self._buffer = ""
        self._directives: list[tuple[str, str]] = []

    def take_directives(self) -> list[tuple[str, str]]:
        """The things the NPC does that have turned up in the reply since last asked, as (what, with what)."""
        directives, self._directives = self._directives, []
        return directives

    def feed(self, chunk: str) -> list[Piece]:
        self._buffer += chunk
        return self._drain(final=False)

    def flush(self) -> list[Piece]:
        return self._drain(final=True)

    def _drain(self, *, final: bool) -> list[Piece]:
        pieces: list[Piece] = []
        while self._buffer:
            match = _TAG.search(self._buffer)
            if match:
                self._emit(pieces, self._buffer[: match.start()])
                tag = match.group(1).lower()
                if tag == SILENT:
                    self.silent = True
                elif tag in MOODS:
                    self.mood = tag
                elif tag in DIRECTIVES and not self.silent:
                    self._directives.append((tag, (match.group(2) or "").strip()))
                # Any other bracketed word is a stage direction that slipped through: not spoken either.
                self._buffer = self._buffer[match.end() :]
                continue

            # No whole tag. Keep back what could be the start of one.
            bracket = self._buffer.rfind("[")
            if not final and bracket != -1 and len(self._buffer) - bracket <= _TAG_HOLD and "]" not in self._buffer[bracket:]:
                self._emit(pieces, self._buffer[:bracket])
                self._buffer = self._buffer[bracket:]
                break
            self._emit(pieces, self._buffer)
            self._buffer = ""
        return pieces

    def _emit(self, pieces: list[Piece], text: str) -> None:
        if text and not self.silent:
            pieces.append(Piece(self.mood, text))


_SENTENCE_END = re.compile(r"""[.!?…]+["'”’)]*\s+""")
# Shorter than this isn't worth a request to the voice on its own ("Aye."), unless it's all there is.
_MIN_SENTENCE = 16


class SentenceBuffer:
    """Cuts streamed text into sentences, so the first one can be spoken while the rest is still being written."""

    def __init__(self) -> None:
        self._buffer = ""

    def feed(self, text: str) -> list[str]:
        self._buffer += text
        sentences: list[str] = []
        start = 0
        for match in _SENTENCE_END.finditer(self._buffer):
            if match.end() - start >= _MIN_SENTENCE:
                sentences.append(self._buffer[start : match.end()].strip())
                start = match.end()
        self._buffer = self._buffer[start:]
        return sentences

    @property
    def unsaid(self) -> bool:
        """Whether part of a sentence is waiting for its end."""
        return bool(self._buffer.strip())

    def flush(self) -> list[str]:
        rest, self._buffer = self._buffer.strip(), ""
        return [rest] if rest else []
