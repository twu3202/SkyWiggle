// Windows desktop inference helpers. Each inference waits for its workers before returning.
#pragma once
#include <algorithm>
#include <cstdint>
#include <cstring>
#include <array>
#include <thread>
#include <atomic>
#include <mutex>
#include <condition_variable>
#include <immintrin.h>
#include <exception>
#include <iterator>
#include <vector>

namespace {
// Single-owner engine. Reuse the same four workers across tile, glyph and
// comparison passes. Park between bursts and join on engine destruction.
class VisualTeam {
  static constexpr unsigned count = 4;
  struct Job {
    void *data;
    void (*call)(void *, size_t);
    std::exception_ptr errors[count + 1]{};
    void run(size_t index) noexcept {
      try { call(data, index); }
      catch (...) { errors[index] = std::current_exception(); }
    }
  };
  // publish releases the job and its inputs. Each worker acquires the
  // epoch, writes only its own output, and decrements pending. The owner
  // acquires zero before destroying the batch or publishing another one.
  std::mutex lock;
  std::condition_variable start, done;
  alignas(64) std::atomic<unsigned> epoch{0};
  Job *job = nullptr;
  alignas(64) std::atomic<unsigned> pending{0};
  std::array<std::thread, count> threads;
  template<class Ready> void await(std::condition_variable &cv, Ready ready) {
    // Bound active waiting. A parked worker checks the same predicate
    // under the lock, including when a wake precedes its first wait.
    for (int i = 0; i < 2048; ++i) {
      if (ready()) return;
      _mm_pause();
    }
    std::unique_lock<std::mutex> guard(lock);
    cv.wait(guard, ready);
  }
  void worker(size_t id) {
    unsigned current = 0;
    for (;;) {
      await(start, [&] { return epoch.load(std::memory_order_acquire) != current; });
      ++current;
      if (!job) return;
      job->run(id);
      if (pending.fetch_sub(1, std::memory_order_acq_rel) == 1) {
        std::lock_guard<std::mutex> guard(lock);
        done.notify_one();
      }
    }
  }
  void publish(Job *next) {
    {
      std::lock_guard<std::mutex> guard(lock);
      job = next;
      pending.store(count, std::memory_order_relaxed);
      epoch.fetch_add(1, std::memory_order_release);
    }
    start.notify_all();
  }
  void stop() {
    publish(nullptr);
    for (auto &t : threads) if (t.joinable()) t.join();
  }
public:
  static constexpr size_t workers = count;
  VisualTeam() {
    try {
      for (size_t i = 0; i < count; ++i)
        threads[i] = std::thread([this,i] { worker(i + 1); });
    } catch (...) { stop(); throw; }
  }
  ~VisualTeam() { stop(); }
  template<class F> void together(F work) {
    Job batch{&work, [](void *ptr, size_t index) { (*static_cast<F *>(ptr))(index); }};
    publish(&batch);
    batch.run(0);
    await(done, [&] { return pending.load(std::memory_order_acquire) == 0; });
    for (auto &error : batch.errors) if (error) std::rethrow_exception(error);
  }
  template<class F> void parallel(int n, F work) {
    std::atomic<int> next{0};
    together([&](size_t) {
      for (;;) {
        int first = next.fetch_add(2, std::memory_order_relaxed);
        if (first >= n) return;
        for (int i = first; i < std::min(n, first + 2); ++i) work(i);
      }
    });
  }
};

// Run a read-only prediction while checking the input. A short prefix can
// reject an obvious change, but only a complete comparison can accept it.
// No pointer identity, image hash or approximate threshold is sufficient.
template<size_t Bytes, class F>
bool matchesWhile(VisualTeam &team, const std::vector<uint8_t> &snapshot, const uint8_t *input, F predict) {
  constexpr size_t parts = VisualTeam::workers;
  constexpr size_t chunk = Bytes / parts;
  static_assert(Bytes >= 512 && chunk * parts == Bytes);
  if (snapshot.size() != Bytes || std::memcmp(snapshot.data(), input, 512))
    return false;
  bool equal[parts]{};
  team.together([&](size_t i) {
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
