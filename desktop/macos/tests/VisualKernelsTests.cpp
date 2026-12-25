// Offline only. Exercise comparison seams and the full local-maximum operator.
#include "../src/VisualKernels.h"
#include <cassert>
#include <cstdio>
#include <random>
#include <stdexcept>

template<int Rows, int Cols>
static void checkPeaks(const std::vector<float> &values) {
  std::vector<int> expected;
  for (int y = 0; y < Rows; ++y)
    for (int x = 0; x < Cols; ++x) {
      int i = y * Cols + x;
      bool keep = true;
      for (int v = std::max(0, y-2); v <= std::min(Rows-1, y+2); ++v)
        for (int u = std::max(0, x-2); u <= std::min(Cols-1, x+2); ++u)
          if (values[v * Cols + u] > values[i]) keep = false;
      if (keep) expected.push_back(i);
    }
  auto actual = peakIndices<Rows, Cols>(values);
  assert(expected == actual);
}

int main() {
  constexpr size_t n = 1440 * 900 * 4, chunk = n / 3;
  std::vector<uint8_t> snapshot(n, 53), pixels = snapshot;
  bool predicted = false;
  auto attempt = [&] {
    predicted = false;
    return matchesWhile<n>(snapshot, pixels.data(), [&] { predicted = true; });
  };
  assert(attempt() && predicted);
  for (size_t index : std::vector<size_t>{0, 511, 512, chunk-1, chunk, chunk+1,
                                         chunk*2-1, chunk*2, chunk*2+1, n-1}) {
    pixels[index] ^= 1;
    assert(!attempt());
    assert(predicted == (index >= 512));
    pixels[index] ^= 1;
    assert(attempt());
  }
  bool caught = false;
  try {
    matchesWhile<n>(snapshot, pixels.data(), [] { throw std::runtime_error("worker"); });
  } catch (const std::runtime_error &) { caught = true; }
  assert(caught && attempt());
  snapshot.clear();
  assert(!attempt() && !predicted);

  checkPeaks<1,4>({1, 1, 1, 1});
  checkPeaks<3,5>({9,1,9,0,9, 1,2,3,4,5, 1,1,1,1,1});
  std::vector<float> grid(225 * 360, -20.f);
  checkPeaks<225,360>(grid);
  std::mt19937 rng(180);
  for (int i = 0; i < 8; ++i) {
    for (auto &x : grid) x = float(rng() % 7) - 3;
    checkPeaks<225,360>(grid);
  }
  puts("PASS exact frame comparisons, worker exception, tied and edge peaks");
}
