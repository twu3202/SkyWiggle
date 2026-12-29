# SkyWiggle Desktop

## Unreleased

- Run the shared Transformer block once or twice, with a learned gate and order-sensitive refinement.
- Reuse verified observations and update spatial features for separate changed regions.
- Keep a short-lived Windows engine across turns. Reject stale approvals, repeated submissions and out-of-order frames.
- Use CPU capture by default on Windows, with a separate opt-in build for Direct3D capture.
- Provide native Windows and Mac snapshot queries, paired timing tools, controlled readback tests and a SafeTensors exporter.

## v0.3.3

- **A faster handoff between frames.** Windows and Mac now save the image in parallel after locating the target. The next instruction can reuse visual features once every byte matches.
- **Smarter CPU scheduling on Windows.** SkyWiggle requests high performance for its own process. Windows still chooses the cores. Explicit EcoQoS preferences stay in effect, and the system power plan stays untouched.
- **Verified decisions.** The new desktop engines matched v0.3.2 byte for byte on all 10,800 action proposals in each paired run.

## v0.3.2

- **Parallel inference.** The controller starts predicting while the engine checks every byte of the frame. A changed pixel discards the speculative result before any action is proposed.
- **Faster visual search.** Both desktop engines run the two page readers together and find peaks with a pair of one-dimensional passes. Windows reuses four workers that sleep between bursts.
- **Same decisions.** Each desktop engine matched all 10,800 action outputs from v0.3.1 built with the same toolchain. Both also passed the 1,920-case synthetic digit suite.

## v0.3.1

- Keep each window’s text local to its clause and require an explicit reference for reuse.
- Separate English type-command payloads from negation scoring and retain stop checks.
- Recheck thin strokes and reject ambiguous digit previews on desktop.
- Join segmented spoken digit commands on Mac. Check focus before restoring the panel after a click.
- Add paired benchmarks and independent completion checks to the Python API.

## v0.3.0

- Control supported Windows and Mac actions from a single English command bar.
- Type in English or Chinese, or review a locally dictated draft.
- Run the Looped Transformer visual policy on the CPU. See the [desktop measurements](docs/desktop/results.md) for latency and test conditions.
- Inspect the visual weights separately in [Skydive-Style-Looped-Transformer](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer).
