#!/usr/bin/env bash
# Source this script from the project directory. No user or system toolchain changes.
set -euo pipefail
CLT=/Library/Developer/CommandLineTools
SDK="$CLT/SDKs/MacOSX.sdk"
mkdir -p build/modules
python3 -B ../../native/pack.py build
cp ../../native/sky.cpp build/sky.cpp
/usr/bin/patch -s build/sky.cpp < src/locator.diff
echo "b6247ba0fb16b0afc1f12f4229296c9d37cc8de8a392d9b33a29669b6f6f4d25  build/sky.cpp" | shasum -a 256 -c -
"$CLT/usr/bin/clang++" -arch arm64 -mmacosx-version-min=14.0 -isysroot "$SDK" -std=c++17 \
    -DACCELERATE_NEW_LAPACK -O3 -ffast-math -Ibuild -I../../native -c src/DesktopVision.cpp -o build/model.o
swiftbuild() {
    "$CLT/usr/bin/swiftc" -O -parse-as-library -swift-version 5 -sdk "$SDK" \
        -module-cache-path "$PWD/build/modules" -target arm64-apple-macos14.0 \
        -import-objc-header src/Bridge.h "$@" build/model.o -framework Accelerate -lc++
}
