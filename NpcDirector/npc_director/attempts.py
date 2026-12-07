"""Social attempts in a conversation: noticing them, following them over several lines, and what the NPC is told.

    a line said to an NPC -> the fast model: is this an attempt, which kind, how good? (claude.Triage)
    -> Attempts: is a check due? (once when the ask is clear, once more for each fresh argument)
    -> the rule set makes the check (rules.py) -> the NPC's reply model is told the outcome, never the numbers

Players never roll and never pick a skill. They talk; the NPC's reaction is all they see
(Docs/NPC-Dialogue-Requirements.md, Part 6).
"""

from __future__ import annotations

from dataclasses import dataclass, field

from npc_director import rules

# An attempt nobody has added to for this long is over; what's said next starts afresh.
ATTEMPT_SECONDS = 180.0

STEPS = ("start", "new", "repeat", "none")
QUALITIES = ("weak", "reasonable", "strong")
SIZES = ("small", "medium", "large")
UNCLEAR = "unclear"


@dataclass(frozen=True)
class Assessment:
    """What the fast model made of one line said to an NPC."""

    # An NPC id, "none" or "unsure". Only meaningful when the rules couldn't tell whom the line was for.
    addressee: str = "unsure"
    # One of rules.KINDS, or None: an ordinary line.
    kind: str | None = None
    # start: a new thing is asked for. new: the same ask, with a fresh argument, evidence or offer. repeat: the same
    # ask and the same argument again. none: not part of an attempt.
    step: str = "none"
    # What they want, in a few words; UNCLEAR while it can't be told yet.
    ask: str = UNCLEAR
    size: str = "medium"
    quality: str = "reasonable"

    @property
    def is_attempt(self) -> bool:
        return self.kind is not None and self.step != "none"


@dataclass
class Attempt:
    """One speaker or group, one NPC, one thing asked for."""

    kind: str
    ask: str
    size: str
    speakers: list[str]
    lines: list[str] = field(default_factory=list)
    checks: int = 0
    repetitions: int = 0
    result: str | None = None
    at: float = 0.0


@dataclass(frozen=True)
class Due:
    """What a line means for the attempt it belongs to."""

    attempt: Attempt
    # A check is to be made now.
    check: bool = False
    # ...and it's a further one, earned by something new.
    new_argument: bool = False
    # The same argument again: no check, and the NPC's patience wears.
    repeat: bool = False


class Attempts:
    """The attempt under way with one NPC, if any."""

    def __init__(self) -> None:
        self.current: Attempt | None = None

    def take(self, speaker_id: str, text: str, assessment: Assessment, now: float) -> Due | None:
        current = self.current
        if current and now - current.at > ATTEMPT_SECONDS:
            current = self.current = None
        if not assessment.is_attempt:
            return None

        clear = assessment.ask != UNCLEAR
        if current is None or assessment.step == "start":
            current = self.current = Attempt(assessment.kind or "persuade", assessment.ask, assessment.size, [speaker_id], at=now)
            current.lines.append(text)
            # The check waits until it's clear what is being asked for.
            return self._due(current, check=clear)

        current.at = now
        current.lines.append(text)
        if speaker_id not in current.speakers:
            # Someone else arguing for the same thing: one attempt, with help.
            current.speakers.append(speaker_id)
        if current.checks == 0:
            # Still working up to the ask.
            if clear:
                current.ask, current.size = assessment.ask, assessment.size
                current.kind = assessment.kind or current.kind
            return self._due(current, check=clear)
        if assessment.step == "repeat":
            current.repetitions += 1
            return Due(current, repeat=True)
        # Something new for an ask already checked: one more check, and what's new counts for it.
        current.kind = assessment.kind or current.kind
        return self._due(current, check=True, new_argument=True)

    @staticmethod
    def _due(attempt: Attempt, *, check: bool, new_argument: bool = False) -> Due:
        if check:
            attempt.checks += 1
        return Due(attempt, check=check, new_argument=new_argument)


_TRY = {
    "persuade": "persuade you",
    "deceive": "get their way by telling you something you can't check",
    "intimidate": "frighten you into it",
    "charm": "charm you",
    "bribe": "buy you",
    "calm": "calm you",
}

_OUTCOME = {
    rules.FAILED: "It does not work on you. Refuse, as yourself.",
    rules.PARTIAL: "It partly works: you hesitate, and offer something smaller instead (a hint, a condition, a part of it), not what was asked.",
    rules.SUCCESS: "It works: you go along with it, as far as what you keep to yourself and your promises allow.",
    rules.STRONG: (
        "It works fully: you are won over and may give more than was asked. If it meets the reason given with something "
        "you keep to yourself, you may let that slip. What nothing could make you do, you still don't, but you soften."
    ),
}

_FAILED_HOW = {
    "deceive": "You don't believe them, and you think less of them for it.",
    "intimidate": "You are not frightened, and you resent the threat.",
    "bribe": "You are not for sale, or not at that price.",
}


def instruction(speaker: str, kind: str, ask: str, degree: str) -> str:
    """What the NPC's reply model is told about a checked attempt: the outcome, never the rules or the numbers."""
    wanted = f" What they want: {ask}." if ask and ask != UNCLEAR else ""
    outcome = _OUTCOME[degree]
    if degree == rules.FAILED and kind in _FAILED_HOW:
        outcome = f"{_FAILED_HOW[kind]} Refuse, as yourself."
    return f"For you alone, not spoken: {speaker} is trying to {_TRY.get(kind, _TRY['persuade'])}.{wanted} {outcome} Let your mood show it."


def repeated(speaker: str, times: int) -> str:
    patience = "Your patience is wearing thin." if times < 2 else "You have had enough of hearing it."
    return f"For you alone, not spoken: {speaker} is repeating the same argument. It carries no more weight than before. {patience}"


def attitude_change(kind: str, degree: str) -> int:
    """How a checked attempt moves the NPC's attitude to the speaker."""
    if degree == rules.FAILED and kind in ("intimidate", "deceive"):
        return -1
    if degree == rules.STRONG and kind in ("charm", "calm"):
        return 1
    return 0
