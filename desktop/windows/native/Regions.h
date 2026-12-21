#pragma once
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct {
  int32_t x, y, width, height, color;
} SWRegion;
int sw_regions(const uint8_t *pixels, size_t bytes, SWRegion *out,
               int capacity);
#ifdef __cplusplus
}
#endif
