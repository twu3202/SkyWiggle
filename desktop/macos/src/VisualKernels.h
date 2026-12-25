// Mac desktop inference helpers. All workers finish before the call returns.
#pragma once
#include <algorithm>
#include <cstdint>
#include <cstring>
#include <dispatch/dispatch.h>
#include <exception>
#include <iterator>
#include <vector>

namespace {
// Execute independent operations on the same read-only input. The calling
// thread joins every worker before using the result or propagating an error.
template<size_t Count, class F> void together(F work) {
  struct Tasks {
    F &work;
    std::exception_ptr errors[Count]{};
  } tasks{work};
  dispatch_apply_f(Count, dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0),
                   &tasks, [](void *ctx, size_t i) {
    auto &t = *static_cast<Tasks *>(ctx);
    try { t.work(i); }
    catch (...) { t.errors[i] = std::current_exception(); }
  });
  for (auto &err : tasks.errors)
    if (err) std::rethrow_exception(err);
}

// Run a read-only prediction while checking the input. A short prefix can
// reject an obvious change, but only a complete comparison can accept it.
// No pointer identity, image hash or approximate threshold is sufficient.
template<size_t Bytes, class F>
bool matchesWhile(const std::vector<uint8_t> &snapshot, const uint8_t *input, F predict) {
  constexpr size_t parts = 3;
  constexpr size_t chunk = Bytes / parts;
  static_assert(Bytes >= 512 && chunk * parts == Bytes);
  if (snapshot.size() != Bytes || std::memcmp(snapshot.data(), input, 512))
    return false;
  bool equal[parts]{};
  together<parts + 1>([&](size_t i) {
    if (i == 0) {
      predict();
    } else {
      size_t offset = (i - 1) * chunk;
      equal[i - 1] = std::memcmp(snapshot.data() + offset, input + offset, chunk) == 0;
    }
  });
  return std::all_of(std::begin(equal), std::end(equal), [](bool v) { return v; });
}

template<int R, int S>
std::vector<int> peakIndices(const std::vector<float> &score) {
  static_assert(S >= 4 && R > 0);
  // A separable 5x5 maximum keeps ties and row-major enumeration.
  // Clamp only at the outer two cells to keep the interior vectorizable.
  std::vector<float> band(R * S);
  for (int r = 0; r < R; ++r) {
    const float *p = score.data() + r * S;
    float *q = band.data() + r * S;
    q[0] = std::max({p[0], p[1], p[2]});
    q[1] = std::max(q[0], p[3]);
    for (int j = 2; j < S - 2; ++j)
      q[j] = std::max(p[j], std::max(std::max(p[j - 2], p[j - 1]),
                                     std::max(p[j + 1], p[j + 2])));
    q[S - 1] = std::max({p[S - 1], p[S - 2], p[S - 3]});
    q[S - 2] = std::max(q[S - 1], p[S - 4]);
  }
  std::vector<int> peaks;
  for (int r = 0; r < R; ++r) {
    const float *a = band.data() + std::max(r - 2, 0) * S;
    const float *b = band.data() + std::max(r - 1, 0) * S;
    const float *c = band.data() + r * S;
    const float *d = band.data() + std::min(r + 1, R - 1) * S;
    const float *e = band.data() + std::min(r + 2, R - 1) * S;
    for (int j = 0; j < S; ++j)
      if (score[r * S + j] >= std::max(c[j], std::max(std::max(a[j], b[j]),
                                                   std::max(d[j], e[j]))))
        peaks.push_back(r * S + j);
  }
  return peaks;
}
} // namespace
