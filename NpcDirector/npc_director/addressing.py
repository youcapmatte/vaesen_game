"""Whom a spoken line is meant for: decided once per line, for all the NPCs that heard it.

The rules of Docs/NPC-Dialogue-Requirements.md, Part 1. Plain code, nothing here talks to a service. The rules either
name one NPC, say the line was for no NPC (everyone just overhears it), or call it ambiguous, which is the only case a
model is asked (claude.py, Triage).

    one NPC in earshot     -> looked at, named, or carrying on a conversation alone with it
    a name used as address -> that NPC ("Holm, where is the library?")
    content against gaze   -> ambiguous (asking about bread while facing the undertaker)
    clear gaze             -> the NPC looked at for most of the line
    gaze switched          -> the NPC turned to early in the line
    follow-on              -> the NPC that just answered this speaker, when nobody else could be meant
    no cue                 -> overheard

All the figures below are starting values: none has been tuned in play.
"""

from __future__ import annotations

import re
from collections.abc import Iterable, Sequence
from dataclasses import dataclass, field

from npc_director.mind import words

# The view centre is "on" an NPC within this angle (degrees). The game server reports NPCs within its own, wider
# look angle; this is the tight one a clear gaze needs.
TIGHT_ANGLE = 12.0
# A second NPC this close in angle to the first makes the gaze confusable.
CONFUSABLE_MARGIN = 8.0
# Clear gaze: on one NPC for at least this share of the line and the moment before it.
CLEAR_SHARE = 0.6
# Looked at at all: within the look angle for at least this share.
LOOKING_SHARE = 0.3
# Gaze switched: on the new NPC from no later than this far into the line, to its end.
SWITCH_BY = 0.4
# Gaze counts from this long before the line began: people look, then speak.
LEAD_IN_S = 1.0
# A player's voice reaches the director later than their gaze does (voice server, speech-to-text). Unmeasured.
HEARING_DELAY_S = 0.4

_SEGMENT = re.compile(r"[,;:.!?—–]+")
# Words that can stand with a name when it's used to address someone: "Excuse me, Mister Holm", "Good evening, sir".
_WITH_A_NAME = frozenset(
    "hello hi hey oh ah say excuse me pardon please good morning day afternoon evening night "
    "sir madam mister mr mrs miss master herr fru the dear old you there".split()
)


@dataclass(frozen=True)
class GazeSample:
    """Where a player's view centre was at one moment, on the director's clock."""

    at: float
    # The NPCs within the server's look angle, nearest the view centre first, each with its angle off centre.
    sees: tuple[tuple[str, float], ...] = ()

    def clearly_on(self) -> str | None:
        if not self.sees or self.sees[0][1] > TIGHT_ANGLE:
            return None
        if len(self.sees) > 1 and self.sees[1][1] - self.sees[0][1] < CONFUSABLE_MARGIN:
            return None
        return self.sees[0][0]


@dataclass(frozen=True)
class Gaze:
    """Where a speaker looked while saying a line, and just before."""

    # The share of that time the view centre was clearly on each NPC, and on nothing else.
    clear: dict[str, float] = field(default_factory=dict)
    # The share each NPC was within the look angle at all.
    loose: dict[str, float] = field(default_factory=dict)
    # The NPC the speaker turned to early in the line and stayed on, if any.
    switched_to: str | None = None
    # Whom they were looking at as the line ended.
    at_end: frozenset[str] = frozenset()
    samples: int = 0

    def clear_target(self) -> str | None:
        best = max(self.clear, key=self.clear.get, default=None)
        return best if best is not None and self.clear[best] >= CLEAR_SHARE else None

    def looked_at(self) -> list[str]:
        return [npc for npc, share in self.loose.items() if share >= LOOKING_SHARE]


def summarize(samples: Sequence[GazeSample], start: float, end: float) -> Gaze:
    """The gaze during a line said from start to end (on the director's clock, already corrected for the delay)."""
    window = [sample for sample in samples if start - LEAD_IN_S <= sample.at <= end]
    if not window:
        return Gaze()

    clear: dict[str, float] = {}
    loose: dict[str, float] = {}
    for sample in window:
        if (npc := sample.clearly_on()) is not None:
            clear[npc] = clear.get(npc, 0.0) + 1.0
        for npc, _ in sample.sees:
            loose[npc] = loose.get(npc, 0.0) + 1.0
    count = float(len(window))

    return Gaze(
        clear={npc: hits / count for npc, hits in clear.items()},
        loose={npc: hits / count for npc, hits in loose.items()},
        switched_to=_switched_to([sample for sample in window if sample.at >= start], start, end),
        at_end=frozenset(npc for npc, _ in window[-1].sees),
        samples=len(window),
    )


def _switched_to(during: Sequence[GazeSample], start: float, end: float) -> str | None:
    if len(during) < 2:
        return None
    final = during[-1].clearly_on()
    if final is None:
        return None
    since = during[-1].at
    for sample in reversed(during):
        if sample.clearly_on() != final:
            break
        since = sample.at
    return final if since <= start + SWITCH_BY * (end - start) else None


def gaze_from_flags(looking: Iterable[str]) -> Gaze:
    """For a game server that only says who is looked at right now (no history): taken as true for the whole line."""
    npcs = list(looking)
    if not npcs:
        return Gaze()
    return Gaze(
        clear={npcs[0]: 1.0} if len(npcs) == 1 else {},
        loose={npc: 1.0 for npc in npcs},
        at_end=frozenset(npcs),
        samples=1,
    )


@dataclass(frozen=True)
class Candidate:
    """An NPC that heard the line, and what could make it the one spoken to."""

    npc_id: str
    # Single words that mean this NPC ("anders", "holm", "caretaker").
    names: frozenset[str] = frozenset()
    # Words that belong to what this NPC does and knows about ("bread", "oven").
    keywords: frozenset[str] = frozenset()
    # The speaker is the only player this NPC can hear.
    alone: bool = False
    # This NPC answered the speaker a moment ago (the follow-on window is still open).
    partner: bool = False


@dataclass(frozen=True)
class Decision:
    addressee: str | None
    # Which rule decided: single, name, gaze, gaze-switched, follow-on, no-cue, or ambiguous:<why>.
    rule: str
    ambiguous: bool = False
    # When ambiguous: the NPCs it could be for, likeliest first.
    between: tuple[str, ...] = ()


def name_use(text: str, names: frozenset[str]) -> str | None:
    """
    How a line uses an NPC's name: "address" (speaking to them: "Holm, where is the library?"), "mention" (speaking
    of them: "Holm told me so"), or None. Told apart by where the pauses fall, which the transcript shows as
    punctuation; without a pause, a name in a longer line is taken as a mention.
    """
    said = words(text)
    if not names or not any(word in names for word in said):
        return None
    if len(said) <= 3:
        return "address"
    for segment in _SEGMENT.split(text):
        part = words(segment)
        if part and any(word in names for word in part) and all(word in names or word in _WITH_A_NAME for word in part):
            return "address"
    # "Hey caretaker where is the library": a greeting straight before the name, at the start.
    for index, word in enumerate(said[:3]):
        if word in names and index > 0 and said[index - 1] in _WITH_A_NAME and said[index - 1] != "the":
            return "address"
    return "mention"


def decide(text: str, candidates: Sequence[Candidate], gaze: Gaze) -> Decision:
    """Whom the line is for, by the rules, in order. The first rule with a single clear answer decides."""
    if not candidates:
        return Decision(None, "no-cue")
    said = set(words(text))

    if len(candidates) == 1:
        only = candidates[0]
        looking = gaze.loose.get(only.npc_id, 0.0) >= LOOKING_SHARE or only.npc_id in gaze.at_end
        if looking or said & only.names or (only.alone and only.partner):
            return Decision(only.npc_id, "single")
        return Decision(None, "no-cue")

    by_id = {candidate.npc_id: candidate for candidate in candidates}
    uses = {candidate.npc_id: name_use(text, candidate.names) for candidate in candidates}
    addressed = [npc for npc, use in uses.items() if use == "address"]
    mentioned = [npc for npc, use in uses.items() if use == "mention"]

    # A name used to address someone.
    if len(addressed) == 1:
        return Decision(addressed[0], "name")
    if len(addressed) > 1:
        return Decision(None, "ambiguous:two-names", True, tuple(addressed))

    target = gaze.clear_target() or gaze.switched_to
    target = target if target in by_id else None
    looked_at = [npc for npc in gaze.looked_at() if npc in by_id]

    # Content against gaze: what's said belongs to another NPC than the one looked at.
    gazed = target or (max(looked_at, key=lambda npc: gaze.loose[npc]) if looked_at else None)
    if gazed and not said & by_id[gazed].keywords:
        fits = [candidate.npc_id for candidate in candidates if candidate.npc_id != gazed and said & candidate.keywords]
        if fits:
            return Decision(None, "ambiguous:content", True, (*fits, gazed))

    # Clear gaze, or a gaze that moved to someone early in the line and stayed.
    if target:
        return Decision(target, "gaze" if target == gaze.clear_target() else "gaze-switched")

    # Looking somewhere near NPCs, but not clearly at one.
    if looked_at:
        named = [npc for npc in looked_at if npc in mentioned]
        if len(named) == 1:
            return Decision(named[0], "name")
        return Decision(None, "ambiguous:gaze", True, tuple(sorted(looked_at, key=lambda npc: -gaze.loose[npc])))

    # Looking at no NPC.
    if mentioned:
        return Decision(None, "ambiguous:name-mentioned", True, tuple(mentioned))

    partners = [candidate for candidate in candidates if candidate.partner]
    if len(partners) == 1:
        partner = partners[0]
        fits = [candidate.npc_id for candidate in candidates if candidate is not partner and said & candidate.keywords]
        if fits and not said & partner.keywords:
            return Decision(None, "ambiguous:content", True, (*fits, partner.npc_id))
        if partner.alone:
            return Decision(partner.npc_id, "follow-on")
        # Other players are near: it may as well be said to one of them.
        return Decision(None, "ambiguous:follow-on", True, (partner.npc_id,))
    if len(partners) > 1:
        return Decision(None, "ambiguous:follow-on", True, tuple(candidate.npc_id for candidate in partners))

    return Decision(None, "no-cue")
