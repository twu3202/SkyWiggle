// Shared desktop preflight. Include after the locator's Engine definition.
// Require a distinct prediction inside a visible cell. A high-scoring glyph
// by itself (for example a page number) is insufficient for a click preview.
#pragma once

namespace {
bool cellAxis(const Bytes &g, int x, int y, bool horizontal) {
  const int center = horizontal ? x : y, across = horizontal ? y : x;
  const int edge = horizontal ? W : H, span = horizontal ? H : W;
  // Two parallel cross-sections outside the glyph must agree on the edges.
  constexpr int offset = 14;
  if (across < offset || across + offset >= span) return false;
  auto pixel = [&](int along, int side) {
    return horizontal ? g[side * W + along] : g[along * W + side];
  };
  auto radius = [&](int sign) {
    const int a = pixel(center, across - offset);
    const int b = pixel(center, across + offset);
    if (std::abs(a - b) > 12) return 0;
    for (int r = 1; r <= 224; ++r) {
      const int t = center + sign * r;
      if (t < 0 || t >= edge) break;
      const int da = pixel(t, across - offset) - a;
      const int db = pixel(t, across + offset) - b;
      if ((da >= 5 && db >= 5) || (da <= -5 && db <= -5)) return r;
      if (std::abs(da) > 32 || std::abs(db) > 32) break;
    }
    return 0;
  };
  const int lo = radius(-1), hi = radius(1);
  return std::min(lo, hi) > offset && std::max(lo, hi) <= 2 * std::min(lo, hi);
}
}

extern "C" int sw_digit_supported(const void *ptr, int32_t query) {
  if (!ptr || query < 0 || query >= 10) return 0;
  const auto &e = *static_cast<const Engine *>(ptr);
  if (!e.rawValid || !e.ticket) return 0;
  // A scroll or stop on a new image can leave old digit evidence resident.
  // Only consult evidence still valid for the current observation.
#ifdef __APPLE__
  if (!e.locatorCurrent) return 0;
#else
  if (!e.previousMatchesCache) return 0;
#endif
  if (e.cacheID < 0 || e.cacheID >= 10 || e.digitStrength[query] <= 1.f)
    return 0;
  int different = 0;
  for (int i = 0; i < 10; ++i) {
    if (i != query && e.digitPosition[i] == e.digitPosition[query])
      return 0;
    // Two classes may share an argmax even if only one clears the
    // strength threshold. A merged prediction is still ambiguous.
    if (e.digitStrength[i] <= 1.f) continue;
    bool first = true;
    for (int j = 0; j < i; ++j)
      if (e.digitStrength[j] > 1.f && e.digitPosition[j] == e.digitPosition[i])
        first = false;
    different += first;
  }
  const int x = e.digitPosition[query] % S * 4;
  const int y = e.digitPosition[query] / S * 4;
  return different >= 3 && cellAxis(e.cache, x, y, true) && cellAxis(e.cache, x, y, false);
}
