"""Builds docs/screenshots/demo.gif from the frames make-screenshots.ps1 saves: make-gif.py <frames> <out>."""
import sys
from pathlib import Path

from PIL import Image

WIDTH = 640
# Frame number and how long it is shown, in milliseconds.
FRAMES = [(1, 1200), (2, 1800), (3, 2200), (4, 2000), (5, 1800), (6, 2800), (7, 2000), (8, 2400)]

folder, out = Path(sys.argv[1]), sys.argv[2]
present = [(folder / f"frame{n}.png", ms) for n, ms in FRAMES if (folder / f"frame{n}.png").exists()]
images = [Image.open(path).convert("RGB") for path, _ in present]
images = [i.resize((WIDTH, round(i.height * WIDTH / i.width)), Image.LANCZOS) for i in images]

# One palette for every frame keeps the file small and the colors steady.
sheet = Image.new("RGB", (WIDTH, images[0].height * len(images)))
for index, image in enumerate(images):
    sheet.paste(image, (0, index * images[0].height))
palette = sheet.quantize(colors=64, dither=Image.Dither.NONE)
frames = [i.quantize(palette=palette, dither=Image.Dither.NONE) for i in images]
frames[0].save(out, save_all=True, append_images=frames[1:], duration=[ms for _, ms in present], loop=0, optimize=True)
