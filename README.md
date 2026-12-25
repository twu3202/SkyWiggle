![SkyWiggle — They dive. We wiggle.](docs/preview/skywiggle.svg)

# SkyWiggle

**66 microseconds. No GPU.**

SkyWiggle is a Skydive-style desktop agent for Windows and Mac. Its Looped Transformer runs locally on your CPU. In a burst of requests on the same screen, the desktop engine proposed a new target in a median **66 µs on Intel Core i5** and **83 µs on Apple M5**. When the image changed, the medians were **7.11 ms** and **5.22 ms**.

[Download for Windows](https://github.com/twu3202/SkyWiggle/releases/latest/download/SkyWiggle-Windows-x64.zip) · [Download for Mac](https://github.com/twu3202/SkyWiggle/releases/latest/download/SkyWiggle-macOS-arm64.zip) · [Model weights](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer) · [中文](docs/desktop/zh.md)

![SkyWiggle’s full startup UI on Windows](docs/desktop/command-bar.png)

One command bar. Type “open browser”, dictate a command, or pick a spot in a window. Press **Esc** in the bar to stop pending work and hide it. Click the taskbar or Dock icon to bring it back.

## GPU-free inference

No dedicated GPU, CUDA, API key or model server required. Ask for a different target on the same screen and SkyWiggle checks the image while the controller computes the next action.

| Platform | Same frame, new target · P50 | P95 | Frame change · P50 | P95 |
|---|---:|---:|---:|---:|
| Windows · Intel Core i5-14600KF | **0.066 ms** | 0.247 ms | **7.11 ms** | 22.93 ms |
| macOS · Apple M5 | **0.083 ms** | 0.173 ms | **5.22 ms** | 24.00 ms |

We timed 10,800 predictions per run on nine prepared frames, from pixels in memory to a proposed action. Capture, speech, OCR, confirmation and input delivery are separate. Windows uses Direct3D 11 for capture. [Repeat runs, a second Windows PC and requests spaced 200 ms apart](docs/desktop/results.md)

## Two passes through one tiny Transformer

The visual controller has **114,414 parameters**. Both passes share one **4,872-parameter block**. The locator reuses unchanged tiles, so a new request on the same screen can use the cached visual features while the controller reconsiders the instruction.

We used a 35B teacher offline during training. The desktop app runs the visual policy locally. Windows, macOS and the standalone [Skydive-Style-Looped-Transformer](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer) use the same visual weights. [Explore the model](docs/model.md) or try the six-frame demo without granting desktop access.

## Where SkyWiggle fits

[OpenAI Skydive](https://openai.com/index/meet-skydive/) showed how natural it can feel to control a desktop by speaking or typing. SkyWiggle is an independent implementation of that interaction pattern. It focuses on quick, inspectable, local proposals for short commands. It has no affiliation with OpenAI and does not use Skydive weights or APIs.

| Project | Hardware and inference path | Reported result | What the clock covers |
|---|---|---:|---|
| **SkyWiggle Desktop** | **Apple M5 CPU · local visual policy** | **0.083 ms / 5.22 ms** | Median for a new target on the same image / changing frames. Nine images, in-memory pixels to proposal. |
| **SkyWiggle Desktop** | **Core i5-14600KF CPU · local visual policy** | **0.066 ms / 7.11 ms** | Same task and timing interval on Windows. |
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

## What’s new in [v0.3.3](https://github.com/twu3202/SkyWiggle/releases/tag/v0.3.3)

- **A faster handoff between frames.** Windows and Mac now save the image in parallel after locating the target. The next instruction can reuse visual features once every byte matches.
- **Smarter CPU scheduling on Windows.** SkyWiggle requests high performance for its own process. Windows still chooses the cores. Explicit EcoQoS preferences stay in effect, and the system power plan stays untouched.
- **Verified decisions.** The new desktop engines matched v0.3.2 byte for byte on all 10,800 action proposals in each paired run.

[See the offline tests](docs/desktop/results.md#desktop-checks) · [Full changelog](CHANGELOG.md)
