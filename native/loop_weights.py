"""Validate the optional controller heads before emitting the desktop header.

Shapes come from the native consumers. None of the source text or C++ names
below are taken from the checkpoint. Storage order for matrices is [in,out].
"""

from pathlib import Path
import hashlib
import numpy as np


FIRST = {
    "mean": (98,), "inv": (98,), "mat1": (98, 40), "bias1": (40,),
    "mat2": (40, 30), "bias2": (30,), "ctr": (48,), "invGate": (48,),
    "gateW": (48, 12), "gateB": (12,), "gateOut": (12,), "gateBias": (1,),
}
TAIL = {
    "tailMean": (128,), "tailInv": (128,), "tailWeights": (128, 64),
    "tailHidden": (64,), "tailOut": (64, 30), "tailBias": (30,),
}
SHAPES = {
    **FIRST, **TAIL, "poolValues": (448, 24), "poolIds": (448,),
    "observedCharacters": (512,), "cautiousPieces": (36,),
    "threshold": (1,),
    "riskIds": (256,), "riskWeights": (257,), "riskThreshold": (1,),
}
TYPES = {
    "poolIds": "<i4", "poolValues": "<f2", "observedCharacters": "u1",
    "cautiousPieces": "<i4", "riskIds": "<i4",
}


def validate(data):
    if set(data) != set(SHAPES):
        raise ValueError("unexpected set of controller tensors")
    for name, shape in SHAPES.items():
        a = data[name]
        if a.shape != shape or a.dtype != np.dtype(TYPES.get(name, "<f4")):
            raise ValueError(f"unexpected controller tensor layout: {name}")
        if not np.isfinite(a).all():
            raise ValueError(f"non-finite controller parameter: {name}")
    for name in ("poolIds", "cautiousPieces", "riskIds"):
        ids = data[name]
        if ids[0] < 1 or ids[-1] > (4096 << 12) + 4095 or not (ids[1:] > ids[:-1]).all():
            raise ValueError(f"invalid token keys: {name}")


def emit(data, target: Path):
    validate(data)

    def digest(*keys):
        raw = b"".join(data[key].tobytes() for key in keys)
        return hashlib.sha256(raw).hexdigest()

    def scalar(key):
        return float(data[key][0]).hex() + "f"

    lines = [
        "// Generated from the verified adaptive tensors. SHA-256 " + digest(*FIRST),
        "constexpr int Hidden=40, GateIn=48, GateHidden=12;",
        "constexpr float threshold=" + scalar("threshold") + ";",
    ]

    def array(key, kind, entries, width):
        lines.append(f"alignas(32) static const {kind} {key}[] = {{")
        for i in range(0, len(entries), width):
            lines.append("  " + ",".join(entries[i:i + width]) + ",")
        lines.append("};")

    def floats(keys):
        for key in keys:
            if data[key].size == 1:
                lines.append(f"constexpr float {key}=" + scalar(key) + ";")
            else:
                array(key, "float", [float(x).hex() + "f" for x in data[key].flat], 8)

    floats(FIRST)
    lines.extend([
        "// Token pooling SHA-256 " + digest("poolIds", "poolValues"),
        "#define SW_LOOP_POOL 1",
        "constexpr int poolSize=448;",
    ])
    array("poolIds", "unsigned int", list(map(str, data["poolIds"])), 16)
    array("poolValues", "unsigned short", list(map(str, data["poolValues"].view("<u2").flat)), 16)
    lines.extend([
        '#include "loop_pool.inc"',
        "#define SW_CHECK_SUPPORT 1",
        "static const unsigned char observedCharacters[512] = {",
    ])
    chars = data["observedCharacters"]
    for i in range(0, len(chars), 32):
        lines.append("  " + ",".join(map(str, chars[i:i + 32])) + ",")
    lines.extend([
        "};",
        "static const unsigned cautiousPieces[] = {" + ",".join(map(str, data["cautiousPieces"])) + "};",
        "#define SW_LOCAL_BUDGET 6",
    ])
    floats(TAIL)
    array("riskIds", "unsigned int", list(map(str, data["riskIds"])), 16)
    floats(["riskWeights", "riskThreshold"])
    target.write_bytes(("\n".join(lines) + "\n").encode("ascii"))
