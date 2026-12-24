# Step: facts

Decide the facts of the case: everything the players could come to know, true or misleading. Later steps put each fact into the world (who knows it, where it can be found) and write the hook, so state each fact plainly here and do not write channels or the hook.

Facts
- List every fact of the case. Each fact's kind is exactly one of: symptom, cause, identity, alibi, motive, resolution, season, colour. The kind says what the fact is about, not how players find it: lore, trace, testimony, physical, event and pattern are not kinds. An old-lore fact naming what the creature is, is identity. A lore fact about how to appease it is resolution. A physical trace of the broken grave is cause.
- A fact states what is true, never who can learn it or how ("in plain view", "anyone can read it", "without asking him"): access is the channels' work. A fix asking for a way into a fact is not yours to make by rewording it.
- visible: true when anyone who stands in the right place, at the right time of day, sees or hears it without searching, asking or being let in: a weir across the falls, a stopped wheel, mist on the water every evening, cattle that will not drink. Nobody in the case can keep a visible fact secret, so ask of every fact whether a passer-by would notice it. False for what must be searched for, for what happened once, for what goes on inside a home, and for anything about why, who, when or what it does.
- Do not put a visible thing and a hidden one in the same fact. "A plank weir stands across the head of the falls" is one fact (visible); "the weir is pinned with iron driven into the rock under the water" is another (not visible), and it is the second that people can hide. When the answer rests on something large and in the open, let the secret be what it means, how it was made or who paid for it, never that it is there.{{visibleRule}}
- Every concrete clue a person's secrets or routine hold (a track they saw, a list they keep, a thing they found) is a fact here, so it gets a way in; the game master voices those records.
- Mark the load-bearing ones (the case cannot be solved without them). Each says what it points to: trueAnswer, neutral, or decoy:<threadId>.
- For every fact that rests on the creature's lore or signs, list the ids it rests on (loreIds). This is how the engine knows which facts are deep lore and which are giveaway tells, so do not leave it empty for a lore-based fact.
- At least one load-bearing identity fact points to the true answer, and the trail to it rests on deep lore: at least one load-bearing true-answer fact lists one of the creature's deep lore ids.
- Map each escalation event to the facts it is (eventFacts). The facts of the opening events are what the players know when they arrive.

Misdirection ({{redHerringDensity}} density)
- {{decoyRule}} Every decoy thread is cleared by true facts (clearedByFactIds), and its own facts point to it (decoy:<threadId>).
- A decoy must survive the first hour of play. Give its suspect at least one true but damning fact that physically places them near the provocation or the harm (seen at the place at the wrong hour, holding something connected to it), not only motive and rumour. The fact must be cleared later by a true fact that explains it innocently.
- {{seasonRule}}
