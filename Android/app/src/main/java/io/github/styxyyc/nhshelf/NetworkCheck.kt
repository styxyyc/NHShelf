package io.github.styxyyc.nhshelf

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import kotlinx.coroutines.*
import java.net.Inet6Address

@Composable
internal fun NetworkCheck(model:ShelfModel) {
    val app=LocalContext.current.applicationContext
    var open by remember { mutableStateOf(false) }
    TextButton(onClick={open=true}) { Text("网络检测") }
    if(!open) return
    var attempt by remember { mutableIntStateOf(0) }
    var report by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    LaunchedEffect(attempt) {
        busy=true
        report=""
        try {
            val prefs=model.netPrefs
            inspectNetwork(app,prefs.getBoolean("smart",true),prefs.getInt("line",0)) { report+=it+"\n" }
        } catch(e:CancellationException) { throw e }
        catch(e:Exception) { report+="检测"+networkReason(e) }
        finally { busy=false }
    }
    AlertDialog(onDismissRequest={open=false},title={Text("网络检测")},text={
        Column(Modifier.verticalScroll(rememberScrollState())) {
            Text(report)
            if(busy) LinearProgressIndicator(Modifier.fillMaxWidth())
            Text("只检测公开接口，不使用账号、镜像或阅读记录。报告仅在本机显示。",style=MaterialTheme.typography.bodySmall)
        }
    },confirmButton={
        TextButton(onClick={open=false}) { Text("关闭") }
    },dismissButton={
        Row {
            TextButton(enabled=!busy,onClick={attempt++}) { Text("重新检测") }
            TextButton(enabled=report.isNotEmpty(),onClick={
                app.getSystemService(android.content.ClipboardManager::class.java)
                    .setPrimaryClip(android.content.ClipData.newPlainText("NHShelf",report))
            }) { Text("复制报告") }
        }
    })
}

internal suspend fun inspectNetwork(app:Context,smart:Boolean,line:Int,show:(String)->Unit)=coroutineScope {
    val cm=app.getSystemService(ConnectivityManager::class.java)
    val active=cm.activeNetwork
    val caps=cm.getNetworkCapabilities(active)
    val kind=when {
        caps==null -> "无网络"
        caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN) -> "VPN"
        caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) -> "Wi-Fi"
        caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) -> "移动数据"
        else -> "其他"
    }
    show("NHShelf ${BuildConfig.VERSION_NAME} · Android ${android.os.Build.VERSION.RELEASE}")
    show("$kind · "+(if(cm.defaultProxy!=null) "系统代理" else "未设代理")+" · "+
        (if(!smart) "系统解析" else if(line==0) "自动" else "线路 $line"))
    if(active==null) return@coroutineScope
    val dns=async(Dispatchers.IO) {
        runCatching {
            val ips=active.getAllByName("nhentai.net")
            "系统解析 IPv4 × ${ips.count { it !is Inet6Address }}，IPv6 × ${ips.count { it is Inet6Address }}"
        }.getOrDefault("系统解析失败")
    }
    val comparison=async(Dispatchers.IO) {
        if(!smart) return@async "备用解析已关闭"
        val client=okhttp3.OkHttpClient.Builder().callTimeout(5,java.util.concurrent.TimeUnit.SECONDS).build()
        try {
            val answers=PublicDns(client).lookup("nhentai.net")
            val local=active.getAllByName("nhentai.net")
            if(answers.any { it in local }) "系统与备用解析有相同地址" else "系统与备用解析地址不同"
        } catch(_:Exception) { "解析对比不可用" }
        finally { client.connectionPool.evictAll() }
    }
    val folder=withContext(Dispatchers.IO) { java.nio.file.Files.createTempDirectory(app.cacheDir.toPath(),"check-").toFile() }
    val api=Catalog(folder,network=SiteNetwork(smart={smart},line={line}))
    suspend fun <T:Any> step(label:String,block:suspend ()->T):T? {
        ensureActive()
        val start=android.os.SystemClock.elapsedRealtime()
        var status="成功"
        val value=try { withContext(Dispatchers.IO) { block() } }
        catch(e:CancellationException) { throw e }
        catch(e:Exception) {
            status=when(e) {
                is CatalogConnectionFailure -> e.message.orEmpty().substringAfter('\n')
                is ReadingError -> e.message.orEmpty()
                is org.json.JSONException -> "数据格式异常"
                else -> networkReason(e)
            }
            null
        }
        show("$label · ${android.os.SystemClock.elapsedRealtime()-start} ms\n$status")
        return value
    }
    try {
        val book=step("目录") { api.listing(Feed.Latest,"",1,true).books.first() }
        show(dns.await()); show(comparison.await())
        if(book!=null) {
            val volume=step("详情") { api.detail(book.id.removePrefix("site-").toInt()) }
            suspend fun image(path:String,thumb:Boolean)=api.image(path,thumb) { file ->
                val bounds=file.inputStream().use(ImageDecoder::bounds)
                check(bounds.width>0 && bounds.height>0)
            }
            book.cover?.let { step("封面") { image(it,true) } }
            volume?.pages?.firstOrNull()?.let { step("阅读图片") { image(it.image,false) } }
        } else show("目录不可用，跳过详情和图片")
        if(cm.activeNetwork!=active) show("检测期间网络已切换，请重新检测")
    } finally {
        withContext(NonCancellable+Dispatchers.IO) { folder.deleteRecursively() }
    }
}
