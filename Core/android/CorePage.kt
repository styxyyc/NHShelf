package io.github.styxyyc.nhshelf

import java.io.File
import java.io.IOException

internal class CorePage(val count: Int, utf8: ByteArray, val bytes: ByteArray, titleBytes: ByteArray) {
    val title = titleBytes.decodeToString()
    val name = utf8.decodeToString()

    companion object {
        init { System.loadLibrary("nhcbz_jni") }
        @JvmStatic private external fun readNative(path: ByteArray, index: Int): CorePage?

        @JvmStatic external fun listing(response: ByteArray, hot: Boolean): ByteArray?
        @JvmStatic external fun exchange(local: ByteArray, incoming: ByteArray, delta: Boolean): ByteArray?

        fun read(file: File, index: Int): CorePage =
            readNative(file.absolutePath.encodeToByteArray(), index)
                ?: throw IOException("Cannot read CBZ page $index")
    }
}
