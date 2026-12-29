# SkyWiggle Desktop for macOS

[English guide](ReadMe.txt) · [简体中文指南](ReadMe.zh-Hans.txt)

The command bar accepts English and Chinese. Press Return to preview an action and confirm it separately. The app can send real clicks, scrolling and keyboard input. Start on an isolated desktop with disposable content. A dispatched action may be irreversible.

## Build and test offline

Use an Apple silicon Mac with Apple's standalone Command Line Tools, the macOS 26 SDK or newer, and Python 3 with NumPy. From this directory in the full repository, run the scripts in sequence.

```sh
bash test.sh
bash build.sh
(cd dist && shasum -a 256 -c SHA256SUMS)
```

For compile-only verification, use `bash test.sh --build-only`. This compiles the tests and the paced replay tool without running them.

Both scripts pack the checked-in model weights, apply [the locator optimization](src/locator.diff) to a build copy of the shared C++ core and verify its hash. The app entry point is [DesktopApp in Panel.swift](src/Panel.swift). The build signs the app locally, checks the extracted archive and writes `dist/SkyWiggle-macOS-arm64.zip`. The signature is ad hoc, without Developer ID signing or Apple notarization.

The native checks for parallel kernels, frame tickets, sparse updates and seven Swift suites use synthetic images, audio packets, temporary app fixtures and simulated desktop actions. Neither script opens the app. The tests do not exercise system permission prompts, screen capture, live OCR, microphone input or event delivery.

The app samples the caret after delivering a confirmed click. The panel stays hidden during the check. An unverified caret cannot authorize text entry. If you see a click receipt without a verified insertion point, inspect the application before deciding what to do next.

## Runtime requirements

The app targets macOS 14 or later on Apple silicon. Selecting a window may require Screen Recording access. Sending input requires Accessibility access. Optional dictation requires macOS 26 or later, microphone access and installed offline speech assets. Dictation fills a draft for review.
