#include "../nhshelf.h"
#include <jni.h>
#include <memory>
#include <string>
#include <cstring>

static std::string input(JNIEnv *env, jbyteArray bytes) {
    std::string data(env->GetArrayLength(bytes), '\0');
    env->GetByteArrayRegion(bytes, 0, data.size(), reinterpret_cast<jbyte*>(data.data()));
    return data;
}

static jbyteArray output(JNIEnv *env, char *text) {
    if (!text) return nullptr;
    size_t size = std::strlen(text);
    auto result = env->NewByteArray(size);
    if (result) env->SetByteArrayRegion(result, 0, size, reinterpret_cast<jbyte*>(text));
    nh_text_free(text);
    return result;
}

extern "C" JNIEXPORT jbyteArray JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_listing(JNIEnv *env, jclass, jbyteArray response, jboolean hot) {
    auto body = input(env, response);
    return output(env, nh_listing(reinterpret_cast<const uint8_t*>(body.data()), body.size(), hot));
}

extern "C" JNIEXPORT jbyteArray JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_exchange(JNIEnv *env, jclass, jbyteArray local, jbyteArray incoming, jboolean delta) {
    auto a = input(env, local);
    auto b = input(env, incoming);
    return output(env, nh_exchange(reinterpret_cast<const uint8_t*>(a.data()), a.size(),
        reinterpret_cast<const uint8_t*>(b.data()), b.size(), delta));
}

extern "C" JNIEXPORT jobject JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_readNative(JNIEnv *env, jobject, jbyteArray path, jint index) {
    auto file = input(env, path);
    if (env->ExceptionCheck()) return nullptr;
    NHBook *book;
    if (nh_open(file.c_str(), &book)) return nullptr;
    std::unique_ptr<NHBook, decltype(&nh_close)> owner(book, nh_close);
    auto copy = [&](bool name, bool title = false) -> jbyteArray {
        size_t size;
        auto data = title ? nh_field(book, NH_TITLE, &size) : nh_get(book, index, name, &size);
        if (!data) return nullptr;
        auto result = env->NewByteArray(size);
        if (result) env->SetByteArrayRegion(result, 0, size, reinterpret_cast<const jbyte*>(data));
        return env->ExceptionCheck() ? nullptr : result;
    };
    auto name = copy(true);
    if (!name) return nullptr;
    auto image = copy(false);
    if (!image) return nullptr;
    auto title = copy(false, true);
    if (!title) return nullptr;
    auto cls = env->FindClass("io/github/styxyyc/nhshelf/CorePage");
    if (!cls) return nullptr;
    auto ctor = env->GetMethodID(cls, "<init>", "(I[B[B[B)V");
    return ctor ? env->NewObject(cls, ctor, static_cast<jint>(nh_count(book)), name, image, title) : nullptr;
}
