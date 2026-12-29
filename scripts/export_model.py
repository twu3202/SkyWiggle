"""Export the visual controller and five visual networks without training or I/O to a desktop."""
import argparse
import hashlib
import json
from pathlib import Path
import sys

import numpy as np
from safetensors.numpy import save_file, load_file

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "native"))
from pack import load
from loop_weights import validate


def export(target):
    target.mkdir(parents=True, exist_ok=True)
    if any((target / name).exists() for name in ("model.safetensors", "config.json")):
        raise FileExistsError("Choose a fresh model directory")
    tensors, sources = {}, {}
    for name in ("workflow", "miniatures", "controls", "layout", "glyph", "adaptive"):
        data = load(name)
        path = ROOT / "loopnet" / (name + ".npz")
        sources[path.name] = hashlib.sha256(path.read_bytes()).hexdigest()
        if name == "adaptive":
            validate(data)
        for key, value in data.items():
            if key.endswith(".num_batches_tracked"):
                continue
            group = name
            if name in ("workflow", "miniatures"):
                if key.startswith(("page.", "address.", "number.")):
                    group = "page" if name == "workflow" else "check"
                elif name == "miniatures":
                    continue
                else:
                    group = "controller"
            if not np.isfinite(value).all() or (name != "adaptive" and value.dtype != np.float32):
                raise ValueError(key)
            if group == "controller" and key == "chars.weight":
                value = value.astype("<f2")
                if not np.isfinite(value).all():
                    raise ValueError("invalid half-precision character table")
            tensors[group + "." + key] = value

    def count(prefix):
        return sum(v.size for k, v in tensors.items() if k.startswith(prefix + "."))

    groups = sorted({k.split(".")[0] for k in tensors})
    block = count("controller.block")
    learned = sum(v.size for k, v in tensors.items()
                  if not k.startswith("adaptive.") and "running_" not in k)
    aux = sum(tensors["adaptive." + name].size for name in (
        "mat1", "bias1", "mat2", "bias2", "gateW", "gateB", "gateOut", "gateBias",
        "poolValues", "tailWeights", "tailHidden", "tailOut", "tailBias", "riskWeights"))
    total = learned + aux
    if (block, count("controller"), aux, total) != (4872, 114414, 27006, 277847):
        raise ValueError("unexpected controller architecture")
    weights = target / "model.safetensors"
    save_file(tensors, weights)
    restored = load_file(weights)
    if set(restored) != set(tensors) or any(
        a.dtype != restored[k].dtype or a.shape != restored[k].shape
        or a.tobytes() != restored[k].tobytes() for k, a in tensors.items()
    ):
        raise ValueError("model did not round trip exactly")

    config = dict(
        format="skywiggle-visual-v2", dtype="mixed", canvas=[1440, 900],
        channel_order="BGRX", max_chars=44, char_vocab=4096, history=6,
        hidden_size=24, num_heads=3, intermediate_size=48, shared_passes=2,
        min_passes=1, max_passes=2, exit_policy="learned", layer_norm_eps=1e-5,
        isolated_token_divisor=6, completion_confidence=0.99, trained_parameters=total,
        controller_parameters=count("controller") + aux, block_elements=block,
        intents=list(map(str, range(10))) + (
            "File Edit View Help Open About Cancel Close OK Save Find New "
            "escape done down_left down_right up_left up_right stop copy_digit"
        ).split(),
        source_sha256=sources, model_sha256=hashlib.sha256(weights.read_bytes()).hexdigest(),
        stored_elements={name: count(name) for name in groups},
        tensor_shapes={k: list(v.shape) for k, v in sorted(tensors.items())},
        tensor_dtypes={k: str(v.dtype) for k, v in sorted(tensors.items())},
    )
    (target / "config.json").write_text(json.dumps(config, indent=2) + "\n", encoding="utf-8")
    print(f"{len(tensors)} tensors, {total} learned parameters, {weights.stat().st_size} bytes")
    print(config["model_sha256"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    export(parser.parse_args().directory)
