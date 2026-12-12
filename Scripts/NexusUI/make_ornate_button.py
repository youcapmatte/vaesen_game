"""The ornate button's layers: frame, plate and glow, at twice the size they are shown at 1080p."""
import os, random, sys
from PIL import Image, ImageDraw, ImageFilter, ImageChops, ImageOps

OUT = sys.argv[1] if len(sys.argv) > 1 else "."
S = 3
W, H = 1024, 144


def shape(inset):
    """The button's outline, drawn in by `inset`: straight edges, slanted shoulders, a point at each end."""
    i = inset
    left = [(64 + i * 0.6, 8 + i), (36 + i * 1.1, 58 + i * 0.25), (6 + i * 2.2, 72), (36 + i * 1.1, 86 - i * 0.25), (64 + i * 0.6, 136 - i)]
    right = [(W - x, y) for x, y in reversed(left)]
    return left + right


def scaled(points):
    return [(x * S, y * S) for x, y in points]


def stroke(d, points, color, width):
    pts = scaled(points) + [scaled(points)[0]]
    d.line(pts, fill=color, width=int(width * S), joint="curve")


def vertical_gradient(top, bottom):
    g = Image.new("RGBA", (W * S, H * S))
    px = g.load()
    for y in range(H * S):
        t = y / (H * S - 1)
        c = tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,)
        for x in range(W * S):
            px[x, y] = c
    return g


def frame():
    # The gilt: light from above, so bright at the top and deeper at the bottom.
    gold = vertical_gradient((236, 208, 140), (132, 102, 52))
    mask = Image.new("L", (W * S, H * S), 0)
    d = ImageDraw.Draw(mask)
    stroke(d, shape(0), 255, 5)
    stroke(d, shape(15), 200, 1.6)
    # A small lozenge inside each point.
    for cx in (58, W - 58):
        d.polygon(scaled([(cx - 9, 72), (cx, 63), (cx + 9, 72), (cx, 81)]), outline=230)
        d.ellipse([(cx - 2.2) * S, (72 - 2.2) * S, (cx + 2.2) * S, (72 + 2.2) * S], fill=230)
    im = Image.new("RGBA", (W * S, H * S), (0, 0, 0, 0))
    # A dark edge under the gilt lifts it off the plate.
    shadow = Image.new("RGBA", (W * S, H * S), (10, 7, 3, 0))
    shadow.putalpha(ImageChops.offset(mask, 0, int(1.5 * S)).filter(ImageFilter.GaussianBlur(1.2 * S)).point(lambda v: int(v * 0.8)))
    im.alpha_composite(shadow)
    gold.putalpha(mask)
    im.alpha_composite(gold)
    # A thin highlight along the upper edge of the outer line.
    hi_mask = Image.new("L", (W * S, H * S), 0)
    stroke(ImageDraw.Draw(hi_mask), [(x, y - 1.3) for x, y in shape(0)], 255, 1.2)
    hi_mask = ImageChops.multiply(hi_mask, mask)
    hi = Image.new("RGBA", (W * S, H * S), (255, 240, 200, 0))
    hi.putalpha(hi_mask.point(lambda v: int(v * 0.7)))
    im.alpha_composite(hi)
    return im.resize((W, H), Image.LANCZOS)


def plate():
    # Aged bronze, as bright as it gets when hovered: the button darkens it for its other states.
    base = vertical_gradient((92, 66, 34), (58, 40, 20))
    random.seed(11)
    noise = Image.effect_noise((W, H), 26).resize((W * S, H * S), Image.BICUBIC).filter(ImageFilter.GaussianBlur(S * 0.7))
    base = ImageChops.add(base, Image.merge("RGBA", (noise, noise, noise, Image.new("L", noise.size, 0))), 1.0, -128)
    base.putalpha(255)
    # Darker towards the edges and the points, as if recessed.
    mask = Image.new("L", (W * S, H * S), 0)
    ImageDraw.Draw(mask).polygon(scaled(shape(3)), fill=255)
    inner = Image.new("L", (W * S, H * S), 0)
    ImageDraw.Draw(inner).polygon(scaled(shape(26)), fill=255)
    inner = inner.filter(ImageFilter.GaussianBlur(16 * S))
    shade = Image.new("RGBA", (W * S, H * S), (14, 9, 4, 0))
    shade.putalpha(ImageOps.invert(inner).point(lambda v: int(v * 0.72)))
    base.alpha_composite(shade)
    base.putalpha(mask)
    return base.resize((W, H), Image.LANCZOS)


def glow():
    w, h = 512, 64
    g = Image.new("L", (w * 2, h * 2), 0)
    d = ImageDraw.Draw(g)
    d.ellipse([w * 0.16, h * 0.62, w * 1.84, h * 1.38], fill=150)
    g = g.filter(ImageFilter.GaussianBlur(h * 0.3))
    core = Image.new("L", (w * 2, h * 2), 0)
    ImageDraw.Draw(core).ellipse([w * 0.5, h * 0.9, w * 1.5, h * 1.1], fill=255)
    core = core.filter(ImageFilter.GaussianBlur(h * 0.1))
    g = ImageChops.lighter(g, core)
    im = Image.new("RGBA", (w * 2, h * 2), (255, 204, 110, 0))
    im.putalpha(g)
    # The very middle is nearly white.
    white = Image.new("RGBA", (w * 2, h * 2), (255, 244, 214, 0))
    white.putalpha(core.point(lambda v: int(v * 0.8)))
    im.alpha_composite(white)
    return im.resize((w, h), Image.LANCZOS)


def grey(im):
    """The same layer without its colour, for a button that can't be pressed."""
    r, g, b, al = im.split()
    l = ImageOps.grayscale(im).point(lambda v: int(v * 0.62))
    return Image.merge("RGBA", (l, l, l, al))


if __name__ == "__main__":
    f, p = frame(), plate()
    f.save(os.path.join(OUT, "T_UI_OrnateButton_Frame.png"))
    p.save(os.path.join(OUT, "T_UI_OrnateButton_Plate.png"))
    grey(f).save(os.path.join(OUT, "T_UI_OrnateButton_Frame_Disabled.png"))
    grey(p).save(os.path.join(OUT, "T_UI_OrnateButton_Plate_Disabled.png"))
    glow().save(os.path.join(OUT, "T_UI_OrnateButton_Glow.png"))
