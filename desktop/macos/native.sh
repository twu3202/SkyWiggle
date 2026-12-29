#!/usr/bin/env bash
# Source this script from the project directory. No user or system toolchain changes.
set -euo pipefail
CLT=/Library/Developer/CommandLineTools
SDK="$CLT/SDKs/MacOSX.sdk"
mkdir -p build/modules
python3 -B ../../native/pack.py build --half-embedding
cp ../../native/sky.cpp build/sky.cpp
/usr/bin/patch -s build/sky.cpp < src/locator.diff
echo "2002306b2899b88bc3476fc3fa97fbed8e669bb6e005c5fdc8915c9f6948b868  build/sky.cpp" | shasum -a 256 -c -
"$CLT/usr/bin/clang++" -arch arm64 -mmacosx-version-min=14.0 -isysroot "$SDK" -std=c++17 \
    -DSW_DESKTOP_DEPTH=Adaptive -DACCELERATE_NEW_LAPACK -O3 -ffast-math -Ibuild -I../../native -c src/DesktopVision.cpp -o build/model.o
swiftbuild() {
    "$CLT/usr/bin/swiftc" -O -parse-as-library -swift-version 5 -sdk "$SDK" \
        -module-cache-path "$PWD/build/modules" -target arm64-apple-macos14.0 \
        -import-objc-header src/Bridge.h "$@" build/model.o -framework Accelerate -lc++
}
