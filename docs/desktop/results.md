# SkyWiggle Desktop measurements

## CPU latency in v0.3.3

The Windows and macOS apps share 250,229 packed FP32 values. The standalone checkpoint contains the unfused tensors. Its packer reproduced the desktop weights byte for byte. The packed array SHA-256 is `86030cfb29b9144d5cee55aa37f0639ae71f7c313bb336da4aa129fc2396ba37`.

The headline uses the first full native runs for Windows A and Mac. Each row covers 10,800 predictions across nine 1440 × 900 BGRA images. The [data file](performance.json) also gives mean latency and counts below 100 µs and 1 ms.

| Platform | Same frame, new target · P50 | P95 | Frame change · P50 | P95 |
|---|---:|---:|---:|---:|
| Mac · Apple M5 | **0.083 ms** | 0.173 ms | **5.22 ms** | 24.00 ms |
| Mac · repeat | **0.092 ms** | 0.268 ms | **6.55 ms** | 30.90 ms |
| Windows A · Core i5-14600KF | **0.066 ms** | 0.247 ms | **7.11 ms** | 22.93 ms |
| Windows A · repeat | **0.093 ms** | 0.262 ms | **7.21 ms** | 22.52 ms |
| Windows B · Core i5-14600KF | **0.103 ms** | 0.253 ms | **8.66 ms** | 23.36 ms |
| Windows B · repeat | **0.100 ms** | 0.274 ms | **7.91 ms** | 24.10 ms |

We discarded six warm-up rounds, then timed 120 rounds. Each round shuffles eight images and ends with a fixed ninth image. Each new frame gets a query for digit 6, followed by queries for digits 1 through 9 without changing the pixels. That gives 1,080 changed frames and 9,720 same-frame requests. Medians and P95 use inclusive linear interpolation.

The stopwatch covers the native `sw_step` call, including misses. Capture, OCR, speech, user approval, input delivery and the visible response are outside that interval. Each engine had its own cache. Both Transformer passes ran on every call.

The primary runs alternate v0.3.2 and v0.3.3 in one process. The Mac repeat reverses the order. The Windows repeats alternate the release with its development build. Both PCs use the same DLL, test program and process-level high QoS request. This controls scheduling policy for the comparison. The operating system chooses the cores. Other CPU activity was present during the Windows runs.

## Paced replay

How quickly does the engine respond when requests arrive about 200 ms apart? This separate replay issued 180 calls per system at about 4.9 Hz. For each of the 18 frames, it issued one initial query and nine more on identical pixels. Some requests used a separate copy of the image. The timer excludes the gap between requests. Windows timings include the C# call into the native library. The Mac replay calls the native library directly.

| Platform | Same frame, new target · P50 | P95 | Frame change · P50 | P95 |
|---|---:|---:|---:|---:|
| Mac · Apple M5 | **0.315 ms** | 0.888 ms | **8.63 ms** | 30.47 ms |
| Windows A · Core i5-14600KF | **0.486 ms** | 0.746 ms | **11.02 ms** | 24.99 ms |
| Windows B · Core i5-14600KF | **0.402 ms** | 0.590 ms | **8.06 ms** | 22.31 ms |

## What the desktop runtime does

For a new frame the engine locates the target, then saves the snapshot in parallel. Apple silicon uses three NEON copy tasks. Windows uses four AVX2 workers. On the next request the controller computes a proposal in parallel with an exact byte comparison. A mismatch discards that speculative result.

Windows requests high QoS for the SkyWiggle process when the host has no explicit execution-speed preference. It keeps existing EcoQoS choices, processor affinity and priority class intact. High QoS can increase power use during activity.

## Desktop checks

We tested Windows in a noninteractive session and macOS with synthetic images, speech packets and simulated input. The Windows driver loaded the packaged SkyVision.dll. The Mac driver linked the same native object as the signed app. The timed call was `sw_step`. We scored the desktop digit checks separately.

### Output parity

All 10,800 action structures matched the v0.3.2 reference byte for byte on each primary run. Separate tests covered changed pixels at partition boundaries, continuation steps, new instructions, menu targets and ambiguous keys. They compared 3,009 steps on Mac and 3,063 on Windows, including the digit suite below. Both the actions and the digit checks matched on every step.

### Digit previews

We scored the proposed points against independent hit boxes. The table shows per-platform results. Windows and macOS returned identical counts in every group. The first five groups use six related synthetic images. The last two use 12 separately drawn layouts with varied spacing, key order and fonts. Manual selection means the app withheld the automatic point.

| Condition | Correct | Wrong | Manual |
|---|---:|---:|---:|
| Original, digits 1–9 | 54 | 0 | 0 |
| Requested key removed, digits 0–9 | 0 | 0 | 60 |
| Shifted by 0–3 px per axis, excluding the original | 795 | 0 | 15 |
| Shuffled key order | 530 | 0 | 10 |
| Six synthetic resizes | 236 | 0 | 88 |
| Separately drawn layouts | 97 | 0 | 11 |
| Requested key removed with a matching page number | 0 | 0 | 24 |

Across 1,920 synthetic cases per platform, the engine proposed 1,712 correct points, withheld 208 and proposed zero wrong points. All 84 missing keys went to manual selection. In the independently drawn intact layouts the checks also withheld 11 correct candidates. Multiple queries share the same images.

To repeat the native checks from the repository root on Apple silicon, run the following with locally installed fonts. Omitting the font flags uses Pillow’s default font on the separately drawn layouts.

```sh
(cd desktop/macos && bash test.sh)
c++ -dynamiclib -arch arm64 -mmacosx-version-min=14.0 desktop/macos/build/model.o -framework Accelerate -o desktop/macos/build/check.dylib
python3 scripts/check_digits.py desktop/macos/build/check.dylib --font /System/Library/Fonts/Supplemental/Arial.ttf --font /System/Library/Fonts/Helvetica.ttc --font /System/Library/Fonts/Supplemental/Verdana.ttf
```

### Commands and outcome checks

- Windows passed both packaged checks, `--verify-ui` and `--verify`, in Session 0. They cover the compact WPF bar, command routing, draft lock, speech model initialization, visual inference, predictive flow, manual correction and cancellation. Parser cases include mixed quoting across windows, shared text, references, missing arguments, negation and sensitive requests.
- macOS tests cover split dictation segments, panel restoration after click delivery, stale callbacks and cancellation. The panel stays hidden during the bounded post-click focus check. If the caret cannot be verified, the click is never retried automatically.
- The [standalone paired benchmark](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer#reproduce-the-checks) uses 54 distinct image and digit pairs per condition. On an Apple M5, 1,296 calls per condition yielded medians of 7.60 ms with new frames and 0.22 ms with only the target changing. These six-image results have a different workload from the nine-image desktop table.
- The [feedback simulation](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer#how-to-verify-completion) distinguishes stopping from success. The raw policy returned `done` even for wrong and missing field values. The caller required independent confirmation and accepted none of those 18 cases.

## Test setup

The Windows ZIP was extracted into a clean directory. All 27 entries in its internal checksum file matched. macOS passed the parallel kernel tests, seven Swift suites, archive extraction, resource checks and ad hoc signature verification. No live microphone or desktop was used.

## Lineage

The shared block was initialized from a small student trained on distributions from a [Qwen4 INT4 GPTQ teacher](https://huggingface.co/Twu31/Qwen4-35B-A3B-INT4-GPTQ-LowLatency/tree/199fc3d80034e295a5ea8746db6d7e1e70c42e03). No teacher checkpoint is distributed. The [original license](Qwen4.LICENSE) carries the upstream attribution. We have not isolated the accuracy contribution of that initialization.
