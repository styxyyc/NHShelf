#include <napi/native_api.h>
#include "translator.h"
#include <memory>
#include <stdexcept>
#include <vector>
#include <string_view>

namespace {
struct Work {
    napi_deferred done{};
    napi_async_work handle{};
    uint64_t ticket{};
    bool closing{};
    std::string path, language, text, output;
    const char * error{};
};

bool readString(napi_env env, napi_value input, size_t max, std::string & value) {
    size_t n = 0;
    if (napi_get_value_string_utf8(env, input, nullptr, 0, &n) != napi_ok || !n || n > max) return false;
    std::vector<char> data(n + 1);
    if (napi_get_value_string_utf8(env, input, data.data(), data.size(), &n) != napi_ok) return false;
    value.assign(data.data(), n);
    return value.find('\0') == std::string::npos;
}
napi_value fail(napi_env env) {
    napi_throw_error(env, nullptr, "translation");
    return nullptr;
}
void execute(napi_env, void * data) noexcept {
    auto & job = *static_cast<Work *>(data);
    try {
        if (job.closing) shelf::release(job.ticket);
        else job.output = shelf::translate(job.ticket, job.path, job.language, job.text);
    } catch (const std::exception & e) {
        job.error = "engine";
        for (const char * known : {"cancelled", "timeout", "length", "model", "context", "memory"}) {
            if (std::string_view(e.what()) == known) job.error = known;
        }
    } catch (...) {
        job.error = "engine";
    }
}
void complete(napi_env env, napi_status status, void * data) {
    std::unique_ptr<Work> job(static_cast<Work *>(data));
    if (!env) return;
    napi_value value{};
    if (status != napi_ok || (!job->closing && job->ticket != shelf::ticket())) job->error = "cancelled";
    if (!job->error && napi_create_string_utf8(env, job->output.data(), job->output.size(), &value) == napi_ok) {
        napi_resolve_deferred(env, job->done, value);
    } else {
        napi_value reason{};
        napi_create_string_utf8(env, job->error ? job->error : "output", NAPI_AUTO_LENGTH, &reason);
        napi_create_error(env, nullptr, reason, &value);
        napi_reject_deferred(env, job->done, value);
    }
    napi_delete_async_work(env, job->handle);
}
napi_value dispatch(napi_env env, napi_callback_info info, bool closing) {
    try {
        auto job = std::make_unique<Work>();
        job->closing = closing;
        if (!closing) {
            napi_value argv[3]{};
            size_t argc = 3;
            if (napi_get_cb_info(env, info, &argc, argv, nullptr, nullptr) != napi_ok || argc != 3 ||
                !readString(env, argv[0], 1024, job->path) ||
                !readString(env, argv[1], 48, job->language) || !readString(env, argv[2], 3200, job->text))
                return fail(env);
        }
        job->ticket = closing ? shelf::cancel() : shelf::ticket();
        napi_value name{}, promise{};
        if (napi_create_string_utf8(env, "NHOfflineText", NAPI_AUTO_LENGTH, &name) != napi_ok ||
            napi_create_promise(env, &job->done, &promise) != napi_ok ||
            napi_create_async_work(env, nullptr, name, execute, complete, job.get(), &job->handle) != napi_ok)
            return fail(env);
        if (napi_queue_async_work(env, job->handle) != napi_ok) {
            napi_delete_async_work(env, job->handle);
            return fail(env);
        }
        job.release();
        return promise;
    } catch (...) {
        return fail(env);
    }
}
napi_value translate(napi_env env, napi_callback_info info) { return dispatch(env, info, false); }
napi_value release(napi_env env, napi_callback_info info) { return dispatch(env, info, true); }
napi_value cancel(napi_env env, napi_callback_info) {
    shelf::cancel();
    napi_value result{};
    napi_get_undefined(env, &result);
    return result;
}
napi_value init(napi_env env, napi_value exports) {
    const napi_property_descriptor methods[] = {
        {"translate", nullptr, translate, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"cancel", nullptr, cancel, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"release", nullptr, release, nullptr, nullptr, nullptr, napi_default, nullptr}
    };
    return napi_define_properties(env, exports, 3, methods) == napi_ok ? exports : fail(env);
}
} // namespace

NAPI_MODULE(nhshelf, init)
