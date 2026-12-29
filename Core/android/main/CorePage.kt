package io.github.styxyyc.nhshelf

import java.io.File
import java.io.IOException

internal class CorePage(val count: Int, utf8: ByteArray, val bytes: ByteArray, titleBytes: ByteArray) {
    val title = titleBytes.decodeToString()
    val name = utf8.decodeToString()

    companion object {
        val available = try { System.loadLibrary("nhcbz_jni"); true } catch (_: UnsatisfiedLinkError) { false }
        @JvmStatic external fun openArchive(path:ByteArray):Long
        @JvmStatic external fun closeArchive(handle:Long)
        @JvmStatic external fun archivePage(handle:Long,index:Int,name:ByteArray):ByteArray?
        @JvmStatic external fun member(path: ByteArray, name: ByteArray, crc: Int, size: Int): ByteArray?
        @JvmStatic external fun metadata(xml: ByteArray): ByteArray?
        @JvmStatic external fun crc(previous: Int, data: ByteArray, length: Int): Int
        @JvmStatic external fun cover(count: Int, page: Int): Int
        @JvmStatic external fun progress(current: Int, furthest: Int, page: Int, count: Int): Int
        @JvmStatic private external fun search(fields: ByteArray, query: ByteArray, language: Boolean): Boolean
        fun matches(fields: String, query: String, language: Boolean = false) =
            available && search(fields.encodeToByteArray(), query.encodeToByteArray(), language)
        @JvmStatic private external fun readNative(path: ByteArray, index: Int): CorePage?

        @JvmStatic external fun discovery(request: ByteArray): ByteArray?
        @JvmStatic external fun listing(response: ByteArray, hot: Boolean): ByteArray?
        @JvmStatic external fun exchange(local: ByteArray, incoming: ByteArray, delta: Boolean): ByteArray?

        fun read(file: File, index: Int): CorePage =
            readNative(file.absolutePath.encodeToByteArray(), index)
                ?: throw IOException("Cannot read CBZ page $index")
    }
}
