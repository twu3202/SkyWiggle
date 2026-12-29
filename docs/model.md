# The SkyWiggle Looped Transformer

SkyWiggle accepts opaque 1440 × 900 BGRA pixels and a short instruction, up to 44 Unicode scalar values. Use one `skywiggle.Native` per serial session. Supply a string to start a new goal, then call `step(frame)` to continue it. Starting a new goal resets action history and the inter-frame difference. The caller owns the input frame. The C ABI is in [sky.h](../native/sky.h).

## From image to action

Two CNNs look for a colored digit on the page. The history of up to six actions, the change in pixels and page evidence form one state token. The controller adds 44 character positions and runs a shared 24-wide Transformer block with three attention heads and a 48-unit feed-forward layer.

The first pass computes the state query against all keys and values, including positional padding. A 40-unit head proposes one of 30 intents. A separate 601-parameter gate estimates when that proposal can stand. Vocabulary coverage and a 257-parameter lexical classifier can request more work. A low-confidence `done` needs a second pass. None of these scores authorizes desktop input.

When needed, the controller finishes the other first-pass rows and feeds them to the same block. Only the state query is required at the second output. The second readout receives this state, the original class probabilities, the page features and two views of the instruction. One sums learned character and adjacent-pair features. The other assigns negative weight near the start and positive weight near the end, so exchanging the two target names can change the prediction.

| Learned component | Parameters |
|---|---:|
| Original controller including the shared block | 114,414 |
| First readout | 5,190 |
| Exit gate | 601 |
| Shared lexical table | 10,752 |
| Position-sensitive second readout | 10,206 |
| Lexical risk classifier | 257 |
| **Controller** | **141,420** |
| Five vision networks | 136,427 |
| **Full visual policy** | **277,847** |

The adaptive weights were trained on generated English and Chinese instructions. We used 77,400 instructions for the readouts, 24,000 for learning the routing decision and 8,100 for calibration. The three sets use distinct sequences of input IDs. The shared Transformer and visual networks stayed fixed in this stage. The [training receipt](../training/adaptive.json) includes tensor shapes, split counts and a digest.

## Export the source checkpoint

The weights in [loopnet](../loopnet) match this source tree. The release downloads and the model on Hugging Face are versioned separately. To export the six bundled networks, install NumPy and SafeTensors in a Python environment and run the following command from the repository root with a fresh output directory.

    python scripts/export_model.py build/visual-model

The exporter writes model.safetensors and config.json. For this revision the model file is 920,972 bytes. Its SHA-256 is 3dc74252e99c8d0df44ba28bf1c2d220b5925243721997df8291c88b80775585.

## Image reuse

Mac and Windows compute only the central locator outputs. Each retained cell uses a 41 × 41 receptive field fully covered by the tile. This removes unused border calculations while keeping the weights and output grid unchanged.

A tile detector uses the green plane to locate controls. For numeric targets a layout prior adjusts candidate scores and a glyph network checks up to 48 patches. The fast path keeps the best position for each digit. For a new buffer the desktop backend checks the pixels. It can refresh up to four disjoint regions and propagate their receptive fields through each layer. Larger changes trigger a full refresh. An exact snapshot may reuse preparatory work, but every target still goes through the current checks. Mac tile work uses up to four concurrent jobs, Linux uses three OpenMP threads. The default Linux build also checks small colour cues and regular 3 × 3 keypad layouts.

The native packer checks the SHA-256 of each source checkpoint before export. The character and lexical tables use binary16 storage and expand to FP32 for computation. The other learned weights use FP32. With `safetensors` installed, run `python scripts/export_model.py output` from the repository root to create the standalone file and configuration in a new directory. The SafeTensors export retains unfused batch statistics. The native build folds them.

### Ask about the same observation

On Windows x64 or Apple silicon the native library issues a new ticket after every successful raw frame submission. Even byte-identical resubmissions rotate the ticket. The Python wrapper checks it again before calling the native engine. Retarget only if you intentionally want to ask another question about the same observation.

```python
from skywiggle import Native, image_bytes

with Native() as model:
    frame = image_bytes("examples/frame0.png")
    first = model.step(frame, "点击6键")
    ticket = model.snapshot
    other = model.retarget(ticket, "点击3键")
    print(first["xy"], other["xy"], other["passes"])
```

`retarget` starts a new goal and resets history. Use `step` with fresh pixels after any action or screen change. The receipt is local to one engine and does not establish that a real screen has stayed unchanged. The standalone library never sends input. Run `python scripts/check_snapshots.py` for equivalence, stale-ticket and cross-session checks.

When a tile has exactly one strong corner on the stride-two sampling grid, the locator checks a shifted grid before discarding it. Only marginal tiles incur this extra check. The desktop [digit guard](../native/digit_guard.h) uses scores, position collisions and two cross-sections per axis to check for a centered control boundary. Borderless keys and distorted images can require manual selection. The raw model can still propose a page number as a key.

## Verifying outcomes

The policy’s `done` ends its proposals. Use a fresh application observation to establish success. The standalone Python helper `verify_completion(action, readback)` accepts a nonblocking callback returning true for a match, false for a mismatch and `None` for missing evidence. It bounds the number of observations and never dispatches or repeats an action. [Run the feedback controls](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer/blob/main/feedback.py).

## Origin and scope

An earlier TinyLoop student learned from an offline INT4 quantization of [Qwen4-35B-A3B](https://huggingface.co/Qwen/Qwen4-35B-A3B). Its shared block initialized the visual workflow policy. The CNNs, action head and workflow fine-tuning use project-generated tasks, synthetic pages, controls and glyphs. This package contains the downstream visual policy’s inference tensors. There is no 35B runtime or external model service. No same-data experiment establishes a causal advantage from the teacher initialization.

Windows uses two local Zipformer recognizers for Mandarin dictation. macOS uses Apple SpeechAnalyzer with installed language assets. Speech produces a draft for review. Neither recognizer determines the depth of the visual Transformer.

The controller handles a limited family of tasks. Scroll locations, the keypad prior and the example page format constrain transfer. A user can change their mind after a complete command. Neither acoustic endpointing nor high model confidence supplies authorization for desktop input. Use an isolated environment when integrating a new task.
