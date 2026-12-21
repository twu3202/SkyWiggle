// Optional second visual pass for repeated cells and miniature graphics.
// Uses the same learned glyph and page weights. No app names or screen labels.
#define SKYWIGGLE_ADAPTIVE
#define sw_step sw_legacy_step
#include "sky.cpp"
#undef sw_step
#undef SKYWIGGLE_ADAPTIVE

namespace {
struct Stroke {
  int x, y, w, h;
};

// Find isolated ink islands on bright backgrounds. Limit work in dense scenes.
std::vector<Stroke> islands(const Bytes &g) {
  std::vector<Stroke> v;
  for (int y = 12; y < H - 16; y++)
    for (int x = 12; x < W - 16; x++) {
      int k = y * W + x;
      if (g[k] > 164 || g[k - 1] < 205 || g[k - W] < 205 ||
          g[k - W - 1] < 205 || g[k - W + 1] < 205)
        continue;
      // Require clean space before an isolated glyph. Reject buttons decorated
      // with borders or neighboring text in the sampling window.
      if (g[k - 5 * W] < 215 || g[k - 9] < 215 || g[k + 9] < 215 || x < 20 ||
          y < 20 || x > W - 32 || y > H - 36)
        continue;
      int left = x, right = x, bottom = y, count = 0;
      bool ok = true;
      for (int j = y - 4; j <= y + 24 && ok; j++)
        for (int i = x - 14; i <= x + 18; i++) {
          if (g[j * W + i] > 186)
            continue;
          if (j < y || (j == y && i < x) || i == x - 14 || i == x + 18 ||
              j == y + 24) {
            ok = false;
            break;
          }
          left = std::min(i, left);
          right = std::max(i, right);
          bottom = std::max(j, bottom);
          count++;
        }
      if (!ok || count < 6 || bottom - y < 5 || bottom - y > 20 ||
          right - left > 15 || right == left)
        continue;
      v.push_back({(left + right) / 2, (y + bottom) / 2, right - left + 1,
                   bottom - y + 1});
      if (v.size() > 120)
        return {};
    }
  return v;
}

// A keypad is accepted only when the learned glyphs support its orientation.
// Both telephone and calculator row orders are considered.
void verifyGrid(const Bytes &g, SWAction &out) {
  if (out.query < 1 || out.query > 9)
    return;
  auto v = islands(g);
  if (v.size() < 9)
    return;
  int tested = 0;
  float best = -1e6f, runner = -1e6f;
  Stroke chosen{};
  for (auto a : v)
    for (auto b : v) {
      int dx = b.x - a.x;
      if (dx < 54 || dx > 260 || std::abs(a.y - b.y) > 3)
        continue;
      for (auto c : v) {
        int dy = c.y - a.y;
        if (dy < 42 || dy > 208 || dy * 3 < dx || dx * 3 < dy ||
            std::abs(c.x - a.x) > 3)
          continue;
        std::array<Stroke, 9> cells{};
        int n = 0;
        for (int i = 0; i < 9; i++) {
          int x = a.x + dx * (i % 3), y = a.y + dy * (i / 3);
          for (auto p : v)
            if (std::abs(p.x - x) <= 4 && std::abs(p.y - y) <= 4 &&
                std::abs(p.h - a.h) <= 3) {
              cells[i] = p;
              n++;
              break;
            }
        }
        if (n != 9)
          continue;
        if (++tested > 8)
          return;
        for (int flip = 0; flip < 2; flip++) {
          float score = 0;
          int supported = 0;
          Stroke goal{};
          for (int i = 0; i < 9; i++) {
            int label = 1 + 3 * (flip ? 2 - i / 3 : i / 3) + i % 3;
            auto p = cells[i];
            float z = glyphScores(g, ((p.y + 2) / 4) * S + (p.x + 2) / 4)[label];
            score += std::max(-5.f, z);
            supported += z > -2.2f;
            if (label == out.query)
              goal = p;
          }
          if (supported < 5)
            continue;
          if (score > best) {
            runner = best;
            best = score;
            chosen = goal;
          } else
            runner = std::max(runner, score);
        }
      }
    }
  if (best > -22.f && best - runner > 2.f) {
    out.x = chosen.x;
    out.y = chosen.y;
  }
}

// Test whether a colour cue has spatial support. Tiny saturated toolbar
// thumbnails alone should not trigger a copy before the document is read.
bool prominent(const uint8_t *p) {
  for (int y = 0; y < H - 48; y += 16)
    for (int x = 0; x < W - 48; x += 16) {
      int count = 0;
      for (int j = y; j < y + 48; j += 8)
        for (int i = x; i < x + 48; i += 8) {
          auto a = p + 4 * (j * W + i);
          count +=
              std::max({a[0], a[1], a[2]}) - std::min({a[0], a[1], a[2]}) > 92;
        }
      if (count >= 27)
        return true;
    }
  return false;
}

bool Engine::retryNeutral() {
  if (hasCue)
    return false;
  if (!neutralNumbers.empty())
    return true;
  if (prominent(raw.data())) {
    hasCue = true;
    return false;
  }
  // The legacy neutral pass copied G to R and B before the 9x9 average.
  // Repeating the already rounded G sample is identical and leaves the
  // original RGB frame, page prediction and motion history untouched.
  for (size_t i = 0; i < reduced.a.size(); i += 3)
    reduced.a[i] = reduced.a[i + 2] = reduced.a[i + 1];
  Vec prediction = read(reduced, false);
  neutralAbsence = prediction[10] == 1.f
                       ? 1.f
                       : std::max(prediction[10], read(reduced, true)[10]);
  neutralNumbers.swap(prediction);
  return true;
}
} // namespace
extern "C" int sw_step(void *ptr, const uint8_t *pixels, size_t bytes,
                       const uint32_t *goal, size_t length, SWAction *out) {
  int rc = runStep(ptr, pixels, bytes, goal, length, out, true);
  if (rc)
    return rc;
  try {
    if (out->intent == 29)
      verifyGrid(static_cast<Engine *>(ptr)->previous, *out);
    return 0;
  } catch (...) {
    return -3;
  }
}
