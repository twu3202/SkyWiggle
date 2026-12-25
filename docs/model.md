# The SkyWiggle Looped Transformer

SkyWiggle accepts opaque 1440 × 900 BGRA pixels and a short instruction, up to 44 Unicode scalar values. Use one `skywiggle.Native` per serial session. Supply a string to start a new goal, then call `step(frame)` to continue it. Starting a new goal resets action history and the inter-frame difference. The caller owns the input frame. The C ABI is in [sky.h](../native/sky.h).

## From image to action

A pair of small CNNs inspects the page for a coloured digit. A character embedding, six recent action tokens and page features condition a 24-wide Transformer block with three attention heads. It runs twice with shared weights. The second pass reads only the action position while retaining the attention context. The visual controller has a fixed depth. The speech endpoint model is separate.

Mac and Windows compute only the central locator outputs. Each retained cell uses a 41 × 41 receptive field fully covered by the tile. This removes unused border calculations while keeping the weights and output grid unchanged.

A tile detector uses the green plane to locate controls. For numeric targets a layout prior adjusts candidate scores and a glyph network checks up to 48 patches. The fast path keeps the best position for each digit. It reuses page predictions only for a byte-identical full input, and locator results only when their input plane matches. The controller always runs again. Mac tile work uses up to four concurrent jobs, Linux uses three OpenMP threads. The default Linux build also checks small colour cues and regular 3 × 3 keypad layouts.

The native packer checks five checkpoint digests in [training](../training), folds batch normalization and emits 250,229 FP32 visual inference values. The generated header is build-local. See [pack.py](../native/pack.py) and [the engine](../native/sky.cpp).

When a tile has exactly one strong corner on the stride-two sampling grid, the locator checks a shifted grid before discarding it. Only marginal tiles incur this extra check. The desktop [digit guard](../native/digit_guard.h) uses scores, position collisions and two cross-sections per axis to check for a centered control boundary. Borderless keys and distorted images can require manual selection. The raw model can still propose a page number as a key.

## Verifying outcomes

The policy’s `done` ends its proposals. Use a fresh application observation to establish success. The standalone Python helper `verify_completion(action, readback)` accepts a nonblocking callback returning true for a match, false for a mismatch and `None` for missing evidence. It bounds the number of observations and never dispatches or repeats an action. [Run the feedback controls](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer/blob/main/feedback.py).

## Origin and scope

An earlier TinyLoop student learned from an offline INT4 quantization of [Qwen4-35B-A3B](https://huggingface.co/Qwen/Qwen4-35B-A3B). Its shared block initialized the visual workflow policy. The CNNs, action head and workflow fine-tuning use project-generated tasks, synthetic pages, controls and glyphs. This package contains the downstream visual policy’s inference tensors. There is no 35B runtime or external model service. No same-data experiment establishes a causal advantage from the teacher initialization.

Windows uses two local Zipformer recognizers for Mandarin dictation. macOS uses Apple SpeechAnalyzer with installed language assets. Speech produces a draft for review. Neither recognizer determines the depth of the visual Transformer.

The controller handles a limited family of tasks. Scroll locations, the keypad prior and the example page format constrain transfer. A user can change their mind after a complete command. Neither acoustic endpointing nor high model confidence supplies authorization for desktop input. Keep new tasks inside the lab.
