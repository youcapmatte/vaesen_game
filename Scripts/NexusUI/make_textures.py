"""Draws the Nexus UI textures that replace the UI kit's low-resolution crops.

The kit's own crops are 33 to 116 pixels high, opaque, and cut out of a mock-up; stretched over a panel they blur.
These are drawn instead, with alpha, at twice the size they are shown at 1080p, in the kit's colours.
Run:  PYTHONPATH=F:/Caches/pillow python make_textures.py   (writes into Textures/ beside this file)
"""
import os, random
from PIL import Image, ImageDraw, ImageFilter, ImageChops

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "Textures")
S = 4  # supersampling

BRASS = (142, 118, 72)
ACCENT = (214, 184, 116)
MUTED = (157, 149, 130)
SURFACE = (35, 40, 44)
PANEL = (20, 24, 24)
INK = (13, 16, 17)
WARM = (58, 43, 22)
WARM_DARK = (38, 28, 15)
RARITY = {"Uncommon": (86, 128, 70), "Rare": (70, 116, 170), "Epic": (126, 86, 170)}


def canvas(w, h):
    return Image.new("RGBA", (w * S, h * S), (0, 0, 0, 0))


def finish(im, name):
    w, h = im.size
    im = im.resize((w // S, h // S), Image.LANCZOS)
    im.save(os.path.join(OUT, name + ".png"))
    return im


def rect(d, x0, y0, x1, y1, fill=None, outline=None, width=1):
    d.rectangle([x0 * S, y0 * S, x1 * S - 1, y1 * S - 1], fill=fill, outline=outline, width=width * S)


def line(d, pts, color, width=1):
    d.line([(x * S, y * S) for x, y in pts], fill=color, width=width * S)


def a(color, alpha):
    return color + (int(alpha * 255),)


def glow(w, h, color, strength, inset):
    """A soft light inside the edges."""
    g = Image.new("L", (w * S, h * S), 0)
    d = ImageDraw.Draw(g)
    d.rectangle([0, 0, w * S - 1, h * S - 1], outline=int(255 * strength), width=inset * S)
    g = g.filter(ImageFilter.GaussianBlur(inset * S * 0.6))
    layer = Image.new("RGBA", (w * S, h * S), color + (0,))
    layer.putalpha(g)
    return layer


def ticks(d, w, h, color, length=7, inset=3):
    """Small corner marks, the frame's one ornament."""
    for cx, cy, sx, sy in ((inset, inset, 1, 1), (w - inset, inset, -1, 1), (inset, h - inset, 1, -1), (w - inset, h - inset, -1, -1)):
        line(d, [(cx, cy + sy * length), (cx, cy), (cx + sx * length, cy)], color, 1)


def button(name, fill, border, inner, glow_color=None, glow_strength=0.0):
    w, h = 128, 64
    im = canvas(w, h)
    d = ImageDraw.Draw(im)
    rect(d, 1, 1, w - 1, h - 1, fill=fill)
    if glow_color:
        im.alpha_composite(glow(w, h, glow_color, glow_strength, 10))
        d = ImageDraw.Draw(im)
    rect(d, 0, 0, w, h, outline=border, width=1)
    rect(d, 4, 4, w - 4, h - 4, outline=inner, width=1)
    finish(im, name)


def hero_button(name, lift, glow_strength, edge):
    """The one grand button of a screen (Log in): a gilt double border, an ornament at each end, light on its edges.

    Drawn at the height it is shown at (64): its top and bottom halves are the nine-slice's edges, so the ornaments
    at the ends keep their shape and only the middle stretches sideways.
    """
    w, h = 256, 64
    im = canvas(w, h)
    px = im.load()
    # A warm, dark plate, a little lighter across the middle.
    for y in range(2 * S, (h - 2) * S):
        t = abs(y / (h * S - 1) - 0.5) * 2
        c = tuple(int(WARM_DARK[i] * (0.55 + lift) + (WARM[i] - WARM_DARK[i]) * (1 - t) * (0.9 + lift)) for i in range(3))
        for x in range(2 * S, (w - 2) * S):
            px[x, y] = c + (250,)
    # Light gathered on the top and bottom edges, strongest in the middle.
    g = Image.new("L", (w * S, h * S), 0)
    gd = ImageDraw.Draw(g)
    for y0 in (0, h - 4):
        gd.ellipse([w * S * 0.3, (y0 - 5) * S, w * S * 0.7, (y0 + 9) * S], fill=int(255 * glow_strength))
    g = g.filter(ImageFilter.GaussianBlur(4 * S))
    light = Image.new("RGBA", (w * S, h * S), (255, 196, 96, 0))
    light.putalpha(g)
    im.alpha_composite(light)
    d = ImageDraw.Draw(im)
    # The border: gilt outside, a dark gap, a fine line inside.
    rect(d, 0, 0, w, h, outline=a(edge, 1.0), width=2)
    rect(d, 2, 2, w - 2, h - 2, outline=(24, 17, 9, 255), width=2)
    rect(d, 5, 5, w - 5, h - 5, outline=a(BRASS, 0.75), width=1)
    # A bright run along the middle of the top and bottom edges.
    for y in (1, h - 1):
        for x in range(w * S):
            k = max(0.0, 1 - abs(x / (w * S - 1) - 0.5) * 3.2)
            if k > 0:
                for yy in range(int((y - 1) * S), int((y + 1) * S)):
                    r, gg, b, al = px[x, yy]
                    px[x, yy] = (int(r + (255 - r) * k * 0.8), int(gg + (232 - gg) * k * 0.8), int(b + (170 - b) * k * 0.8), al)
    d = ImageDraw.Draw(im)
    # At each end: a lozenge with a bead in it, a curl above and below, and a point towards the label.
    gold = a(ACCENT, 1.0)
    cy = h / 2
    for cx, sx in ((22, 1), (w - 22, -1)):
        for sy in (-1, 1):
            # From the lozenge's tip out to the corner, then a short run along the inner line.
            line(d, [(cx, cy + sy * 11), (cx - sx * 12, cy + sy * 22), (cx + sx * 6, cy + sy * 22)], a(BRASS, 1.0), 1)
            d.arc([(cx - 4 + sx * 8) * S, (cy + sy * 17 - 4) * S, (cx + 4 + sx * 8) * S, (cy + sy * 17 + 4) * S], 0, 360, fill=a(BRASS, 0.9), width=S)
        d.polygon([((cx - 8) * S, cy * S), (cx * S, (cy - 11) * S), ((cx + 8) * S, cy * S), (cx * S, (cy + 11) * S)], fill=(30, 21, 10, 255))
        line(d, [(cx - 8, cy), (cx, cy - 11), (cx + 8, cy), (cx, cy + 11), (cx - 8, cy)], gold, 1)
        d.ellipse([(cx - 2.5) * S, (cy - 2.5) * S, (cx + 2.5) * S, (cy + 2.5) * S], fill=gold)
        d.polygon([((cx + sx * 11) * S, (cy - 3) * S), ((cx + sx * 22) * S, cy * S), ((cx + sx * 11) * S, (cy + 3) * S)], fill=a(BRASS, 1.0))
    finish(im, name)


def slot(name, fill, border, border_width=1, tick=None, glow_color=None, glow_strength=0.0):
    w = h = 128
    im = canvas(w, h)
    d = ImageDraw.Draw(im)
    if fill:
        rect(d, 1, 1, w - 1, h - 1, fill=fill)
    if glow_color:
        im.alpha_composite(glow(w, h, glow_color, glow_strength, 14))
        d = ImageDraw.Draw(im)
    rect(d, 0, 0, w, h, outline=border, width=border_width)
    if tick:
        ticks(d, w, h, tick)
    finish(im, name)


def fading_line(name, w, h, color, thickness=1, diamond=0):
    im = canvas(w, h)
    px = im.load()
    y0 = (h * S - thickness * S) // 2
    for x in range(w * S):
        t = x / (w * S - 1)
        alpha = int(255 * min(1.0, 4 * t * (1 - t) * 1.6))
        for y in range(y0, y0 + thickness * S):
            px[x, y] = color + (alpha,)
    if diamond:
        d = ImageDraw.Draw(im)
        cx, cy = w / 2, h / 2
        d.polygon([((cx - diamond) * S, cy * S), (cx * S, (cy - diamond) * S), ((cx + diamond) * S, cy * S), (cx * S, (cy + diamond) * S)], fill=(0, 0, 0, 0), outline=None)
        line(d, [(cx - diamond, cy), (cx, cy - diamond), (cx + diamond, cy), (cx, cy + diamond), (cx - diamond, cy)], color + (255,), 1)
    finish(im, name)


def main():
    os.makedirs(OUT, exist_ok=True)
    random.seed(1890)

    # Panel background: a quiet grain that tiles.
    n = 256
    grain = Image.new("RGB", (n, n))
    px = grain.load()
    for y in range(n):
        for x in range(n):
            v = random.gauss(0, 2.2)
            px[x, y] = tuple(max(0, min(255, int(c + v + (0.6 * v if i == 0 else 0)))) for i, c in enumerate(PANEL))
    soft = grain.filter(ImageFilter.GaussianBlur(0.6))
    # Blurring breaks the seam; wrap-blend it back.
    grain = ImageChops.offset(soft, n // 2, n // 2).filter(ImageFilter.GaussianBlur(0.3))
    grain.convert("RGBA").save(os.path.join(OUT, "T_UI_Panel_Background.png"))

    # An inner frame: one fine line and corner marks, for panels inside the window and for tooltips.
    im = canvas(128, 128)
    d = ImageDraw.Draw(im)
    rect(d, 1, 1, 127, 127, fill=a(INK, 0.55))
    rect(d, 0, 0, 128, 128, outline=a(BRASS, 0.55), width=1)
    ticks(d, 128, 128, a(ACCENT, 0.8), length=10, inset=4)
    finish(im, "T_UI_Inset_Frame")

    button("T_UI_Button_Normal", a(INK, 0.96), a(BRASS, 0.75), a(BRASS, 0.18))
    button("T_UI_Button_Hovered", a(WARM, 0.96), a(ACCENT, 1.0), a(ACCENT, 0.30), ACCENT, 0.22)
    button("T_UI_Button_Pressed", a(WARM_DARK, 0.98), a(BRASS, 1.0), a(BRASS, 0.30))
    button("T_UI_Button_Disabled", a(INK, 0.6), a(MUTED, 0.30), a(MUTED, 0.08))
    hero_button("T_UI_Button_Hero_Normal", 0.0, 0.55, (176, 146, 86))
    hero_button("T_UI_Button_Hero_Hovered", 0.25, 0.95, ACCENT)
    hero_button("T_UI_Button_Hero_Pressed", -0.15, 0.35, BRASS)
    # The chosen tab and the main action: lit, but not hovered.
    button("T_UI_Button_Active", a(WARM, 0.92), a(ACCENT, 0.9), a(ACCENT, 0.22), ACCENT, 0.14)

    # A dark well with a soft lighter rim inside its edge, as if recessed.
    slot("T_UI_Slot_Empty", a(INK, 0.94), (74, 70, 61, 255), tick=a(BRASS, 0.7), glow_color=(120, 108, 84), glow_strength=0.10)
    # Laid over a picture to fade its edges into the panel around it (the character in the equipment panel).
    im = canvas(256, 256)
    im.alpha_composite(glow(256, 256, (12, 15, 16), 1.0, 46))
    finish(im, "T_UI_Vignette")
    slot("T_UI_Slot_Hover", None, a(BRASS, 1.0), glow_color=ACCENT, glow_strength=0.16)
    slot("T_UI_Slot_Selected", None, a(ACCENT, 1.0), border_width=2, tick=a(ACCENT, 1.0), glow_color=ACCENT, glow_strength=0.30)
    slot("T_UI_Slot_Refused", None, (150, 60, 50, 255), glow_color=(150, 60, 50), glow_strength=0.25)
    for rarity, color in RARITY.items():
        slot("T_UI_Slot_" + rarity, None, a(color, 1.0), border_width=2, glow_color=color, glow_strength=0.18)

    fading_line("T_UI_Divider", 512, 4, BRASS, 1)
    fading_line("T_UI_Ornament", 128, 16, ACCENT, 1, diamond=5)

    # Under the chosen page in the top bar: a line with a diamond, and a little light above it.
    w, h = 360, 176
    im = canvas(w, h)
    light = Image.new("L", (w * S, h * S), 0)
    ImageDraw.Draw(light).ellipse([70 * S, 120 * S, 290 * S, 220 * S], fill=46)
    light = light.filter(ImageFilter.GaussianBlur(26 * S))
    layer = Image.new("RGBA", im.size, ACCENT + (0,))
    layer.putalpha(light)
    im.alpha_composite(layer)
    px = im.load()
    for x in range(40 * S, 320 * S):
        t = (x - 40 * S) / (280 * S - 1)
        alpha = int(255 * min(1.0, 4 * t * (1 - t) * 1.5))
        for y in range(165 * S, 167 * S):
            px[x, y] = ACCENT + (alpha,)
    d = ImageDraw.Draw(im)
    cx, cy, r = 180, 166, 7
    d.polygon([((cx - r) * S, cy * S), (cx * S, (cy - r) * S), ((cx + r) * S, cy * S), (cx * S, (cy + r) * S)], fill=a(INK, 1.0))
    line(d, [(cx - r, cy), (cx, cy - r), (cx + r, cy), (cx, cy + r), (cx - r, cy)], a(ACCENT, 1.0), 2)
    finish(im, "T_UI_Nav_Selected")

    # A key cap for the key hints.
    im = canvas(48, 48)
    d = ImageDraw.Draw(im)
    rect(d, 1, 1, 47, 47, fill=a(INK, 0.9))
    rect(d, 0, 0, 48, 48, outline=a(MUTED, 0.7), width=1)
    finish(im, "T_UI_KeyCap")

    # The trough a progress bar's fill lies in.
    im = canvas(64, 16)
    d = ImageDraw.Draw(im)
    rect(d, 1, 1, 63, 15, fill=a(INK, 0.95))
    rect(d, 0, 0, 64, 16, outline=a(BRASS, 0.5), width=1)
    finish(im, "T_UI_Bar_Frame")

    # The close button: a square with a cross, quiet and lit.
    for name, border, cross in (("T_UI_Close_Normal", a(BRASS, 0.6), a(MUTED, 1.0)), ("T_UI_Close_Hovered", a(ACCENT, 1.0), a(ACCENT, 1.0))):
        im = canvas(64, 64)
        d = ImageDraw.Draw(im)
        rect(d, 1, 1, 63, 63, fill=a(INK, 0.9))
        rect(d, 0, 0, 64, 64, outline=border, width=1)
        line(d, [(20, 20), (44, 44)], cross, 2)
        line(d, [(44, 20), (20, 44)], cross, 2)
        finish(im, name)


if __name__ == "__main__":
    main()
