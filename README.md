![SkyWiggle — They dive. We wiggle.](docs/preview/skywiggle.svg)

# SkyWiggle

SkyWiggle is a Skydive-style desktop agent that proposed a target in **22 microseconds** on a verified frame in a warm Windows CPU replay. Its Looped Transformer reads the command, checks the screen and decides whether a second pass would help.

[Latest release for Windows](https://github.com/twu3202/SkyWiggle/releases/latest/download/SkyWiggle-Windows-x64.zip) · [Latest release for Mac](https://github.com/twu3202/SkyWiggle/releases/latest/download/SkyWiggle-macOS-arm64.zip) · [Source weights](loopnet) · [Published model](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer) · [中文](docs/desktop/zh.md)

![SkyWiggle’s full startup UI on Windows](docs/desktop/command-bar.png)

One command bar. Type “open browser”, dictate a command, or pick a spot in a window. Press **Esc** in the bar to stop pending work and hide it. Click the taskbar or Dock icon to bring it back.

## GPU-free inference

The visual model runs inside the app. No CUDA, remote inference, model server or API key. The default Windows build uses GDI capture. Optional dictation uses local speech models on Windows and installed Apple speech assets on Mac.

| Windows CPU replay | Median | P95 |
|---|---:|---:|
| New target on a verified frame in a running stream | **0.022 ms** | **0.065 ms** |
| Separate command, same pixels supplied again | **0.704 ms** | **1.065 ms** |
| Separate command, different image | **7.047 ms** | **9.733 ms** |

We timed each request from command parsing to a checked point on an Intel Core i5-14600KF at 5 Hz. The first row reuses a verified frame and cycles through nine familiar commands. Between requests the app can precompute class scores. Each request still checks the location. The next two include a new task and a fresh image submission. All three start with the pixels in memory. Capture, speech, manual approval, input delivery and rendering are outside this clock.

For a separate 10 Hz check, the test also activated a hidden native control and read back its new state. **240 of 240** receipts matched, with a median of **0.106 ms** and a P95 of **6.780 ms** across repeated and changing frames. [See the test setup and exact intervals](docs/desktop/results.md).

## One Transformer block, one or two passes

The controller can return after one pass or run the same **4,872-parameter block** again. Its second readout uses word position to distinguish two targets in a correction. In 90 simulated sessions, **417 of 435 decisions** took the first exit. The policy completed all 54 two-pane keypad tasks and 33 of 36 menu tasks.

The full visual policy has **277,847 learned parameters**, including five vision networks. We used our INT4 Qwen4-35B-A3B teacher offline. Only the small student and the local vision models are needed at inference. [Explore the architecture](docs/model.md) · [Export these weights](docs/model.md#export-the-source-checkpoint)

## Where SkyWiggle fits

[OpenAI Skydive](https://openai.com/index/meet-skydive/) showed how natural it can feel to control a desktop by speaking or typing. SkyWiggle is an independent implementation of that interaction pattern. It focuses on quick, inspectable, local proposals for short commands. It has no affiliation with OpenAI and does not use Skydive weights or APIs.

| Project | Hardware and inference path | Reported result | What the clock covers |
|---|---|---:|---|
| **SkyWiggle Desktop** | **Intel Core i5-14600KF CPU** | **0.022 ms** | Median to a checked point in a running stream, with a repeated command set and a verified frame. |
| **SkyWiggle Desktop** | **Same CPU, separate commands** | **0.704 ms / 7.047 ms** | Median to a checked point when resubmitting the same pixels / submitting different pixels. |
| [Open-Skydive](https://github.com/lancelin111/open-skydive/blob/408c2edda2af1c897cdf46df2769512d479c841c/README.md#L103-L110) | RTX 4090/5090 class · Qwen4-35B-A3B | 93.9 ms / 225.7 ms | Request to first parsed action with a visual KV hit / [a cold 540p screen](https://github.com/lancelin111/open-skydive/blob/408c2edda2af1c897cdf46df2769512d479c841c/cloud/README.md#L5-L7). Prior prefill and input dispatch excluded. |
| [Opensky](https://github.com/saadkamal/opensky/blob/910c29d84147333782562e6d37d8ab99e618a82f/docs/latency.md#L112-L136) | M3 Max · Ollama, Qwen3-VL 2B | 1,142 ms | Warm median to validated coordinates on seven app screenshots, including server checks. 7/7 after the authors corrected a label. |
| [Opensky](https://github.com/saadkamal/opensky/blob/910c29d84147333782562e6d37d8ab99e618a82f/docs/latency.md#L112-L136) | M3 Max · Studio, Qwen4 35B-A3B | 1,772 ms | Same seven screenshots, warm median including model checks and generation. 7/7 after correction. |

SkyWiggle puts the visual model directly inside the desktop app. The other projects report their own results on different hardware, tasks and timing intervals.

## Try the desktop app

[Windows guide](docs/desktop/windows.txt) · [Mac guide](docs/desktop/mac.txt) · [Checksums](https://github.com/twu3202/SkyWiggle/releases/latest/download/SHA256SUMS)

The desktop builds can send **real input**. Start on an isolated test desktop and avoid sensitive or irreversible actions. The English bar accepts supported commands in English and Chinese directly. No setup menu is required.

| | Windows x64 | macOS · Apple silicon |
|---|---|---|
| Start | Extract the whole portable ZIP. Run `SkyWiggle.exe`. | Open `SkyWiggle Desktop.app` on macOS 14+. |
| First command | `practice` opens a disposable test window. | `Open Finder then open Downloads` previews a local folder. |
| Choose window | **Ctrl+L** | **⌘L** |
| Restore after Esc | Click the taskbar icon. | Click the Dock icon. |
| Optional dictation | Bundled Mandarin recognition | English or Mandarin with installed macOS 26+ speech assets |

Try `scroll down`, `click 6`, `click "Help"` or `type "hello"`. Check the selected window and proposed location before confirming. Windows can open a matched application directly on submission. macOS asks for a separate confirmation. Text entry depends on the target control and focus checks. Esc stops work that has yet to be sent. Already delivered input can take effect.

<details>
<summary>See the click preview on Windows</summary>

![Manually selected point and confirmation button in the isolated Windows test](docs/desktop/confirm.png)

</details>

**Dictate or type.** Review the draft, especially names, numbers and corrections. Typing goes straight to the command bar.

Check the ZIP against the published checksums. The Windows build is unsigned. The Mac build is signed ad hoc and has no Apple notarization.

## Run the visual demo without desktop access

Use Python 3.10+ and a C++17 compiler on Apple silicon or on a Windows or Linux x86-64 CPU with AVX2, FMA and F16C. The included CLI reads image files and emits predictions.

```sh
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
bash scripts/build.sh
python3 skywiggle.py demo
python3 skywiggle.py predict examples/frame0.png '点击6键'
python3 skywiggle.py bench --paired
```

On Windows, run `python -m pip install -r requirements.txt`, then `scripts\build_windows.cmd` from an x64 MSVC developer prompt. Use `python` for the examples. On Windows and Mac, try `python skywiggle.py bench --paired --snapshot` to time the explicit frame-reuse API separately.

The example asks the model to scroll, read the yellow number and point to its matching key. The expected sequence is four scrolls, a point at **(540, 492)**, then stop. The recorded images advance independently. The example spells out the canonical input used for this replay.

[Build Windows](desktop/windows/README.md) · [Build macOS](desktop/macos/README.md) · [Visual demo](examples/replay.html) · [License](LICENSE) · [Attribution](NOTICE) · [Teacher license](docs/desktop/Qwen4.LICENSE)

## What’s new in the source tree

- **Adaptive depth.** A learned exit selects one or two passes, with extra context for revisions.
- **Faster screen updates.** Two far-apart changes can update separate regions. New commands still get fresh target checks.
- **Short-lived reuse.** Windows keeps a single engine for the selected window for up to 30 seconds. Changing the target or stopping clears it. Each confirmation is single-use.

[Changelog](CHANGELOG.md) · [Desktop measurements](docs/desktop/results.md)
