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
// Borrowed UTF-8, empty for absent or unusable optional metadata. Copy before the next call.
enum NHField { NH_TITLE, NH_SERIES, NH_NUMBER, NH_WRITER, NH_PENCILLER, NH_LANGUAGE, NH_TAGS, NH_GENRE, NH_PAGE_COUNT };
const uint8_t *nh_field(const NHBook *book, uint32_t field, size_t *len);
// UTF-8 words (all required), primary LanguageISO code. Empty strings disable filters.
bool nh_matches(const NHBook *book, const char *query, const char *language);
// Native saved page is one-based (0 unset). Returns zero-based page index.
size_t nh_cover(const NHBook *book, size_t saved_page);
// Stream one page through length and ZIP CRC checks. Does not decode images.
bool nh_verify_page(NHBook *book, size_t index);
void nh_close(NHBook *book);
#ifdef __cplusplus
}
#endif
