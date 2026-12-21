// Pixel-only proposals. Neither the source program nor any training/test
// annotation is available to this code. Group flat enclosures and glyph runs.
#include "Regions.h"
#include <algorithm>
#include <cmath>
#include <vector>

namespace {
constexpr int W = 1440, H = 900, N = W * H;
int colorOf(int r, int g, int b) {
  int hi = std::max({r, g, b}), lo = std::min({r, g, b});
  float d = hi - lo;
  if (d < 38 || d < .24f * hi || hi < 76)
    return 0;
  float h = (hi == r   ? (g - b) / d
             : hi == g ? 2 + (b - r) / d
                       : 4 + (r - g) / d) *
            60;
  if (h < 0)
    h += 360;
  if (h < 14 || h >= 336)
    return 1;
  if (h < 39)
    return hi < 215 && d < .72f * hi ? 0 : 6; // brown / beige
  if (h < 72)
    return 2;
  if (h < 173)
    return 3;
  if (h < 256)
    return 4;
  return 5;
}
int cx(const SWRegion &b) { return b.x + b.width / 2; }
int cy(const SWRegion &b) { return b.y + b.height / 2; }
bool covered(const SWRegion &b, const SWRegion &q) {
  return cx(q) >= b.x && cx(q) < b.x + b.width && cy(q) >= b.y &&
         cy(q) < b.y + b.height;
}
void order(std::vector<SWRegion> &v) {
  std::sort(v.begin(), v.end(), [](auto a, auto b) { return cy(a) < cy(b); });
  for (size_t i = 0; i < v.size();) {
    size_t j = i + 1;
    while (j < v.size() && cy(v[j]) - cy(v[i]) <= 9)
      ++j;
    std::sort(v.begin() + i, v.begin() + j,
              [](auto a, auto b) { return cx(a) < cx(b); });
    i = j;
  }
}
} // namespace

int sw_regions(const uint8_t *p, size_t bytes, SWRegion *out, int capacity) {
  if (!p || bytes != 4 * N || !out || capacity < 1 || capacity > 512)
    return -1;
  try {
    std::vector<uint8_t> seen(N), luma(N), edge(N);
    std::vector<int> q;
    std::vector<SWRegion> boxes, text;
    q.reserve(N);
    for (int i = 0; i < N; ++i)
      luma[i] = (p[4 * i] * 29 + p[4 * i + 1] * 150 + p[4 * i + 2] * 77) >> 8;
    for (int i = 0; i < N; ++i) {
      if (seen[i])
        continue;
      q.clear();
      q.push_back(i);
      seen[i] = 1;
      int x0 = i % W, x1 = x0, y0 = i / W, y1 = y0;
      const uint8_t *base = p + 4 * i;
      auto expand = [&](int j) {
        if (seen[j])
          return;
        auto cur = p + 4 * j;
        if (std::abs(int(cur[1]) - base[1]) > 7 ||
            std::abs(int(cur[0]) - base[0]) > 7 ||
            std::abs(int(cur[2]) - base[2]) > 7)
          return;
        seen[j] = 1;
        q.push_back(j);
      };
      for (size_t t = 0; t < q.size(); t++) {
        int j = q[t], x = j % W, y = j / W;
        x0 = std::min(x, x0);
        x1 = std::max(x, x1);
        y0 = std::min(y, y0);
        y1 = std::max(y, y1);
        if (x > 0)
          expand(j - 1);
        if (x < W - 1)
          expand(j + 1);
        if (y > 0)
          expand(j - W);
        if (y < H - 1)
          expand(j + W);
      }
      int w = x1 - x0 + 1, h = y1 - y0 + 1;
      // Screen-edge fills and broad background panels are not enclosures.
      if (x0 == 0 || y0 == 0 || x1 == W - 1 || y1 == H - 1 || w < 16 ||
          h < 12 || w > 410 || (h > 96 && w > 124) || h > 168 || w > h * 13 ||
          h > w * 4 || q.size() < .47 * w * h)
        continue;
      int c = colorOf(base[2], base[1], base[0]);
      if (!c && q.size() > .995 * w * h && (w < 24 || h < 17))
        continue;
      if (boxes.size() < 512)
        boxes.push_back({x0, y0, w, h, c});
    }
    // Join nearby vertical strokes into text-like runs. Long vertical edges
    // and single horizontal separators have too few transitions to qualify.
    for (int y = 1; y < H - 1; y++) {
      int first = -1, last = 0, count = 0;
      auto mark = [&]() {
        if (first >= 0 && count >= 3 && last - first >= 3 && last - first < 360)
          std::fill(edge.begin() + y * W + first,
                    edge.begin() + y * W + last + 1, 1);
      };
      for (int x = 1; x < W; x++) {
        int j = y * W + x;
        if (std::abs(int(luma[j]) - luma[j - 1]) < 45)
          continue;
        if (first < 0 || x - last > 6) {
          mark();
          first = x;
          count = 0;
        }
        last = x;
        ++count;
      }
      mark();
    }
    for (int i = W; i < N - W; i++) {
      if (!edge[i])
        continue;
      q.clear();
      q.push_back(i);
      edge[i] = 0;
      int x0 = i % W, x1 = x0, y0 = i / W, y1 = y0;
      for (size_t t = 0; t < q.size(); t++) {
        int j = q[t], x = j % W, y = j / W;
        x0 = std::min(x0, x);
        x1 = std::max(x1, x);
        y0 = std::min(y0, y);
        y1 = std::max(y1, y);
        for (int k : {j - 1, j + 1, j - W, j + W}) {
          if (edge[k]) {
            edge[k] = 0;
            q.push_back(k);
          }
        }
      }
      int w = x1 - x0 + 1, h = y1 - y0 + 1;
      if (w < 9 || h < 5 || h > 46 || w > 360 || text.size() >= 512)
        continue;
      int pad = std::min(2, std::min(y0, H - 1 - y1));
      SWRegion rect{x0, y0 - pad, w, h + 2 * pad, 0};
      if (std::none_of(boxes.begin(), boxes.end(),
                       [&](auto b) { return covered(b, rect); }))
        text.push_back(rect);
    }
    order(boxes);
    order(text);
    int n = 0;
    for (auto &group : {&boxes, &text})
      for (auto r : *group) {
        if (n == capacity)
          return n;
        bool duplicate = false;
        for (int i = 0; i < n; i++)
          if (covered(out[i], r) || (std::abs(cx(out[i]) - cx(r)) < 18 &&
                                     std::abs(cy(out[i]) - cy(r)) < 13)) {
            duplicate = true;
            break;
          }
        if (!duplicate)
          out[n++] = r;
      }
    return n;
  } catch (...) {
    return -2;
  }
}
