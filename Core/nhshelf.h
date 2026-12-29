#pragma once
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct Book NHBook;
// Runtime ABI generation, independent of product and Cargo versions.
uint32_t nh_abi_version(void);
typedef struct {
    const uint8_t *name;
    size_t name_len;
    uint64_t size, compressed;
    uint32_t crc;
    uint16_t method; // 0 stored, 8 deflate, UINT16_MAX unsupported
    bool directory, encrypted;
} NHEntry;
// Same open status as nh_open. Unfiltered, zero-based central directory order.
// Serialize calls per handle. Release exactly once via nh_close.
int32_t nh_raw_open(const char *path, NHBook **out, size_t *count);
// On success copy borrowed UTF-8 name[0..name_len] before next call or close.
bool nh_raw_info(NHBook *book, size_t index, NHEntry *out);
// Caller owns writable dest[len]. Supply expected CRC and expanded size.
// Stored/deflate, 1 byte to 48 MiB. Discard output on failure.
bool nh_raw_read(NHBook *book, size_t index, uint32_t crc, uint8_t *dest, size_t len);
// Non-null inputs. UTF-8 path. 0 success, 1 path/IO, 2 invalid or unsupported archive.
int32_t nh_open(const char *path, NHBook **out);
size_t nh_count(const NHBook *book);
// Serialize calls. Borrowed UTF-8 name or encoded image until next get/close.
// Zero-based index. NULL indicates invalid index or read failure.
const uint8_t *nh_get(NHBook *book, size_t index, bool name_only, size_t *len);
// Borrowed UTF-8, empty for absent or unusable optional metadata. Copy before the next call.
enum NHField { NH_TITLE, NH_SERIES, NH_NUMBER, NH_WRITER, NH_PENCILLER, NH_LANGUAGE, NH_TAGS, NH_GENRE, NH_PAGE_COUNT, NH_WEB };
const uint8_t *nh_field(const NHBook *book, uint32_t field, size_t *len);
// UTF-8 words (all required), primary LanguageISO code. Empty strings disable filters.
bool nh_matches(const NHBook *book, const char *query, const char *language);
// Native saved page is one-based (0 unset). Returns zero-based page index.
size_t nh_cover(const NHBook *book, size_t saved_page);
// Stream one page through length and ZIP CRC checks. Does not decode images.
bool nh_verify_page(NHBook *book, size_t index);
// Returned strings are owned UTF-8. Release once via nh_text_free. NULL denotes invalid input.
void nh_text_free(char *text);
char *nh_comic_info(const uint8_t *xml, size_t len);
char *nh_route(const char *kind, int32_t id, int32_t page, const char *sort, const uint8_t *query, size_t len);
// One UTF-8 JSON batch (score or page). Free the returned UTF-8 JSON via nh_text_free.
char *nh_discovery(const uint8_t *data, size_t len);
char *nh_listing(const uint8_t *data, size_t len, bool hot);
// For identity-encoded 206 with matching strong ETag. body=-1 if Content-Length is absent.
bool nh_range_matches(int64_t offset, int64_t total, int64_t from, int64_t to, int64_t length, int64_t body);
// Merge selected shelf fields or return only changes relative to local. Free via nh_text_free.
char *nh_exchange(const uint8_t *local, size_t n, const uint8_t *incoming, size_t m, bool delta);
// One-based pages. Returns updated furthest page, or zero for stale/invalid updates.
uint32_t nh_progress(uint32_t current, uint32_t furthest, uint32_t base, uint32_t page, uint32_t total);
// Cached member read. Caller owns dest[len]. 0 OK, 1 unsupported archive/name, 2 failed/cancelled.
int32_t nh_read_member(const char *path, const char *name, uint32_t crc, uint8_t *dest, size_t len, int32_t (*cancelled)(void));
size_t nh_cover_index(size_t count, size_t saved_page);
bool nh_search(const char *fields, const char *query, bool language);
// Start at zero, pass the returned CRC into the next chunk.
uint32_t nh_crc32(uint32_t previous, const uint8_t *data, size_t len);
bool nh_unpack(const uint8_t *src, size_t n, bool deflate, uint8_t *dest, size_t len, uint32_t crc);
void nh_close(NHBook *book);
#ifdef __cplusplus
}
#endif
