#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Draws Gantry's logo and icons from the pixel grids below. Needs Pillow. Run it after changing a grid:

    python Assets/gantry/build_logo.py
"""

from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / "SS14.Launcher/Assets"
APP = ROOT / "PublishFiles/Space Station 14 Launcher.app/Contents/Resources"

IVORY, CHARCOAL, EDGE = "#ede6d2", "#1c1b18", "#4b4739"
# The six bars of the Wolfgate logo.
SPECTRUM = ["#56d4dc", "#7cc96f", "#e3c15c", "#e08a3e", "#d95f4b", "#c06bb4"]

LETTERS = {
    "G": ".#######/########/##....../##....../##..####/##..####/##....##/########/.######.",
    "A": ".######./########/##....##/##....##/########/########/##....##/##....##/##....##",
    "N": "##....##/###...##/####..##/#####.##/##.#####/##..####/##...###/##....##/##....##",
    "T": "########/########/...##.../...##.../...##.../...##.../...##.../...##.../...##...",
    "R": "#######./########/##....##/##....##/########/#######./##..###./##...###/##....##",
    "Y": "##....##/##....##/##....##/########/.######./...##.../...##.../...##.../...##...",
}
ROCKET = (
    "...##.../...##.../..####../..####../.######./.##..##./.##..##./.######./.######./"
    ".######./.######./.######./.######./########/########/##.##.##/#..##..#"
)


class Grid:
    """Colored rectangles on a grid of pixels."""

    def __init__(self, width, height):
        self.width, self.height, self.rects = width, height, []

    def rect(self, color, x, y, width, height):
        self.rects.append((color, x, y, width, height))

    def bits(self, color, rows, x, y):
        for dy, row in enumerate(rows.split("/")):
            start = None
            for dx, bit in enumerate(row + "."):
                if bit == "#" and start is None:
                    start = dx
                elif bit != "#" and start is not None:
                    self.rect(color, x + start, y + dy, dx - start, 1)
                    start = None

    def add(self, other, x, y):
        self.rects += [(c, x + rx, y + ry, w, h) for c, rx, ry, w, h in other.rects]

    def image(self, scale=1):
        image = Image.new("RGBA", (self.width, self.height))
        for color, x, y, w, h in self.rects:
            image.paste(color, (x, y, x + w, y + h))
        return image.resize((self.width * scale, self.height * scale), Image.Resampling.NEAREST)

    def svg(self):
        body = "".join(f'<path fill="{c}" d="M{x} {y}h{w}v{h}h-{w}z"/>' for c, x, y, w, h in self.rects)
        return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {self.width} {self.height}" '
                f'shape-rendering="crispEdges">{body}</svg>\n')


def wordmark():
    grid = Grid(58, 9)
    for i, letter in enumerate("GANTRY"):
        grid.bits(IVORY, LETTERS[letter], i * 10, 0)
    return grid


def mark():
    """The tower, whose arms are the six bars, and the rocket beside it."""
    grid = Grid(24, 24)
    grid.rect(IVORY, 2, 3, 2, 18)
    for i, color in enumerate(SPECTRUM):
        grid.rect(color, 4, 3 + i * 3, 7, 2)
    grid.bits(IVORY, ROCKET, 13, 3)
    grid.rect(IVORY, 2, 21, 20, 1)
    return grid


def logo():
    grid = Grid(90, 24)
    grid.add(mark(), 0, 0)
    grid.add(wordmark(), 31, 8)
    return grid


def icon():
    """32 x 32, with the cut corners of the game's windows."""
    grid = Grid(32, 32)
    for y in range(32):
        left = 4 - y // 2 * 2 if y < 4 else 0
        right = (y - 26) // 2 * 2 if y >= 28 else 0
        grid.rect(EDGE, left, y, 32 - left - right, 1)
        if 0 < y < 31:
            grid.rect(CHARCOAL, left + 1, y, 30 - left - right, 1)
    grid.rect(EDGE, 2, 2, 3, 1)
    grid.rect(EDGE, 0, 4, 3, 1)
    grid.rect(EDGE, 29, 27, 3, 1)
    grid.rect(EDGE, 27, 29, 3, 1)
    grid.add(mark(), 4, 4)
    return grid


def small_icon():
    """16 x 16. The large one would turn to mush at this size."""
    grid = Grid(16, 16)
    grid.rect(CHARCOAL, 1, 0, 15, 1)
    grid.rect(CHARCOAL, 0, 1, 16, 14)
    grid.rect(CHARCOAL, 0, 15, 15, 1)
    grid.rect(IVORY, 2, 2, 1, 11)
    for i, color in enumerate(SPECTRUM):
        grid.rect(color, 3, 2 + i * 2, 4, 1)
    grid.rect(IVORY, 10, 2, 1, 1)
    grid.rect(IVORY, 9, 3, 3, 7)
    grid.rect(IVORY, 8, 10, 5, 2)
    grid.rect(CHARCOAL, 10, 5, 1, 2)
    grid.rect(IVORY, 2, 13, 12, 1)
    return grid


def icon_image(size):
    if size < 32:
        return small_icon().image(3).resize((size, size), Image.Resampling.BOX)
    if size % 32 == 0:
        return icon().image(size // 32)
    return icon().image(3).resize((size, size), Image.Resampling.BOX)


def main():
    here = Path(__file__).parent
    for name, grid in ("logo", logo()), ("wordmark", wordmark()), ("icon", icon()), ("icon-small", small_icon()):
        (here / f"{name}.svg").write_text(grid.svg(), encoding="utf-8", newline="\n")

    # 16 times its size, so it can be shown at any scaling without looking soft.
    wordmark().image(16).save(ASSETS / "logo-long.png", optimize=True)

    sizes = [16, 24, 32, 48, 64, 128, 256]
    images = [icon_image(size) for size in sizes]
    images[-1].save(ASSETS / "icon.ico", sizes=[(s, s) for s in sizes], append_images=images[:-1])

    big = icon_image(1024)
    rest = [icon_image(size) for size in (16, 32, 64, 128, 256, 512)]
    for path in APP / "ss14.icns", APP / "Space Station 14.app/Contents/Resources/ss14.icns":
        big.save(path, append_images=rest)


if __name__ == "__main__":
    main()
