# Step: minds and channels

Put the facts into the world: what every person knows, thinks and lies about, and every way the players can come to each fact. The facts are fixed: they are in the case so far, and you refer to them by id.

Minds
- A person under a threat thinks why it is real (one of their thinks): "No one in the parish would take a stoker's word over the master of Östansjö, and the strap is the only proof."
- Every significant person knows or thinks something in this case. Fact ids go only in knows (and channels), never in prose: secrets, lies, beliefs and actions are plain words.
- For every cast member: what they know, as fact ids (f1, f2…) from the facts list given above, never a title or description, each with source and when. What they think (beliefs, true or false) and what they lie about and the story they tell.
- givesAway, for every cast member: each piece of their own prose (a secret, a fear, a drive, their guilt, a belief, their routine, the description of something they might do) from which a listener would learn or guess a fact, with those fact ids. Go through all of it for each person: secrets, guilt, drives, fears, routine, every permitted action's description, and the beliefs you write here. A belief that is someone's own reading of a fact they keep back (they heard the words and took them for a blessing) is tied to that fact, mistaken or not. Copy each piece whole and word for word as text, never one sentence out of it, and never the plotRole. "He left nothing at the race this year" gives away the fact that he stopped the offering; so does "that the drowning is on him", and "Blames the dam" gives away the dam. Prose that gives nothing away is not listed. The game leaves listed prose out of what the person may say until the fact is out, so a missed one is a leak.
- deflections, for every cast member: one for every fact in their knows, with two exceptions: a fact they lie about, and a fact they tell through a channel of their own with no condition. A fact they know and have no channel for needs one too. Check each person's knows list against this before you answer. topic is what a question about it would be about, named without the fact ("the company's dam", "this year's offering at the race"). says is what they answer: something they could truthfully say that neither states nor denies the fact and adds no new detail ("That is the company's business. Ask at the sawmill office."). The game gives the person only the topic and the answer until the fact is out, so someone with neither a lie nor a deflection makes something up when asked.
- A lie's story and a deflection never state, confirm or hint at the fact they cover.
- Every testimony or overheard channel is backed by a knows entry of its source. Anyone who was told something was told by someone who knows it.
- Knowledge told by a named person who never appears (in offstagePeople) is told:offstage:<id>.
- Knowledge may come from someone anonymous outside the cast only as told:bystander:<role> (told:bystander:carter, told:bystander:miner's wife). Use it for gossip. It never makes a load-bearing fact reachable on its own: a load-bearing fact needs two channels from people who know it first-hand (witnessed, self, lore, or told by a cast member who knows it) or from traces and documents.
- when is a few words ("the night of the felling", "two days before arrival"), on the same calendar as the facts and the events.

Channels
- Channel kind is exactly one of: testimony, trace, document, overheard, knowledgeGated, event. Something players see for themselves at a place is a trace.
- Every load-bearing fact that is not a fact of an opening event gets at least two independent channels: different people or different spots. Losing any single channel must still leave every load-bearing fact reachable.
- Testimony and overheard channels name the person (sourceCharacterId), who must know the fact. Traces and documents name the place and the affordance id they are in (placeId, affordanceId: ids from the level).
- A trace or document in someone's home names them as sourceCharacterId and sits in their own home: their homeAffordanceId or something inside it, never another person's house or a shared building they do not live in.
- Gate later discoveries on earlier ones with knowsFact, but keep at least one honest clue to the true answer open from the start (no knowsFact gate, or gated only on facts of the opening events). Include at least one knowledgeGated channel.
- Trust never opens a load-bearing fact by itself, in a channel added later as much as in the first ones: a channel that asks for trust also asks for something the players must do or find (a roll, a knowsFact, an item). Trust alone is fine for other facts.
- What a person tells freely must not give away what the same person keeps back: no reveal says more than its own fact, and a fact held behind a condition does not follow plainly from one they tell without it. Something anyone can see at a place (a dam, a stopped wheel) is not kept back by the people who live beside it.
- {{giveawayRule}}
- Mix testimony and physical traces: a group that only talks, or only searches, should still get far.
- A fact a beat may put into the world later still needs a way to learn it afterwards; the arc adds those once the beats exist.
- reveal is what the players perceive, in plain words, not the fact statement: one or two short sentences.
- Keep to the budget: two channels for each load-bearing fact (a third only when it opens a different kind of way in), one for each other fact and decoy fact. A case with more channels is not fairer, only longer to run.
