// Inference-only SkyWiggle. No display, files, permissions or network APIs.
#include "sky.h"
#include "desktop_prompt.h"
#include "VisualKernels.h"
#include "weights.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <memory>
#include <iterator>
#include <utility>
#include <numeric>
#include <vector>
#if defined(_WIN32)
#include <atomic>
#endif
#ifdef __APPLE__
#include <Accelerate/Accelerate.h>
#include <dispatch/dispatch.h>
#include <atomic>
#include <exception>
#elif defined(__AVX2__) && defined(__FMA__)
#include <immintrin.h>
#endif

namespace {
namespace p = params;

using Vec = std::vector<float>;
using Bytes = std::vector<uint8_t>;
constexpr int W = 1440, H = 900, S = 360, R = 225, N = S * R;
using p::Layer;

void gemm(const float *x, const float *w, float *y, int rows, int k, int out) {
#ifdef __APPLE__
  cblas_sgemm(CblasRowMajor, CblasNoTrans, CblasNoTrans, rows, out, k, 1, x, k,
              w, out, 0, y, out);
#else
  int i = 0;
#if defined(__AVX2__) && defined(__FMA__)
  // Six adjacent pixels share each vector of weights. The last columns
  // overlap when channels are not a multiple of eight.
  if (out >= 8)
    for (; i + 6 <= rows; i += 6) {
      for (int c = 0; c < out; c += 8) {
        int j = std::min(c, out - 8);
#ifdef _MSC_VER
        // Keep six independent accumulators in registers on MSVC.
        const float *src = x + i * k;
        const float *filter = w + j;
        auto v0 = _mm256_setzero_ps();
        auto v1 = _mm256_setzero_ps();
        auto v2 = _mm256_setzero_ps();
        auto v3 = _mm256_setzero_ps();
        auto v4 = _mm256_setzero_ps();
        auto v5 = _mm256_setzero_ps();
        for (int u = 0; u < k; ++u) {
          auto weight = _mm256_loadu_ps(filter + u * out);
          v0 = _mm256_fmadd_ps(_mm256_broadcast_ss(src + 0 * k + u), weight, v0);
          v1 = _mm256_fmadd_ps(_mm256_broadcast_ss(src + 1 * k + u), weight, v1);
          v2 = _mm256_fmadd_ps(_mm256_broadcast_ss(src + 2 * k + u), weight, v2);
          v3 = _mm256_fmadd_ps(_mm256_broadcast_ss(src + 3 * k + u), weight, v3);
          v4 = _mm256_fmadd_ps(_mm256_broadcast_ss(src + 4 * k + u), weight, v4);
          v5 = _mm256_fmadd_ps(_mm256_broadcast_ss(src + 5 * k + u), weight, v5);
        }
        _mm256_storeu_ps(y + (i + 0) * out + j, v0);
        _mm256_storeu_ps(y + (i + 1) * out + j, v1);
        _mm256_storeu_ps(y + (i + 2) * out + j, v2);
        _mm256_storeu_ps(y + (i + 3) * out + j, v3);
        _mm256_storeu_ps(y + (i + 4) * out + j, v4);
        _mm256_storeu_ps(y + (i + 5) * out + j, v5);
#else
        __m256 sums[6] = {};
        for (int u = 0; u < k; u++) {
          auto weight = _mm256_loadu_ps(w + u * out + j);
          for (int z = 0; z < 6; z++)
            sums[z] = _mm256_fmadd_ps(_mm256_set1_ps(x[(i + z) * k + u]),
                                      weight, sums[z]);
        }
        for (int z = 0; z < 6; z++)
          _mm256_storeu_ps(y + (i + z) * out + j, sums[z]);
#endif
      }
    }
#endif
  for (; i < rows; i++)
    for (int j = 0; j < out; j++) {
      float v = 0;
      for (int z = 0; z < k; z++)
        v += x[i * k + z] * w[z * out + j];
      y[i * out + j] = v;
    }
#endif
}
void silu(Vec &v) {
  for (auto &x : v)
    x = x / (1.f + std::exp(-x));
}
Vec linear(const Vec &x, const Layer &l, bool active = false) {
  int n = int(x.size()) / l.in;
  Vec y(n * l.out);
  gemm(x.data(), l.w, y.data(), n, l.in, l.out);
  for (int i = 0; i < n; i++)
    for (int j = 0; j < l.out; j++)
      y[i * l.out + j] += l.b[j];
  if (active)
    silu(y);
  return y;
}
struct Map {
  int h, w;
  Vec a;
};
#if defined(_MSC_VER) && defined(__AVX2__) && defined(__FMA__)
// Keep two 8-channel weight vectors hot for each group of six inputs.
// Only called on six-row padded maps. Each lane keeps its original FMA order.
void locatorGemm16(const float *x, const float *w, float *y, int rows, int k, int out) {
  for (int i = 0; i + 6 <= rows; i += 6) {
    const float *src = x + i * k;
    for (int j = 0; j < out; j += 16) {
      const float *filter = w + j;
      __m256 a0{}, a1{}, a2{}, a3{}, a4{}, a5{};
      __m256 b0{}, b1{}, b2{}, b3{}, b4{}, b5{};
      for (int u = 0; u < k; ++u) {
        const auto wa = _mm256_loadu_ps(filter + u * out);
        const auto wb = _mm256_loadu_ps(filter + u * out + 8);
        const auto x0 = _mm256_broadcast_ss(src + 0 * k + u);
        a0 = _mm256_fmadd_ps(x0, wa, a0);
        b0 = _mm256_fmadd_ps(x0, wb, b0);
        const auto x1 = _mm256_broadcast_ss(src + 1 * k + u);
        a1 = _mm256_fmadd_ps(x1, wa, a1);
        b1 = _mm256_fmadd_ps(x1, wb, b1);
        const auto x2 = _mm256_broadcast_ss(src + 2 * k + u);
        a2 = _mm256_fmadd_ps(x2, wa, a2);
        b2 = _mm256_fmadd_ps(x2, wb, b2);
        const auto x3 = _mm256_broadcast_ss(src + 3 * k + u);
        a3 = _mm256_fmadd_ps(x3, wa, a3);
        b3 = _mm256_fmadd_ps(x3, wb, b3);
        const auto x4 = _mm256_broadcast_ss(src + 4 * k + u);
        a4 = _mm256_fmadd_ps(x4, wa, a4);
        b4 = _mm256_fmadd_ps(x4, wb, b4);
        const auto x5 = _mm256_broadcast_ss(src + 5 * k + u);
        a5 = _mm256_fmadd_ps(x5, wa, a5);
        b5 = _mm256_fmadd_ps(x5, wb, b5);
      }
      _mm256_storeu_ps(y + (i + 0) * out + j, a0);
      _mm256_storeu_ps(y + (i + 0) * out + j + 8, b0);
      _mm256_storeu_ps(y + (i + 1) * out + j, a1);
      _mm256_storeu_ps(y + (i + 1) * out + j + 8, b1);
      _mm256_storeu_ps(y + (i + 2) * out + j, a2);
      _mm256_storeu_ps(y + (i + 2) * out + j + 8, b2);
      _mm256_storeu_ps(y + (i + 3) * out + j, a3);
      _mm256_storeu_ps(y + (i + 3) * out + j + 8, b3);
      _mm256_storeu_ps(y + (i + 4) * out + j, a4);
      _mm256_storeu_ps(y + (i + 4) * out + j + 8, b4);
      _mm256_storeu_ps(y + (i + 5) * out + j, a5);
      _mm256_storeu_ps(y + (i + 5) * out + j + 8, b5);
    }
  }
}
#endif
template <int LocatorLayer = -1, const Layer *Bank = p::loc, bool Valid = (LocatorLayer >= 0)>
Map conv(const Map &x, const Layer &input, Vec *shared = nullptr) {
  const Layer &l = LocatorLayer >= 0 ? Bank[LocatorLayer] : input;
  const int k = l.k, pad = Valid ? 0 : k / 2, s = l.stride, c = l.in, out = l.out;
  const int h = Valid ? (x.h - k) / s + 1 : (x.h + s - 1) / s;
  const int w = Valid ? (x.w - k) / s + 1 : (x.w + s - 1) / s;
  const int dim = c * k * k;
  // Retain the six-row AVX kernel for the locator's final partial batch.
  const int rows = Valid ? (h * w + 5) / 6 * 6 : h * w;
  Map y{h, w, Vec(rows * out)};
  // Bounded im2col scratch. Keep the batch in L2.
  constexpr int batch = 96;
  // Reuse one bounded buffer across the six layers of this tile.
  // gemm only consumes padded output rows for valid convolutions, discarded below.
  Vec local;
  Vec &scratch = shared ? *shared : local;
  if (scratch.size() < batch * dim) scratch.resize(batch * dim);
  for (int base = 0; base < h * w; base += batch) {
    int n = std::min(batch, h * w - base);
    for (int u = 0; u < n; u++) {
      int row = (u + base) / w * s - pad, col = (u + base) % w * s - pad;
#if defined(_WIN32) || defined(__APPLE__)
      if (Valid || (row >= 0 && col >= 0 && row + k <= x.h && col + k <= x.w)) {
        for (int t = 0; t < k; t++)
          std::memcpy(scratch.data() + (u * k + t) * k * c,
                      x.a.data() + ((row + t) * x.w + col) * c,
                      k * c * sizeof(float));
        continue;
      }
#endif
      int a = std::max(0, -col), b = std::min(k, x.w - col);
      for (int t = 0; t < k; t++) {
        int r = row + t;
        float *d = scratch.data() + (u * k + t) * k * c;
        if (r < 0 || r >= x.h) {
          std::fill_n(d, k * c, 0.f);
          continue;
        }
        std::fill_n(d, a * c, 0.f);
        std::memcpy(d + a * c, x.a.data() + (r * x.w + col + a) * c,
                    (b - a) * c * sizeof(float));
        std::fill_n(d + b * c, (k - b) * c, 0.f);
      }
    }
    int batchRows = std::min(batch, rows - base);
#if defined(_MSC_VER) && defined(__AVX2__) && defined(__FMA__)
    if (Valid && out % 16 == 0) {
      locatorGemm16(scratch.data(), l.w, y.a.data() + base * out, batchRows, dim, out);
      continue;
    }
#endif
    gemm(scratch.data(), l.w, y.a.data() + base * out, batchRows, dim, out);
  }
  y.a.resize(h * w * out);
  for (int i = 0; i < h * w; i++)
    for (int j = 0; j < out; j++)
      y.a[i * out + j] += l.b[j];
  silu(y.a);
  return y;
}
template<auto &Layers, size_t... I>
Map cascade(Map x, std::index_sequence<I...>) {
  Vec scratch;
  ((x = conv<int(I), Layers, false>(x, Layers[I], &scratch)), ...);
  return x;
}
template <auto &Layers> Map features(Map x) {
  return cascade<Layers>(std::move(x), std::make_index_sequence<std::size(Layers)>{});
}
void softmax(float *x, int n) {
  float peak = *std::max_element(x, x + n), z = 0;
  for (int i = 0; i < n; i++) {
    x[i] = std::exp(x[i] - peak);
    z += x[i];
  }
  for (int i = 0; i < n; i++)
    x[i] /= z;
}
int argmax(const Vec &x, int n) {
  return int(std::max_element(x.begin(), x.begin() + n) - x.begin());
}
Vec pageDecision(const Map& f,bool guard) {
  Vec prob = linear(f.a, guard ? p::checkAddr : p::pageAddr);
  softmax(prob.data(), int(prob.size()));
  Vec pooled(48);
  for (size_t i = 0; i < prob.size(); i++)
    for (int j = 0; j < 48; j++)
      pooled[j] += prob[i] * f.a[i * 48 + j];
  Vec v = linear(linear(pooled, guard ? p::checkNum : p::pageNum, true),
                 guard ? p::checkOut : p::pageOut);
  softmax(v.data(), 11);
  return v;
}
Vec read(const Map &image, bool guard) {
  auto f = guard ? features<p::check>(image) : features<p::page>(image);
  return pageDecision(f,guard);
}
Vec norm(Vec x, const float *w, const float *b) {
  for (size_t i = 0; i < x.size(); i += 24) {
    float mu = 0, var = 0;
    for (int j = 0; j < 24; j++)
      mu += x[i + j];
    mu /= 24;
    for (int j = 0; j < 24; j++) {
      float d = x[i + j] - mu;
      var += d * d;
    }
    float scale = 1 / std::sqrt(var / 24 + 1e-5f);
    for (int j = 0; j < 24; j++)
      x[i + j] = (x[i + j] - mu) * scale * w[j] + b[j];
  }
  return x;
}
void block(Vec &x, bool last) {
  Vec qkv = linear(norm(x, p::n1w, p::n1b), p::qkv);
  // The second block feeds only the first token to the action head.
  int count = last ? 1 : 45;
  Vec context(count * 24);
  for (int i = 0; i < count; i++)
    for (int head = 0; head < 3; head++) {
      float weights[45] = {};
      int offset = head * 8;
      for (int j = 0; j < 45; j++) {
        for (int d = 0; d < 8; d++)
          weights[j] +=
              qkv[72 * i + offset + d] * qkv[72 * j + offset + 24 + d];
        weights[j] *= 0.353553390593f;
      }
      softmax(weights, 45);
      for (int j = 0; j < 45; j++)
        for (int d = 0; d < 8; d++)
          context[i * 24 + offset + d] +=
              weights[j] * qkv[72 * j + 48 + offset + d];
    }
  x.resize(count * 24);
  Vec y = linear(context, p::proj);
  for (size_t i = 0; i < x.size(); i++)
    x[i] += y[i];
  Vec h = linear(norm(x, p::n2w, p::n2b), p::ff1);
  for (float &v : h)
    v *= 0.5f * (1 + std::erf(v * 0.707106781187f));
  y = linear(h, p::ff2);
  for (size_t i = 0; i < x.size(); i++)
    x[i] += y[i];
}
Vec resize(const Vec &a, int h, int w, int height, int width) {
  Vec out(height * width);
  for (int i = 0; i < height; i++)
    for (int j = 0; j < width; j++) {
      float y = std::max(0.f, (i + .5f) * h / height - .5f),
            x = std::max(0.f, (j + .5f) * w / width - .5f);
      int left = int(x), right = std::min(w - 1, left + 1), top = int(y),
          bottom = std::min(h - 1, top + 1);
      x -= left;
      y -= top;
      out[i * width + j] =
          (1 - y) * (a[top * w + left] * (1 - x) + a[top * w + right] * x) +
          y * (a[bottom * w + left] * (1 - x) + a[bottom * w + right] * x);
    }
  return out;
}
// Expose the frozen locator's six different shapes to the optimizer.
// Materialize the outputs in layer order, as in the generic convolution loop.
template <size_t... I>
Map locator(Map x, std::index_sequence<I...>) {
  Vec scratch;
  scratch.reserve(96 * 288);
  ((x = conv<static_cast<int>(I)>(x, p::loc[I], &scratch)), ...);
  return x;
}
struct Tile {
  static bool eligible(const uint8_t* pixels,int width) {
    // A thin stroke can straddle the stride-two lattice. Recheck only
    // marginal tiles on a shifted lattice before running the locator.
    auto corners = [&](int phase) {
      int count = 0;
      for (int i = phase; i < 58 && count < 2; i += 2)
        for (int j = phase; j < 78 && count < 2; j += 2) {
          int u = i * width + j;
          count += std::abs(pixels[u] - pixels[u + width * 2]) > 26 &&
                   std::abs(pixels[u] - pixels[u + 2]) > 26;
        }
      return count;
    };
    int count = corners(0);
    return count >= 2 || (count == 1 && corners(1) >= 2);
  }
  Bytes pixels;
  Vec data;
  bool update(const Bytes &g, int row, int col) {
    int x = col * 80 - 20, y = row * 60 - 20;
    Bytes frame(120 * 100, 255);
    for (int i = std::max(y, 0); i < std::min(y + 100, H); i++)
      std::memcpy(frame.data() + (i - y) * 120 + std::max(0, -x),
                  g.data() + i * W + std::max(x, 0),
                  std::min(x + 120, W) - std::max(0, x));
    if (frame == pixels)
      return false;
    pixels.swap(frame);
    data.clear();
    if (!eligible(pixels.data() + 20 * 120 + 20,120)) return false;
    Map patch{100, 120, Vec(12000)};
    for (int i = 0; i < 12000; i++)
      patch.a[i] = pixels[i] / 255.f;
#if defined(_WIN32) || defined(__APPLE__)
    // Only the central 15x20 cells are consumed. For the frozen locator,
    // valid convolutions start at full-map offsets 1,1,2,3,4,5 respectively.
    // The final receptive field is 41x41, fitting the 20-pixel tile halo.
    patch = locator(std::move(patch), std::make_index_sequence<std::size(p::loc)>{});
    data = linear(patch.a, p::locOut);
#else
    auto f = features<p::loc>(std::move(patch));
    Vec core(15 * 20 * 32);
    for (int i = 0; i < 15; i++)
      std::copy_n(f.a.data() + ((i + 5) * 30 + 5) * 32, 20 * 32,
                  core.data() + i * 20 * 32);
    data = linear(core, p::locOut);
#endif
    return true;
  }
};
Vec glyphScores(const Bytes &gray, int pos) {
  int x = (pos % S) * 4 - 12, y = (pos / S) * 4 - 12;
  Map m{24, 24, Vec(576, 255)};
  for (int i = 0; i < 24; i++)
    for (int j = 0; j < 24; j++)
      if (x + j >= 0 && x + j < W && y + i >= 0 && y + i < H)
        m.a[i * 24 + j] = gray[(y + i) * W + x + j];
  float mean = std::accumulate(m.a.begin(), m.a.end(), 0.f) / 576;
  for (float &v : m.a)
    v = std::abs(v - mean) / 128;
  auto f = features<p::glyph>(std::move(m));
  Vec pooled(128);
  // AdaptiveAvgPool2d: the central row and column of a 3x3 map overlap.
  for (int i = 0; i < 2; i++)
    for (int j = 0; j < 2; j++)
      for (int c = 0; c < 32; c++)
        for (int y0 = i; y0 <= i + 1; y0++)
          for (int x0 = j; x0 <= j + 1; x0++)
            pooled[c * 4 + i * 2 + j] += 0.25f * f.a[(y0 * 3 + x0) * 32 + c];
  Vec logits = linear(pooled, p::glyphOut);
  float mx = *std::max_element(logits.begin(), logits.end()), z = 0;
  for (float v : logits)
    z += std::exp(v - mx);
  float normalizer = std::log(z);
  for (float &v : logits) v = v - mx - normalizer;
  return logits;
}
#include "desktop_sparse.inc"
#include "desktop_damage.inc"
#ifdef SW_DESKTOP_DEPTH
#include "loop_core.inc"
#endif
struct Engine {
  local_pixels::Evidence local;
  local_pixels::EmptyArea empty;
  local_pixels::TileChanges changes;
  VisualTeam team;
  std::array<Tile, 270> tiles;
  Bytes previous, cache, raw;
  bool rawValid = false;
  uint64_t ticket = 0;
  PromptMemory prompts;
#ifdef SW_REPORT_DEPTH
  unsigned lastDepth = 0;
#endif
  Vec numbers;
  float absence = 0;
  std::array<int, 10> digitPosition{};
  std::array<float, 10> digitStrength{};
  int cacheID = -1, position = 0;
  bool previousMatchesCache = false;
  float strength = 0;
  int history[6] = {}, tokens[44] = {};
  bool started = false;
  void invalidate() {
    ticket = 0;
    ready = 0;
    started = rawValid = local.ready = local.layout.ready = false;
    cacheID = -1;
    previousMatchesCache = false;
    changes.pending.fill(true);
    for (auto& tile : tiles) {
      tile.pixels.clear();
      tile.data.clear();
    }
  }
  void locate(const Bytes &g, int q, SWAction &out) {
    // Layout and glyph candidates are shared across all digit queries.
    // Only the green plane enters this locator. The page reader below uses RGB.
    if (cacheID >= 0 && (cacheID == q || (cacheID < 10 && q < 10)) &&
        (previousMatchesCache || cache == g)) {
      previousMatchesCache = true;
      if (q < 10) {
        position = digitPosition[q];
        strength = digitStrength[q];
      }
      out.x = position % S * 4;
      out.y = position / S * 4;
      out.score = strength;
      return;
    }
    cacheID = -1;
    previousMatchesCache = false;
    Vec score(N, -20.f);
    std::array<int, 270> updated{};
    team.parallel(270, [&](int i) {
      int row = i / 18, col = i % 18;
      if (changes.pending[i] || tiles[i].pixels.empty())
        updated[i] = tiles[i].update(g, row, col);
      auto &data = tiles[i].data;
      if (data.empty())
        return;
      for (int j = 0; j < 300; j++) {
        const float *a = data.data() + j * 23;
        score[(row * 15 + j / 20) * S + col * 20 + j % 20] =
            (q < 10 ? *std::max_element(a, a + 10) : a[q]) - a[22];
      }
    });
    changes.reset();
    out.tiles = std::accumulate(updated.begin(), updated.end(), 0);
    if (q < 10) {
      Map small{56, 90, Vec(56 * 90 * 2)};
      for (int i = 0; i < 56; i++)
        for (int j = 0; j < 90; j++) {
          float top = -1e5f;
          for (int dy = 0; dy < 4; dy++)
            for (int dx = 0; dx < 4; dx++)
              top = std::max(top, score[(i * 4 + dy) * S + j * 4 + dx]);
          float d = 1 / (1 + std::exp(-top));
          small.a[2 * (i * 90 + j)] = d;
          small.a[2 * (i * 90 + j) + 1] = d > 0.55f;
        }
      const auto& prior = local.layout.get(std::move(small));
      for (int i = 0; i < N; i++)
        score[i] += 2.2f * prior[i];
      auto peaks = peakIndices<R, S>(score);
      int n = std::min(48, int(peaks.size()));
      std::partial_sort(
          peaks.begin(), peaks.begin() + n, peaks.end(), [&](int a, int b) {
            return score[a] > score[b] || (score[a] == score[b] && a < b);
          });
      empty.mark(peaks,n);
      local.align(peaks,n);
      std::vector<Vec> evidence(n);
      team.parallel(n, [&](int i) { evidence[i] = local.glyph[i].get(g,peaks[i]); });
      Vec logits(n);
      for (int digit = 0; digit < 10; digit++) {
        for (int i = 0; i < n; i++)
          logits[i] = std::min(20.f, score[peaks[i]]) * .36f + evidence[i][digit];
        int index = argmax(logits, n);
        digitPosition[digit] = peaks[index];
        digitStrength[digit] = logits[index];
      }
      position = digitPosition[q];
      strength = digitStrength[q];
    } else {
      position = argmax(score, N);
      strength = score[position];
    }
    cache = g;
    cacheID = q;
    previousMatchesCache = true;
    out.x = position % S * 4;
    out.y = position / S * 4;
    out.score = strength;
  }
  Vec controller(int delta, const int *preview = nullptr, unsigned *depth = nullptr) {
#ifdef SW_DESKTOP_DEPTH
    const int* ids=preview ? preview : tokens;
    loop_core::Decision evidence{};
    auto result=loop_core::predict(loop_core::SW_DESKTOP_DEPTH, prompts, ids,
                                   preview ? nullptr : history, delta, absence, evidence);
#ifdef SW_REPORT_DEPTH
    if (depth) *depth = evidence.depth;
    if (!preview) lastDepth = evidence.depth;
#endif
    return result;
#else
    Vec state(72);
    for (int i = 0; i < 6; i++)
      std::copy_n(p::prev + (preview ? 0 : history[i]) * 8, 8, state.data() + i * 8);
    state[70] = std::min(1.f, delta * .01f);
    state[71] = absence;
    Vec z = linear(linear(state, p::context1, true), p::context2);
    const int *ids = preview ? preview : tokens;
    z.resize(45 * 24);
    for (int i = 0; i < 44; i++)
      for (int j = 0; j < 24; j++)
        z[24 + i * 24 + j] = p::chars[ids[i] * 24 + j] + p::pos[i * 24 + j];
    prompts.first(z, ids, [&] { block(z, false); });
    block(z, true);
    Vec logits =
        linear(linear(norm(z, p::n3w, p::n3b), p::head1, true), p::head2);
    softmax(logits.data(), 30);
    return logits;
#endif
  }
  // Only for sw_retarget on the current engine-owned snapshot. The
  // controller inputs are fixed by this ticket, the reset history and
  // the exact 44 token IDs. The locator and guard still run per request.
  struct Prepared {
    int ids[44];
    Vec probabilities;
#ifdef SW_REPORT_DEPTH
    unsigned depth = 0;
#endif
  };
  std::array<Prepared, 16> prepared;
  size_t ready = 0;
  Vec retargetScores() {
    for (size_t i = 0; i < ready; ++i)
      if (!std::memcmp(tokens, prepared[i].ids, sizeof(tokens))) {
#ifdef SW_REPORT_DEPTH
        lastDepth = prepared[i].depth;
#endif
        return prepared[i].probabilities;
      }
    return controller(0);
  }
  bool prepareOne() {
    const int *next = prompts.take();
    if (!next || ready == prepared.size()) return false;
    auto& row = prepared[ready];
    std::copy_n(next, 44, row.ids);
#ifdef SW_REPORT_DEPTH
    row.probabilities = controller(0, row.ids, &row.depth);
#else
    row.probabilities = controller(0, row.ids);
#endif
    ++ready;
    return true;
  }
  void step(const uint8_t *pixels, const uint32_t *goal, size_t length,
            SWAction &out) {
    if (goal) {
      std::fill_n(history, 6, 0);
      for (int i = 0; i < 44; i++)
        tokens[i] = size_t(i) < length ? 1 + goal[i] % 4095 : 0;
      started = true;
    }
    int delta = 0;
    // Exact bytes, no hash collisions. A new goal resets history and delta.
    // Never reuse an action, a coordinate or a safety decision.
    Vec logits;
    // Reuse only on exact equality. No action or history update occurs until
    // comparison completes. A changed frame always computes fresh logits.
    // Only sw_retarget may omit pixels, after matching the snapshot ticket.
    // A separate buffer (including a recycled address) still needs a full check.
    bool changed = false;
    local_pixels::DirtyFrame areas;
    if (!pixels)
      logits = retargetScores();
    else if (!rawValid) {
      changed = true;
      areas.full();
    } else {
      changed = areas.scan<4>(raw,pixels,[&](auto all){team.together(all);},
                            [&]{ logits = controller(0); });
    }
    if (changed) {
      rawValid = false;
      changes.note(areas);
      bool carry = false;
      Bytes g;
      Map frame{};
      if (areas.small() && local.ready && previous.size()==size_t(W*H)) {
        frame = local.input;
        g.swap(previous);
        bool recolored = areas.apply(pixels,g,frame,!goal,delta);
        carry = previousMatchesCache && (!recolored || empty.reuse(areas,tiles,g,cache,cacheID));
      } else {
        g.resize(W * H);
        frame=Map{100, 160, Vec(100 * 160 * 3)};
#if defined(_MSC_VER) && defined(__AVX2__)
        if (goal || previous.empty()) {
          // Gather green bytes from 32 BGRA pixels, reordering the 128-bit lanes.
          static_assert(H * W % 32 == 0);
          const auto mask = _mm256_set1_epi32(255);
          const auto order = _mm256_setr_epi32(0,4,1,5,2,6,3,7);
          for (int i = 0; i < H * W; i += 32) {
            auto green = [&](int off) {
              auto v = _mm256_loadu_si256(reinterpret_cast<const __m256i*>(pixels + 4 * (i + off)));
              return _mm256_and_si256(_mm256_srli_epi32(v,8),mask);
            };
            auto lo = _mm256_packus_epi32(green(0),green(8));
            auto hi = _mm256_packus_epi32(green(16),green(24));
            auto bytes = _mm256_permutevar8x32_epi32(_mm256_packus_epi16(lo,hi),order);
            _mm256_storeu_si256(reinterpret_cast<__m256i*>(g.data() + i),bytes);
          }
        } else
#endif
        for (int i = 0; i < H * W; i++) {
          g[i] = pixels[4 * i + 1];
          if (!goal && !previous.empty())
            delta += std::abs(g[i] - previous[i]) >= 36;
        }
        for (int i = 0; i < 100; i++)
          for (int j = 0; j < 160; j++) {
            int sums[3] = {};
#if defined(_MSC_VER) && defined(__AVX2__)
            // Accumulate 8 contiguous BGRA pixels plus the ninth column per row.
            // Lanes fit in uint16_t, including the vertical sum (18 * 255).
            __m256i acc{};
            const uint8_t *b = pixels + (i * 9 * W + j * 9) * 4;
            for (int y = 0; y < 9; ++y) {
              auto row = b + y * W * 4;
              auto pix = _mm256_loadu_si256(reinterpret_cast<const __m256i*>(row));
              auto zero = _mm256_setzero_si256();
              auto pair = _mm256_add_epi16(_mm256_unpacklo_epi8(pix,zero),
                                           _mm256_unpackhi_epi8(pix,zero));
              acc = _mm256_add_epi16(acc, pair);
              for (int c = 0; c < 3; ++c) sums[c] += row[32+2-c];
            }
            auto four = _mm_add_epi16(_mm256_castsi256_si128(acc), _mm256_extracti128_si256(acc,1));
            auto eight = _mm_add_epi16(four, _mm_srli_si128(four,8));
            sums[0] += _mm_extract_epi16(eight,2);
            sums[1] += _mm_extract_epi16(eight,1);
            sums[2] += _mm_extract_epi16(eight,0);
#else
            for (int y = 0; y < 9; y++)
              for (int x = 0; x < 9; x++) {
                auto b = pixels + ((i * 9 + y) * W + j * 9 + x) * 4;
                for (int c = 0; c < 3; c++)
                  sums[c] += b[2 - c];
              }
#endif
            for (int c = 0; c < 3; c++)
              frame.a[(i * 160 + j) * 3 + c] = ((sums[c] + 40) / 81) / 255.f;
          }
      }
      Vec heads[2];
      local.compute(frame,heads,[&](auto run){team.together(run);});
      Vec prediction = std::move(heads[0]);
      float absent = prediction[10] == 1.f
                         ? 1.f
                         : std::max(prediction[10], heads[1][10]);

      // locate() receives only previous. Its equality proof expires on every
      // replacement, including changes that did not run the locator.
      previousMatchesCache = carry;
      previous.swap(g);
      numbers.swap(prediction);
      absence = absent;
      logits = controller(delta);
    }
    out.delta = delta;
    int action = argmax(logits, 30);
    std::move(history + 1, history + 6, history);
    history[5] = action + 1;
    out.intent = action;
    out.number = argmax(numbers, 11);
    out.probability = logits[action];
    out.query = -1;
    if (action < 22 || action == 29) {
      out.query = action == 29 ? argmax(numbers, 10) : action;
      locate(previous, out.query, out);
    } else if (action >= 24 && action <= 27) {
      out.direction = action >= 26 ? -1 : 1;
      out.x = (action % 2 ? 3 : 1) * W / 4;
      out.y = H / 2;
    }
    if (changed && areas.small()) {
      // Non-updated bytes were compared by the dispatching CPU team.
      areas.publish(raw,pixels);
      rawValid = true;
    } else if (changed) {
      // Capture the next comparison snapshot after the locator has finished
      // walking its tile buffers. Never reuse a partially updated snapshot.
      constexpr size_t size = W * H * 4;
      constexpr size_t part = size / VisualTeam::workers;
      static_assert(part * VisualTeam::workers == size && part % 32 == 0);
      raw.resize(size);
      team.together([&](size_t lane) {
        if (lane == 0) return;
        const size_t start = (lane - 1) * part;
        // Cacheable stores, for the next request on the same frame.
        for (size_t i = start; i < start + part; i += 32) {
          auto v = _mm256_loadu_si256(reinterpret_cast<const __m256i *>(pixels + i));
          _mm256_storeu_si256(reinterpret_cast<__m256i *>(raw.data() + i), v);
        }
      });
      rawValid = true;
    }
  }
};
} // namespace
#include "desktop_snapshot.inc"
extern "C" void *sw_create() {
  try {
    return new Engine();
  } catch (...) {
    return nullptr;
  }
}
extern "C" void sw_destroy(void *ptr) { delete static_cast<Engine *>(ptr); }
extern "C" int sw_step(void *ptr, const uint8_t *pixels, size_t bytes,
                       const uint32_t *goal, size_t length, SWAction *out) {
  if (!ptr) return -1;
  auto engine = static_cast<Engine *>(ptr);
  if (!pixels || !out || bytes != size_t(W * H * 4) || length > 44 ||
      (goal != nullptr) != (length > 0)) {
    engine->invalidate();
    return -1;
  }
  if (!goal && !engine->started)
    return -2;
  *out = {};
  engine->ticket = 0;
  engine->ready = 0;
  try {
    engine->step(pixels, goal, length, *out);
    engine->ticket = nextSnapshotTicket();
    engine->prompts.beginFrame();
    return 0;
  } catch (...) {
    engine->invalidate();
    return -3;
  }
}

#include "digit_guard.h"
