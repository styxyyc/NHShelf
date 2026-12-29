#pragma once
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct Book NHBook;
// Non-null inputs. UTF-8 path. 0 success, 1 path/IO, 2 invalid or unsupported archive.
int32_t nh_open(const char *path, NHBook **out);
size_t nh_count(const NHBook *book);
// Serialize calls. Borrowed UTF-8 name or encoded image until next get/close.
// Zero-based index. NULL indicates invalid index or read failure.
const uint8_t *nh_get(NHBook *book, size_t index, bool name_only, size_t *len);
void nh_close(NHBook *book);
#ifdef __cplusplus
}
#endif
