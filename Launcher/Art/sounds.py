"""Makes the launcher's sounds (Assets/Sounds): a pop for a message and a light bell for a notification.

    python sounds.py     needs only Python
"""
import array
import math
import pathlib
import wave

TARGET = pathlib.Path(__file__).parent.parent / "NorseGames.Launcher" / "Assets" / "Sounds"
RATE = 44100
# Nothing for a moment first: sound cards that have been asleep swallow the beginning.
LEAD = 0.03


def pop():
    """A bubble: one soft tone that slides quickly upwards and is gone."""
    length, samples, phase = 0.13, [], 0.0
    for i in range(int(RATE * length)):
        t = i / RATE
        phase += 2 * math.pi * (380 + 620 * (1 - math.exp(-t / 0.028))) / RATE
        samples.append((math.sin(phase) + 0.15 * math.sin(2 * phase)) * min(1, t / 0.003) * math.exp(-t / 0.028))
    return samples


def bell():
    """A small bell struck twice, the second a fourth higher. Its overtones are a bell's, not a string's, and die first."""
    length, samples = 1.5, [0.0] * int(RATE * 1.5)
    for start, note, strength in ((0.0, 1174.66, 0.75), (0.11, 1567.98, 1.0)):
        for ratio, level, ring in ((1.0, 1.0, 0.36), (1.003, 0.35, 0.33), (2.0, 0.22, 0.2), (2.76, 0.2, 0.12), (5.4, 0.06, 0.04)):
            for i in range(int(RATE * start), len(samples)):
                t = i / RATE - start
                samples[i] += strength * level * math.sin(2 * math.pi * note * ratio * t) * min(1, t / 0.002) * math.exp(-t / ring)
    return samples


def save(name, samples, peak):
    loudest = max(abs(s) for s in samples)
    fade = int(RATE * 0.02)
    count = len(samples)
    shaped = [s / loudest * peak * min(1, (count - 1 - i) / fade) for i, s in enumerate(samples)]
    data = array.array("h", [0] * int(RATE * LEAD) + [round(s * 32767) for s in shaped])
    TARGET.mkdir(parents=True, exist_ok=True)
    with wave.open(str(TARGET / name), "wb") as file:
        file.setnchannels(1)
        file.setsampwidth(2)
        file.setframerate(RATE)
        file.writeframes(data.tobytes())
    print(f"{name}: {len(data) / RATE:.2f} s, {(TARGET / name).stat().st_size // 1024} KB")


if __name__ == "__main__":
    save("message.wav", pop(), 0.45)
    save("notification.wav", bell(), 0.28)
