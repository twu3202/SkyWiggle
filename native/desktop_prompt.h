// Per-engine first-pass reuse. This never caches actions, coordinates,
// guard results or final logits. The model re-evaluates the second pass.
#pragma once
#include <array>
#include <cstdint>
#include <cstring>
#include <utility>
#include <vector>

namespace {
class PromptMemory {
  struct Entry {
    int ids[44]{};
    float state[24]{};
    uint64_t context = 0;
    std::vector<float> hidden;
  };
  std::array<Entry, 16> entries;
  size_t next = 0, pending = 0, cursor = 0;

public:
  void beginFrame() { pending = entries.size(); cursor = next; }
  // One bounded unit at a time so a newer frame or request can preempt
  // speculative work. Only consider goals actually seen by this engine.
  const int *take() {
    if (!pending) return nullptr;
    auto& row = entries[(cursor + --pending) % entries.size()];
    if (!row.hidden.empty()) return row.ids;
    pending = 0;
    return nullptr;
  }

  template<class Pass>
  void first(std::vector<float>& z, const int *ids, Pass compute, uint64_t context=0) {
    // The state token is the exact projected context (including history,
    // delta and absence). Other rows depend only on the 44 token IDs.
    Entry *match = nullptr;
    for (auto& row : entries) {
      if (row.hidden.empty() || std::memcmp(row.ids, ids, sizeof(row.ids))) continue;
      if (row.context==context && !std::memcmp(row.state, z.data(), sizeof(row.state))) {
        z = row.hidden;
        return;
      }
      match = &row;
      break;
    }
    Entry replacement;
    replacement.context = context;
    std::memcpy(replacement.ids, ids, sizeof(replacement.ids));
    std::memcpy(replacement.state, z.data(), sizeof(replacement.state));
    compute();
    replacement.hidden = z;
    if (!match) {
      match = &entries[next];
      next = (next + 1) % entries.size();
    }
    *match = std::move(replacement);
  }
};
}
