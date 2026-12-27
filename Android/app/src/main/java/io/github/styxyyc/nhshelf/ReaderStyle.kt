package io.github.styxyyc.nhshelf

import org.json.JSONObject

internal data class ReaderStyle(
    val layout: Int = 0, val right: Boolean = false, val tapArea: Int = 1,
    val fitWidth: Boolean = false, val background: Int = 0, val brightness: Int = 0,
    val keepOn: Boolean = false, val controls: Boolean = true, val strip: Boolean = true,
    val prefetch: Int = 1, val pullExit: Boolean = true, val coverAlone: Boolean = true,
    val trim: Boolean = false, val panel: Boolean = false, val tone: Int = 0,
    val dim: Int = 0, val interval: Int = 0, val pairStart: Int = 0,
) {
    val edge get() = listOf(.16f,.23f,.32f)[tapArea]
    val vertical get() = layout == 1
    fun dual(landscape: Boolean) = layout == 2 || (layout == 3 && landscape)
    fun encode(): String = JSONObject().apply {
        put("layout",layout).put("right",right).put("tap",tapArea).put("width",fitWidth)
        put("bg",background).put("brightness",brightness).put("keep",keepOn)
        put("controls",controls).put("strip",strip).put("pre",prefetch).put("pull",pullExit)
        put("solo",coverAlone).put("trim",trim).put("panel",panel).put("tone",tone)
        put("dim",dim).put("interval",interval).put("pair",pairStart)
    }.toString()
    companion object {
        fun parse(raw: String): ReaderStyle {
            val j = runCatching { JSONObject(raw) }.getOrNull() ?: return ReaderStyle()
            fun number(k: String, max: Int, initial: Int = 0) = j.optInt(k,initial).coerceIn(0,max)
            return ReaderStyle(number("layout",3),j.optBoolean("right"),number("tap",2,1),j.optBoolean("width"),
                number("bg",2),number("brightness",100),j.optBoolean("keep"),j.optBoolean("controls",true),
                j.optBoolean("strip",true),number("pre",3,1),j.optBoolean("pull",true),j.optBoolean("solo",true),
                j.optBoolean("trim"),j.optBoolean("panel"),number("tone",3),number("dim",70),
                number("interval",3),number("pair",1))
        }
    }
}

/** Pair only consecutive portrait pages. The focused page stays independent of its spread. */
internal fun readingSpreads(total: Int, dual: Boolean, style: ReaderStyle, wide: Set<Int> = emptySet()): List<IntRange> {
    var n = 1
    return buildList {
        while (n <= total) {
            val single = !dual || (style.coverAlone && n == 1) || n == total ||
                n in wide || n+1 in wide || (style.pairStart == 1 && n == if(style.coverAlone) 2 else 1)
            val end = if(single) n else n+1
            add(n..end)
            n = end+1
        }
    }
}

internal fun List<IntRange>.positionOf(page: Int): Int {
    val index = binarySearch { if(page < it.first) 1 else if(page > it.last) -1 else 0 }
    return if(index >= 0) index else 0
}

internal fun ShelfModel.styleFor(book: Book? = null) = ReaderStyle.parse(
    book?.notes?.style?.takeIf { it.isNotBlank() } ?: preference("reader")
)
