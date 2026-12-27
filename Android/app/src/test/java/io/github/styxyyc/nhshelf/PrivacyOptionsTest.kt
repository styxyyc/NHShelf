package io.github.styxyyc.nhshelf

import org.junit.Assert.*
import org.junit.Test

class PrivacyOptionsTest {
    @Test fun firstLaunchAndPrivateRestartHaveDifferentPolicies() {
        val base = PrivacyOptions()
        assertFalse(base.skipHistory)
        assertTrue(base.effectiveCover)
        val secret = base.copy(privateMode = true)
        assertTrue(secret.skipHistory)
        assertTrue(secret.redactNotices)
        assertTrue(secret.forNewProcess().privateMode)
        assertFalse(secret.copy(resetOnRestart = true).forNewProcess().privateMode)
        assertTrue(secret.copy(resetOnRestart = true, history = false).forNewProcess().skipHistory)
    }

    @Test fun hidingTitlesAndPausingHistoryAreIndependent() {
        assertFalse(PrivacyOptions(hideTitles = true).skipHistory)
        assertTrue(PrivacyOptions(history = false).skipHistory)
        assertFalse(PrivacyOptions(history = false).privateMode)
        assertFalse(PrivacyOptions().redactNotices)
    }

    @Test fun protectionOverridesSwitcherPreference() {
        val noCover = PrivacyOptions(cover = false)
        assertFalse(noCover.effectiveCover)
        assertTrue(noCover.copy(privateMode = true).effectiveCover)
        assertTrue(noCover.copy(lockedOnLaunch = true).effectiveCover)
    }

    @Test fun lockDelayUsesElapsedTimeAtTheExactBoundary() {
        assertFalse(PrivacyOptions().shouldLock(0, Long.MAX_VALUE))
        val enabled = PrivacyOptions(lockedOnLaunch = true)
        assertFalse(enabled.shouldLock(null, 2000))
        assertTrue(enabled.shouldLock(2000, 2000))
        for (delay in listOf(60, 300, 900)) {
            val policy = enabled.copy(timeout = delay)
            assertFalse(policy.shouldLock(2000, 1999L + delay * 1000))
            assertTrue(policy.shouldLock(2000, 2000L + delay * 1000))
            assertTrue(policy.shouldLock(2000, 10))
        }
    }
}
