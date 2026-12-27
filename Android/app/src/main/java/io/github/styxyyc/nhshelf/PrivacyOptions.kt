package io.github.styxyyc.nhshelf

/** Preferences shared across sessions. Never persist an unlocked state. */
internal data class PrivacyOptions(
    val privateMode: Boolean = false,
    val resetOnRestart: Boolean = false,
    val history: Boolean = true,
    val hideTitles: Boolean = false,
    val lockedOnLaunch: Boolean = false,
    val timeout: Int = 0,
    val cover: Boolean = true,
) {
    val skipHistory get() = privateMode || !history
    val forceCover get() = privateMode || lockedOnLaunch
    val effectiveCover get() = cover || forceCover
    val redactNotices get() = hideTitles || privateMode

    fun forNewProcess(): PrivacyOptions =
        if (privateMode && resetOnRestart) copy(privateMode = false) else this

    // Use elapsed time (including sleep). Clock discontinuity must never prolong access.
    fun shouldLock(leftAt: Long?, now: Long): Boolean {
        if (!lockedOnLaunch || leftAt == null) return false
        return now < leftAt || now - leftAt >= timeout * 1000L
    }

    companion object {
        val delays = listOf(0, 60, 300, 900)
    }
}

internal enum class AuthAction(val title: String) {
    Enable("开启应用锁"), Disable("关闭应用锁"), Unlock("解锁书库")
}
