package io.github.styxyyc.nhshelf

import android.content.Context
import android.os.SystemClock
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/** Lives with the Activity's ViewModel, independent of the book database and navigation. */
internal class Privacy(context: Context) {
    private val store = context.getSharedPreferences("privacy", Context.MODE_PRIVATE)
    private val initial = PrivacyOptions(
        privateMode = store.getBoolean("private", false),
        resetOnRestart = store.getBoolean("exit", false),
        history = store.getBoolean("history", true),
        hideTitles = store.getBoolean("titles", false),
        lockedOnLaunch = store.getBoolean("lock", false),
        timeout = store.getInt("delay", 0).takeIf { it in PrivacyOptions.delays } ?: 0,
        cover = store.getBoolean("cover", true)
    )
    var options by mutableStateOf(initial.forNewProcess())
        private set
    var locked by mutableStateOf(options.lockedOnLaunch)
        private set
    var privateReader by mutableStateOf(false)
    var credentials by mutableStateOf(false)
    var error by mutableStateOf<String?>(null)
        private set
    var checking by mutableStateOf(false)
        private set
    var autoPrompt by mutableStateOf(locked)
        private set
    private var leftAt: Long? = null
    private var generation = 0L

    init {
        if (initial.privateMode != options.privateMode) store.edit().putBoolean("private", false).apply()
    }

    val sensitive get() = privateReader || options.privateMode || credentials
    val coverWindow get() = options.effectiveCover || privateReader || credentials || locked

    fun preferences(value: PrivacyOptions) {
        // Only a successful OS challenge may toggle the lock.
        require(value.lockedOnLaunch == options.lockedOnLaunch && value.timeout in PrivacyOptions.delays)
        error = null
        save(value)
    }

    private fun save(value: PrivacyOptions) {
        options = value
        store.edit().putBoolean("private", value.privateMode)
            .putBoolean("exit", value.resetOnRestart)
            .putBoolean("history", value.history)
            .putBoolean("titles", value.hideTitles)
            .putBoolean("lock", value.lockedOnLaunch)
            .putInt("delay", value.timeout)
            .putBoolean("cover", value.cover).apply()
    }

    fun leave() {
        if (!options.lockedOnLaunch || locked) return
        leftAt = SystemClock.elapsedRealtime()
        if (options.timeout == 0) lockNow(automatic = !checking)
    }

    fun enter() {
        if (!locked && options.shouldLock(leftAt, SystemClock.elapsedRealtime())) lockNow(automatic = !checking)
        leftAt = null
    }

    fun lockNow(automatic: Boolean = false) {
        if (!options.lockedOnLaunch) return
        locked = true
        autoPrompt = automatic
        error = null
    }

    fun begin(action: AuthAction): Long? {
        if (checking || (locked && action != AuthAction.Unlock)) return null
        if (action == AuthAction.Unlock && !locked) return null
        autoPrompt = false
        checking = true
        error = null
        return ++generation
    }

    fun finish(token: Long, action: AuthAction, failure: String?) {
        if (token != generation || !checking) return
        checking = false
        autoPrompt = false
        error = failure
        if (failure != null) return
        when (action) {
            AuthAction.Enable -> save(options.copy(lockedOnLaunch = true))
            AuthAction.Disable -> save(options.copy(lockedOnLaunch = false))
            AuthAction.Unlock -> Unit
        }
        leftAt = null
        locked = false
    }

    fun cancelPending() {
        if (checking) {
            generation++
            checking = false
            error = "验证已取消，请重试"
        }
    }
}
