// Desktop only. A serial engine owns an immutable BGRA snapshot. Every
// successful raw submission issues a new ticket, even on byte equality.
// A failed raw submission revokes the ticket and the continuation state.
// A goal on that snapshot runs the policy with the same dispatch guards.
// These functions never accept a caller's mutable image as proof of equality.
#pragma once
#include "sky.h"
#ifdef __cplusplus
extern "C" {
#endif
uint64_t sw_snapshot(const void *ptr);
// Optional idle work, at most one prior prompt per call. No history update.
// Returns 1 for work, 0 when drained, negative for invalid/expired input.
int sw_prepare_recent(void *ptr, uint64_t ticket);
int sw_retarget(void *ptr, uint64_t ticket, const uint32_t *goal,
                size_t length, SWAction *out);
#ifdef __cplusplus
}
#endif
