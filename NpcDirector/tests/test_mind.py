from pathlib import Path

from npc_director.mind import Mind, ReplyParser, SentenceBuffer
from npc_director.persona import Persona, Voice, load_persona

NPCS = Path(__file__).resolve().parent.parent / "npcs"


def caretaker() -> Persona:
    return Persona(
        id="caretaker",
        name="Anders Holm",
        persona="The caretaker.",
        voice=Voice("voice-1"),
        also_called=("the caretaker",),
    )


class Clock:
    def __init__(self) -> None:
        self.time = 100.0

    def __call__(self) -> float:
        return self.time


def mind() -> tuple[Mind, Clock]:
    clock = Clock()
    return Mind(caretaker(), now=clock), clock


# ---- Who is being spoken to


def test_looking_at_the_npc_is_speaking_to_it():
    m, _ = mind()
    assert m.hear("p1", "Ylva", "Is the cellar locked?", looking=True, alone=False)


def test_talk_between_players_is_overheard_not_answered():
    m, _ = mind()
    assert not m.hear("p1", "Ylva", "Let's search the cellar tonight.", looking=False, alone=False)
    assert "to someone else; you overhear it" in m.messages()[-1]["content"]


def test_saying_its_name_is_speaking_to_it_without_looking():
    m, _ = mind()
    assert m.hear("p1", "Ylva", "Holm, where is the library?", looking=False, alone=False)
    assert m.hear("p1", "Ylva", "Ask the caretaker about it.", looking=False, alone=False)


def test_the_word_the_alone_is_not_its_name():
    m, _ = mind()
    assert not m.hear("p1", "Ylva", "Where is the key?", looking=False, alone=False)


def test_mid_conversation_alone_with_it_needs_no_looking():
    m, clock = mind()
    m.hear("p1", "Ylva", "Good evening.", looking=True, alone=True)
    m.said("Evening, madam.", "neutral", to="p1")

    clock.time += 5
    assert m.hear("p1", "Ylva", "Cold tonight.", looking=False, alone=True)

    # Not with others about (it could be for them), and not after the conversation has gone cold.
    assert not m.hear("p1", "Ylva", "Cold tonight.", looking=False, alone=False)
    clock.time += 60
    assert not m.hear("p1", "Ylva", "Cold tonight.", looking=False, alone=True)


def test_someone_else_does_not_inherit_the_conversation():
    m, _ = mind()
    m.hear("p1", "Ylva", "Good evening.", looking=True, alone=False)
    m.said("Evening, madam.", "neutral", to="p1")
    assert not m.hear("p2", "Erik", "What a dreary place.", looking=False, alone=True)


# ---- What Claude is shown


def test_messages_alternate_and_end_on_what_was_said_to_it():
    m, _ = mind()
    m.hear("p1", "Ylva", "We go at midnight.", looking=False, alone=False)
    m.hear("p2", "Erik", "Agreed.", looking=False, alone=False)
    m.hear("p1", "Ylva", "Caretaker, is the cellar locked?", looking=True, alone=False)
    m.said("It is, madam.", "wary", to="p1")
    m.hear("p1", "Ylva", "May we have the key?", looking=True, alone=False)

    messages = m.messages()
    assert [message["role"] for message in messages] == ["user", "assistant", "user"]
    assert messages[0]["content"].count("\n") == 2  # three lines, one turn
    assert "Ylva (to you): Caretaker, is the cellar locked?" in messages[0]["content"]
    assert messages[1]["content"] == "[wary] It is, madam."
    assert messages[2]["content"] == "Ylva (to you): May we have the key?\n(You have nothing with you to give.)"


def test_an_interrupted_line_is_remembered_as_cut_off():
    m, _ = mind()
    m.hear("p1", "Ylva", "Tell me about the cellar.", looking=True, alone=True)
    m.said("The cellar is no place for", "wary", to="p1", interrupted=True)
    m.hear("p1", "Ylva", "Never mind that.", looking=True, alone=True)

    messages = m.messages()
    assert messages[1]["content"].endswith("—")
    assert messages[2]["content"].startswith("(You were interrupted before you finished.)")


def test_messages_always_start_and_end_with_a_user_turn():
    m, _ = mind()
    m.said("Hm.", "neutral", to=None)
    assert [message["role"] for message in m.messages()] == ["user", "assistant", "user"]


def test_the_system_prompt_carries_the_character_and_the_moods():
    prompt = Mind(load_persona(NPCS, "caretaker")).system_prompt()
    assert "Anders Holm" in prompt
    assert "[silent]" in prompt and "[afraid]" in prompt
    assert "What you keep to yourself" in prompt


# ---- Its own voice coming back through a microphone


def test_its_own_words_coming_back_are_an_echo():
    m, _ = mind()
    m.said("The cellar is kept locked, and I hold the key.", "wary", to="p1")
    assert m.is_echo("the cellar is kept locked and I hold the key")
    assert m.is_echo("cellar is kept locked and I hold")
    assert not m.is_echo("then give me the key to the cellar please")


def test_an_old_line_is_not_an_echo():
    m, clock = mind()
    m.said("The cellar is kept locked, and I hold the key.", "wary", to="p1")
    clock.time += 60
    assert not m.is_echo("the cellar is kept locked and I hold the key")


# ---- The reply as it streams


def feed(parser: ReplyParser, *chunks: str) -> list[tuple[str, str]]:
    pieces = [piece for chunk in chunks for piece in parser.feed(chunk)] + parser.flush()
    return [(piece.mood, piece.text) for piece in pieces]


def test_the_mood_tag_is_taken_out_and_applied():
    parser = ReplyParser()
    assert feed(parser, "[wary] Who's asking?") == [("wary", " Who's asking?")]
    assert parser.mood == "wary"


def test_a_tag_split_across_chunks():
    parser = ReplyParser()
    pieces = feed(parser, "[wa", "ry] Who's", " asking? [ang", "ry] Out!")
    assert "".join(text for _, text in pieces) == " Who's asking?  Out!"
    assert pieces[0][0] == "wary" and pieces[-1] == ("angry", " Out!")


def test_silent_means_nothing_is_spoken():
    parser = ReplyParser()
    assert feed(parser, "[sil", "ent]") == []
    assert parser.silent


def test_a_stage_direction_is_not_spoken():
    parser = ReplyParser()
    assert "".join(text for _, text in feed(parser, "[wary] Hm. [sighs] Very well.")) == " Hm.  Very well."


def test_a_bracket_that_is_not_a_tag_is_kept():
    parser = ReplyParser()
    assert "".join(text for _, text in feed(parser, "[neutral] Room [3 on the left.")) == " Room [3 on the left."


def test_sentences_come_out_as_they_finish():
    buffer = SentenceBuffer()
    assert buffer.feed("The cellar is kept locked. And I ho") == ["The cellar is kept locked."]
    assert buffer.feed("ld the key, madam. ") == ["And I hold the key, madam."]
    assert buffer.flush() == []


def test_a_tiny_sentence_waits_for_the_next():
    buffer = SentenceBuffer()
    assert buffer.feed("Hm. ") == []
    assert buffer.feed("That is not for me to say. ") == ["Hm. That is not for me to say."]


def test_what_is_left_is_spoken_at_the_end():
    buffer = SentenceBuffer()
    assert buffer.feed("Aye") == []
    assert buffer.flush() == ["Aye"]


# ---- Character files


def test_the_caretakers_file_loads():
    persona = load_persona(NPCS, "caretaker")
    assert persona.name == "Anders Holm"
    assert {"anders", "holm", "caretaker"} <= persona.name_words()
    assert "Gyllencreutz" in persona.speech_keyterms()


def test_an_id_that_could_not_be_a_file_name_is_refused():
    assert load_persona(NPCS, "../caretaker") is None
    assert load_persona(NPCS, "nobody") is None
