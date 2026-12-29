// Included once, after the platform's Engine definition.
#include "desktop_snapshot.h"
namespace {
uint64_t nextSnapshotTicket() {
  static std::atomic<uint64_t> counter{0};
  return counter.fetch_add(1, std::memory_order_relaxed) + 1;
}
}

extern "C" uint64_t sw_snapshot(const void *ptr) {
  const auto *e = static_cast<const Engine *>(ptr);
  return e && e->rawValid ? e->ticket : 0;
}

extern "C" int sw_retarget(void *ptr, uint64_t ticket, const uint32_t *goal,
                            size_t length, SWAction *out) {
  if (!ptr || !goal || !length || length > 44 || !out) return -1;
  auto *e = static_cast<Engine *>(ptr);
  if (!ticket || ticket != sw_snapshot(ptr)) return -2;
  *out = {};
  try {
    e->step(nullptr, goal, length, *out);
    return 0;
  } catch (...) {
    e->ticket = 0;
    e->invalidate();
    return -3;
  }
}

extern "C" int sw_prepare_recent(void *ptr, uint64_t ticket) {
  if (!ptr || !ticket || ticket != sw_snapshot(ptr)) return -2;
  try {
    return static_cast<Engine *>(ptr)->prepareOne() ? 1 : 0;
  } catch (...) {
    // An incomplete pass never replaces a valid entry.
    return -3;
  }
}

#ifdef SW_REPORT_DEPTH
extern "C" int sw_last_depth(const void* ptr) {
  auto* e=static_cast<const Engine*>(ptr);
  return e && e->rawValid ? int(e->lastDepth) : 0;
}
#endif
