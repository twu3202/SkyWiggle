#pragma once
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif

// No IO. Single owner, serial use. Fixed input: BGRA, 1440 x 900, opaque.
// New goal: 1..44 Unicode scalar values. Continuation: null pointer, length 0.
typedef struct {
  int32_t intent, number, query, x, y, direction, tiles, delta;
  float probability, score;
} SWAction;
void *sw_create(void);
void sw_destroy(void *engine);
int sw_step(void *engine, const uint8_t *pixels, size_t bytes,
            const uint32_t *goal, size_t length, SWAction *out);

#ifdef __cplusplus
}
#endif
