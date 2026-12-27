#include "translator.h"
#include "llama.h"
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdio>
#include <memory>
#include <mutex>
#include <stdexcept>
#include <vector>

namespace shelf {
namespace {
using Clock = std::chrono::steady_clock;
using Model = std::unique_ptr<llama_model, decltype(&llama_model_free)>;
using Context = std::unique_ptr<llama_context, decltype(&llama_free)>;
using Batch = std::unique_ptr<llama_batch_ext, decltype(&llama_batch_ext_free)>;
using Sampler = std::unique_ptr<llama_sampler, decltype(&llama_sampler_free)>;
constexpr int limit = 768;
constexpr int batchSize = 64;
constexpr int threadCount = 3;
std::atomic<uint64_t> generation{1};
std::mutex lock;
std::once_flag initialized;
Model model(nullptr, llama_model_free);
Context context(nullptr, llama_free);
std::string opened;
struct Watch {
    uint64_t id;
    Clock::time_point deadline;
};
Watch current{};

bool stop(void *) {
    return generation.load() != current.id || Clock::now() >= current.deadline;
}
void check() {
    if (generation.load() != current.id) throw std::runtime_error("cancelled");
    if (Clock::now() >= current.deadline) throw std::runtime_error("timeout");
}
void discard() {
    context.reset();
    model.reset();
    opened.clear();
}
void prepare(const std::string & path) {
    std::call_once(initialized, []() {
        llama_log_set([](ggml_log_level level, const char * line, void *) {
#ifdef _WIN32
            if (level == GGML_LOG_LEVEL_ERROR) std::fputs(line, stderr);
#else
            (void)level; (void)line;
#endif
        }, nullptr);
        llama_backend_init();
    });
    if (opened != path || !model) {
        discard();
        auto options = llama_model_default_params();
        options.n_gpu_layers = 0;
        options.load_mode = LLAMA_LOAD_MODE_MMAP;
        options.use_extra_bufts = false;
        options.load_mtp = false;
        options.progress_callback = [](float, void *) { return !stop(nullptr); };
        model.reset(llama_model_load_from_file(path.c_str(), options));
        check();
        if (!model) throw std::runtime_error("model");
        opened = path;
    }
    if (!context) {
        auto params = llama_context_default_params();
        params.n_ctx = limit;
        params.n_batch = batchSize;
        params.n_ubatch = batchSize;
        params.n_threads = threadCount;
        params.n_threads_batch = threadCount;
        params.n_seq_max = 1;
        params.n_outputs_max = 1;
        params.abort_callback = stop;
        params.abort_callback_data = nullptr;
        context.reset(llama_init_from_model(model.get(), params));
        check();
        if (!context) throw std::runtime_error("context");
    }
}
void append(std::vector<llama_token> & ids, const llama_vocab * vocab, const std::string & part, bool special) {
    llama_token buf[limit];
    int n = llama_tokenize(vocab, part.data(), static_cast<int32_t>(part.size()), buf, limit, false, special);
    if (n < 0 || ids.size() + n > limit - 192) throw std::runtime_error("length");
    ids.insert(ids.end(), buf, buf + n);
}
void feed(llama_batch_ext * batch, int start, const llama_token * ids, int count, bool sample) {
    check();
    llama_batch_ext_clear(batch);
    for (int i = 0; i < count; ++i) {
        int idx = llama_batch_ext_add_token(batch, 0, ids[i]);
        llama_pos pos = start + i;
        if (idx < 0 || !llama_batch_ext_set_pos(batch, idx, &pos)) throw std::runtime_error("position");
    }
    if (sample && !llama_batch_ext_set_output_logits(batch, count - 1, true)) throw std::runtime_error("logits");
    int result = llama_process(context.get(), LLAMA_PROCESS_TYPE_DECODE, batch);
    check();
    if (result) throw std::runtime_error("decode");
}
std::string infer(const std::string & language, const std::string & text) {
    std::vector<llama_token> ids;
    const llama_vocab * vocab = llama_model_get_vocab(model.get());
    // Only the framing can carry control tokens. The OCR result is plain text.
    append(ids, vocab, "<|im_start|>user\n", true);
    append(ids, vocab, "请将以下文本翻译为" + language + "，直接输出翻译结果，不要进行任何解释。\n\n" + text, false);
    int promptSize = static_cast<int>(ids.size());
    append(ids, vocab, "<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n", true);
    Batch batch(llama_batch_ext_init(context.get()), llama_batch_ext_free);
    Sampler greedy(llama_sampler_init_greedy(), llama_sampler_free);
    if (!batch || !greedy) throw std::runtime_error("memory");
    int length = static_cast<int>(ids.size());
    for (int i = 0; i < length; i += batchSize) {
        int count = std::min(batchSize, length - i);
        feed(batch.get(), i, ids.data() + i, count, i + count == length);
    }
    std::string out;
    int maxTokens = std::min(192, std::max(44, promptSize * 3));
    for (int i = 0; i < maxTokens; ++i) {
        check();
        llama_token token = llama_sampler_sample(greedy.get(), context.get(), -1);
        if (llama_vocab_is_eog(vocab, token)) {
            if (out.empty()) throw std::runtime_error("empty");
            return out;
        }
        char part[512];
        int n = llama_token_to_piece(vocab, token, part, sizeof(part), 0, false);
        if (n <= 0 || out.size() + n > 3000) throw std::runtime_error("invalid");
        out.append(part, n);
        feed(batch.get(), length + i, &token, 1, true);
    }
    // Never overlay a cut-off or looping sentence on the page.
    throw std::runtime_error("length");
}
} // namespace

uint64_t ticket() noexcept { return generation.load(); }
uint64_t cancel() noexcept { return ++generation; }

std::string translate(uint64_t request, const std::string & path, const std::string & language,
                      const std::string & text) {
    if (text.empty() || text.size() > 3200 || language.empty() || language.size() > 48 || path.empty())
        throw std::runtime_error("input");
    std::lock_guard<std::mutex> guard(lock);
    current = {request, Clock::now() + std::chrono::seconds(65)};
    check();
    try {
        prepare(path);
        std::string result = infer(language, text);
        llama_memory_clear(llama_get_memory(context.get()), true);
        check();
        return result;
    } catch (...) {
        // In particular, never reuse a partially updated recurrent state after abort.
        context.reset();
        throw;
    }
}
void release(uint64_t request) {
    std::lock_guard<std::mutex> guard(lock);
    if (request == ticket()) discard();
}
} // namespace shelf
