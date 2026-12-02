"""The rule set behind skill checks in conversation (Docs/NPC-Dialogue-Requirements.md, Part 6).

The dialogue knows kinds of attempt (persuade, intimidate...) and circumstances. A **rule set** turns those and the
characters' abilities into a result, as a degree. Today that is the Vaesen tabletop game's abilities; another game's
rules replace `VaesenRules` without the dialogue changing. Checks are made here, in code, never by a model.

What was said and the circumstances weigh most; ability shifts where the lines between the degrees fall; chance
plays a small part (NPC_CHECK_CHANCE). The player sees no roll, so a result has to follow from what they said.
"""

from __future__ import annotations

import os
import random
from collections.abc import Mapping, Sequence
from dataclasses import dataclass, field
from typing import Protocol

# The kinds of attempt the dialogue can detect. "Reading" someone is not one: it is passive (RuleSet.notices).
KINDS = ("persuade", "deceive", "intimidate", "charm", "bribe", "calm")

# Results, worst first.
FAILED, PARTIAL, SUCCESS, STRONG = "failed", "partial", "success", "strong success"
DEGREES = (FAILED, PARTIAL, SUCCESS, STRONG)

Abilities = Mapping[str, int]


@dataclass(frozen=True)
class Modifiers:
    """The circumstances of an attempt."""

    # How good the attempt itself was: weak, reasonable or strong. Weighs most.
    quality: str = "reasonable"
    # How much is asked: small, medium or large.
    size: str = "medium"
    # The NPC's attitude to the speaker, -2 (hostile) to 2 (devoted).
    attitude: int = 0
    # A later check in the same attempt, earned by a fresh argument, evidence or an offer.
    new_argument: bool = False
    # How often the same argument has been repeated.
    repetitions: int = 0
    # Anything else the game adds (conditions, talents, gear), in the same units as the score.
    extra: float = 0.0


@dataclass(frozen=True)
class Check:
    degree: str
    # What the rule set used, for the log: "Manipulation + Empathy (5)".
    used: str
    score: float
    parts: dict[str, float] = field(default_factory=dict)


class RuleSet(Protocol):
    def attempt(self, kind: str, abilities: Sequence[Abilities], modifiers: Modifiers) -> Check:
        """One check of an attempt. `abilities` are those of everyone arguing for it, the main speaker first."""
        ...

    def notices(self, abilities: Abilities) -> bool:
        """Whether a character notices that an NPC is lying or hiding a strong feeling. Passive: nobody asks for it."""
        ...


def _chance() -> float:
    try:
        return max(0.0, float(os.getenv("NPC_CHECK_CHANCE", "0.6")))
    except ValueError:
        return 0.6


class VaesenRules:
    """
    The Vaesen tabletop game's abilities. A character has attributes (Physique, Precision, Logic, Empathy) and
    skills; a test uses one of each. Characters in the game have no abilities yet: until the game server reports
    them, everyone is taken as an average investigator.
    """

    # Kind of attempt to (skill, attribute). Which ones exactly is an open question in the requirements.
    SKILLS = {
        "persuade": ("manipulation", "empathy"),
        "charm": ("manipulation", "empathy"),
        "deceive": ("manipulation", "empathy"),
        "bribe": ("manipulation", "empathy"),
        "intimidate": ("manipulation", "empathy"),
        "calm": ("inspiration", "empathy"),
    }
    AVERAGE_ATTRIBUTE = 3
    AVERAGE_SKILL = 1

    QUALITY = {"weak": -2.5, "reasonable": 0.0, "strong": 2.5}
    SIZE = {"small": 1.5, "medium": 0.0, "large": -1.5}
    # Below the first: failed. Below the second: partial. Below the third: success. Otherwise a strong success.
    LINES = (-1.0, 1.0, 3.0)

    def __init__(self, rng: random.Random | None = None, chance: float | None = None) -> None:
        self._rng = rng or random.Random()
        self._chance = _chance() if chance is None else chance

    def pool(self, abilities: Abilities, skill: str, attribute: str) -> int:
        return int(abilities.get(attribute, self.AVERAGE_ATTRIBUTE)) + int(abilities.get(skill, self.AVERAGE_SKILL))

    def attempt(self, kind: str, abilities: Sequence[Abilities], modifiers: Modifiers) -> Check:
        skill, attribute = self.SKILLS.get(kind, self.SKILLS["persuade"])
        pools = [self.pool(one, skill, attribute) for one in abilities] or [self.AVERAGE_ATTRIBUTE + self.AVERAGE_SKILL]
        # The best speaker's ability counts; each of the others helps a little.
        best = max(pools)
        average = self.AVERAGE_ATTRIBUTE + self.AVERAGE_SKILL
        parts = {
            "said": self.QUALITY.get(modifiers.quality, 0.0),
            "ask": self.SIZE.get(modifiers.size, 0.0),
            "attitude": 0.75 * max(-2, min(2, modifiers.attitude)),
            "ability": max(-1.2, min(1.6, 0.4 * (best - average))),
            "help": min(1.0, 0.5 * (len(pools) - 1)),
            "new argument": 1.0 if modifiers.new_argument else 0.0,
            "repetition": -0.75 * modifiers.repetitions,
            "other": modifiers.extra,
            "chance": self._rng.uniform(-self._chance, self._chance),
        }
        score = sum(parts.values())
        degree = DEGREES[sum(score >= line for line in self.LINES)]
        return Check(degree, f"{skill.capitalize()} + {attribute.capitalize()} ({best})", round(score, 2), {k: round(v, 2) for k, v in parts.items() if v})

    def notices(self, abilities: Abilities) -> bool:
        # Observation, with Logic or Empathy, whichever the character is better at. Dice as at the table: one six
        # among as many dice as the pool is a success.
        attribute = max(int(abilities.get("logic", self.AVERAGE_ATTRIBUTE)), int(abilities.get("empathy", self.AVERAGE_ATTRIBUTE)))
        pool = attribute + int(abilities.get("observation", self.AVERAGE_SKILL))
        return any(self._rng.randint(1, 6) == 6 for _ in range(max(1, pool)))


class FixedRules:
    """A rule set that always gives the same result: for tests, and for trying the dialogue without chance."""

    def __init__(self, degree: str = SUCCESS, notices: bool = True) -> None:
        self.degree = degree
        self._notices = notices
        self.checks: list[tuple[str, Modifiers]] = []

    def attempt(self, kind: str, abilities: Sequence[Abilities], modifiers: Modifiers) -> Check:
        self.checks.append((kind, modifiers))
        return Check(self.degree, "fixed", 0.0)

    def notices(self, abilities: Abilities) -> bool:
        return self._notices
