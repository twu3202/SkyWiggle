# SkyWiggle Desktop measurements

## CPU latency in v0.3.2

The Windows and macOS apps share 250,229 packed FP32 values. The standalone checkpoint contains the unfused tensors. Its packer reproduced the desktop weights byte for byte. The packed array SHA-256 is `86030cfb29b9144d5cee55aa37f0639ae71f7c313bb336da4aa129fc2396ba37`.

The [data file](performance.json) gives latency, mean time and counts below 1 ms for each workload. Each run covers 1,080 changed frames and 9,720 same-frame queries.

| Platform | Workload | Calls | P50 | P95 |
|---|---|---:|---:|---:|
| macOS · Apple M5 | Frame changes | 1,080 | **4.95 ms** | 22.43 ms |
| macOS · Apple M5 | New target on same frame | 9,720 | **0.077 ms** | 0.163 ms |
| Windows · Core i5-14600KF | Frame changes | 1,080 | **6.68 ms** | 21.48 ms |
| Windows · Core i5-14600KF | New target on same frame | 9,720 | **0.054 ms** | 0.291 ms |

The headline uses the Mac release engine on the original v0.3.0 frame schedule, with a same-frame median of 77.459 µs. Rebuilding the package produced a byte-identical engine object. Repeating the same test gave medians of 82.167 µs and 5.27 ms. On Windows, 9,720 of 9,720 same-frame calls took less than one millisecond. The first Mac run recorded 9,718 of 9,720 below one millisecond.

We also ran the identical pair of Windows DLLs on a second PC with the same i5-14600KF CPU. That system recorded medians of 0.2035 ms on the same frame and 13.89 ms on a changing frame (P95 of 0.538 ms and 51.59 ms). Each machine uses its own scheduler, memory configuration and background workload. We did not establish the cause of the difference.

The native driver holds nine 1440 × 900 BGRA frames in memory. Each round shuffles the first eight and ends with the same ninth frame. Each new frame gets a query for digit 6 followed by queries for digits 1 through 9. We discarded six warm-up rounds and timed 120 rounds. P95 uses inclusive linear interpolation. The CPU scheduler and clock frequencies were unconstrained. The Windows driver alternated a v0.3.1 source rebuild and the v0.3.2 release DLL in one process. Both used MSVC 14.44. The Mac driver rotated three engines, including the v0.3.1 reference, through all six possible orders. Each engine held its own cache. The controller ran twice through its shared block on every call.

Timing covers the native policy call, including misses. Frames can share unchanged tiles. File loading, screen capture, speech, OCR, queueing, confirmation, input delivery and the visible response all fall outside this interval. Windows uses AVX2/FMA with a 96-row batch for the locator. The Apple silicon build specializes its locator convolutions with a 384-row batch.

## Desktop checks

We tested Windows in a noninteractive session and macOS with synthetic images, speech packets and simulated input. The Windows driver loaded the packaged SkyVision.dll. The Mac driver linked the same native object as the signed app. The timed call was `sw_step`. We scored the desktop digit checks separately.

### Output parity

For each platform we compared the complete action structure against v0.3.1 on every one of the 10,800 timed calls. Every byte matched. Separate tests covered changed pixels at partition boundaries, continuation steps, new instructions, menu targets and ambiguous keys. They compared 3,009 steps on Mac and 3,063 on Windows, including the digit suite below. Both the action and the digit checks matched on every step.

We also compared against the original Windows v0.3.1 DLL built with MSVC 14.51. Floating-point fields differed on 1,139 of 3,063 steps. The selected actions and digit checks agreed on all 3,063.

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
