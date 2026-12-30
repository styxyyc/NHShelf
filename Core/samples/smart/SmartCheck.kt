package io.github.styxyyc.nhshelf

import java.io.File

fun main(args: Array<String>) {
    check(CorePage.available) { "JNI unavailable" }
    File(args[0]).bufferedReader(Charsets.UTF_8).useLines { lines ->
        for (line in lines) {
            val reply = CorePage.discovery(line.encodeToByteArray())
            System.out.write(reply ?: "null".encodeToByteArray())
            System.out.write(10)
        }
    }
    System.out.flush()
}
