![SkyWiggle — They dive. We wiggle.](docs/preview/skywiggle.svg)

# SkyWiggle

**A Skydive-style computer-use agent for Windows and Mac. A Looped Transformer runs locally on your CPU.**

![SkyWiggle’s full startup UI on Windows](docs/desktop/command-bar.png)

Type `open browser`, say a short command, or pick a point in a window. Press **Esc** in the bar to stop pending work and hide it. SkyWiggle accepts supported English and Chinese commands directly.

[Windows](docs/desktop/windows.txt) · [macOS](docs/desktop/mac.txt) · [Model weights](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer) · [Benchmarks](docs/desktop/results.md) · [中文](docs/desktop/zh.md)

**Building from source?** The current source adds checks for ambiguous digit keys, separates text across windows and verifies the caret before restoring the Mac panel. The [v0.3.0 downloads](https://github.com/twu3202/SkyWiggle/releases/tag/v0.3.0) predate these changes. [See what we tested](docs/desktop/results.md#source-checks).

## GPU-free inference

**6.20 ms on Apple M5. 12.44 ms on Intel Core i5.** Those are median times to propose a target when the frame changes. When only the target changes, both CPUs take less than half a millisecond at the median.

| Platform | Frame changes · P50 | P95 | Same frame, new target · P50 | P95 |
|---|---:|---:|---:|---:|
| macOS · Apple M5 | **6.20 ms** | 21.99 ms | **0.18 ms** | 0.22 ms |
| Windows · Intel Core i5-14600KF | **12.44 ms** | 30.71 ms | **0.36 ms** | 0.74 ms |

For the v0.3.0 packages, each platform ran 10,800 visual predictions on nine prepared frames. Timing starts with pixels in memory and ends at an action proposal. It excludes screen capture, OCR, speech, confirmation and input delivery. [Method, accuracy and limits](docs/desktop/results.md)

The visual policy needs no CUDA, dedicated GPU, API key or model server. Windows uses Direct3D 11 for window capture. System graphics and optional OS speech services can still use hardware acceleration.

## Two passes through one tiny Transformer

The visual controller has **114,414 parameters**. Both passes share one **4,872-parameter block**. The locator reuses unchanged tiles, so a new request on the same screen can use the cached visual features while the controller reconsiders the instruction.

We used a 35B teacher offline during training. The desktop app runs the visual policy locally. Windows, macOS and the standalone [Skydive-Style-Looped-Transformer](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer) use the same visual weights. [Explore the model](docs/model.md) or try the six-frame demo without granting desktop access.

## Where SkyWiggle fits

[OpenAI Skydive](https://openai.com/index/meet-skydive/) showed how natural it can feel to control a desktop by speaking or typing. SkyWiggle is an independent implementation of that interaction pattern. It focuses on quick, inspectable, local proposals for short commands. It has no affiliation with OpenAI and does not use Skydive weights or APIs.

| Project | Hardware and inference path | Reported result | What the clock covers |
|---|---|---:|---|
| **SkyWiggle Desktop** | **Apple M5 CPU · local visual policy** | **0.18 ms / 6.20 ms** | Median for a new target on the same image / changing frames. Nine-image native test, in-memory pixels to proposal. |
| [Open-Skydive](https://github.com/lancelin111/open-skydive/blob/408c2edda2af1c897cdf46df2769512d479c841c/README.md#L103-L110) | RTX 4090/5090 class · Qwen4-35B-A3B | 93.9 ms / 225.7 ms | Request to first parsed action with a visual KV hit / [a cold 540p screen](https://github.com/lancelin111/open-skydive/blob/408c2edda2af1c897cdf46df2769512d479c841c/cloud/README.md#L5-L7). Prior prefill and input dispatch excluded. |
| [Opensky](https://github.com/saadkamal/opensky/blob/910c29d84147333782562e6d37d8ab99e618a82f/docs/latency.md#L112-L136) | M3 Max · Ollama, Qwen3-VL 2B | 1,142 ms | Warm median to validated coordinates on seven app screenshots, including server checks. 7/7 after the authors corrected a label. |
| [Opensky](https://github.com/saadkamal/opensky/blob/910c29d84147333782562e6d37d8ab99e618a82f/docs/latency.md#L112-L136) | M3 Max · Studio, Qwen4 35B-A3B | 1,772 ms | Same seven screenshots, warm median including model checks and generation. 7/7 after correction. |

Our dedicated policy can run directly on a CPU with no model server. Open-Skydive and Opensky use larger models for more varied instructions. Those projects supplied their own figures. Differences in hardware, tasks and timing boundaries rule out a direct speed ranking.

## Try the desktop app

[Download for Windows](https://github.com/twu3202/SkyWiggle/releases/latest/download/SkyWiggle-Windows-x64.zip) · [Download for Mac](https://github.com/twu3202/SkyWiggle/releases/latest/download/SkyWiggle-macOS-arm64.zip)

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

**Voice is optional.** Dictation fills a draft. After about 700 ms of silence you can finish manually. Automatic completion waits for about 1.6 seconds of quiet. Read back names, numbers and negatives before submitting. For the shortest path, type the command.

**What still trips it up.** The current source completed all 54 keypad simulations on the shared layout. It still missed three of 36 menu tasks. New layouts, small labels and speech corrections remain difficult. A model prediction of `done` can accompany a wrong or missing result. [Check the outcome independently](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer#how-to-verify-completion).

The apps support a limited command set. Speech-to-click latency remains unverified. The Windows ZIP is unsigned. The Mac build has a local ad hoc signature and no Apple notarization. The desktop checks used isolated fixtures.

## Run the visual demo without desktop access

On Apple silicon or AVX2/FMA Linux, use Python 3.10+ and a C++17 compiler. The included CLI reads image files and emits predictions.

```sh
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
bash scripts/build.sh
python3 skywiggle.py demo
python3 skywiggle.py predict examples/frame0.png '点击6键'
python3 skywiggle.py bench --paired
```

The example asks the model to scroll, read the yellow number and point to its matching key. The expected sequence is four scrolls, a point at **(540, 492)**, then stop. The recorded images advance independently. The CLI uses canonical Chinese instructions internally.

[Build Windows](desktop/windows/README.md) · [Build macOS](desktop/macos/README.md) · [Visual demo](examples/replay.html) · [License](LICENSE) · [Attribution](NOTICE) · [Teacher license](docs/desktop/Qwen4.LICENSE)
