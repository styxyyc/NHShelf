package io.github.styxyyc.nhshelf

import android.app.KeyguardManager
import android.hardware.biometrics.BiometricManager
import android.hardware.biometrics.BiometricPrompt
import android.os.CancellationSignal
import androidx.activity.ComponentActivity

/** Credentials are entered only in the system UI. No app PIN or credential is stored. */
internal class DeviceAuth(
    private val activity: ComponentActivity,
    private val access: () -> Privacy,
) {
    private var cancellation: CancellationSignal? = null

    fun request(action: AuthAction) {
        if (activity.isFinishing || activity.isDestroyed) return
        val privacy = access()
        val token = privacy.begin(action) ?: return
        val signal = CancellationSignal()
        cancellation = signal
        fun complete(error: String?) {
            if (cancellation !== signal) return
            cancellation = null
            if (!activity.isFinishing && !activity.isDestroyed) privacy.finish(token, action, error)
        }
        try {
            if (activity.getSystemService(KeyguardManager::class.java)?.isDeviceSecure != true) {
                complete("请先在系统设置中设置屏幕锁，再回来验证")
                return
            }
            val prompt = BiometricPrompt.Builder(activity)
                .setTitle(action.title)
                .setSubtitle("NHShelf")
                .setAllowedAuthenticators(
                    BiometricManager.Authenticators.BIOMETRIC_STRONG or
                        BiometricManager.Authenticators.DEVICE_CREDENTIAL
                )
                .build()
            prompt.authenticate(signal, activity.mainExecutor, object : BiometricPrompt.AuthenticationCallback() {
                override fun onAuthenticationSucceeded(result: BiometricPrompt.AuthenticationResult) {
                    complete(null)
                }

                override fun onAuthenticationError(errorCode: Int, errString: CharSequence) {
                    val cancelled = errorCode == BiometricPrompt.BIOMETRIC_ERROR_USER_CANCELED ||
                        errorCode == BiometricPrompt.BIOMETRIC_ERROR_CANCELED
                    complete(if (cancelled) "验证已取消，请重试" else "验证未完成，$errString")
                }
            })
        } catch (_: RuntimeException) {
            complete("系统暂时无法验证，请检查屏幕锁设置后重试")
        }
    }

    fun close() {
        access().cancelPending()
        val signal = cancellation
        cancellation = null
        signal?.cancel()
    }
}
