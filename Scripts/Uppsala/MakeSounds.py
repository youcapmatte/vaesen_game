"""Makes the town's stand-in sounds out of arithmetic: bells, a hammer on an anvil, a steam whistle, rain, wind, the
river at a weir and a fire. Written as WAV files to VaesenGame/Data/Uppsala/build/sounds, where CreateUppsalaGreybox.py
picks them up; a sound of the same name in /Game/Vaesen/Audio/Uppsala is used instead when there is one, so each can be
replaced by a recording without touching anything else (Docs/Uppsala-Assets.md lists them).

    python -I Scripts/Uppsala/MakeSounds.py
"""
import math
import os
import random
import struct
import wave

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "VaesenGame", "Data", "Uppsala", "build", "sounds")
RATE = 22050


def write(name, samples):
    peak = max(1e-9, max(abs(s) for s in samples))
    with wave.open(os.path.join(OUT, name + ".wav"), "wb") as f:
        f.setnchannels(1)
        f.setsampwidth(2)
        f.setframerate(RATE)
        f.writeframes(b"".join(struct.pack("<h", int(s / peak * 30000)) for s in samples))


def bell(hum, seconds, strike=1.0):
    """A church bell: the partials of a cast bell over its hum note, each dying at its own rate."""
    # (times the hum, loudness, seconds to die away): hum, prime, tierce, quint, nominal and two above.
    partials = ((1.0, 0.6, 1.0), (2.0, 1.0, 0.75), (2.4, 0.8, 0.55), (3.0, 0.45, 0.4), (4.0, 0.7, 0.3), (5.33, 0.3, 0.2), (6.7, 0.2, 0.14))
    out = []
    for i in range(int(seconds * RATE)):
        t = i / RATE
        value = sum(loud * math.exp(-t / (life * seconds * 0.45)) * math.sin(2 * math.pi * hum * times * t) for times, loud, life in partials)
        # The clapper's knock.
        value += strike * math.exp(-t * 60.0) * math.sin(2 * math.pi * hum * 9.1 * t)
        out.append(value * min(1.0, t * 400.0))
    return out


def hammer():
    """A hammer on an anvil: a hard ring that is gone at once."""
    out = []
    for i in range(int(0.7 * RATE)):
        t = i / RATE
        value = sum(loud * math.exp(-t * die) * math.sin(2 * math.pi * pitch * t)
                    for pitch, loud, die in ((2180.0, 1.0, 9.0), (3420.0, 0.6, 12.0), (5130.0, 0.4, 18.0), (860.0, 0.5, 30.0)))
        out.append(value * min(1.0, t * 2000.0))
    return out


def noise(seconds, colour, dice):
    """Hiss, darker the nearer colour is to 0 (each sample keeps that much of the one before)."""
    out, last = [], 0.0
    for _ in range(int(seconds * RATE)):
        last = last * colour + dice.uniform(-1.0, 1.0) * (1.0 - colour)
        out.append(last)
    return out


def loop(samples, blend=0.5):
    """Made to go round without a seam: its end faded into its beginning."""
    n = int(blend * RATE)
    body = samples[n:]
    for i in range(n):
        t = i / n
        body[len(body) - n + i] = body[len(body) - n + i] * (1.0 - t) + samples[i] * t
    return body


def whistle():
    """A steam whistle: two notes a little apart, with the breath of the steam in it."""
    dice = random.Random(3)
    hiss = noise(2.6, 0.5, dice)
    out = []
    for i in range(int(2.6 * RATE)):
        t = i / RATE
        swell = min(1.0, t * 6.0) * min(1.0, (2.6 - t) * 4.0)
        tone = sum(math.sin(2 * math.pi * pitch * t * (1.0 - 0.02 * math.exp(-t * 5.0))) for pitch in (620.0, 742.0, 1240.0)) / 3.0
        out.append((tone * 0.8 + hiss[i] * 0.5) * swell)
    return out


def rain():
    dice = random.Random(4)
    hiss = noise(5.0, 0.35, dice)
    low = noise(5.0, 0.93, dice)
    out = [hiss[i] * 0.7 + low[i] * 2.0 for i in range(len(hiss))]
    # Single drops on something near.
    for _ in range(140):
        at = dice.randrange(len(out) - 400)
        pitch = dice.uniform(1800.0, 4200.0)
        for i in range(300):
            out[at + i] += 0.35 * math.exp(-i / 40.0) * math.sin(2 * math.pi * pitch * i / RATE)
    return loop(out)


def wind():
    dice = random.Random(5)
    base = noise(8.0, 0.985, dice)
    high = noise(8.0, 0.9, dice)
    out = []
    for i in range(len(base)):
        t = i / RATE
        gust = 0.55 + 0.45 * math.sin(2 * math.pi * t / 8.0) * math.sin(2 * math.pi * t / 2.9 + 1.0)
        out.append(base[i] * 6.0 * gust + high[i] * 0.5 * gust * gust)
    return loop(out, 1.0)


def river():
    dice = random.Random(6)
    rush = noise(5.0, 0.6, dice)
    deep = noise(5.0, 0.97, dice)
    out = []
    for i in range(len(rush)):
        t = i / RATE
        out.append(rush[i] * (0.8 + 0.2 * math.sin(2 * math.pi * t * 0.7)) + deep[i] * 5.0)
    return loop(out)


def fire():
    dice = random.Random(7)
    out = [v * 4.0 for v in noise(5.0, 0.96, dice)]
    for _ in range(90):
        at = dice.randrange(len(out) - 300)
        loud = dice.uniform(0.3, 1.0)
        for i in range(dice.randint(20, 200)):
            out[at + i] += loud * dice.uniform(-1.0, 1.0) * math.exp(-i / 30.0)
    return loop(out)


def main(only_missing=False):
    os.makedirs(OUT, exist_ok=True)
    # name: (the sound, whether it goes round and round)
    sounds = {
        "bell_cathedral": lambda: bell(98.0, 7.0),          # a great bell
        "bell_gunilla": lambda: bell(147.0, 6.0),
        "bell_church": lambda: bell(196.0, 5.0),
        "hammer": hammer,
        "whistle": whistle,
        "rain": rain,
        "wind": wind,
        "river": river,
        "fire": fire,
    }
    for name, make in sounds.items():
        if only_missing and os.path.exists(os.path.join(OUT, name + ".wav")):
            continue
        write(name, make())
        print("  made", name)


if __name__ == "__main__":
    main()
