# SkyWiggle CPU measurements

The app and the Python library use the same learned parameters. The starting state matters as much as the code that runs after a command arrives. A retained frame can answer another question immediately. A new observation first has to be compared with the previous one.

All desktop measurements below used an Intel Core i5-14600KF on Windows in a noninteractive session. Inference ran on the CPU. We used synthetic images, allowed Windows to schedule the threads and applied high QoS only to each test process. The raw frame is already in memory at the start of the command clock. The results exclude capture, window activation, audio, dictation, manual confirmation and rendering. All latency columns are in milliseconds. We report the ordinary median and nearest-rank P95 across both blocks, including long samples.

[Aggregate results](performance.json) · [Build and replay](../../desktop/windows/README.md#check-adaptive-inference-in-isolation)

## Separate commands at 5 Hz

The [separate-turn replay](../../desktop/windows/tests/SeparateTurnsTests.cs) creates a new task, cancellation token and inference worker for every command, as the Windows command bar does. It starts the clock immediately before parsing, publishes an independently acquired buffer and stops when the point passes validation. It includes the cache lookup and full pixel resubmission. Each synthetic frame was decoded before the timed interval. Real window capture rejects frames from before the live turn. The previous draft must be rejected. It does not drive the UI.

| Observation | Requests | Median | P95 | Mean |
|---|---:|---:|---:|---:|
| Same image | 108 | 0.704 | 1.065 | 0.759 |
| Changed image | 12 | 7.047 | 9.733 | 6.875 |
| All requests | 120 | 0.728 | 6.838 | 1.371 |

## Running stream at 5 Hz

The [paced replay](../../desktop/windows/tests/PacedPolicyTests.cs) keeps one stream alive. The clock includes parsing, choosing the target and validating the proposal. A new image is published before the first request of each ten-command group. The other nine requests reuse the verified image. Periodic equal-buffer publications are checked before the timed request and are excluded. Warm-up covers all nine digit prompts. While the stream is idle it can prepare class probabilities for recent prompts on this exact snapshot. A hit still requires a location and a guard check. We did not count hits. This timing combines reuse, scheduling and inference, so it cannot isolate the gain from the exit gate.

| Observation | Requests | Median | P95 | Mean |
|---|---:|---:|---:|---:|
| Same image | 216 | 0.022 | 0.065 | 0.029 |
| Changed image | 24 | 7.603 | 8.898 | 6.919 |
| All requests | 240 | 0.023 | 7.430 | 0.718 |

## Native control receipt at 10 Hz

The [receipt replay](../../desktop/windows/tests/ReceiptTests.cs) alternates English and Chinese inputs. The test publishes synthetic pixels, parses the command, validates the target, consumes the draft once, toggles its own hidden Win32 checkbox and reads the new state. The clock starts before parsing and ends at the state read. The test then verifies the state and attempts to reuse the consumed draft. All 240 state transitions matched and all duplicate submissions were refused. The fixture routes a point to a control using its hit box. It does not move a real cursor or measure another application's response.

| Observation | Requests | Median | P95 | Mean |
|---|---:|---:|---:|---:|
| Same image | 216 | 0.104 | 0.233 | 0.118 |
| Changed image | 24 | 6.786 | 11.115 | 7.161 |
| All requests | 240 | 0.106 | 6.780 | 0.823 |

Each replay discarded ten warm-up commands per block. The separate-turn condition used two blocks of 60. The stream and receipt conditions each used two blocks of 120. The image changes on one request in ten, so the overall P95 is sensitive to the cost of processing changed pixels. The small changed-image subsets have higher sampling uncertainty. We interleaved the two builds in reverse order between blocks.

## Repeat run after the frame and approval checks

We repeated the two blocks on the same CPU, alternating build order. The tables above and the README describe the initial experiment. Each cell below reports the second experiment's median and P95 in milliseconds. Both runs include parsing. The timed tests use in-memory images and exclude capture and user confirmation.

| Path | Requests per build | v0.3.3 | Adaptive |
|---|---:|---:|---:|
| Running stream, same image | 216 | 0.578 / 0.798 | 0.032 / 0.069 |
| Running stream, changed image | 24 | 7.956 / 13.557 | 8.078 / 10.586 |
| Separate command, same image | 108 | 13.430 / 18.576 | 0.795 / 1.248 |
| Separate command, changed image | 12 | 13.649 / 17.539 | 7.133 / 11.550 |
| Hidden control and readback, all images | 240 | 0.640 / 7.965 | 0.105 / 7.495 |

The largest gains came from reusing verified pixels and keeping one engine available between commands. For a changed image in a running stream the median was slightly higher in this repeat. All 240 control readbacks matched for each build. Repeated commits were rejected.

## Where sparse updates help

The [synthetic differential test](../../native/desktop_patch_test.cpp) exercised 576 frames with edge pixels, alpha-only edits, disjoint changes, tile seams, full changes and 384 additional snapshot queries. A dense control and the candidate matched on all 960 result structures and all 8,190 digit checks. The [layer test](../../native/desktop_sparse_test.cpp) compared 124,694,994 values without a bit difference under this Windows build. The incremental feature storage estimate is about 3.06 MB per active engine. It excludes the rest of the process and the raw image buffers.

A second interleaved test fed 720 prepared buffers per engine. Each cycle changed the page, added a caret, changed two remote patches, repeated the current frame, changed four corners and painted a status area. Both builds returned the expected guarded digit for all 720 queries. The median including the digit check was **2.695 ms**. Disjoint updates benefit most. A page-wide change can still require full work.

## Next-intent accuracy

The PR's 17,807 labels are synthetic development states. Each supplies the expected action history and screen features. The original checkpoint matched 7,905 labels. With the new readouts, always taking two passes matched 13,687. Adaptive inference matched 13,688 with 4,222 early exits. The readouts and input features changed too, so the gain over the previous checkpoint cannot be attributed to the gate alone.

After freezing the weights we generated 1,800 additional instructions with 2,700 states. The adaptive and always-two-pass readouts each matched 2,048 states. Adaptive inference took the first exit 701 times. These are policy proposals. A correct prediction does not establish that input was delivered.

| Synthetic diagnostic | Original | Adaptive |
|---|---:|---:|
| Both orders of a target pair correct | 0/300 | 158/300 |
| Wrong action proposed on an order swap | 43/600 | 138/600 |
| Correct stop on English hold requests | 128/150 | 119/150 |

On the order swaps, the new policy abstained less often, so both correct and incorrect proposals increased. The host must check the requested target and handle stop and confirmation independently. See the [full breakdown](performance.json) for counts by language and task.

## Accuracy and reproduction

- The existing digit test yielded 1,705 correct localizations and 215 manual fallbacks across 1,920 requests, including 84 absent controls. No wrong target passed the guard. Profile results are in [performance.json](performance.json).
- The standalone synthetic policy completed 54/54 two-pane keypad sessions and 33/36 menu sessions. The other three hit View when the requested item was Open. The keypad sessions took the first exit 297 times in 297 decisions. The menus took it 120 times in 138 decisions. The host checks the outcome separately from the policy's completion prediction.
- The [source model benchmarks](../../skywiggle.py) use a separate Python API clock. On Windows and Mac, `python skywiggle.py bench --paired --rounds 24 --snapshot` measures both buffer paths and explicit snapshot queries. Python benchmark P95 uses the inclusive sample quantile.
- The Windows package passed `--verify-ui` and `--verify` in isolation. The Apple silicon app and tests were compiled, the archive was extracted and the ad hoc signature was verified. This round contains no macOS runtime timing, Linux execution or live microphone results.

For the controller dimensions and the role of the offline teacher, see [the model guide](../model.md).
