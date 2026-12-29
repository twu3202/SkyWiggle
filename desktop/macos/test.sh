#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
case "${1:-}" in
    ""|--build-only) ;;
    *) echo "Usage: bash test.sh [--build-only]" >&2; exit 2;;
esac
mode="${1:-}"
source native.sh
work=$(mktemp -d "$PWD/build/offline.XXXXXXXX")
"$CLT/usr/bin/clang++" -arch arm64 -std=c++17 -O3 -ffast-math \
    -mmacosx-version-min=14.0 -isysroot "$SDK" tests/VisualKernelsTests.cpp -o "$work/VisualKernels"
native=("$CLT/usr/bin/clang++" -arch arm64 -std=c++17 -O3 -ffast-math
    -mmacosx-version-min=14.0 -isysroot "$SDK" -Ibuild -I../../native
    -DACCELERATE_NEW_LAPACK -DSW_DESKTOP_DEPTH=Adaptive -framework Accelerate)
"${native[@]}" ../../native/desktop_snapshot_test.cpp build/model.o -o "$work/snapshot"
"${native[@]}" -include src/VisualKernels.h ../../native/desktop_sparse_test.cpp -o "$work/sparse"
: > "$work/checks.log"
if [[ $mode != --build-only ]]; then
    for test in VisualKernels snapshot sparse; do
        "$work/$test" | tee -a "$work/checks.log"
    done
fi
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
    if [[ $mode != --build-only ]]; then
        "$work/$suite" | tee -a "$work/checks.log"
    fi
done
swiftbuild -warnings-as-errors "${surface[@]}" src/Policy.swift tests/PacedPolicyTests.swift -o "$work/PacedPolicy"
if [[ $mode == --build-only ]]; then
    printf 'Compiled only. No tests executed. %s\n' "$work"
    exit 0
fi
shasum -a 256 src/* test.sh native.sh tests/*Tests.swift tests/*Tests.cpp resources/*.{png,icns,json,LICENSE} resources/*.lproj/InfoPlist.strings build/model.o build/weights.h build/loop_parameters.inc > "$work/sources.sha256"
printf '%s\n' "$work" > build/last-test
cat "$work/checks.log" > build/checks.log
