package io.github.styxyyc.nhshelf

import android.os.Bundle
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

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            val colors = if (isSystemInDarkTheme()) darkColorScheme(
                primary = Color(0xFFFF89A3), onPrimary = Color(0xFF50001B),
                background = Color(0xFF101012), surface = Color(0xFF1D1D21),
                onSurface = Color(0xFFF6F5F6), onSurfaceVariant = Color(0xFFBDBBC3),
                surfaceVariant = Color(0xFF2D2C32), outlineVariant = Color(0xFF39383E),
                primaryContainer = Color(0xFF482634), onPrimaryContainer = Color(0xFFFFBDCA)
            ) else lightColorScheme(
                primary = Berry, onPrimary = Color.White,
                background = Color.White, surface = Color.White,
                onSurface = Color(0xFF1A191D), onSurfaceVariant = Color(0xFF68676E),
                surfaceVariant = Color(0xFFF3F3F6), outlineVariant = Color(0xFFE7E6EB),
                primaryContainer = Color(0xFFFFEEF2), onPrimaryContainer = Berry
            )
            MaterialTheme(colorScheme = colors) { App(model) }
        }
    }

    override fun onTrimMemory(level: Int) {
        super.onTrimMemory(level)
        if (level >= 10) model.images.clear()
    }
}

@Composable
private fun App(model: ShelfModel) {
    val nav = rememberNavController()
    val notices = remember { SnackbarHostState() }
    val importing by model.importing.collectAsStateWithLifecycle()
    LaunchedEffect(model) {
        model.notices.collectLatest { notices.showSnackbar(it, duration = SnackbarDuration.Short) }
    }
    fun back() {
        if (nav.previousBackStackEntry != null) nav.popBackStack()
    }
    fun read(id: String, page: Int) {
        nav.navigate("reader/$id/$page") { launchSingleTop = true }
    }
    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
        Box {
            NavHost(navController = nav, startDestination = "shelf") {
                composable("shelf") {
                    Home(model, { id -> nav.navigate("detail/$id") { launchSingleTop = true } }, ::read)
                }
                composable("detail/{key}") { entry ->
                    BookContent(model, entry.arguments!!.getString("key")!!, ::back) { volume ->
                        Details(model, volume, ::back) { page -> read(volume.book.id, page) }
                    }
                }
                composable("reader/{key}/{page}", arguments = listOf(
                    navArgument("page") { type = NavType.IntType }
                )) { entry ->
                    BookContent(model, entry.arguments!!.getString("key")!!, ::back) { volume ->
                        Reader(model, volume, entry.arguments!!.getInt("page"), ::back)
                    }
                }
            }
            SnackbarHost(notices, Modifier.align(Alignment.BottomCenter)
                .navigationBarsPadding().imePadding().padding(bottom = 80.dp))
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
    val existing = model.books?.firstOrNull { it.id == id }
    var volume by remember(id) { mutableStateOf<Volume?>(null) }
    var error by remember(id) { mutableStateOf<String?>(null) }
    var retry by remember { mutableIntStateOf(0) }
    val consent = id.startsWith("site-") && !model.guest
    val ready = model.books != null
    LaunchedEffect(id, retry, ready, consent) {
        if (!ready || consent) return@LaunchedEffect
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
    if (result != null && !consent) {
        val updated = existing?.let { result.book.copy(page = it.page.coerceAtMost(result.book.count), opened = it.opened) }
        content(if (updated != null) result.copy(book = updated) else result)
    } else {
        Column(Modifier.fillMaxSize().safeDrawingPadding().padding(horizontal = 16.dp)) {
            Header("作品详情", back)
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                when {
                    consent -> GuestNotice(model::enableGuest)
                    model.loadError != null -> Message(model.loadError!!, "重试", model::reload)
                    error != null -> Message(error!!, "重试", { retry++ })
                    else -> CircularProgressIndicator()
                }
            }
        }
    }
}
