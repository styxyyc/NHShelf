#include "../nhshelf.h"
#include <jni.h>
#include <memory>
#include <string>

extern "C" JNIEXPORT jobject JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_readNative(JNIEnv *env, jobject, jbyteArray path, jint index) {
    std::string file(env->GetArrayLength(path), '\0');
    env->GetByteArrayRegion(path, 0, file.size(), reinterpret_cast<jbyte*>(file.data()));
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
