"""Draws the shop's pictures (Assets/Products/{product id}.png) and Valhalla's icon (Assets/Games/valhalla.png).

    python draw.py [part of a name]     needs only Python and Microsoft Edge, which turns each drawing into a PNG

A picture is layers from back to front: sky, light, far land, near land, the subject in silhouette, mist, grain.
The same numbers give the same picture every time.
"""
import math
import pathlib
import random
import subprocess
import sys
import tempfile

HERE = pathlib.Path(__file__).parent
ASSETS = HERE.parent / "NorseGames.Launcher" / "Assets"
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"


def path(points, close=True):
    return "M" + " L".join(f"{x:.1f},{y:.1f}" for x, y in points) + ("Z" if close else "")


def ridge(rng, w, h, base, rough, jag, step=14):
    """A line of hills or mountains across the picture, filled to the bottom."""
    phases = [(rng.uniform(0, 6.28), rng.uniform(0.6, 1.4)) for _ in range(4)]
    points = [(-10, h + 10)]
    x = -10
    while x <= w + 10:
        y = base + sum(rough / (i + 1) * math.sin(x / w * 6.28 * f * (i + 1) + p) for i, (p, f) in enumerate(phases))
        points.append((x, y + rng.uniform(-jag, jag)))
        x += step
    points.append((w + 10, h + 10))
    return path(points)


def spruce(rng, x, y, height):
    """A spruce standing at (x, y)."""
    width = height * rng.uniform(0.17, 0.23)
    tiers = max(5, int(height / 9))
    left, right = [], []
    for i in range(tiers):
        t = (i + 1) / tiers
        ty = y - height * (1 - t * 0.93)
        reach = width * t * rng.uniform(0.82, 1.15)
        left += [(x - reach, ty + height * 0.015), (x - reach * 0.42, ty - height * 0.012)]
        reach = width * t * rng.uniform(0.82, 1.15)
        right += [(x + reach, ty + height * 0.015), (x + reach * 0.42, ty - height * 0.012)]
    return path([(x, y - height)] + left + [(x - 1.5, y), (x + 1.5, y)] + right[::-1])


def forest(rng, w, base, low, high, gap, skip=None):
    d, x = [], -10
    while x < w + 10:
        if not (skip and skip[0] < x < skip[1]):
            d.append(spruce(rng, x, base + rng.uniform(-3, 5), rng.uniform(low, high)))
        x += gap * rng.uniform(0.6, 1.4)
    return " ".join(d)


def stars(rng, w, h, count, colour="#fff"):
    return "".join(
        f'<circle cx="{rng.uniform(0, w):.1f}" cy="{rng.uniform(0, h):.1f}" r="{rng.uniform(0.4, 1.5):.2f}" fill="{colour}" opacity="{rng.uniform(0.25, 0.9):.2f}"/>'
        for _ in range(count))


def sparks(rng, cx, cy, sx, sy, count, colour):
    return "".join(
        f'<circle cx="{rng.gauss(cx, sx):.1f}" cy="{rng.gauss(cy, sy):.1f}" r="{rng.uniform(0.6, 2.3):.2f}" fill="{colour}" opacity="{rng.uniform(0.35, 1):.2f}"/>'
        for _ in range(count))


def branch(rng, x, y, angle, length, width, depth, out):
    """A bare tree, limb by limb."""
    x2, y2 = x + math.cos(angle) * length, y + math.sin(angle) * length
    bend = rng.uniform(-0.18, 0.18) * length
    mx, my = (x + x2) / 2 - math.sin(angle) * bend, (y + y2) / 2 + math.cos(angle) * bend
    out.append(f'<path d="M{x:.1f},{y:.1f} Q{mx:.1f},{my:.1f} {x2:.1f},{y2:.1f}" stroke-width="{width:.1f}"/>')
    if depth == 0:
        return
    for _ in range(3 if depth > 3 else 2):
        branch(rng, x2, y2, angle + rng.uniform(-0.75, 0.75), length * rng.uniform(0.64, 0.84), width * 0.62, depth - 1, out)


def linear(name, *stops, horizontal=False):
    end = 'x2="1" y2="0"' if horizontal else 'x2="0" y2="1"'
    return f'<linearGradient id="{name}" x1="0" y1="0" {end}>' + "".join(
        f'<stop offset="{o}" stop-color="{c}" stop-opacity="{a}"/>' for o, c, a in ((s + (1,))[:3] for s in stops)) + "</linearGradient>"


def glow(name, colour, strength=1.0):
    return (f'<radialGradient id="{name}"><stop offset="0" stop-color="{colour}" stop-opacity="{strength}"/>'
            f'<stop offset="0.35" stop-color="{colour}" stop-opacity="{strength * 0.4:.2f}"/>'
            f'<stop offset="1" stop-color="{colour}" stop-opacity="0"/></radialGradient>')


def light(name, cx, cy, r, ry=None):
    return f'<ellipse cx="{cx}" cy="{cy}" rx="{r}" ry="{ry or r}" fill="url(#{name})"/>'


def mist(y, height, colour, opacity, seed):
    return (f'<filter id="mist{seed}" x="0" y="0" width="1" height="1"><feTurbulence type="fractalNoise" baseFrequency="0.006 0.028" numOctaves="4" seed="{seed}"/>'
            f'<feColorMatrix values="0 0 0 0 1  0 0 0 0 1  0 0 0 0 1  2.6 0 0 0 -0.95"/></filter>'
            f'<linearGradient id="fade{seed}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#000"/><stop offset="0.5" stop-color="#fff"/><stop offset="1" stop-color="#000"/></linearGradient>'
            f'<mask id="m{seed}"><rect x="0" y="{y}" width="100%" height="{height}" fill="url(#fade{seed})"/></mask>'
            f'<g mask="url(#m{seed})" opacity="{opacity}"><g style="mix-blend-mode:normal">'
            f'<rect x="0" y="{y}" width="100%" height="{height}" filter="url(#mist{seed})"/>'
            f'<rect x="0" y="{y}" width="100%" height="{height}" fill="{colour}" opacity="0.35"/></g></g>')


def aurora(rng, w, top, colour, count=3, height=120, opacity=0.5):
    """Curtains of northern light."""
    parts = [f'<linearGradient id="au{colour[1:]}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{colour}" stop-opacity="0"/>'
             f'<stop offset="0.75" stop-color="{colour}" stop-opacity="1"/><stop offset="1" stop-color="{colour}" stop-opacity="0"/></linearGradient>'
             f'<filter id="soft{colour[1:]}" x="-0.1" y="-0.3" width="1.2" height="1.6"><feGaussianBlur stdDeviation="5 9"/></filter>'
             f'<g filter="url(#soft{colour[1:]})" opacity="{opacity}">']
    for c in range(count):
        phase, lift = rng.uniform(0, 6.28), top + c * 22
        x = -20
        while x < w + 20:
            y = lift + 26 * math.sin(x / w * 5 + phase) + 10 * math.sin(x / w * 13 + phase * 2)
            tall = height * rng.uniform(0.6, 1.1)
            parts.append(f'<rect x="{x:.0f}" y="{y - tall * 0.5:.0f}" width="9" height="{tall:.0f}" fill="url(#au{colour[1:]})" opacity="{rng.uniform(0.25, 0.8):.2f}"/>')
            x += 8
    return "".join(parts) + "</g>"


def longship(x, y, s, hull="#0a0d0f", sail="#3c1512", sail2="#5d211a", torn=False):
    """A longship, keel at (x, y), s = half its length."""
    k = s / 100
    shields = "".join(
        f'<circle cx="{x + (i - 3.5) * 16 * k:.1f}" cy="{y - 14 * k:.1f}" r="{6.2 * k:.1f}" fill="{"#8a6a2c" if i % 2 else "#5b1f19"}" stroke="{hull}" stroke-width="{1.6 * k:.1f}"/>'
        f'<circle cx="{x + (i - 3.5) * 16 * k:.1f}" cy="{y - 14 * k:.1f}" r="{1.7 * k:.1f}" fill="{hull}"/>' for i in range(8))
    stripes = "".join(
        f'<path d="M{x + (-50 + i * 25) * k:.1f},{y - 112 * k:.1f} Q{x + (-44 + i * 25) * k:.1f},{y - 70 * k:.1f} {x + (-52 + i * 26) * k:.1f},{y - 36 * k:.1f} '
        f'L{x + (-39 + i * 26) * k:.1f},{y - 33 * k:.1f} Q{x + (-31 + i * 25) * k:.1f},{y - 70 * k:.1f} {x + (-38 + i * 25) * k:.1f},{y - 112 * k:.1f}Z" fill="{sail2}"/>'
        for i in range(4))
    holes = ""
    if torn:
        holes = (f'<path d="M{x - 52 * k:.1f},{y - 30 * k:.1f} l{12 * k:.1f},{-22 * k:.1f} l{6 * k:.1f},{18 * k:.1f} l{11 * k:.1f},{-34 * k:.1f} l{7 * k:.1f},{32 * k:.1f} '
                 f'l{15 * k:.1f},{-18 * k:.1f} l{7 * k:.1f},{20 * k:.1f} l{14 * k:.1f},{-40 * k:.1f} l{8 * k:.1f},{36 * k:.1f} l{14 * k:.1f},{-14 * k:.1f} l{10 * k:.1f},{26 * k:.1f}Z" fill="#000"/>'
                 f'<path d="M{x - 20 * k:.1f},{y - 92 * k:.1f} l{10 * k:.1f},{6 * k:.1f} l{-3 * k:.1f},{15 * k:.1f} l{-9 * k:.1f},{-7 * k:.1f}Z M{x + 22 * k:.1f},{y - 78 * k:.1f} l{9 * k:.1f},{4 * k:.1f} l{-5 * k:.1f},{12 * k:.1f}Z" fill="#000"/>')
    return (f'<mask id="sail{int(x)}"><rect width="100%" height="100%" fill="#fff"/>{holes}</mask>'
            f'<g mask="url(#sail{int(x)})"><path d="M{x - 52 * k:.1f},{y - 112 * k:.1f} L{x + 52 * k:.1f},{y - 112 * k:.1f} Q{x + 68 * k:.1f},{y - 72 * k:.1f} {x + 54 * k:.1f},{y - 34 * k:.1f} '
            f'Q{x:.1f},{y - 24 * k:.1f} {x - 56 * k:.1f},{y - 36 * k:.1f} Q{x - 44 * k:.1f},{y - 74 * k:.1f} {x - 52 * k:.1f},{y - 112 * k:.1f}Z" fill="{sail}"/>{stripes}</g>'
            f'<g stroke="{hull}" fill="none" stroke-linecap="round"><path d="M{x:.1f},{y - 6 * k:.1f} V{y - 124 * k:.1f}" stroke-width="{3.4 * k:.1f}"/>'
            f'<path d="M{x - 57 * k:.1f},{y - 113 * k:.1f} H{x + 57 * k:.1f}" stroke-width="{3 * k:.1f}"/>'
            f'<path d="M{x:.1f},{y - 122 * k:.1f} L{x - 88 * k:.1f},{y - 22 * k:.1f} M{x:.1f},{y - 122 * k:.1f} L{x + 88 * k:.1f},{y - 22 * k:.1f}" stroke-width="{0.9 * k:.1f}" opacity="0.8"/></g>'
            f'<path d="M{x - 92 * k:.1f},{y - 18 * k:.1f} Q{x - 108 * k:.1f},{y - 40 * k:.1f} {x - 106 * k:.1f},{y - 62 * k:.1f} q{-12 * k:.1f},{-1 * k:.1f} {-17 * k:.1f},{5 * k:.1f} '
            f'q{2 * k:.1f},{-14 * k:.1f} {17 * k:.1f},{-17 * k:.1f} q{12 * k:.1f},{-1 * k:.1f} {13 * k:.1f},{13 * k:.1f} Q{x - 92 * k:.1f},{y - 36 * k:.1f} {x - 76 * k:.1f},{y - 16 * k:.1f} '
            f'L{x + 76 * k:.1f},{y - 16 * k:.1f} Q{x + 96 * k:.1f},{y - 36 * k:.1f} {x + 98 * k:.1f},{y - 60 * k:.1f} q{7 * k:.1f},{-9 * k:.1f} {12 * k:.1f},{0:.1f} q{1 * k:.1f},{9 * k:.1f} {-5 * k:.1f},{9 * k:.1f} '
            f'Q{x + 104 * k:.1f},{y - 8 * k:.1f} {x + 62 * k:.1f},{y + 6 * k:.1f} Q{x:.1f},{y + 12 * k:.1f} {x - 62 * k:.1f},{y + 6 * k:.1f} Q{x - 84 * k:.1f},{y:.1f} {x - 92 * k:.1f},{y - 18 * k:.1f}Z" fill="{hull}"/>'
            f'{shields}')


def waves(rng, w, h, top, rows, dark, crest):
    out = []
    for r in range(rows):
        y = top + (h - top) * (r / rows) ** 1.25
        size = 3 + r * 2.2
        x, d = -20, f"M-20,{h + 10} L-20,{y:.1f}"
        while x < w + 20:
            run = rng.uniform(26, 48) + r * 9
            d += f" q{run / 2:.1f},{-size * rng.uniform(0.7, 1.6):.1f} {run:.1f},0"
            x += run
        out.append(f'<path d="{d} L{w + 60},{h + 10}Z" fill="{dark}" opacity="{0.45 + 0.5 * r / rows:.2f}" stroke="{crest}" stroke-width="1" stroke-opacity="{0.35 - 0.2 * r / rows:.2f}"/>')
    return "".join(out)


# Head lifted to howl, on a rock; drawn around (0, 0) at its feet, about 200 high.
WOLF = ("M-92,0 C-88,-26 -82,-44 -66,-62 C-78,-58 -104,-40 -122,-12 C-128,-30 -112,-64 -84,-84 C-58,-104 -28,-104 -4,-112 "
        "C10,-122 18,-136 26,-150 L30,-168 L42,-160 L52,-178 L60,-160 C70,-166 82,-184 92,-206 L101,-203 L100,-192 L108,-190 C106,-170 98,-146 84,-130 "
        "C82,-112 74,-92 62,-78 C60,-54 64,-30 72,-8 L82,0 L52,0 C48,-22 42,-40 36,-54 C34,-34 36,-18 42,0 L14,0 C12,-22 10,-38 6,-52 "
        "C-14,-46 -34,-46 -48,-52 C-56,-40 -58,-26 -54,-8 L-46,0 L-70,0 C-72,-14 -70,-24 -66,-34 C-72,-24 -74,-12 -72,0 Z")


def hall(x, y, s, wall="#0c0a08", lit="#ffcf6b"):
    """A great hall seen from the gable, the middle of its threshold at (x, y)."""
    k = s / 100
    def p(*pairs):
        return path([(x + a * k, y - b * k) for a, b in pairs])
    posts = "".join(f'<rect x="{x + (a - 2.5) * k:.1f}" y="{y - 46 * k:.1f}" width="{5 * k:.1f}" height="{46 * k:.1f}" fill="{wall}"/>' for a in (-58, -38, 38, 58))
    return (f'<path d="{p((-72, 0), (-72, 46), (72, 46), (72, 0))}" fill="{lit}" opacity="0.5"/>{posts}'
            f'<path d="{p((-92, 40), (0, 128), (92, 40), (80, 40), (0, 108), (-80, 40))}" fill="{wall}"/>'
            f'<path d="{p((-78, 44), (0, 110), (78, 44))}" fill="#1c130b"/>'
            f'<path d="M{x - 6 * k:.1f},{y - 118 * k:.1f} q{-4 * k:.1f},{-26 * k:.1f} {-30 * k:.1f},{-32 * k:.1f} q{18 * k:.1f},{-2 * k:.1f} {30 * k:.1f},{8 * k:.1f} q{8 * k:.1f},{8 * k:.1f} {6 * k:.1f},{22 * k:.1f} '
            f'q{-2 * k:.1f},{-14 * k:.1f} {6 * k:.1f},{-22 * k:.1f} q{12 * k:.1f},{-10 * k:.1f} {30 * k:.1f},{-8 * k:.1f} q{-26 * k:.1f},{6 * k:.1f} {-30 * k:.1f},{32 * k:.1f}Z" fill="{wall}"/>'
            f'<path d="M{x - 17 * k:.1f},{y:.1f} V{y - 34 * k:.1f} Q{x:.1f},{y - 58 * k:.1f} {x + 17 * k:.1f},{y - 34 * k:.1f} V{y:.1f}Z" fill="#fff1c2"/>'
            f'<circle cx="{x}" cy="{y - 76 * k:.1f}" r="{7 * k:.1f}" fill="{lit}"/>')


def person(x, y, s, colour="#07090a", extra=""):
    k = s / 100
    return (f'<g transform="translate({x},{y}) scale({k:.3f})" fill="{colour}"><circle cx="0" cy="-90" r="9"/>'
            f'<path d="M-9,-80 Q0,-85 9,-80 L17,-44 L20,0 L-20,0 L-17,-44Z"/>{extra}</g>')


# ---- The pictures -----------------------------------------------------------------------------------------------

def longship_of_the_dead(w, h):
    r = random.Random(11)
    return (linear("sky", (0, "#06141a"), (0.6, "#12414a"), (1, "#2d7a78")) + glow("moon", "#c9fff0", 0.9)
            + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + stars(r, w, h * 0.5, 70)
            + light("moon", 430, 120, 230, 190) + '<circle cx="430" cy="96" r="44" fill="#d9fff2" opacity="0.92"/>'
            + f'<path d="{ridge(r, w, h, 190, 14, 5)}" fill="#0d2f35" opacity="0.8"/>'
            + mist(120, 110, "#9fe8d8", 0.5, 3) + waves(r, w, h, 206, 3, "#0b2a30", "#9ff0df")
            + longship(424, 232, 122, "#04090b", "#20464a", "#173539", torn=True)
            + sparks(r, 424, 196, 130, 26, 34, "#8dffe1") + waves(r, w, h, 236, 4, "#05161a", "#8fe6d4") + mist(190, 100, "#bff5ea", 0.75, 8))


def wolfs_chain(w, h):
    r = random.Random(4)
    links, x, y = "", 300, 246
    for i in range(17):
        cx, cy = 130 + i * 17, 246 - 58 * math.sin(i / 16 * math.pi) * 0.35 - i * 2.4
        links += f'<ellipse cx="{cx:.1f}" cy="{cy:.1f}" rx="11" ry="{6.5 if i % 2 else 3.2}" transform="rotate({-10 + i},{cx:.1f},{cy:.1f})"/>'
    return (linear("sky", (0, "#160a12"), (0.55, "#4d1620"), (1, "#a8402a")) + glow("moon", "#ff8a5c", 0.9) + glow("gold", "#ffd37a", 0.8)
            + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + stars(r, w, h * 0.4, 40, "#ffd9c0")
            + light("moon", 470, 120, 300, 230) + '<circle cx="470" cy="118" r="92" fill="#f2895c"/><circle cx="470" cy="118" r="92" fill="url(#moon)" opacity="0.6"/>'
            + '<g fill="#c9623f" opacity="0.5"><circle cx="440" cy="90" r="15"/><circle cx="500" cy="140" r="20"/><circle cx="462" cy="164" r="9"/><circle cx="516" cy="88" r="8"/></g>'
            + f'<path d="{ridge(r, w, h, 196, 20, 8)}" fill="#3b1119"/>' + mist(140, 90, "#ffb08a", 0.4, 5)
            + f'<path d="{forest(r, w, 250, 34, 70, 15, (270, 560))}" fill="#1d090f"/>'
            + '<path d="M230,300 L286,246 L352,236 L420,240 L500,234 L560,252 L640,300Z" fill="#0d0508"/>'
            + f'<g transform="translate(436,242) scale(1.02)"><path d="{WOLF}" fill="#0d0508"/></g>'
            + f'<ellipse cx="300" cy="226" rx="150" ry="40" fill="url(#gold)" opacity="0.35"/><g fill="none" stroke="#ffcf6b" stroke-width="3.2">{links}</g>'
            + sparks(r, 330, 200, 130, 36, 40, "#ffb45c") + f'<path d="{ridge(r, w, h, 274, 6, 4)}" fill="#080305"/>')


def serpents_tide(w, h):
    r = random.Random(21)

    def coil(cx, top, half, thick, shade):
        spines = "".join(
            f'<path d="M{cx + half * math.cos(a) - 6:.1f},{236 - (236 - top) * math.sin(a) + 2:.1f} l{7 * math.cos(a) + 4:.1f},{-20 * math.sin(a) - 3:.1f} l7,{17 * math.sin(a):.1f}Z" fill="{shade}"/>'
            for a in [0.35 + i * 0.2 for i in range(13)])
        arch = f"M{cx - half},{250} C{cx - half},{top - 24} {cx + half},{top - 24} {cx + half},{250}"
        return (f'{spines}<path d="{arch}" fill="none" stroke="{shade}" stroke-width="{thick}"/>'
                f'<path d="{arch}" fill="none" stroke="#5fe0c0" stroke-width="{thick * 0.12:.1f}" opacity="0.5" transform="translate(0,{-thick * 0.36:.1f})"/>'
                f'<path d="{arch}" fill="none" stroke="#0a1f25" stroke-width="{thick * 0.5:.1f}" stroke-dasharray="3 9" opacity="0.6"/>')

    head = ('<g transform="translate(596,92) scale(1.15)"><path d="M62,150 C76,92 70,52 34,36 C10,26 -26,30 -62,48 L-78,60 L-60,62 L-70,74 L-42,70 C-30,76 -14,76 -2,72 C14,84 12,118 -2,150Z" fill="#0c2b30"/>'
            '<path d="M34,36 l14,-26 l4,28 M52,48 l24,-18 l-8,28 M64,72 l24,-6 l-18,22 M10,28 l2,-22 l12,24" fill="#0c2b30"/>'
            '<path d="M-60,62 l6,9 l4,-9 l6,9 l5,-10" fill="#d7f5e6"/><circle cx="-10" cy="47" r="4.6" fill="#ffe07a"/><circle cx="-10" cy="47" r="13" fill="#ffe07a" opacity="0.28"/>'
            '<path d="M36,42 C66,58 74,96 62,146" fill="none" stroke="#5fe0c0" stroke-width="3" opacity="0.5"/></g>')
    return (linear("sky", (0, "#0a1620"), (0.55, "#23505c"), (1, "#8fb9a5")) + glow("sun", "#ffe9b0", 0.8)
            + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + light("sun", 300, 170, 320, 150) + mist(20, 130, "#0a1620", 0.5, 6)
            + '<g stroke="#e9fff6" fill="none" stroke-width="2" opacity="0.85"><path d="M150,-5 l16,44 l-14,6 l22,48 l-10,4 l14,34"/><path d="M152,45 l-24,28 l4,16" stroke-width="1.2"/></g>'
            + waves(r, w, h, 196, 3, "#1d4a53", "#c8f5e4") + coil(470, 108, 62, 34, "#103a40") + coil(720, 150, 50, 28, "#103a40") + head
            + longship(262, 244, 66, "#050b0d", "#7a2a1e", "#b98a3a") + waves(r, w, h, 228, 5, "#0a2329", "#b9f0de")
            + sparks(r, 560, 224, 110, 12, 50, "#e9fff6"))


def roots_of_yggdrasil(w, h):
    r = random.Random(17)
    limbs = []
    for angle in (-2.62, -2.2, -1.82, -1.5, -1.16, -0.8, -0.48):
        branch(r, 408 + math.cos(angle) * 12, 150, angle, 46, 11, 5, limbs)
    roots = "".join(
        f'<path d="M{408 + s * 13},186 C{408 + s * 30},214 {408 + s * b * 0.5:.0f},{206 + d * 0.3:.0f} {408 + s * b},{212 + d}" stroke-width="{t}"/>'
        for s in (-1, 1) for b, d, t in ((70, 70, 13), (150, 50, 10), (240, 60, 8), (330, 34, 5)))
    leaves = sparks(r, 408, 82, 132, 38, 260, "#ffe39a") + sparks(r, 408, 76, 120, 34, 160, "#9df5b8")
    return (linear("sky", (0, "#071018"), (0.6, "#143a3a"), (1, "#2f6b4f")) + glow("life", "#ffe08a", 0.85) + glow("deep", "#58f0b0", 0.7)
            + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + stars(r, w, h * 0.7, 110) + aurora(r, w, 46, "#4fe0a8", 2, 100, 0.35)
            + light("life", 408, 100, 290, 170) + f'<path d="{ridge(r, w, h, 206, 12, 4)}" fill="#0c2726"/>' + mist(140, 90, "#c8ffe0", 0.4, 12)
            + f'<path d="M0,{h} V214 Q200,196 408,192 Q620,196 {w},216 V{h}Z" fill="#07110f"/>' + light("deep", 408, 262, 230, 60)
            + f'<g fill="none" stroke="#050b0a" stroke-linecap="round">{"".join(limbs)}</g>'
            + '<path d="M384,196 C396,176 394,160 390,140 L426,140 C422,160 420,176 434,196Z" fill="#050b0a"/>'
            + f'<g fill="none" stroke="#0b1d19" stroke-linecap="round">{roots}</g><g fill="none" stroke="#7dffc6" stroke-linecap="round" opacity="0.55" transform="translate(0,-2)" style="stroke-width:1.4">{roots.replace("stroke-width", "data-w")}</g>'
            + leaves + sparks(r, 408, 250, 190, 14, 60, "#8dffd0") + person(330, 200, 25) + person(343, 200, 22))


def forge_of_surt(w, h):
    r = random.Random(9)
    lava = "".join(f'<path d="M{x},{y} q{dx},18 {dx * 0.4:.0f},40 t{dx * 0.8:.0f},44 t{dx * 0.3:.0f},60" stroke-width="{t}"/>'
                   for x, y, dx, t in ((200, 108, -22, 5), (214, 108, 20, 4), (640, 132, -18, 4), (652, 130, 26, 5)))
    giant = ('<g transform="translate(424,262) scale(1.12)"><path d="M-64,20 C-70,-50 -76,-92 -54,-120 C-44,-134 -26,-140 -18,-146 C-22,-166 -14,-184 0,-186 C14,-184 22,-166 18,-146 '
             'C30,-140 46,-134 56,-120 C66,-112 78,-124 88,-136 L100,-126 C92,-106 78,-92 62,-92 C62,-50 64,-20 66,20Z" fill="#120504"/>'
             '<path d="M-16,-178 l-18,-20 l6,28 M16,-178 l18,-20 l-6,28" fill="#120504"/>'
             '<path d="M-9,-168 l7,3 M9,-168 l-7,3" stroke="#ffe28a" stroke-width="3.2" stroke-linecap="round"/>'
             '<path d="M-30,-104 l12,20 l-8,14 l16,26 M28,-108 l-8,22 l10,18 l-10,20 M0,-126 l4,18 l-8,14" fill="none" stroke="#ff8b2e" stroke-width="2.4"/>'
             '<g transform="rotate(16,94,-130)"><path d="M88,-120 L84,-232 L94,-256 L104,-232 L100,-120Z" fill="url(#blade)"/><path d="M76,-122 h36 v8 h-36z M90,-114 h8 v24 h-8z" fill="#120504"/></g></g>')
    return (linear("sky", (0, "#140606"), (0.5, "#5a1608"), (1, "#e0641a")) + linear("blade", (0, "#fff6cf"), (0.5, "#ffb52e"), (1, "#f0560e"))
            + glow("fire", "#ffb53f", 0.95) + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + mist(0, 130, "#2b0b06", 0.55, 14)
            + light("fire", 430, 170, 330, 190) + light("fire", 206, 104, 120, 90) + light("fire", 646, 128, 110, 80)
            + '<path d="M-10,290 L70,214 L140,150 L186,106 L226,106 L270,160 L330,220 L400,290Z M470,290 L560,200 L624,130 L668,130 L730,196 L830,270 V290Z" fill="#250a07"/>'
            + f'<g fill="none" stroke="#ff9a2e" stroke-linecap="round">{lava}</g>' + light("fire", 540, 40, 150, 130) + giant
            + f'<path d="{ridge(r, w, h, 256, 8, 7)}" fill="#0b0302"/>' + sparks(r, 430, 140, 210, 80, 170, "#ffc25a") + mist(210, 80, "#ff8b3a", 0.35, 15))


def dance_of_dreams(w, h):
    """The Witch Cat Inn on a November night: one window lit, and someone pale in the yard."""
    r = random.Random(31)
    trees = []
    branch(r, 92, 262, -1.45, 62, 15, 6, trees)
    branch(r, 742, 264, -1.75, 56, 13, 6, trees)
    rain = "".join(f'<path d="M{x:.0f},{y:.0f} l-5,17" opacity="{r.uniform(0.1, 0.4):.2f}"/>' for x, y in ((r.uniform(0, w), r.uniform(-10, h)) for _ in range(170)))
    def window(x, y, lit):
        fill = "#ffc968" if lit else "#27305a"
        return (f'<rect x="{x}" y="{y}" width="17" height="22" fill="{fill}"/><path d="M{x + 8.5},{y} v22 M{x},{y + 10} h17" stroke="#0b0c1c" stroke-width="2"/>'
                + (light("lamp", x + 8, y + 11, 52, 46) if lit else ""))
    inn = ('<path d="M300,254 V150 L318,96 H520 L540,150 V254Z" fill="#0f1128"/><path d="M286,156 L316,88 H524 L554,156 L540,154 L516,100 H324 L300,154Z" fill="#1c2048"/>'
           '<path d="M382,154 L420,62 L458,154Z" fill="#0f1128"/><path d="M372,158 L420,48 L468,158 L458,156 L420,72 L382,156Z" fill="#1c2048"/>'
           '<path d="M338,92 V58 h16 V90Z M488,92 V64 h15 V92Z" fill="#0b0c1c"/><path d="M540,254 V196 L600,206 V254Z" fill="#0c0e22"/><path d="M536,198 L606,210 L604,202 L540,186Z" fill="#1c2048"/>'
           '<path d="M408,254 V214 h24 V254Z" fill="#05060f"/>'
           + window(411, 112, True) + "".join(window(x, 168, False) for x in (318, 352, 470, 504)) + "".join(window(x, 214, x == 470) for x in (318, 352, 470, 504)))
    sign = ('<path d="M262,256 V176 h30" fill="none" stroke="#080914" stroke-width="4"/><path d="M270,178 v7 M288,178 v7" stroke="#080914" stroke-width="1.6"/><path d="M263,185 h32 v25 h-32z" fill="#3a3f72"/>'
            '<path d="M271,207 q-1,-9 4,-11 l-1,-7 l4,3 h3 l4,-3 l-1,7 q5,3 4,11Z" fill="#080914"/>')
    ghost = ('<filter id="haze" x="-1" y="-0.5" width="3" height="2"><feGaussianBlur stdDeviation="1.1"/></filter>' + light("ring", 654, 218, 78, 74)
             + '<g transform="translate(654,262) scale(0.86)" fill="#e6f0ff" filter="url(#haze)"><circle cx="0" cy="-93" r="8.5"/><path d="M-2,-103 q-15,2 -13,30 q-1,14 -5,24 q12,-4 16,-26Z M2,-103 q15,2 13,30 q1,14 5,24 q-12,-4 -16,-26Z" opacity="0.65"/>'
               '<path d="M-8,-83 Q0,-87 8,-83 L10,-54 Q18,-26 17,4 Q8,-4 2,6 Q-6,-4 -17,4 Q-17,-28 -10,-54Z" opacity="0.92"/><path d="M-8,-79 L-14,-42 M8,-79 L14,-42" stroke="#e6f0ff" stroke-width="4" stroke-linecap="round"/>'
               '<circle cx="-3" cy="-93" r="1.5" fill="#1c2048"/><circle cx="3" cy="-93" r="1.5" fill="#1c2048"/></g>')
    return (linear("sky", (0, "#090a1c"), (0.6, "#262a58"), (1, "#56608f")) + glow("moon", "#dfe9ff", 0.8) + glow("ring", "#c3d8ff", 0.8) + glow("lamp", "#ffbb55", 0.75)
            + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + light("moon", 620, 66, 250, 170) + '<circle cx="620" cy="62" r="38" fill="#e9efff"/>' + mist(8, 110, "#1a1c40", 0.6, 24)
            + f'<path d="{forest(r, w, 236, 50, 104, 15)}" fill="#1b1e44"/>' + mist(140, 100, "#cfe0ff", 0.45, 22)
            + f'<path d="M0,{h} V248 Q260,236 430,250 T{w},244 V{h}Z" fill="#0a0c1e"/>' + inn + sign
            + f'<g fill="none" stroke="#06070f" stroke-linecap="round">{"".join(trees)}</g>' + ghost
            + f'<g stroke="#cfdcff" stroke-width="1.1">{rain}</g>' + mist(216, 72, "#dfeaff", 0.65, 23))


def thursday_wolf(w, h):
    r = random.Random(13)

    def cottage(x, y, s):
        return (f'<g transform="translate({x},{y}) scale({s})"><path d="M-34,0 V-26 L0,-52 L34,-26 V0Z" fill="#150f12"/><path d="M-41,-22 L0,-56 L41,-22 L36,-18 L0,-47 L-36,-18Z" fill="#d7dfe8"/>'
                f'<rect x="14" y="-62" width="9" height="20" fill="#150f12"/><rect x="-20" y="-20" width="11" height="11" fill="#ffc45c"/><rect x="6" y="-20" width="11" height="11" fill="#ffc45c"/></g>'
                + light("lamp", x, y - 12 * s, 60 * s, 36 * s))

    return (linear("sky", (0, "#0a1119"), (0.6, "#24384a"), (1, "#6b8494")) + glow("moon", "#fff3d0", 0.8) + glow("lamp", "#ffb84d", 0.65) + glow("eye", "#ffd24a", 0.9)
            + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + stars(r, w, h * 0.45, 50) + light("moon", 560, 88, 260, 180) + '<circle cx="560" cy="84" r="50" fill="#fbf1d6"/>'
            + '<g fill="#dccfa8" opacity="0.6"><circle cx="546" cy="72" r="9"/><circle cx="576" cy="96" r="12"/><circle cx="574" cy="62" r="5"/></g>'
            + f'<path d="{ridge(r, w, h, 176, 18, 4)}" fill="#1c2d3b"/><path d="{forest(r, w, 206, 30, 62, 12)}" fill="#16242f"/>' + mist(130, 90, "#cfe0ea", 0.5, 32)
            + f'<path d="M0,{h} V218 Q220,196 430,216 T{w},206 V{h}Z" fill="#8fa3b3"/><path d="M0,{h} V236 Q240,214 460,238 T{w},230 V{h}Z" fill="#c3d0da"/>'
            + cottage(120, 232, 0.95) + cottage(214, 222, 0.7) + cottage(292, 226, 0.62)
            + '<path d="M420,300 L476,246 L560,232 L640,240 L720,262 L760,300Z" fill="#0a0d11"/>'
            + f'<g transform="translate(566,240) scale(0.94)"><path d="{WOLF}" fill="#080a0d"/></g>'
            + f'<path d="{forest(r, w, 296, 70, 150, 30, (40, 730))}" fill="#06090c"/>'
            + "".join(f'<circle cx="{r.uniform(0, w):.0f}" cy="{r.uniform(0, h):.0f}" r="{r.uniform(0.8, 2.6):.1f}" fill="#fff" opacity="{r.uniform(0.3, 0.9):.2f}"/>' for _ in range(150)))


def valhalla(w, h):
    r = random.Random(7)
    steps = "".join(f'<path d="M{w / 2 - 46 - i * 13},{330 + i * 13} h{92 + i * 26} v14 h{-(92 + i * 26)}Z" fill="{"#2a1f12" if i % 2 else "#362816"}"/>' for i in range(9))
    host = "".join(person(x, 452 + abs(x - w / 2) * 0.05, 62, "#080605",
                          '<path d="M24,0 V-128" stroke="#080605" stroke-width="3.4"/><path d="M24,-146 l-5,20 h10Z"/><circle cx="-18" cy="-46" r="17"/>') for x in (118, 180, 238, 444, 502, 562))
    return (linear("sky", (0, "#0b0f22"), (0.5, "#3a2440"), (1, "#d98a35")) + glow("sun", "#ffd98a", 1)
            + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + stars(r, w, h * 0.45, 130) + aurora(r, w, 70, "#49d7b0", 3, 150, 0.4)
            + light("sun", w / 2, 270, 420, 290)
            + "".join(f'<path d="M{w / 2},290 L{w / 2 + 700 * math.cos(a):.0f},{290 + 700 * math.sin(a):.0f} L{w / 2 + 700 * math.cos(a + 0.05):.0f},{290 + 700 * math.sin(a + 0.05):.0f}Z" fill="#ffe7ad" opacity="0.11"/>' for a in [-3.0 + i * 0.22 for i in range(14)])
            + '<path d="M-10,490 L60,300 L110,340 L170,236 L230,330 L300,280 L390,290 L450,326 L520,226 L580,330 L630,290 L700,490Z" fill="#4a2c3a" opacity="0.85"/>'
            + mist(250, 130, "#ffd9a0", 0.5, 41) + f'<path d="M110,490 Q220,344 {w / 2},330 Q460,344 570,490Z" fill="#20150f"/>'
            + hall(w / 2, 334, 148) + light("sun", w / 2, 306, 170, 100) + steps + host
            + f'<path d="{ridge(r, w, h, 456, 8, 4)}" fill="#080605"/>' + sparks(r, w / 2, 270, 160, 90, 120, "#ffd98a"))


def vaesen(w, h):
    r = random.Random(5)
    trunks = "".join(f'<path d="M{x - t},{h} Q{x - t * 0.5 + r.uniform(-12, 12):.0f},{h / 2} {x - t * 0.4:.0f},-10 H{x + t * 0.4:.0f} Q{x + t * 0.5 + r.uniform(-12, 12):.0f},{h / 2} {x + t},{h}Z"/>'
                     for x, t in ((30, 34), (112, 20), (578, 22), (652, 38)))
    twigs = []
    for x, y, a in ((60, 150, -0.5), (128, 220, -0.9), (566, 190, -2.3), (622, 110, -2.7), (48, 60, 0.1), (640, 40, 3.0)):
        branch(r, x, y, a, 62, 8, 4, twigs)
    return (linear("sky", (0, "#0a1512"), (0.55, "#1f4237"), (1, "#6d8f6a")) + glow("pale", "#d8f0cf", 0.75) + glow("lamp", "#ffbe55", 1)
            + f'<rect width="{w}" height="{h}" fill="url(#sky)"/>' + light("pale", 350, 190, 330, 250)
            + f'<path d="{forest(r, w, 330, 120, 230, 26, (270, 440))}" fill="#1c3a31" opacity="0.85"/>' + mist(180, 170, "#d5ecd2", 0.6, 51)
            # What waits between the trees: antlered, long in the arm, only its eyes clear.
            + '<g transform="translate(356,372)" fill="#0a1512"><path d="M-46,64 C-54,-70 -50,-130 -30,-162 C-22,-176 -16,-184 -14,-196 C-20,-214 -12,-232 0,-232 C12,-232 20,-214 14,-196 C16,-184 22,-176 30,-162 C50,-130 54,-70 46,64Z"/>'
            '<path d="M-34,-150 C-66,-116 -70,-60 -62,-6 l-9,26 M34,-150 C66,-116 70,-60 62,-6 l9,26" fill="none" stroke="#0a1512" stroke-width="10" stroke-linecap="round"/>'
            '<path d="M-8,-226 C-18,-262 -50,-262 -62,-300 M-26,-254 C-30,-276 -22,-290 -28,-308 M-46,-272 C-60,-272 -74,-280 -82,-292 M8,-226 C18,-262 50,-262 62,-300 M26,-254 C30,-276 22,-290 28,-308 M46,-272 C60,-272 74,-280 82,-292" fill="none" stroke="#0a1512" stroke-width="6" stroke-linecap="round"/>'
            '<circle cx="-6" cy="-211" r="2.7" fill="#fff3b8"/><circle cx="6" cy="-211" r="2.7" fill="#fff3b8"/></g>'
            + mist(290, 130, "#cfe6cc", 0.65, 52) + f'<g fill="#050b09">{trunks}</g><g fill="none" stroke="#050b09" stroke-linecap="round">{"".join(twigs)}</g>'
            + f'<path d="M0,{h} V430 Q200,396 340,414 T{w},424 V{h}Z" fill="#060d0a"/>' + light("lamp", 226, 366, 120, 96)
            + person(204, 432, 104, "#040706", '<path d="M-15,-96 h30 l-5,-3 q-1,-14 -10,-14 q-9,0 -10,14Z"/><path d="M12,-74 L23,-64" stroke="#040706" stroke-width="5"/>')
            + '<path d="M222,360 h9 v13 h-9z" fill="#ffe6a6"/>' + sparks(r, 340, 350, 150, 50, 30, "#e9f7c9"))


def icon(w, h):
    planks = "".join(f'<path d="M{x},40 V216" stroke="#3a1512" stroke-width="1.6" opacity="0.8"/>' for x in range(62, 200, 17))
    rivets = "".join(f'<circle cx="{128 + 73 * math.cos(a):.1f}" cy="{128 + 73 * math.sin(a):.1f}" r="3" fill="#6d4c18"/>' for a in [i * math.pi / 8 for i in range(16)])
    axe = ('<path d="M-4,-104 h8 v208 h-8z" fill="#7a5426"/><path d="M4,-96 C22,-98 34,-108 42,-116 C52,-92 52,-66 42,-42 C34,-54 22,-62 4,-62Z" fill="#cfd6d8"/>'
           '<path d="M42,-116 C52,-92 52,-66 42,-42 C46,-66 46,-92 42,-116Z" fill="#fff"/>')
    return (linear("bg", (0, "#33224a"), (1, "#0c0a14")) + glow("sun", "#ffc766", 0.8) + linear("gold", (0, "#f3cc77"), (1, "#a8752a"))
            + f'<rect width="{w}" height="{h}" rx="52" fill="url(#bg)"/>' + light("sun", 128, 112, 130)
            + f'<g transform="translate(128,128) rotate(45)">{axe}</g><g transform="translate(128,128) scale(-1,1) rotate(45)">{axe}</g>'
            + '<circle cx="128" cy="128" r="66" fill="#8e2a20"/><path d="M128,62 A66,66 0 0 1 194,128 H128Z M128,194 A66,66 0 0 1 62,128 H128Z" fill="#d9a441"/>'
            + f'<clipPath id="disc"><circle cx="128" cy="128" r="66"/></clipPath><g clip-path="url(#disc)">{planks}</g>'
            + '<circle cx="128" cy="128" r="73" fill="none" stroke="url(#gold)" stroke-width="13"/>' + rivets
            + '<circle cx="128" cy="128" r="19" fill="url(#gold)" stroke="#5f4012" stroke-width="2.5"/>'
            + f'<rect x="10" y="10" width="{w - 20}" height="{h - 20}" rx="44" fill="none" stroke="#d9a441" stroke-opacity="0.45" stroke-width="3"/>')


CARD, COVER = (816, 288), (680, 480)
PICTURES = {
    "Products/vaesen.png": (vaesen, COVER),
    "Products/vaesen-dance-of-dreams.png": (dance_of_dreams, CARD),
    "Products/vaesen-thursday-wolf.png": (thursday_wolf, CARD),
    "Products/valhalla.png": (valhalla, COVER),
    "Products/valhalla-longship-of-the-dead.png": (longship_of_the_dead, CARD),
    "Products/valhalla-wolfs-chain.png": (wolfs_chain, CARD),
    "Products/valhalla-serpents-tide.png": (serpents_tide, CARD),
    "Products/valhalla-roots-of-yggdrasil.png": (roots_of_yggdrasil, CARD),
    "Products/valhalla-forge-of-surt.png": (forge_of_surt, CARD),
    "Games/valhalla.png": (icon, (256, 256)),
}

# A little grain and dark corners, so the flat shapes read as one painted picture.
FINISH = ('<filter id="grain" x="0" y="0" width="1" height="1"><feTurbulence type="fractalNoise" baseFrequency="0.8" numOctaves="2" seed="2"/><feColorMatrix values="0 0 0 0 0.5  0 0 0 0 0.5  0 0 0 0 0.5  0.9 0 0 0 -0.28"/></filter>'
          '<radialGradient id="corners" cx="0.5" cy="0.45" r="0.75"><stop offset="0.55" stop-color="#000" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity="0.6"/></radialGradient>'
          '<rect width="100%" height="100%" filter="url(#grain)" opacity="0.28" style="mix-blend-mode:overlay"/><rect width="100%" height="100%" fill="url(#corners)"/>')


def main():
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as work:
        for name, (draw, (w, h)) in PICTURES.items():
            if len(sys.argv) > 1 and sys.argv[1] not in name:
                continue
            finish = "" if draw is icon else FINISH
            page = pathlib.Path(work) / "page.html"
            page.write_text(f'<!doctype html><style>html,body{{margin:0;background:transparent;overflow:hidden}}svg{{display:block}}</style>'
                            f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}">{draw(w, h)}{finish}</svg>', encoding="utf-8")
            target = ASSETS / name
            target.parent.mkdir(parents=True, exist_ok=True)
            # Edge's window cannot be as small as an icon: the window is larger and the picture is what --window-size says.
            subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--no-first-run", f"--user-data-dir={work}\\profile",
                            "--default-background-color=00000000", f"--window-size={w},{h}", f"--screenshot={target}", page.as_uri()],
                           check=True, capture_output=True, timeout=120)
            print(f"{name}: {target.stat().st_size // 1024} KB")


if __name__ == "__main__":
    main()
