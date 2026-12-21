// Compile the verified desktop locator once. Proposal checks reuse its per-digit
// scores, without another forward pass or a second set of model weights.
#include "sky.cpp"

extern "C" int sw_digit_supported(const void *ptr, int32_t query) {
  if (!ptr || query < 0 || query >= 10) return 0;
  const auto &e = *static_cast<const Engine *>(ptr);
  if (e.cacheID < 0 || e.cacheID >= 10 || e.digitStrength[query] <= 1.f)
    return 0;
  int different = 0;
  for (int i = 0; i < 10; ++i) {
    if (e.digitStrength[i] <= 1.f) continue;
    if (i != query && e.digitPosition[i] == e.digitPosition[query])
      return 0;
    bool first = true;
    for (int j = 0; j < i; ++j)
      if (e.digitStrength[j] > 1.f && e.digitPosition[j] == e.digitPosition[i])
        first = false;
    different += first;
  }
  return different >= 3;
}
