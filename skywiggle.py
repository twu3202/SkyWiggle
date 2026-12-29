"""Run the local policy on in-memory frames. No event injection."""

import argparse
import ctypes as C
import json
import math
from pathlib import Path
import statistics
import sys
import time

ROOT = Path(__file__).resolve().parent
LIB = ROOT / "build" / {"darwin": "sky.dylib", "win32": "sky.dll"}.get(sys.platform, "sky.so")
SIZE = (1440, 900)


class Output(C.Structure):
    _fields_ = [
        (k, C.c_int32)
        for k in ("intent", "number", "query", "x", "y", "direction", "tiles", "delta")
    ] + [("probability", C.c_float), ("score", C.c_float)]


class Native:
    def __init__(self):
        lib = C.CDLL(str(LIB))
        lib.sw_create.argtypes = []
        lib.sw_create.restype = C.c_void_p
        lib.sw_destroy.argtypes = [C.c_void_p]
        lib.sw_destroy.restype = None
        lib.sw_step.argtypes = [
            C.c_void_p,
            C.c_char_p,
            C.c_size_t,
            C.POINTER(C.c_uint32),
            C.c_size_t,
            C.POINTER(Output),
        ]
        lib.sw_step.restype = C.c_int
        # The portable policy reports its depth. The separate desktop ABI
        # can also be used by the synthetic digit checker without this export.
        self.depth = getattr(lib, "sw_last_depth", None)
        if self.depth is not None:
            self.depth.argtypes = [C.c_void_p]
            self.depth.restype = C.c_int
        self._snapshot = getattr(lib, "sw_snapshot", None)
        self._retarget = getattr(lib, "sw_retarget", None)
        self._ticket = 0
        if self._snapshot is not None and self._retarget is not None:
            self._snapshot.argtypes = [C.c_void_p]
            self._snapshot.restype = C.c_uint64
            self._retarget.argtypes = [
                C.c_void_p, C.c_uint64, C.POINTER(C.c_uint32), C.c_size_t, C.POINTER(Output),
            ]
            self._retarget.restype = C.c_int
        self.lib = lib
        self.ptr = lib.sw_create()
        if not self.ptr:
            raise MemoryError("engine")

    def close(self):
        if self.ptr:
            self.lib.sw_destroy(self.ptr)
            self.ptr = None
            self._ticket = 0

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        self.close()

    def step(self, raw, text=None):
        """Pass 1440x900 BGRA bytes. Supply text on a new task, None to continue."""
        if not self.ptr:
            raise RuntimeError("Engine is closed")
        self._ticket = 0
        if not isinstance(raw, bytes) or len(raw) != SIZE[0] * SIZE[1] * 4:
            raise ValueError("Expected 1440x900 BGRA bytes")
        if text is not None and (not isinstance(text, str) or not 1 <= len(text) <= 44):
            raise ValueError("goal")
        codes = (C.c_uint32 * len(text))(*map(ord, text)) if text else None
        v = Output()
        rc = self.lib.sw_step(
            self.ptr, raw, len(raw), codes, len(text or ""), C.byref(v)
        )
        if rc:
            raise ValueError(f"native step error {rc}")
        if self._snapshot is not None and self._retarget is not None:
            self._ticket = self._snapshot(self.ptr)
        return self._prediction(v)

    @property
    def snapshot(self):
        """Opaque ID of the last accepted raw frame, local to this library."""
        return self._ticket or None

    def retarget(self, snapshot, text):
        """Propose a *new* goal on an explicit, immutable previous frame.

        Supply new pixels to step() whenever the observation changes. A
        snapshot proves identity, never freshness or permission to act.
        """
        if not self.ptr:
            raise RuntimeError("Engine is closed")
        if self._retarget is None:
            raise NotImplementedError("Snapshot queries require the Windows x64 or macOS arm64 build")
        if type(snapshot) is not int or not snapshot or snapshot != self._ticket:
            raise ValueError("Expired or foreign snapshot")
        if not isinstance(text, str) or not 1 <= len(text) <= 44:
            raise ValueError("goal")
        codes = (C.c_uint32 * len(text))(*map(ord, text))
        v = Output()
        rc = self._retarget(self.ptr, snapshot, codes, len(text), C.byref(v))
        if rc:
            self._ticket = 0
            raise ValueError(f"native retarget error {rc}")
        return self._prediction(v)

    def _prediction(self, v):
        item = dict(
            intent=v.intent, number=v.number, p=v.probability, delta=v.delta,
        )
        if self.depth is not None:
            item["passes"] = self.depth(self.ptr)
        if v.query >= 0:
            return dict(
                op="point",
                query=v.query,
                xy=[v.x, v.y],
                strength=round(v.score, 3),
                tiles=v.tiles,
                **item,
            )
        if v.direction:
            return dict(op="wheel", direction=v.direction, xy=[v.x, v.y], **item)
        return dict(op={22: "escape", 23: "done", 28: "stop"}[v.intent], **item)


def verify_completion(action, readback, *, timeout_s=0.3, max_checks=4, interval_s=0.02):
    """Check a terminal proposal using an independent, nonblocking observation.

    readback() returns True on a verified match, False on a contradiction
    or None when no fresh evidence is available. Never resend an action here.
    The deadline limits polling. The caller must bound its own I/O.
    """
    op = action["op"]
    if op != "done":
        return "stopped" if op == "stop" else "running"
    if (not isinstance(max_checks, int) or max_checks < 1
            or not math.isfinite(timeout_s) or timeout_s <= 0
            or not math.isfinite(interval_s) or interval_s < 0):
        raise ValueError("Expected a finite deadline and a positive check limit")
    deadline = time.monotonic() + timeout_s
    for i in range(max_checks):
        if time.monotonic() >= deadline:
            break
        verdict = readback()
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            break
        if verdict is True:
            return "confirmed"
        if verdict is False:
            return "mismatch"
        if verdict is not None:
            raise TypeError("readback must return True, False or None")
        if i + 1 < max_checks and interval_s:
            time.sleep(min(interval_s, remaining))
    return "unverified"


def image_bytes(path):
    """Fit the image into the canvas. Results refer to this padded canvas."""
    from PIL import Image, ImageOps

    with Image.open(path, formats=["PNG", "JPEG"]) as src:
        if src.width * src.height > 40_000_000:
            raise ValueError("Screenshot exceeds 40 megapixels")
        rgb = ImageOps.exif_transpose(src).convert("RGBA")
        img = ImageOps.pad(rgb, SIZE, color=(255, 255, 255, 255))
        canvas = Image.new("RGB", SIZE, "white")
        canvas.paste(img, mask=img.getchannel("A"))
        return canvas.tobytes("raw", "BGRX")


def dataset():
    return [image_bytes(ROOT / "examples" / f"frame{i}.png") for i in range(6)]


def measure(engine, data, goal):
    start = time.perf_counter_ns()
    r = engine.step(data, goal)
    r["ms"] = round((time.perf_counter_ns() - start) / 1e6, 6)
    return r


def demo():
    scenario = json.loads((ROOT / "examples/scenario.json").read_bytes())
    with Native() as engine:
        for i, (frame, expected) in enumerate(
            zip(dataset(), scenario["steps"], strict=True)
        ):
            prediction = measure(engine, frame, scenario["goal"] if i == 0 else None)
            print(json.dumps({"frame": i, **prediction}), flush=True)
            if prediction["op"] != expected["op"] or (
                prediction.get("direction") != expected.get("direction")
            ):
                raise RuntimeError(f"Unexpected action on frame {i}")
            if (
                "xy" in expected
                and sum((v - w) ** 2 for v, w in zip(prediction["xy"], expected["xy"]))
                > 14**2
            ):
                raise RuntimeError(f"Missed target on frame {i}")


def samples(frames, repeats, paired=False, snapshot=False):
    # Legacy changed-frame order repeats 18 pairs. Paired order rotates
    # the frame offset on each digit and covers the full Cartesian product.
    # "same" primes each frame, then measures all 54 pairs once per round.
    cases = ("changed", "same", "snapshot") if snapshot else ("changed", "same")
    for case in cases:
        with Native() as engine:
            engine.step(frames[-1], "点击9键")
            for i in range(6 * repeats):
                ix = i % 6
                if case != "changed":
                    engine.step(frames[ix], "点击9键")
                for j in range(9):
                    if case != "changed":
                        index = ix
                    elif paired:
                        index = (i + j) % 6
                    else:
                        index = (9 * i + j) % 6
                    k = j + 1
                    goal = f"点击{k}键"
                    if case == "snapshot":
                        ticket = engine.snapshot
                        if ticket is None:
                            raise RuntimeError("No snapshot support in this build")
                        start = time.perf_counter_ns()
                        r = engine.retarget(ticket, goal)
                        r["ms"] = round((time.perf_counter_ns() - start) / 1e6, 6)
                    else:
                        r = measure(engine, frames[index], goal)
                    x, y = r.get("xy", [-1, -1])
                    cx, cy = 180 + 181 * ((k - 1) % 3), 382 + 111 * (2 - (k - 1) // 3)
                    hit = r["op"] == "point" and abs(x - cx) <= 84 and abs(y - cy) <= 50
                    yield dict(case=case, frame=index, digit=k, hit=hit, **r)


def summarize(rows):
    for case in dict.fromkeys(r["case"] for r in rows):
        group = [r for r in rows if r["case"] == case]
        ms = [r["ms"] for r in group]
        yield dict(
            case=case,
            n=len(group),
            unique_pairs=len({(r["frame"], r["digit"]) for r in group}),
            correct=sum(r["hit"] for r in group),
            median_ms=round(statistics.median(ms), 4),
            mean_ms=round(statistics.fmean(ms), 4),
            p95_ms=round(statistics.quantiles(ms, n=100, method="inclusive")[94], 4),
        )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="op", required=True)
    sub.add_parser("demo", help="run the six-frame exercise")
    b = sub.add_parser("bench", help="time in-memory decisions including misses")
    b.add_argument("--rounds", type=int, default=3)
    b.add_argument("--paired", action="store_true", help="cover all 54 pairs in each condition")
    b.add_argument("--snapshot", action="store_true", help="also time explicit snapshot queries")
    b.add_argument("--raw", action="store_true", help="print all rows as JSON lines")
    p = sub.add_parser("predict", help="propose an action for a PNG or JPEG")
    p.add_argument("image", type=Path)
    p.add_argument("goal")
    args = parser.parse_args()
    if not LIB.is_file():
        parser.error("Build with scripts/build_windows.cmd or bash scripts/build.sh first")
    if args.op == "demo":
        demo()
    elif args.op == "predict":
        raw = image_bytes(args.image)
        with Native() as engine:
            print(json.dumps(measure(engine, raw, args.goal)))
    elif args.op == "bench":
        if not 1 <= args.rounds <= 100:
            parser.error("--rounds must be 1..100")
        rows = list(samples(dataset(), args.rounds, args.paired, args.snapshot))
        for r in (rows if args.raw else summarize(rows)):
            print(json.dumps(r))


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        raise SystemExit(130)
    except (ValueError, RuntimeError, OSError) as exc:
        raise SystemExit(str(exc))
