package io.github.styxyyc.nhshelf

import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import kotlinx.coroutines.*
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import java.io.File
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

internal const val RELEASES="https://github.com/styxyyc/NHShelf/releases"
internal data class Upgrade(val version:String,val bytes:Long,val digest:String,val notes:String,val asset:Long=0) {
    val url get()="$RELEASES/download/android-v$version/NHShelf-Android-$version.apk"
}

internal object Updates {
    private val client=OkHttpClient.Builder().connectTimeout(6,TimeUnit.SECONDS)
        .readTimeout(20,TimeUnit.SECONDS).followSslRedirects(false).build()
    private val pattern=Regex("""android-v([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})""")
    private fun number(version:String)=version.split('.').fold(0L) { n,v-> n*100000+v.toLong() }

    fun latest(rows:JSONArray):Upgrade? = (0 until rows.length()).mapNotNull { i ->
        val row=rows.optJSONObject(i) ?: return@mapNotNull null
        if(row.optBoolean("draft") || row.optBoolean("prerelease")) return@mapNotNull null
        val v=pattern.matchEntire(row.optString("tag_name"))?.groupValues?.get(1) ?: return@mapNotNull null
        val assets=row.optJSONArray("assets") ?: return@mapNotNull null
        val apk=(0 until assets.length()).mapNotNull { assets.optJSONObject(it) }
            .firstOrNull { it.optString("name")=="NHShelf-Android-$v.apk" && it.optString("state")=="uploaded" }
            ?: return@mapNotNull null
        Upgrade(v,apk.optLong("size"),apk.optString("digest"),row.optString("body").take(600),apk.optLong("id"))
    }.maxByOrNull { number(it.version) }

    fun newer(v:String)=number(v)>number(BuildConfig.VERSION_NAME)

    fun checkRelease():Upgrade {
        val sources=listOf(
            "https://api.github.com/repos/styxyyc/NHShelf/releases?per_page=30",
            "https://raw.githubusercontent.com/styxyyc/NHShelf/main/Android/latest.json",
            "https://cdn.jsdelivr.net/gh/styxyyc/NHShelf@main/Android/latest.json"
        )
        for(url in sources) {
            val result=runCatching {
                val request=Request.Builder().url(url).header("User-Agent","NHShelf-Android").build()
                val call=client.newCall(request)
                call.timeout().timeout(9,TimeUnit.SECONDS)
                call.execute().use { response ->
                    require(response.isSuccessful)
                    val source=checkNotNull(response.body).source()
                    require(!source.request(4L*1024*1024))
                    latest(JSONArray(source.readUtf8()))
                }
            }.getOrNull()
            if(result!=null) return result
        }
        error("No Android release")
    }

    fun direct(context:Context):Boolean {
        val manager=context.getSystemService(android.net.ConnectivityManager::class.java) ?: return false
        val caps=manager.getNetworkCapabilities(manager.activeNetwork) ?: return false
        return caps.hasCapability(android.net.NetworkCapabilities.NET_CAPABILITY_NOT_VPN) && manager.defaultProxy==null
    }

    fun sources(update:Upgrade,direct:Boolean)=buildList {
        val mirror="https://gh-proxy.com/"+update.url
        if(direct) add(mirror)
        if(update.asset>0) add("https://api.github.com/repos/styxyyc/NHShelf/releases/assets/${update.asset}")
        add(update.url)
        if(!direct) add(mirror)
    }

    fun verify(context:Context,file:File,update:Upgrade,installed:Long=BuildConfig.VERSION_CODE.toLong()) {
        require(file.length()==update.bytes)
        val hash=MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer=ByteArray(65536)
            while(true) {
                val count=input.read(buffer)
                if(count<0) break
                hash.update(buffer,0,count)
            }
        }
        require("sha256:"+hash.digest().joinToString("") { "%02x".format(it) }==update.digest)
        val pm=context.packageManager
        val flags=PackageManager.PackageInfoFlags.of(PackageManager.GET_SIGNING_CERTIFICATES.toLong())
        val current=pm.getPackageInfo(context.packageName,flags)
        val next=checkNotNull(pm.getPackageArchiveInfo(file.path,flags))
        require(next.packageName==current.packageName && next.versionName==update.version && next.longVersionCode>installed)
        val signers=checkNotNull(current.signingInfo).apkContentsSigners
        require(signers.isNotEmpty() && signers.contentEquals(checkNotNull(next.signingInfo).apkContentsSigners))
    }

    suspend fun download(context:Context,update:Upgrade,progress:(Float)->Unit):File {
        require(update.bytes in 1..150_000_000 && update.digest.matches(Regex("sha256:[a-f0-9]{64}")))
        val dir=File(context.cacheDir,"updates").apply { mkdirs() }
        val file=File(dir,"NHShelf-${update.version}.apk")
        if(file.exists() && runCatching { verify(context,file,update) }.isSuccess) return file
        val tmp=File.createTempFile("download-",".apk",dir)
        try {
            val job=currentCoroutineContext()
            for(url in sources(update,direct(context))) {
                job.ensureActive()
                progress(0f)
                try {
                    client.newCall(Request.Builder().url(url).header("Accept","application/octet-stream").build()).execute().use { response ->
                        require(response.code==200 && response.header("Content-Type")?.contains("text/",true)!=true)
                        val input=checkNotNull(response.body).byteStream()
                        tmp.outputStream().use { output ->
                            val buffer=ByteArray(65536)
                            var total=0L
                            while(true) {
                                job.ensureActive()
                                val n=input.read(buffer)
                                if(n<0) break
                                total+=n
                                require(total<=update.bytes)
                                output.write(buffer,0,n)
                                progress(total.toFloat()/update.bytes)
                            }
                        }
                    }
                    verify(context,tmp,update)
                    check(tmp.renameTo(file))
                    return file
                } catch(e:CancellationException) { throw e }
                catch(_:Exception) { job.ensureActive() }
            }
            error("Download or integrity check failed")
        } finally { tmp.delete() }
    }
}

@Composable
internal fun UpdateScreen(back:()->Unit) {
    val context=LocalContext.current
    val scope=rememberCoroutineScope()
    var status by remember { mutableStateOf("正在检查 GitHub 发布版本…") }
    var release by remember { mutableStateOf<Upgrade?>(null) }
    var busy by remember { mutableStateOf(false) }
    var progress by remember { mutableFloatStateOf(0f) }
    var ready by remember { mutableStateOf<File?>(null) }
    fun install() {
        val file=ready ?: return
        if(!context.packageManager.canRequestPackageInstalls()) {
            status="请允许从 NHShelf 安装应用，再点继续安装。"
            return
        }
        runCatching {
            val uri=FileProvider.getUriForFile(context,context.packageName+".share",file)
            context.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri,"application/vnd.android.package-archive")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
            status="已校验安装包，请在系统窗口确认安装。"
        }.onFailure { status="无法打开系统安装程序，请前往 GitHub 下载。" }
    }
    val permission=rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { install() }
    fun requestInstall() {
        if(context.packageManager.canRequestPackageInstalls()) install()
        else runCatching {
            status="请允许从 NHShelf 安装应用，返回后继续。"
            permission.launch(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,Uri.parse("package:"+context.packageName)))
        }.onFailure { status="请在系统设置中允许从 NHShelf 安装应用。" }
    }
    suspend fun refresh() {
        busy=true
        status="正在检查 GitHub 发布版本…"
        try {
            val result=withContext(Dispatchers.IO) { Updates.checkRelease() }
            release=result.takeIf { Updates.newer(it.version) }
            status=if(release==null) "已是最新版本" else "发现新版本 ${result.version}"
        } catch(e:CancellationException) { throw e }
        catch(_:Exception) { status="无法检查更新，请重试或打开 GitHub 发布页。" }
        finally { busy=false }
    }
    LaunchedEffect(Unit) { refresh() }
    ToolScreen("检查更新",back) {
        Panel {
            Column(Modifier.fillMaxWidth().padding(16.dp),verticalArrangement=Arrangement.spacedBy(12.dp)) {
                Text("NHShelf Android · "+BuildConfig.VERSION_NAME)
                Text(status,color=tones.onSurfaceVariant)
                val update=release
                if(update!=null) {
                    if(update.notes.isNotBlank()) Text(update.notes)
                    Text("直连时优先使用 gh-proxy.com，使用 VPN 或系统代理时优先从 GitHub 下载。失败自动换线，安装前校验文件和签名。",style=MaterialTheme.typography.bodySmall)
                    if(busy) LinearProgressIndicator(progress={progress},modifier=Modifier.fillMaxWidth())
                    Button(enabled=!busy,onClick={
                        if(ready!=null) requestInstall()
                        else scope.launch {
                            busy=true
                            progress=0f
                            status="正在下载并校验，请留在此页…"
                            try {
                                ready=withContext(Dispatchers.IO) { Updates.download(context,update) { progress=it } }
                                requestInstall()
                            } catch(e:CancellationException) { throw e }
                            catch(_:Exception) { status="下载或安装包校验失败，已停止安装。请重试。" }
                            finally { busy=false }
                        }
                    }) { Text(if(ready!=null) "继续安装" else if(busy) "下载中 ${(progress*100).toInt()}%" else "下载并安装 · ${update.bytes/1000000} MB") }
                } else if(!busy) OutlinedButton(onClick={scope.launch { refresh() }}) { Text("重新检查") }
                TextButton(onClick={
                    runCatching { context.startActivity(Intent(Intent.ACTION_VIEW,Uri.parse(update?.url ?: RELEASES))) }
                        .onFailure { status="未找到可用的浏览器。" }
                }) { Text(if(update==null) "打开 GitHub 发布页" else "浏览器下载 APK") }
            }
        }
    }
}
