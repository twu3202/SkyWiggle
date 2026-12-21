# SkyWiggle Desktop measurements

## CPU latency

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

## What the model gets right

The [standalone reference demo](../../README.md#run-the-visual-demo-without-desktop-access) runs a different, six-image keypad workload. Each condition scored 144/162. Digit 1 accounts for all 18 misses. Repetition improves timing precision but does not add new tasks.

The Mac desktop wrapper withholds a digit proposal when strong digit predictions share a location or too few distinct keys are visible. On 120 development cases, it proposed 92 correct points, required 28 manual choices and proposed zero incorrect points. On six additional synthetic layouts with reordered keys, 52 of 60 proposals landed correctly and eight required manual selection. All ten cases with the requested key removed fell back to manual selection. These are synthetic images, not general app success rates.

## Voice and desktop checks

On Windows, two CPU replay workers each delivered 21 synthetic Mandarin clips at the original audio rate in 5 ms packets using the packaged recognition libraries. After punctuation normalization, 40 of 42 transcripts matched. All 12 negative or revised requests locked the draft. Of 30 affirmative requests, 26 were correct and available, two were incorrectly locked, and two wrong transcripts remained available. Check the text before submission.

On Mac, a separate diagnostic replayed historical English transcripts from synthetic audio. Only 6 of 39 positive trials produced the requested preview. The same 13 commands appeared three times. These were recorded transcripts from an earlier recognizer run. They cannot measure the current app's microphone accuracy. We recommend typing precise numbers.

Windows WPF tests ran in a noninteractive session. macOS tests used synthetic images, simulated window identities and injected event handlers. We have not verified live microphone capture, login-desktop focus, input delivery, interactive stop behavior or speech-to-execution latency for these builds.

## Lineage

The shared block was initialized from a small student trained on distributions from a [Qwen4 INT4 GPTQ teacher](https://huggingface.co/Twu31/Qwen4-35B-A3B-INT4-GPTQ-LowLatency/tree/199fc3d80034e295a5ea8746db6d7e1e70c42e03). No teacher checkpoint is distributed. The [original license](Qwen4.LICENSE) carries the upstream attribution. We have not isolated the accuracy contribution of that initialization.
