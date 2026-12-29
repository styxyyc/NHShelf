package io.github.styxyyc.nhshelf

import android.os.Bundle
import android.content.Intent
import android.net.Uri
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.ImageView
import androidx.core.view.doOnPreDraw
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavType
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.rememberNavController
import androidx.navigation.navArgument
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.collectLatest

class MainActivity : ComponentActivity() {
    private val model by viewModels<ShelfModel>()
    private val authentication = DeviceAuth(this) { model.privacy }
    private var curtain: View? = null
    private var leavingPrivate = false
    private var foreground = false
    private var renderedLock = false

    private var incoming by mutableStateOf(emptyList<Uri>())
    private fun receive(request:Intent) {
        val values=runCatching {
            when(request.action) {
                Intent.ACTION_VIEW -> listOfNotNull(request.data)
                Intent.ACTION_SEND -> listOfNotNull(request.getParcelableExtra(Intent.EXTRA_STREAM,Uri::class.java))
                Intent.ACTION_SEND_MULTIPLE -> request.getParcelableArrayListExtra(Intent.EXTRA_STREAM,Uri::class.java).orEmpty()
                else -> emptyList()
            }
        }.getOrDefault(emptyList())
        if(values.size>ComicArchive.MAX_PAGES) {model.notify("选择的文件过多");return}
        incoming=values.filter { it.scheme=="content" && it.authority!=packageName+".share" }.distinct()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        receive(intent)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if(savedInstanceState==null && intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY==0) receive(intent)
        enableEdgeToEdge()
        protectWindow(model.privacy.coverWindow, model.privacy.sensitive || model.privacy.locked)
        setContent {
            val privacy = model.privacy
            val cover = privacy.coverWindow
            val secure = privacy.sensitive || privacy.locked
            val locked = privacy.locked
            LaunchedEffect(locked,secure) {model.downloads.unlocked(!locked && !secure)}
            SideEffect {
                protectWindow(cover, secure)
                renderedLock = locked
                if (foreground && locked == privacy.locked) curtain?.visibility = View.GONE
            }
            val palette = if (isSystemInDarkTheme()) darkColorScheme(
                primary = Color(0xFFFF89A3), onPrimary = Color(0xFF50001B),
                background = Color(0xFF101012), surface = Color(0xFF1D1D21),
                onSurface = Color(0xFFF6F5F6), onSurfaceVariant = Color(0xFFBDBBC3),
                surfaceVariant = Color(0xFF2D2C32), outlineVariant = Color(0xFF39383E),
                primaryContainer = Color(0xFF482634), onPrimaryContainer = Color(0xFFFFBDCA)
            ) else lightColorScheme(
                primary = Berry, onPrimary = Color.White,
                background = Color(0xFFFFFDFE), surface = Color.White,
                onSurface = Color(0xFF1A191D), onSurfaceVariant = Color(0xFF68676E),
                surfaceVariant = Color(0xFFF5F4F7), outlineVariant = Color(0xFFE7E6EB),
                primaryContainer = Color(0xFFFFEEF2), onPrimaryContainer = Berry
            )
            val colors = palette.copy(secondary=palette.primary, onSecondary=palette.onPrimary,
                secondaryContainer=palette.primaryContainer,onSecondaryContainer=palette.onPrimaryContainer,
                surfaceContainerHighest=palette.surfaceVariant,surfaceContainer=palette.surface,
                surfaceContainerHigh=palette.surface,surfaceContainerLow=palette.surfaceVariant)
            MaterialTheme(colorScheme = colors) {
                val content = rememberSaveableStateHolder()
                if (locked) {
                    LockScreen(privacy, { authentication.request(AuthAction.Unlock) }, { moveTaskToBack(true) })
                } else {
                    content.SaveableStateProvider("library") { App(model, authentication::request) }
                    if(incoming.isNotEmpty() && model.books!=null) {
                        AlertDialog(onDismissRequest={incoming=emptyList()},title={Text("导入到当前书库？")},
                            text={Text("收到 ${incoming.size} 个文件。压缩包将分别导入，多张图片会按文件名排序合成一本书。")},
                            confirmButton={TextButton({model.files.add(incoming,openAfter=true);incoming=emptyList()}) {Text("确认导入")}},
                            dismissButton={TextButton({incoming=emptyList()}) {Text("取消")}})
                    }
                }
            }
        }
    }

    private fun protectWindow(cover: Boolean, secure: Boolean) {
        setRecentsScreenshotEnabled(!cover)
        val flag = WindowManager.LayoutParams.FLAG_SECURE
        if (secure) window.addFlags(flag)
        else window.clearFlags(flag)
    }

    // The overview can take the top position without pausing or stopping the activity.
    override fun onTopResumedActivityChanged(isTopResumedActivity: Boolean) {
        super.onTopResumedActivityChanged(isTopResumedActivity)
        if (isTopResumedActivity) returnToLibrary() else leaveLibrary()
    }

    private fun returnToLibrary() {
        foreground = true
        leavingPrivate = false
        val privacy = model.privacy
        privacy.enter()
        // Keep the native cover over the old frame until the restored or locked UI is ready.
        window.decorView.doOnPreDraw {
            if (foreground && renderedLock == privacy.locked) curtain?.visibility = View.GONE
        }
        window.decorView.invalidate()
        if (privacy.locked && privacy.autoPrompt) authentication.request(AuthAction.Unlock)
    }

    private fun leaveLibrary() {
        if (!foreground) return
        foreground = false
        leavingPrivate = model.privacy.sensitive
        if (model.privacy.coverWindow) {
            if (curtain == null) {
                val host = window.decorView as ViewGroup
                val size = (74 * resources.displayMetrics.density).toInt()
                val sheet = FrameLayout(this).apply {
                    val day = (resources.configuration.uiMode and
                        android.content.res.Configuration.UI_MODE_NIGHT_MASK) != android.content.res.Configuration.UI_MODE_NIGHT_YES
                    setBackgroundColor(if (day) 0xFFFAF9FB.toInt() else 0xFF141416.toInt())
                    isClickable = true
                    addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.nhshelf) },
                        FrameLayout.LayoutParams(size, size, Gravity.CENTER))
                }
                host.addView(sheet, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
                curtain = sheet
            }
            curtain?.visibility = View.VISIBLE
        }
        if (!isChangingConfigurations) model.privacy.leave()
    }

    override fun onStart() {
        super.onStart()
        model.downloads.active(true)
        model.lan.active(true)
    }

    override fun onStop() {
        model.lan.active(false)
        model.downloads.active(false)
        super.onStop()
        if (!isChangingConfigurations) model.vault.saveIncrement(automatic = true)
    }

    override fun onPause() {
        leaveLibrary()
        super.onPause()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        // Never put an incognito book ID, page number or private query in the recents task state.
        // A lock screen may still hold an incognito reader in the in-memory navigation state.
        val sensitive = leavingPrivate || model.privacy.sensitive || model.privacy.locked
        super.onSaveInstanceState(if (sensitive && !isChangingConfigurations) Bundle() else outState)
    }

    override fun onDestroy() {
        authentication.close()
        super.onDestroy()
    }

    override fun onTrimMemory(level: Int) {
        super.onTrimMemory(level)
        if (level >= 10) model.images.clear()
    }
}

@Composable
private fun App(model: ShelfModel, auth: (AuthAction) -> Unit) {
    val nav = rememberNavController()
    val notices = remember { SnackbarHostState() }
    val importing by model.importing.collectAsStateWithLifecycle()
    val task by model.tasks.label.collectAsStateWithLifecycle()
    LaunchedEffect(model) {
        model.notices.collectLatest { notices.showSnackbar(it, duration = SnackbarDuration.Short) }
    }
    LaunchedEffect(model.ui.openImport) {
        model.ui.openImport?.let {
            model.ui.openImport=null
            nav.popBackStack("shelf",false)
            nav.navigate("reader/$it/1/Normal")
        }
    }
    fun back() {
        if (nav.previousBackStackEntry != null) nav.popBackStack()
    }
    fun read(id: String, page: Int, opening: Opening = Opening.Normal) {
        nav.navigate("reader/$id/$page/${opening.name}") { launchSingleTop = true }
    }
    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
        Box {
            NavHost(navController = nav, startDestination = "shelf") {
                composable("shelf") {
                    Home(model, { nav.navigate("privacy") { launchSingleTop = true } },
                        { id -> nav.navigate("detail/$id") { launchSingleTop = true } }, { id, page -> read(id, page) })
                }
                composable("privacy") {
                    PrivacyScreen(model, ::back, auth)
                }
                composable("detail/{key}") { entry ->
                    BookContent(model, entry.arguments!!.getString("key")!!, ::back) { volume ->
                        Details(model, volume, ::back, { id -> nav.navigate("detail/$id") },
                            { id,page -> read(id,page,Opening.Preview) }, {tab->model.ui.select(tab);nav.popBackStack("shelf",false)}) { page, opening -> read(volume.book.id, page, opening) }
                    }
                }
                composable("reader/{key}/{page}/{opening}", arguments = listOf(
                    navArgument("page") { type = NavType.IntType }
                )) { entry ->
                    val opening = Opening.valueOf(entry.arguments!!.getString("opening")!!)
                    val incognito = opening == Opening.Private || model.privacy.options.skipHistory
                    DisposableEffect(incognito) {
                        model.privacy.privateReader = incognito
                        onDispose {
                            model.privacy.privateReader = false
                            if (incognito) model.images.clear()
                        }
                    }
                    BookContent(model, entry.arguments!!.getString("key")!!, ::back) { volume ->
                        Reader(model, volume, entry.arguments!!.getInt("page"), opening, incognito, ::back,
                            { nav.popBackStack("shelf",false) }, { other ->
                                nav.popBackStack("shelf",false)
                                read(other.id,if(other.inProgress) other.page else 1,
                                    if(incognito) Opening.Private else Opening.Normal)
                            })
                    }
                }
            }
            SnackbarHost(notices, Modifier.align(Alignment.BottomCenter)
                .navigationBarsPadding().imePadding().padding(bottom = 80.dp))
            task?.let { label ->
                AlertDialog(onDismissRequest = {},title = { Text(label) },
                    text = { LinearProgressIndicator(Modifier.fillMaxWidth()) },
                    confirmButton = { TextButton({ model.tasks.job?.cancel() }) { Text("取消") } })
            }
            importing?.let { status ->
                AlertDialog(onDismissRequest = {}, title = { Text("导入作品") }, text = {
                    Column(verticalArrangement = Arrangement.spacedBy(15.dp)) {
                        Text(status.note)
                        if (status.progress == null) LinearProgressIndicator(Modifier.fillMaxWidth())
                        else LinearProgressIndicator(progress = { status.progress }, modifier = Modifier.fillMaxWidth())
                    }
                }, confirmButton = { TextButton(onClick = model::cancelImport) { Text("取消导入") } })
            }
        }
    }
}

@Composable
private fun BookContent(
    model: ShelfModel, id: String, back: () -> Unit, content: @Composable (Volume) -> Unit
) {
    val existing = model.visibleBooks.firstOrNull { it.id == id }
    var volume by remember(id) { mutableStateOf<Volume?>(null) }
    var error by remember(id) { mutableStateOf<String?>(null) }
    var retry by remember { mutableIntStateOf(0) }
    val ready = model.books != null
    LaunchedEffect(id, retry, ready) {
        if (!ready) return@LaunchedEffect
        error = null
        try {
            volume = model.volume(id)
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            error = e.explain("作品加载失败，请检查网络或本机文件")
        }
    }
    val result = volume
    if (result != null) {
        val updated = existing?.let { if (!it.online) it else result.book.copy(
            page = it.page.coerceAtMost(result.book.count), opened = it.opened, notes = it.notes) }
        content(if (updated != null) result.copy(book = updated) else result)
    } else {
        Column(Modifier.fillMaxSize().safeDrawingPadding().padding(horizontal = 16.dp)) {
            Header("作品详情", back)
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                when {
                    model.loadError != null -> Message(model.loadError!!, "重试", model::reload)
                    error != null -> Message(error!!, "重试", { retry++ })
                    else -> CircularProgressIndicator()
                }
            }
        }
    }
}
