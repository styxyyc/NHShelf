#include "../nhshelf.h"
#include <napi/native_api.h>
#include <memory>
#include <cstring>
#include <string>

static napi_value readPage(napi_env env, napi_callback_info info) {
    napi_value args[2], result, count, name, bytes;
    size_t argc = 2, size;
    uint32_t index;
    if (napi_get_cb_info(env, info, &argc, args, nullptr, nullptr) != napi_ok || argc != 2 ||
        napi_get_value_string_utf8(env, args[0], nullptr, 0, &size) != napi_ok ||
        napi_get_value_uint32(env, args[1], &index) != napi_ok) {
        napi_throw_type_error(env, nullptr, "Expected path and page index");
        return nullptr;
    }
    std::string path(size, '\0');
    NHBook *book;
    if (napi_get_value_string_utf8(env, args[0], path.data(), size + 1, &size) != napi_ok ||
        nh_open(path.c_str(), &book)) {
        napi_throw_error(env, nullptr, "Cannot open CBZ");
        return nullptr;
    }
    std::unique_ptr<NHBook, decltype(&nh_close)> owner(book, nh_close);
    auto text = nh_get(book, index, true, &size);
    if (!text || napi_create_string_utf8(env, reinterpret_cast<const char*>(text), size, &name) != napi_ok) {
        napi_throw_range_error(env, nullptr, "Invalid page");
        return nullptr;
    }
    auto data = nh_get(book, index, false, &size);
    void *dest;
    if (!data || napi_create_arraybuffer(env, size, &dest, &bytes) != napi_ok) {
        napi_throw_error(env, nullptr, "Cannot read page");
        return nullptr;
    }
    std::memcpy(dest, data, size);
    napi_value title;
    auto value = nh_field(book, NH_TITLE, &size);
    if (napi_create_string_utf8(env, reinterpret_cast<const char*>(value), size, &title) != napi_ok ||
        napi_create_object(env, &result) != napi_ok ||
        napi_set_named_property(env, result, "title", title) != napi_ok ||
        napi_create_uint32(env, nh_count(book), &count) != napi_ok ||
        napi_set_named_property(env, result, "count", count) != napi_ok ||
        napi_set_named_property(env, result, "name", name) != napi_ok ||
        napi_set_named_property(env, result, "bytes", bytes) != napi_ok) return nullptr;
    return result;
}

static napi_value textResult(napi_env env, char *text) {
    if (!text) {
        napi_throw_error(env, nullptr, "Invalid catalog or shelf document");
        return nullptr;
    }
    napi_value result;
    auto status = napi_create_string_utf8(env, text, NAPI_AUTO_LENGTH, &result);
    nh_text_free(text);
    return status == napi_ok ? result : nullptr;
}

static napi_value discovery(napi_env env, napi_callback_info info) {
    napi_value arg;
    size_t argc = 1, size;
    void *data;
    if (napi_get_cb_info(env, info, &argc, &arg, nullptr, nullptr) != napi_ok || argc != 1 ||
        napi_get_arraybuffer_info(env, arg, &data, &size) != napi_ok) return textResult(env, nullptr);
    return textResult(env, nh_discovery(static_cast<const uint8_t*>(data), size));
}

static napi_value listing(napi_env env, napi_callback_info info) {
    napi_value args[2];
    size_t argc = 2, size;
    void *data;
    bool hot;
    if (napi_get_cb_info(env, info, &argc, args, nullptr, nullptr) != napi_ok || argc != 2 ||
        napi_get_arraybuffer_info(env, args[0], &data, &size) != napi_ok ||
        napi_get_value_bool(env, args[1], &hot) != napi_ok) return textResult(env, nullptr);
    return textResult(env, nh_listing(static_cast<const uint8_t*>(data), size, hot));
}

static napi_value exchange(napi_env env, napi_callback_info info) {
    napi_value args[3];
    size_t argc = 3, n, m;
    void *a, *b;
    bool delta;
    if (napi_get_cb_info(env, info, &argc, args, nullptr, nullptr) != napi_ok || argc != 3 ||
        napi_get_arraybuffer_info(env, args[0], &a, &n) != napi_ok ||
        napi_get_arraybuffer_info(env, args[1], &b, &m) != napi_ok ||
        napi_get_value_bool(env, args[2], &delta) != napi_ok) return textResult(env, nullptr);
    return textResult(env, nh_exchange(static_cast<const uint8_t*>(a), n, static_cast<const uint8_t*>(b), m, delta));
}

static napi_value unpack(napi_env env, napi_callback_info info) {
    napi_value args[4], result;
    size_t argc = 4, n;
    uint32_t size, crc;
    void *src, *dest;
    bool deflate;
    if (napi_get_cb_info(env, info, &argc, args, nullptr, nullptr) != napi_ok || argc != 4 ||
        napi_get_arraybuffer_info(env, args[0], &src, &n) != napi_ok ||
        napi_get_value_bool(env, args[1], &deflate) != napi_ok ||
        napi_get_value_uint32(env, args[2], &size) != napi_ok || !size || size > 50331648 ||
        napi_get_value_uint32(env, args[3], &crc) != napi_ok ||
        napi_create_arraybuffer(env, size, &dest, &result) != napi_ok ||
        !nh_unpack(static_cast<uint8_t*>(src), n, deflate, static_cast<uint8_t*>(dest), size, crc)) {
        napi_throw_error(env, nullptr, "Invalid ZIP member");
        return nullptr;
    }
    return result;
}

static napi_value metadata(napi_env env, napi_callback_info info) {
    napi_value arg;
    size_t argc = 1, n;
    void *src;
    if (napi_get_cb_info(env, info, &argc, &arg, nullptr, nullptr) != napi_ok || !argc ||
        napi_get_arraybuffer_info(env, arg, &src, &n) != napi_ok) return textResult(env, nullptr);
    return textResult(env, nh_comic_info(static_cast<uint8_t*>(src), n));
}

static napi_value search(napi_env env, napi_callback_info info) {
    napi_value args[3], result;
    size_t argc = 3, n;
    bool language;
    std::string values[2];
    if (napi_get_cb_info(env, info, &argc, args, nullptr, nullptr) != napi_ok || argc != 3 ||
        napi_get_value_bool(env, args[2], &language) != napi_ok) return textResult(env, nullptr);
    for (int i = 0; i < 2; ++i) {
        if (napi_get_value_string_utf8(env, args[i], nullptr, 0, &n) != napi_ok) return textResult(env, nullptr);
        values[i].resize(n);
        napi_get_value_string_utf8(env, args[i], values[i].data(), n + 1, &n);
    }
    napi_get_boolean(env, nh_search(values[0].c_str(), values[1].c_str(), language), &result);
    return result;
}

static napi_value init(napi_env env, napi_value exports) {
    napi_property_descriptor props[] = {
        {"unpack", nullptr, unpack, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"metadata", nullptr, metadata, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"search", nullptr, search, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"readPage", nullptr, readPage, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"discovery", nullptr, discovery, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"listing", nullptr, listing, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"exchange", nullptr, exchange, nullptr, nullptr, nullptr, napi_default, nullptr}
    };
    return napi_define_properties(env, exports, sizeof(props)/sizeof(props[0]), props) == napi_ok ? exports : nullptr;
}

static napi_module module = {1, 0, nullptr, init, "nhcbz_ohos", nullptr, {0}};
extern "C" __attribute__((constructor)) void registerCbz() { napi_module_register(&module); }
