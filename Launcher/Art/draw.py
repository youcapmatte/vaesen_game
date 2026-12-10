"""Draws Valhalla's icon (Assets/Games/valhalla.png). The shop's pictures come from crop.py.

    python draw.py [part of a name]     needs only Python and Microsoft Edge, which turns each drawing into a PNG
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


# Head lifted to howl, on a rock; drawn around (0, 0) at its feet, about 200 high.


# ---- The pictures -----------------------------------------------------------------------------------------------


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


PICTURES = {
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
