package io.github.styxyyc.nhshelf

/** Separates the page being inspected from the one to resume. All page numbers start at one. */
internal data class ReadingVisit(
    val page: Int,
    val preview: Boolean = false,
    val anchor: Int? = null,
) {
    init {
        require(page >= 1)
        require(anchor == null || (!preview && anchor > 0 && anchor != page))
    }

    fun seek(target: Int): ReadingVisit {
        if (target == page) return this
        if (preview) return copy(page = target)
        val from = anchor ?: page
        return ReadingVisit(target, anchor = from.takeUnless { it == target })
    }

    // Swiping in a preview never promotes it, even when reaching the final page.
    fun turn(target: Int) = if (target == page) this else ReadingVisit(target, preview)

    fun resume() = anchor?.let { ReadingVisit(it) } ?: this

    fun confirm() = ReadingVisit(page)

    fun canRecord(displayed: Int?, privateReading: Boolean) =
        page == displayed && !privateReading && !preview && anchor == null
}

internal enum class Opening { Normal, Preview, Private }
