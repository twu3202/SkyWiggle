#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
source native.sh
work=$(mktemp -d "$PWD/build/offline.XXXXXXXX")
"$CLT/usr/bin/clang++" -arch arm64 -std=c++17 -O3 -ffast-math \
    -mmacosx-version-min=14.0 -isysroot "$SDK" tests/VisualKernelsTests.cpp -o "$work/VisualKernels"
"$work/VisualKernels" | tee "$work/checks.log"
surface=(src/WindowSurface.swift src/InputFocus.swift)
for suite in Launch Dictation Surface Focus Policy Session Language; do
    case "$suite" in
        Launch|Dictation) files=("src/$suite.swift");;
        Language) files=(src/Language.swift src/Messages.swift);;
        Focus|Surface) files=("${surface[@]}");;
        Policy) files=("${surface[@]}" src/Policy.swift);;
        Session) files=("${surface[@]}" src/Policy.swift src/Session.swift src/Dictation.swift src/Launch.swift);;
    esac
    swiftbuild -warnings-as-errors "${files[@]}" "tests/${suite}Tests.swift" -o "$work/$suite"
    "$work/$suite" | tee -a "$work/checks.log"
done
shasum -a 256 src/* test.sh native.sh tests/*Tests.swift tests/*Tests.cpp resources/*.{png,icns,json,LICENSE} resources/*.lproj/InfoPlist.strings build/model.o build/weights.h > "$work/sources.sha256"
printf '%s\n' "$work" > build/last-test
cat "$work/checks.log" > build/checks.log
