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
Java_io_github_styxyyc_nhshelf_CorePage_discovery(JNIEnv *env, jclass, jbyteArray request) {
    auto data = input(env, request);
    return output(env, nh_discovery(reinterpret_cast<const uint8_t*>(data.data()), data.size()));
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

extern "C" JNIEXPORT jbyteArray JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_member(JNIEnv *env, jclass, jbyteArray path, jbyteArray name, jint crc, jint size) {
    auto file = input(env, path), key = input(env, name);
    if (size < 16 || size > 50331648) return nullptr;
    auto result = env->NewByteArray(size);
    if (!result) return nullptr;
    auto bytes = env->GetByteArrayElements(result, nullptr);
    if (!bytes) return nullptr;
    int status = nh_read_member(file.c_str(), key.c_str(), crc, reinterpret_cast<uint8_t*>(bytes), size, [](){ return 0; });
    env->ReleaseByteArrayElements(result, bytes, status ? JNI_ABORT : 0);
    if (status == 2) env->ThrowNew(env->FindClass("java/io/IOException"), "Invalid CBZ page");
    return status ? nullptr : result;
}

extern "C" JNIEXPORT jbyteArray JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_metadata(JNIEnv *env, jclass, jbyteArray xml) {
    auto data = input(env, xml);
    return output(env, nh_comic_info(reinterpret_cast<const uint8_t*>(data.data()), data.size()));
}

extern "C" JNIEXPORT jboolean JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_search(JNIEnv *env, jclass, jbyteArray fields, jbyteArray query, jboolean language) {
    return nh_search(input(env, fields).c_str(), input(env, query).c_str(), language);
}

extern "C" JNIEXPORT jint JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_cover(JNIEnv *, jclass, jint count, jint page) {
    return nh_cover_index(count, page);
}

extern "C" JNIEXPORT jint JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_progress(JNIEnv *, jclass, jint current, jint furthest, jint page, jint count) {
    return nh_progress(current, furthest, current, page, count);
}

extern "C" JNIEXPORT jint JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_crc(JNIEnv *env, jclass, jint previous, jbyteArray data, jint length) {
    if (length < 0 || length > env->GetArrayLength(data)) {
        env->ThrowNew(env->FindClass("java/lang/IndexOutOfBoundsException"), "CRC chunk");
        return 0;
    }
    auto bytes = env->GetPrimitiveArrayCritical(data, nullptr);
    if (!bytes) return 0;
    auto crc = nh_crc32(previous, static_cast<uint8_t*>(bytes), length);
    env->ReleasePrimitiveArrayCritical(data, bytes, JNI_ABORT);
    return static_cast<jint>(crc);
}

extern "C" JNIEXPORT jlong JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_openArchive(JNIEnv *env, jclass, jbyteArray path) {
    NHBook *book = nullptr;
    size_t count;
    nh_raw_open(input(env,path).c_str(), &book, &count);
    return reinterpret_cast<jlong>(book);
}

extern "C" JNIEXPORT void JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_closeArchive(JNIEnv *, jclass, jlong handle) {
    nh_close(reinterpret_cast<NHBook*>(handle));
}

extern "C" JNIEXPORT jbyteArray JNICALL
Java_io_github_styxyyc_nhshelf_CorePage_archivePage(JNIEnv *env, jclass, jlong handle, jint index, jbyteArray name) {
    auto book = reinterpret_cast<NHBook*>(handle);
    auto expected = input(env,name);
    NHEntry entry;
    if (!nh_raw_info(book,index,&entry) || entry.name_len != expected.size() ||
        std::memcmp(entry.name,expected.data(),entry.name_len) || !entry.size || entry.size > 32*1024*1024)
        return nullptr; // Native ZIP decoder handles legacy filename encodings.
    auto result = env->NewByteArray(entry.size);
    if (!result) return nullptr;
    auto dest = env->GetByteArrayElements(result,nullptr);
    if (!dest) return nullptr;
    bool ok = nh_raw_read(book,index,entry.crc,reinterpret_cast<uint8_t*>(dest),entry.size);
    env->ReleaseByteArrayElements(result,dest,ok ? 0 : JNI_ABORT);
    if (!ok) env->ThrowNew(env->FindClass("java/io/IOException"),"Invalid CBZ page");
    return ok ? result : nullptr;
}
