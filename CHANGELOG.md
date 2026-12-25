# SkyWiggle Desktop

## Unreleased

- Keep each window’s text local to its clause and require an explicit reference for reuse.
- Separate English type-command payloads from negation scoring and retain stop checks.
- Recheck thin strokes and reject ambiguous digit previews on desktop.
- Join segmented spoken digit commands on Mac. Check focus before restoring the panel after a click.
- Add paired benchmark coverage and independent completion checks to the Python API.

## v0.3.0

- Control supported Windows and Mac actions from a single English command bar.
- Type in English or Chinese, or review a locally dictated draft.
- Run the Looped Transformer visual policy on the CPU. See the [desktop measurements](docs/desktop/results.md) for latency and test conditions.
- Inspect the visual weights separately in [Skydive-Style-Looped-Transformer](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer).
