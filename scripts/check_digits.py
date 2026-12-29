"""Exercise a desktop locator on synthetic frames only. No desktop access."""

import argparse
from collections import Counter, defaultdict
import ctypes as C
import json
from pathlib import Path
import random
import sys

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
import skywiggle as sw  # noqa: E402


def keypad():
    boxes = {0: (96, 665, 446, 766)}
    for n in range(1, 10):
        col, row = (n - 1) % 3, 2 - (n - 1) // 3
        x, y = 180 + 181 * col, 382 + 111 * row
        boxes[n] = (x - 84, y - 50, x + 85, y + 51)
    return boxes


def cases(fonts):
    """Yield image, requested digit(s), and expected boxes. None means absent."""
    rng = random.Random(1225)
    keys = range(1, 10)
    boxes = keypad()
    for i in range(6):
        with Image.open(ROOT / "examples" / f"frame{i}.png") as src:
            frame = src.convert("RGB")
        for key, box in boxes.items():
            erased = frame.copy()
            erased.paste("white", box)
            yield "missing", erased, {key: None}
        for dx in range(4):
            for dy in range(4):
                moved = Image.new("RGB", frame.size, (230, 236, 245))
                moved.paste(frame, (dx, dy))
                yield "moves" if dx or dy else "original", moved, {
                    k: (x + dx, y + dy, r + dx, b + dy)
                    for k in keys
                    for x, y, r, b in [boxes[k]]
                }
        for w, h in [
            (1440, 810),
            (1200, 900),
            (1440, 720),
            (900, 900),
            (720, 900),
            (1440, 618),
        ]:
            left, top = (1440 - w) // 2, (900 - h) // 2
            scaled = Image.new("RGB", frame.size, "black")
            scaled.paste(frame.resize((w, h), Image.Resampling.BICUBIC), (left, top))
            expected = {}
            for key in keys:
                x, y, r, b = boxes[key]
                expected[key] = (
                    left + x * w / 1440,
                    top + y * h / 900,
                    left + ((r - 1) * w) // 1440 + 1,
                    top + ((b - 1) * h) // 900 + 1,
                )
            yield "scale", scaled, expected
        for _ in range(10):
            order = list(keys)
            rng.shuffle(order)
            shuffled = frame.copy()
            for slot, key in enumerate(order, 1):
                shuffled.paste(frame.crop(boxes[key]), boxes[slot])
            yield "shuffle", shuffled, {
                key: boxes[slot] for slot, key in enumerate(order, 1)
            }

    # New positions, spacings, glyph sizes, key order and a static page counter.
    for j in range(12):
        bg = (246, 246, 240)
        image = Image.new("RGB", sw.SIZE, bg)
        draw = ImageDraw.Draw(image)
        order = list(keys)
        rng.shuffle(order)
        x0, y0 = rng.randrange(50, 810), rng.randrange(136, 300)
        dx, dy = rng.randrange(112, 168), rng.randrange(88, 129)
        size = 17 + j % 6
        font = (
            ImageFont.truetype(fonts[j % len(fonts)], size)
            if fonts
            else ImageFont.load_default(size)
        )
        cells = {}
        for i, key in enumerate(order):
            x, y = x0 + dx * (i % 3), y0 + dy * (i // 3)
            cells[key] = (x, y, x + dx - 15, y + dy - 13)
            draw.rounded_rectangle(
                cells[key], radius=10, fill="white", outline="#b0bcc5"
            )
            draw.text(
                (x + (dx - 15) // 2, y + (dy - 13) // 2),
                str(key),
                fill="#262638",
                font=font,
                anchor="mm",
            )
        draw.text((1090, 65), "Page 1 of 5", fill="#212141", font=font)
        yield "independent", image, cells
        for k in (1, 5):
            absent = image.copy()
            absent.paste(bg, cells[k])
            yield "independent_missing", absent, {k: None}


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("library", type=Path, help="Locally built desktop test library")
    args.add_argument(
        "--font",
        action="append",
        default=[],
        help="Optional local font file, repeatable",
    )
    opts = args.parse_args()
    sw.LIB = opts.library.resolve(strict=True)
    counts = defaultdict(Counter)
    with sw.Native() as policy:
        supported = policy.lib.sw_digit_supported
        supported.argtypes = [C.c_void_p, C.c_int32]
        supported.restype = C.c_int
        for group, image, targets in cases(opts.font):
            pixels = image.tobytes("raw", "BGRX")
            for key, box in targets.items():
                a = policy.step(pixels, f"点击{key}键")
                result = "manual"
                if (
                    a.get("query") == key
                    and a["intent"] == key
                    and (a["p"] >= 0.5 if sys.platform == "win32" else a["p"] > 0.5)
                    # The native guard checks the unrounded strength above 1.
                    and supported(policy.ptr, key)
                ):
                    x, y = a["xy"]
                    hit = box and box[0] <= x < box[2] and box[1] <= y < box[3]
                    result = "correct" if hit else "wrong"
                counts[group][result] += 1
    print(json.dumps(counts, indent=2))
    if any(group["wrong"] for group in counts.values()):
        raise SystemExit("A wrong point passed the desktop guard")
    if counts["missing"]["manual"] != 60 or counts["original"]["correct"] != 54:
        raise SystemExit("Unexpected result on a bundled image")


if __name__ == "__main__":
    main()
