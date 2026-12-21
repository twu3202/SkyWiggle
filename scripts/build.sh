#!/usr/bin/env bash
# Build a platform-local inference library. No downloads or event injection.
set -euo pipefail
cd "$(dirname "$0")/.."
python=${PYTHON:-python3}
"$python" -B native/pack.py build
flags=(-std=c++17 -O3 -ffast-math -Ibuild)
source=native/sky.cpp
case "$(uname -sm)" in
  "Darwin arm64")
    CLT=${CLT:-/Library/Developer/CommandLineTools}
    "${CXX:-$CLT/usr/bin/clang++}" "${flags[@]}" -dynamiclib -arch arm64 \
      -mmacosx-version-min=14.0 -isysroot "${SDK:-$CLT/SDKs/MacOSX.sdk}" \
      -DACCELERATE_NEW_LAPACK "$source" -framework Accelerate -o build/sky.dylib ;;
  "Linux x86_64")
    if [[ ${SKY_ADAPTIVE:-1} == 1 ]]; then source=native/adaptive.cpp; fi
    for flag in fma avx2; do
      grep -qw "$flag" /proc/cpuinfo || { echo "CPU missing $flag" >&2; exit 1; }
    done
    "${CXX:-g++}" "${flags[@]}" -mavx2 -mfma -fopenmp -fPIC -shared \
      "$source" -o build/sky.so ;;
  *) echo 'Supported platforms are Apple silicon and AVX2/FMA Linux x86-64.' >&2; exit 1 ;;
esac
echo "Built $source"
