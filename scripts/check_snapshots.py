"""Exercise the Python snapshot API using the bundled images, without OS input."""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from skywiggle import Native, dataset


def reject(fn):
    try:
        fn()
    except (RuntimeError, ValueError):
        return
    raise AssertionError("stale or invalid snapshot accepted")


def main():
    frames = dataset()
    checks = 0
    with Native() as a, Native() as b:
        reject(lambda: a.retarget(None, "点击6键"))
        for picture in frames:
            first = a.step(picture, "点击6键")
            token = a.snapshot
            if token is None:
                raise RuntimeError("build the Windows or Mac snapshot backend first")
            if first != b.step(picture, "点击6键"):
                raise AssertionError("session initialization mismatch")
            reject(lambda: b.retarget(token, "点击1键"))
            reject(lambda: a.retarget(True, "点击1键"))
            reject(lambda: a.retarget(token + 2**64, "点击1键"))
            reject(lambda: a.retarget(token, "x" * 45))
            for i in range(1, 10):
                goal = f"点击{i}键"
                if a.retarget(token, goal) != b.step(picture, goal):
                    raise AssertionError("snapshot mismatch")
                checks += 1
            if a.step(picture) != b.step(picture):
                raise AssertionError("continuation mismatch")
            reject(lambda: a.retarget(token, "点击3键"))
            reject(lambda: a.step(b"short", "点击2键"))
            if a.snapshot is not None:
                raise AssertionError("failed observation did not revoke token")
    reject(lambda: a.retarget(token, "点击2键"))
    print(f"PASS {checks} paired predictions and six continuations. Stale and foreign snapshots rejected.")


if __name__ == "__main__":
    main()
