# SkyWiggle Desktop for Windows x64

SkyWiggle reads a selected window and can send real clicks, scrolling and keystrokes. Start with the practice window on an isolated desktop. Avoid sensitive content, payments and irreversible actions. Esc stops pending work, but cannot undo input already sent.

## Run the portable app

Use a Windows x64 PC with AVX2, FMA and F16C, .NET Framework 4.8 and the Visual C++ x64 runtime. The app is unsigned. Compare the SHA-256 of `SkyWiggle-Windows-x64.zip` with the published checksum. Quit SkyWiggle, extract the entire archive to a fresh directory, and open `SkyWiggle.exe` there.

Type `practice` and press Enter. Press Ctrl+L to select the practice window. Try `click 6`, press Enter to preview, then check the window and marker before confirming. In the command bar, Esc clears the target and minimizes the bar. Restore it from the taskbar or press Alt+F4 in the bar to quit.

The interface is in English. Supported typed commands can be English or Chinese. The microphone produces a Mandarin draft for manual review and submission. Check the final words, negatives and names before submitting. See the [English guide](Guide.txt) or [中文说明](Guide.zh-CN.txt).

## Working across windows

SkyWiggle pairs each text value with its own clause. For example, `在《左》输入红色，然后在《右》输入「蓝色」` assigns different values to the two windows. Missing text stops the plan. Review the window names and values before confirming. For a digit without a reliable key boundary, use `scan` and select the point manually.

Keep `SkyWiggle.exe` and `SkyVision.dll` from the same build together. The app calls the engine’s digit-check export before proposing a key.

## Build from source

Use an x64 MSVC developer command prompt with C++17 and the Windows SDK. Put Python 3.10 or later with NumPy, the .NET 8 runtime, and the NuGet CLI on PATH. Run these commands from `desktop\windows`.

```bat
python -m pip install -r ..\..\requirements.txt
nuget install packages.config -OutputDirectory build\packages -ExcludeVersion -NonInteractive
python build.py
```

The first command restores compiler and reference packages. For offline compilation, put the four packages listed in [packages.config](packages.config) in separate directories under `build\packages`, each named after its package ID without a version suffix. The compiler runs on .NET 8 and targets .NET Framework 4.8. Use `python build.py --managed-only` to compile the two executables without MSVC.

[build.py](build.py) compiles the command bar, practice window and visual engine. The default GDI capture path needs no GPU package. For optional Direct3D window capture, use a clean output directory and pass `--with-wgc` with C++20 and the C++/WinRT headers installed. The visual engine uses [the shared tensor packer](../../native/pack.py) with the repository's `loopnet` and `training` directories. The build never starts the app. Output goes to `build\bin`.

## Check visual inference offline

From the same x64 developer prompt, compile and run the synthetic tests. They exercise worker startup and shutdown, exception handling, full-frame comparison and peak selection without capturing the desktop.

```bat
cl /nologo /std:c++17 /O2 /EHsc /utf-8 /fp:fast /arch:AVX2 /Inative tests\VisualKernelsTests.cpp /Fo:build\VisualKernelsTests.obj /Fe:build\VisualKernelsTests.exe
build\VisualKernelsTests.exe
```

To check scheduling with the .NET Framework compiler in a fresh console process, use the following commands on Windows 11.

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /platform:x64 /out:build\SchedulingTests.exe src\InferenceScheduling.cs tests\InferenceSchedulingTests.cs
build\SchedulingTests.exe
```

At startup the command bar requests high QoS for its own process when Windows has no explicit execution-speed policy for it. An explicit EcoQoS choice takes precedence. Windows still selects the cores. No system power setting changes. Higher performance can draw more power while the app is running.

## Check adaptive inference in isolation

Run `python build.py --tests` to compile the offline suites. Keep the test output separate from the portable app. In a noninteractive Windows test session (Session 0), change to the repository’s `examples` directory. The checks use its synthetic pictures. The receipt suite creates hidden controls in its own process. It never uses the global input dispatcher.

```bat
set "T=..\desktop\windows\build\bin"
"%T%\snapshot.exe"
"%T%\sparse.exe"
"%T%\patch.exe"
"%T%\SnapshotSafetyTests.exe"
"%T%\PacedPolicyTests.exe" 12 200 "%TEMP%\sky-flow.csv"
"%T%\SeparateTurnsTests.exe" 60 200 "%TEMP%\sky-turns.csv"
"%T%\ReceiptTests.exe" 120 100 "%TEMP%\sky-readback.csv"
python ..\scripts\check_digits.py "%T%\SkyVision.dll"
```

Run the three timed commands twice with distinct output filenames to collect two blocks. Pool the rows from both files for each test. Use the sum of parse_ns and flow_ns for the stream, proposal_ns for separate turns and total_ns for receipts. Divide nanoseconds by one million for milliseconds. The first request of each group of ten changes the image.

The paced test uses one flow for ten requests per frame. The separate-turn test creates a new flow and supplies fresh pixels on every request. The receipt test checks a native checkbox at the proposed location and rejects repeat submissions. See [timing intervals and aggregation](../../docs/desktop/results.md).

## Assemble a local build

Start with a separate, freshly extracted copy of the matching verified portable archive. Copy only the following files from `build\bin` into the folder containing `SkyWiggle.exe`, replacing their counterparts.

- `SkyWiggle.exe`, `SkyWiggle.exe.config`, `SkyWiggle.ico` and `Practice.exe`
- `SkyVision.dll` for the default native build. Omit `SkyCapture.dll` unless you explicitly built with `--with-wgc`.

Keep the archive's `Commands.bin`, `asr`, `large`, `checks`, `sherpa-onnx-c-api.dll`, `onnxruntime.dll`, notices and licenses together. These runtime assets come from the portable archive. See its `ThirdParty.txt` for speech dependencies and attribution. The local build uses CPU dictation only.

The public source omits development harnesses and uses descriptive names for the speech and draft classes. Compiler versions and source layout can change binary hashes. The published checksums apply to the unmodified archive and its contents.
