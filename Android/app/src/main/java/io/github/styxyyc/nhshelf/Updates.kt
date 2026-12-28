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
internal data class Upgrade(val version:String,val bytes:Long,val digest:String,val notes:String,val asset:Long=0,val bundle:String=version) {
    val recovery get()=version!=bundle
    val filename get()=if(recovery) "NHShelf-Android-$version-compat-$bundle.apk" else "NHShelf-Android-$version.apk"
    val url get()="$RELEASES/download/android-v$bundle/$filename"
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

    fun choices(rows:JSONArray):List<Upgrade> {
        val main=latest(rows) ?: return emptyList()
        val results=mutableListOf(main)
        val name=Regex("""NHShelf-Android-([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})-compat-${Regex.escape(main.version)}\.apk""")
        for(i in 0 until rows.length()) {
            val release=rows.getJSONObject(i)
            if(release.optString("tag_name")!="android-v${main.version}" || release.optBoolean("draft") || release.optBoolean("prerelease")) continue
            val assets=release.optJSONArray("assets") ?: continue
            for(j in 0 until assets.length()) {
                val apk=assets.getJSONObject(j)
                val v=name.matchEntire(apk.optString("name"))?.groupValues?.get(1) ?: continue
                if(apk.optString("state")!="uploaded" || number(v)>=number(main.version)) continue
                results.add(Upgrade(v,apk.optLong("size"),apk.optString("digest"),
                    "历史兼容包，保留原版阅读和浏览功能，更新组件与当前版相同。建议先备份书库。",apk.optLong("id"),main.version))
            }
        }
        return results.distinctBy { it.version }.sortedByDescending { number(it.version) }
    }

    fun newer(v:String)=number(v)>number(BuildConfig.VERSION_NAME)

    fun checkRelease():Upgrade=available().first()

    fun available():List<Upgrade> {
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
                    choices(JSONArray(source.readUtf8())).takeIf { it.isNotEmpty() }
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
        require(next.packageName==current.packageName && next.versionName==update.version && (next.longVersionCode>installed ||
            next.longVersionCode==installed && update.version!=BuildConfig.VERSION_NAME &&
            (update.recovery || newer(update.version))))
        val signers=checkNotNull(current.signingInfo).apkContentsSigners
        require(signers.isNotEmpty() && signers.contentEquals(checkNotNull(next.signingInfo).apkContentsSigners))
    }

    suspend fun download(context:Context,update:Upgrade,progress:(Float)->Unit):File {
        require(update.bytes in 1..150_000_000 && update.digest.matches(Regex("sha256:[a-f0-9]{64}")))
        val dir=File(context.cacheDir,"updates").apply { mkdirs() }
        val file=File(dir,update.filename)
        if(file.exists() && runCatching { verify(context,file,update) }.isSuccess) return file
        val tmp=File.createTempFile("download-",".apk",dir)
        try {
            val routes=sources(update,direct(context)).toMutableList()
            while(routes.isNotEmpty()) {
                currentCoroutineContext().ensureActive()
                progress(0f)
                val winner=java.util.concurrent.atomic.AtomicReference<String?>()
                try {
                    raceDownload(client,routes,update.bytes,tmp,winner,progress)
                    currentCoroutineContext().ensureActive()
                    verify(context,tmp,update)
                    check(tmp.renameTo(file))
                    return file
                } catch(e:CancellationException) { throw e }
                catch(_:Exception) {
                    currentCoroutineContext().ensureActive()
                    if(!routes.remove(winner.get() ?: break)) break
                }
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
    var options by remember { mutableStateOf(emptyList<Upgrade>()) }
    var history by remember { mutableStateOf(false) }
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
            options=withContext(Dispatchers.IO) { Updates.available() }
            val result=options.first()
            ready=null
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
                val previous=options.filter { it.recovery && it.version!=BuildConfig.VERSION_NAME }
                if(!busy && previous.isNotEmpty()) {
                    TextButton(onClick={ history=!history }) { Text(if(history) "收起历史版本" else "回退历史版本") }
                    if(history) previous.forEach { old ->
                        OutlinedButton(onClick={
                            ready=null
                            release=old
                            status="已选择历史版本 ${old.version}"
                            history=false
                        }) { Text("回退到 ${old.version}") }
                    }
                }
                if(!busy && release?.recovery==true) {
                    TextButton(onClick={
                        ready=null
                        release=options.firstOrNull()?.takeIf { Updates.newer(it.version) }
                        status=if(release==null) "已是最新版本" else "发现新版本 ${release?.version}"
                    }) { Text("返回最新版") }
                }
                val update=release
                if(update!=null) {
                    if(update.notes.isNotBlank()) Text(update.notes)
                    Text("同时测试 GitHub 和 gh-proxy.com，优先使用最先传完 96 KB 的线路。安装前校验文件及签名。",style=MaterialTheme.typography.bodySmall)
                    if(busy) LinearProgressIndicator(progress={progress},modifier=Modifier.fillMaxWidth())
                    Button(enabled=!busy,onClick={
                        if(ready!=null) requestInstall()
                        else scope.launch {
                            busy=true
                            progress=0f
                            status="正在测速、下载并校验，请留在此页…"
                            try {
                                ready=withContext(Dispatchers.IO) { Updates.download(context,update) { if(it==0f || it==1f || it-progress>=.01f) progress=it } }
                                requestInstall()
                            } catch(e:CancellationException) { throw e }
                            catch(_:Exception) { status="下载或安装包校验失败，已停止安装。请重试。" }
                            finally { busy=false }
                        }
                    }) { Text(if(ready!=null) "继续安装" else if(busy) "下载中 ${(progress*100).toInt()}%" else if(update.recovery) "下载并回退至 ${update.version}" else "下载并安装 · ${update.bytes/1000000} MB") }
                } else if(!busy) OutlinedButton(onClick={scope.launch { refresh() }}) { Text("重新检查") }
                TextButton(onClick={
                    runCatching { context.startActivity(Intent(Intent.ACTION_VIEW,Uri.parse(update?.url ?: RELEASES))) }
                        .onFailure { status="未找到可用的浏览器。" }
                }) { Text(if(update==null) "打开 GitHub 发布页" else "浏览器下载 APK") }
            }
        }
    }
}
