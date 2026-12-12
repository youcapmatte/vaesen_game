"""Makes the Windows game's icon (VaesenGame/Build/Windows/Application.ico) from the painting icon.png.

    python icon.py     needs Pillow

Unreal puts Application.ico into the .exe when the game is linked, so package the client again after a change.
"""
import pathlib

from PIL import Image, ImageDraw, ImageFilter

HERE = pathlib.Path(__file__).parent
TARGET = HERE.parent.parent / "VaesenGame" / "Build" / "Windows" / "Application.ico"
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
# The letter without the frame: in the smallest sizes the frame is only a blur, and leaves the letter too small to read.
LETTER = (62, 62, 408, 408)


def icon(painting, size):
    picture = painting.crop(LETTER) if size <= 32 else painting.copy()
    n = picture.width * 4
    corners = Image.new("L", (n, n))
    ImageDraw.Draw(corners).rounded_rectangle([0, 0, n - 1, n - 1], n * 0.225, fill=255)
    picture.putalpha(corners.resize(picture.size, Image.LANCZOS))
    picture = picture.resize((size, size), Image.LANCZOS)
    return picture.filter(ImageFilter.UnsharpMask(0.6, 60, 0)) if size <= 64 else picture


if __name__ == "__main__":
    painting = Image.open(HERE / "icon.png").convert("RGB")
    pictures = [icon(painting, size) for size in SIZES]
    pictures[-1].save(TARGET, sizes=[(s, s) for s in SIZES], append_images=pictures[:-1])
    print(f"{TARGET.name}: {TARGET.stat().st_size // 1024} KB")
