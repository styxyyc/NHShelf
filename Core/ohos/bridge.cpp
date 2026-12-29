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

static napi_value init(napi_env env, napi_value exports) {
    napi_property_descriptor prop = {"readPage", nullptr, readPage, nullptr, nullptr, nullptr, napi_default, nullptr};
    return napi_define_properties(env, exports, 1, &prop) == napi_ok ? exports : nullptr;
}

static napi_module module = {1, 0, nullptr, init, "nhcbz_ohos", nullptr, {0}};
extern "C" __attribute__((constructor)) void registerCbz() { napi_module_register(&module); }
