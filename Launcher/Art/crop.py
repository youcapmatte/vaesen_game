"""Makes the shop's pictures (Assets/Products/{product id}.png) from the paintings in Art/Products.

    pip install pillow
    python crop.py [part of a name]

A painting is cut to the shape of its card, around its middle, and made three times as large as the card for sharp screens.
"""
import pathlib
import sys

from PIL import Image, ImageOps

HERE = pathlib.Path(__file__).parent
TARGET = HERE.parent / "NorseGames.Launcher" / "Assets" / "Products"
CARD, COVER = (816, 288), (680, 480)
# The games themselves have a wide card with a squarer picture.
COVERS = {"vaesen", "valhalla"}

for source in sorted((HERE / "Products").glob("*.webp")):
    if len(sys.argv) > 1 and sys.argv[1] not in source.stem:
        continue
    size = COVER if source.stem in COVERS else CARD
    picture = ImageOps.fit(Image.open(source).convert("RGB"), size, Image.Resampling.LANCZOS)
    target = TARGET / (source.stem + ".png")
    picture.save(target, optimize=True)
    print(f"{target.name}: {target.stat().st_size // 1024} KB")
