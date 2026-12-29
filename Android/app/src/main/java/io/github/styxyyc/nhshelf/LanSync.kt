package io.github.styxyyc.nhshelf

import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import androidx.compose.runtime.*
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.*

internal class LanSync(private val model:ShelfModel) {
    private val device=LanDevice(model.app,model.space.settings,model.profile?.let { "account-${it.id}" } ?: "guest")
    private val prefs=model.prefs
    var address by mutableStateOf(device.address)
        private set
    var enabled by mutableStateOf(address!=null && prefs.getBoolean("lanAuto",false))
        private set
    var busy by mutableStateOf(false)
        private set
    var status by mutableStateOf(prefs.getString("lanStatus","").orEmpty())
        private set
    private var foreground=false
    private var reading=false
    private var pending:Job?=null
    private fun allowed()=!model.demo && !model.privacy.sensitive && !model.privacy.locked && !model.privacy.options.skipHistory
    private fun report(text:String) {
        status=text
        prefs.edit().putString("lanStatus",text).apply()
    }
    private var automatic:Job?=null
    private fun run(autoRequest:Boolean=false,action:suspend ()->String) {
        if (busy) return
        busy=true
        val work=model.viewModelScope.launch {
            try { report(action()) }
            catch (e:CancellationException) { throw e }
            catch (_:AuthorizationExpired) {
                automatic=null
                auto(false)
                withContext(Dispatchers.IO) { device.forget() }
                address=null
                report("授权已失效，请重新配对")
            } catch (e:Exception) { report(e.explain("无法连接电脑，离线修改已保留")) }
            finally { busy=false }
        }
        if (autoRequest) automatic=work
    }
    fun pair(host:String,code:String,remember:Boolean)=run {
        address=withContext(Dispatchers.IO) { device.pair(host,code,remember) }
        "已配对，手动同步或开启自动同步"
    }
    fun unpair() {
        if (busy) return
        auto(false)
        run {
            val revoked=withContext(Dispatchers.IO) { device.unpair() }
            address=null
            if (revoked) "已解除配对" else "已删除本机授权，请在电脑移除离线设备"
        }
    }
    fun auto(on:Boolean) {
        enabled=on
        prefs.edit().putBoolean("lanAuto",on).apply()
        if (on) schedule() else { pending?.cancel(); automatic?.cancel() }
    }
    fun active(value:Boolean) {
        foreground=value
        if (value) schedule() else { pending?.cancel(); automatic?.cancel() }
    }
    fun reader(value:Boolean) {
        reading=value
        if (!reading) schedule()
    }
    fun schedule(delayMs:Long=750) {
        if (!enabled || !foreground || !allowed()) return
        pending?.cancel()
        pending=model.viewModelScope.launch {
            delay(delayMs)
            val cm=model.app.getSystemService(ConnectivityManager::class.java)
            val net=cm.getNetworkCapabilities(cm.activeNetwork) ?: return@launch
            if (enabled && foreground && !reading && allowed() &&
                (net.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || net.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))) sync(true)
        }
    }
    fun sync(autoRequest:Boolean=false)=run(autoRequest) {
        if (!allowed() || reading) problem("请退出隐私阅读并启用阅读历史后同步")
        val books=model.books ?: problem("请等待书库加载")
        var snapshot=books
        val conflicts=withContext(Dispatchers.IO) {
            device.sync(books) { changes ->
                withContext(Dispatchers.Main) {
                    if (!allowed() || reading || model.books!==snapshot) problem("书库已变化，请重新同步")
                    model.saveSynced(changes)
                    snapshot=model.books ?: problem("书库已关闭")
                }
            }
        }
        val time=java.text.DateFormat.getDateTimeInstance(java.text.DateFormat.SHORT,java.text.DateFormat.SHORT).format(java.util.Date())
        "已同步 $time" + if (conflicts>0) " · $conflicts 本采用电脑最新进度" else ""
    }
}
