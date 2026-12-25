# SkyWiggle Desktop measurements

## CPU latency in the v0.3.0 downloads

The Windows and macOS apps share 250,229 packed FP32 values. The standalone checkpoint contains the unfused tensors. Its packer reproduced the desktop weights byte for byte. The packed array SHA-256 is `86030cfb29b9144d5cee55aa37f0639ae71f7c313bb336da4aa129fc2396ba37`.

The [data file](performance.json) gives P50 and P95 in milliseconds for the released engines. It also breaks out frame-change timing by image. Each platform contributes 1,080 changed-frame calls and 9,720 same-frame calls.

| Platform | Workload | Calls | P50 | P95 |
|---|---|---:|---:|---:|
| macOS · Apple M5 | Frame changes | 1,080 | **6.20 ms** | 21.99 ms |
| macOS · Apple M5 | New target on same frame | 9,720 | **0.18 ms** | 0.22 ms |
| Windows · Core i5-14600KF | Frame changes | 1,080 | **12.44 ms** | 30.71 ms |
| Windows · Core i5-14600KF | New target on same frame | 9,720 | **0.36 ms** | 0.74 ms |

The native driver holds nine 1440 × 900 BGRA frames in memory. Each round shuffles the first eight and ends with the same ninth frame. Each new frame gets a query for digit 6 followed by queries for digits 1 through 9. We discarded six warm-up rounds and timed 120 rounds. P95 uses inclusive linear interpolation. The CPU scheduler and clock frequencies were unconstrained.

Timing covers the native policy call, including misses. Frames can share unchanged tiles. File loading, screen capture, speech, OCR, queueing, confirmation, input delivery and the visible response all fall outside this interval. Windows uses AVX2/FMA with a 96-row batch for the locator. The Apple silicon build specializes six convolution layers with a 384-row batch.

## Source checks

The following checks cover the current source. The v0.3.0 ZIPs have separate measurements above. All new tests ran offline. They did not drive a live desktop.

### Digit previews

We used the macOS native locator with its digit checks, then scored proposals against independent hit boxes. The first five rows use six related synthetic images. The last two use 12 separately drawn layouts with varied spacing, key order and fonts. Counts include every requested digit. A manual result withholds the automatic point.

| Condition | Correct | Wrong | Manual |
|---|---:|---:|---:|
| Original, digits 1–9 | 54 | 0 | 0 |
| Requested key removed, digits 0–9 | 0 | 0 | 60 |
| Shifted by 0–3 px per axis, excluding the original | 795 | 0 | 15 |
| Shuffled key order | 530 | 0 | 10 |
| Six synthetic resizes | 236 | 0 | 88 |
| Separately drawn layouts | 97 | 0 | 11 |
| Requested key removed with a matching page number | 0 | 0 | 24 |

The extra checks have a cost. Under the same resizes the released code proposed 240 correct and seven wrong points, leaving 77 for manual selection. On the separately drawn intact layouts it proposed 108 correct points. The source now withholds 11 of those. Zero wrong previews here does not establish a real-world error rate. The Swift pipeline separately checked the bundled images with each requested key removed and withheld all 60 previews.

To repeat the native checks from the repository root on Apple silicon, run the following with locally installed fonts. Omitting the font flags uses Pillow’s default font on the separately drawn layouts.

```sh
(cd desktop/macos && bash test.sh)
c++ -dynamiclib -arch arm64 -mmacosx-version-min=14.0 desktop/macos/build/model.o -framework Accelerate -o desktop/macos/build/check.dylib
python3 scripts/check_digits.py desktop/macos/build/check.dylib --font /System/Library/Fonts/Supplemental/Arial.ttf --font /System/Library/Fonts/Helvetica.ttc --font /System/Library/Fonts/Supplemental/Verdana.ttf
```

### Commands and outcome checks

- Windows parser checks cover two windows, four combinations of quoted and unquoted text, shared text, missing arguments, explicit references, plain English literals, negation and sensitive requests. The managed app compiled against .NET Framework 4.8 references. The Windows native source was exercised with the Apple compiler backend. The updated Windows binary and live input path have not been validated on Windows.
- macOS tests cover split dictation segments, panel restoration after click delivery, stale callbacks and cancellation. The panel stays hidden during the bounded post-click focus check. If the caret cannot be verified, the click is never retried automatically.
- The [standalone paired benchmark](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer#reproduce-the-checks) uses 54 distinct image and digit pairs per condition. On an Apple M5, 1,296 calls per condition yielded medians of 7.60 ms with new frames and 0.22 ms with only the target changing. These six-image results have a different workload from the nine-image desktop table.
- The [feedback simulation](https://huggingface.co/Twu31/Skydive-Style-Looped-Transformer#how-to-verify-completion) distinguishes stopping from success. The raw policy returned `done` even for wrong and missing field values. The caller required independent confirmation and accepted none of those 18 cases.

## Earlier checks on the v0.3.0 release

The [standalone reference demo](https://github.com/twu3202/SkyWiggle/tree/v0.3.0#run-the-visual-demo-without-desktop-access) ran a different, six-image keypad workload. Each condition scored 144/162. Digit 1 accounts for all 18 misses. Repetition improves timing precision but does not add new tasks.

The Mac desktop wrapper in v0.3.0 withholds a digit proposal when strong digit predictions share a location or too few distinct keys are visible. On 120 development cases, it proposed 92 correct points, required 28 manual choices and proposed zero incorrect points. On six additional synthetic layouts with reordered keys, 52 of 60 proposals landed correctly and eight required manual selection. All ten cases with the requested key removed fell back to manual selection. These are synthetic images, not general app success rates.

## Voice and desktop checks for v0.3.0

On Windows, two CPU replay workers each delivered 21 synthetic Mandarin clips at the original audio rate in 5 ms packets using the packaged recognition libraries. After punctuation normalization, 40 of 42 transcripts matched. All 12 negative or revised requests locked the draft. Of 30 affirmative requests, 26 were correct and available, two were incorrectly locked, and two wrong transcripts remained available. Check the text before submission.

On Mac, a separate diagnostic replayed historical English transcripts from synthetic audio. Only 6 of 39 positive trials produced the requested preview. The same 13 commands appeared three times. These were recorded transcripts from an earlier recognizer run. They cannot measure the current app's microphone accuracy. We recommend typing precise numbers.

Windows WPF tests ran in a noninteractive session. macOS tests used synthetic images, simulated window identities and injected event handlers. We have not verified live microphone capture, login-desktop focus, input delivery, interactive stop behavior or speech-to-execution latency for these builds.

## Lineage

The shared block was initialized from a small student trained on distributions from a [Qwen4 INT4 GPTQ teacher](https://huggingface.co/Twu31/Qwen4-35B-A3B-INT4-GPTQ-LowLatency/tree/199fc3d80034e295a5ea8746db6d7e1e70c42e03). No teacher checkpoint is distributed. The [original license](Qwen4.LICENSE) carries the upstream attribution. We have not isolated the accuracy contribution of that initialization.
