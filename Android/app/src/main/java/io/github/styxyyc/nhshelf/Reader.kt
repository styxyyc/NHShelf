package io.github.styxyyc.nhshelf

import android.app.Activity
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.isSpecified
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.*
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import kotlinx.coroutines.launch
import kotlin.math.abs
import kotlin.math.roundToInt

private val ToolBackground = Color(0xE62A292C)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun Reader(model: ShelfModel, volume: Volume, start: Int, exit: () -> Unit) {
    val book = volume.book
    val pager = rememberPagerState(initialPage = start.coerceIn(1, book.count) - 1) { book.count }
    val scope = rememberCoroutineScope()
    var controls by rememberSaveable { mutableStateOf(true) }
    var jumping by rememberSaveable { mutableStateOf(false) }
    var slider by remember { mutableStateOf<Float?>(null) }
    val page = pager.settledPage + 1
    val selected = slider?.roundToInt() ?: page
    val zoom = remember(page) { Zoom() }
    fun go(n: Int) {
        if (n !in 1..book.count) return
        zoom.reset()
        slider = null
        scope.launch {
            if (abs(n - page) == 1) pager.animateScrollToPage(n - 1)
            else pager.scrollToPage(n - 1)
        }
    }
    ReaderBars(controls || jumping)
    BackHandler(zoom.scale > 1f && !jumping) { zoom.reset() }
    Box(Modifier.fillMaxSize().background(Color.Black)) {
        HorizontalPager(
            state = pager, modifier = Modifier.fillMaxSize(), beyondViewportPageCount = 1,
            userScrollEnabled = zoom.scale <= 1f, key = { it }
        ) { index ->
            val active = pager.settledPage == index
            PageSurface(model, volume, index, active, if (active) zoom else remember(index) { Zoom() }) { fraction ->
                when {
                    zoom.scale > 1f -> controls = !controls
                    fraction < .23f && page > 1 -> go(page - 1)
                    fraction > .77f && page < book.count -> go(page + 1)
                    else -> controls = !controls
                }
            }
        }
        if (controls) {
            Box(Modifier.align(Alignment.TopCenter).fillMaxWidth().height(114.dp)
                .background(Brush.verticalGradient(listOf(Color.Black.copy(.6f), Color.Transparent))))
            Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(226.dp)
                .background(Brush.verticalGradient(listOf(Color.Transparent, Color.Black.copy(.74f)))))
            // Three-button navigation follows the system theme on some launchers.
            // Gesture navigation has no bottom tappable elements and keeps the black canvas.
            Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth()
                .windowInsetsBottomHeight(WindowInsets.tappableElement).background(tones.surface))
            Row(Modifier.align(Alignment.TopCenter).fillMaxWidth().statusBarsPadding()
                .displayCutoutPadding().padding(horizontal = 14.dp, vertical = 9.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                RoundAction("退出阅读", exit, background = ToolBackground, tint = Color.White) {
                    Icon(Icons.Default.Close, null)
                }
                Box(Modifier.weight(1f), contentAlignment = Alignment.Center) {
                    Text(book.title, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center,
                        fontWeight = FontWeight.SemiBold, color = Color.White, fontSize = 15.sp,
                        modifier = Modifier.background(Color.Black.copy(alpha = .58f), CircleShape)
                            .padding(horizontal = 12.dp, vertical = 6.dp))
                }
                RoundAction(if (zoom.scale > 1f) "恢复原比例" else "放大",
                    { zoom.toggle() }, background = ToolBackground, tint = Color.White) {
                    ZoomIcon(zoom.scale > 1f)
                }
            }
            Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth()
                .navigationBarsPadding().displayCutoutPadding()
                .pointerInput(Unit) { detectTapGestures { } }
                .padding(start = 14.dp, end = 14.dp, bottom = 12.dp),
                horizontalAlignment = Alignment.CenterHorizontally) {
                if (book.count > 1) {
                    if (!book.online || volume.pages.getOrNull(page - 1)?.thumb != null) {
                        Filmstrip(model.images, volume, selected, ::go)
                    }
                    Slider(
                        value = slider ?: page.toFloat(), onValueChange = { slider = it },
                        onValueChangeFinished = { slider?.roundToInt()?.let(::go) },
                        valueRange = 1f..book.count.toFloat(),
                        thumb = {
                            Box(Modifier.width(17.dp).height(48.dp), contentAlignment = Alignment.Center) {
                                Box(Modifier.size(17.dp).shadow(2.dp, CircleShape).background(Color.White, CircleShape))
                            }
                        },
                        track = {
                            Canvas(Modifier.fillMaxWidth().height(4.dp)) {
                                val y = size.height / 2
                                val fraction = ((slider ?: page.toFloat()) - 1f) / (book.count - 1)
                                drawLine(Color.White.copy(.34f), Offset(0f, y), Offset(size.width, y),
                                    size.height, StrokeCap.Round)
                                drawLine(Color.White, Offset(0f, y), Offset(size.width * fraction, y),
                                    size.height, StrokeCap.Round)
                            }
                        },
                        modifier = Modifier.fillMaxWidth()
                            .windowInsetsPadding(WindowInsets.systemGestures.only(WindowInsetsSides.Horizontal))
                            .height(48.dp).actionLabel("阅读进度")
                    )
                }
                Row(Modifier.fillMaxWidth().background(ToolBackground, CircleShape)
                    .padding(horizontal = 8.dp, vertical = 2.dp), horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically) {
                    IconButton({ go(page - 1) }, enabled = page > 1, modifier = Modifier.actionLabel("上一页")) {
                        Chevron(false, Color.White.copy(if (page > 1) 1f else .33f))
                    }
                    TextButton({ jumping = true }, modifier = Modifier.heightIn(min = 48.dp).actionLabel("跳页")) {
                        Text("$selected / ${book.count}", color = Color.White, fontSize = 16.sp,
                            fontWeight = FontWeight.SemiBold, maxLines = 1)
                    }
                    IconButton({ go(page + 1) }, enabled = page < book.count, modifier = Modifier.actionLabel("下一页")) {
                        Chevron(true, Color.White.copy(if (page < book.count) 1f else .33f))
                    }
                }
            }
        }
    }
    if (jumping) JumpDialog(page, book.count, { jumping = false }) { jumping = false; go(it) }
}

@Composable
private fun ReaderBars(visible: Boolean) {
    val view = LocalView.current
    val useLightNavigation = !isSystemInDarkTheme() &&
        WindowInsets.tappableElement.getBottom(androidx.compose.ui.platform.LocalDensity.current) > 0
    val controller = remember(view) {
        WindowCompat.getInsetsController((view.context as Activity).window, view)
    }
    DisposableEffect(controller, useLightNavigation) {
        val window = (view.context as Activity).window
        val contrast = if (android.os.Build.VERSION.SDK_INT >= 29) window.isNavigationBarContrastEnforced else false
        if (android.os.Build.VERSION.SDK_INT >= 29) window.isNavigationBarContrastEnforced = false
        val previous = controller.systemBarsBehavior
        val lightStatus = controller.isAppearanceLightStatusBars
        val lightNavigation = controller.isAppearanceLightNavigationBars
        controller.isAppearanceLightStatusBars = false
        controller.isAppearanceLightNavigationBars = useLightNavigation
        controller.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        onDispose {
            controller.show(WindowInsetsCompat.Type.systemBars())
            controller.isAppearanceLightStatusBars = lightStatus
            controller.isAppearanceLightNavigationBars = lightNavigation
            controller.systemBarsBehavior = previous
            if (android.os.Build.VERSION.SDK_INT >= 29) window.isNavigationBarContrastEnforced = contrast
        }
    }
    LaunchedEffect(visible) {
        if (visible) controller.show(WindowInsetsCompat.Type.systemBars())
        else controller.hide(WindowInsetsCompat.Type.systemBars())
    }
}

@Composable
private fun ZoomIcon(enlarged: Boolean) {
    Canvas(Modifier.size(24.dp)) {
        val u = size.width / 24
        drawCircle(Color.White, 7*u, Offset(10*u, 10*u), style = Stroke(2*u))
        drawLine(Color.White, Offset(15*u, 15*u), Offset(21*u, 21*u), 2*u, StrokeCap.Round)
        drawLine(Color.White, Offset(7*u, 10*u), Offset(13*u, 10*u), 1.7f*u, StrokeCap.Round)
        if (!enlarged) drawLine(Color.White, Offset(10*u, 7*u), Offset(10*u, 13*u), 1.7f*u, StrokeCap.Round)
    }
}

@Composable
private fun PageSurface(
    model: ShelfModel, volume: Volume, index: Int, active: Boolean, zoom: Zoom, tap: (Float) -> Unit
) {
    var retry by remember { mutableIntStateOf(0) }
    val state = picture(model.images, volume, index, Artwork.Reader, retry)
    val currentTap by rememberUpdatedState(tap)
    // Offscreen pages are prefetched by HorizontalPager. Only record a displayed, decoded page.
    LaunchedEffect(active, state.bitmap) {
        if (active && state.bitmap != null) model.record(volume.book, index + 1)
    }
    val bitmap = state.bitmap
    Box(Modifier.fillMaxSize().clip(androidx.compose.ui.graphics.RectangleShape)
        .pointerInput(zoom) {
            detectTapGestures(
                onDoubleTap = { zoom.toggle(it - Offset(size.width / 2f, size.height / 2f)) },
                onTap = { currentTap(it.x / size.width) }
            )
        }, contentAlignment = Alignment.Center) {
        when {
            bitmap != null -> {
                Image(bitmap.asImageBitmap(), "第 ${index + 1} 页", contentScale = ContentScale.Fit,
                    modifier = Modifier.fillMaxSize()
                        .pointerInput(zoom, bitmap) {
                            zoom.viewport = size
                            zoom.aspect = bitmap.width.toFloat() / bitmap.height
                            awaitEachGesture {
                                awaitFirstDown(requireUnconsumed = false, pass = PointerEventPass.Initial)
                                var panning = false
                                var distance = Offset.Zero
                                do {
                                    val event = awaitPointerEvent(PointerEventPass.Initial)
                                    val count = event.changes.count { it.pressed }
                                    val pan = event.calculatePan()
                                    distance += pan
                                    if (count >= 2 || (zoom.scale > 1f && distance.getDistance() > viewConfiguration.touchSlop))
                                        panning = true
                                    if (panning && count > 0) {
                                        val center = event.calculateCentroid(useCurrent = false)
                                        if (center.isSpecified) {
                                            zoom.apply(event.calculateZoom(), pan,
                                                center - Offset(size.width / 2f, size.height / 2f))
                                        }
                                        event.changes.forEach { it.consume() }
                                    }
                                } while (event.changes.any { it.pressed })
                            }
                        }.graphicsLayer {
                            scaleX = zoom.scale
                            scaleY = zoom.scale
                            translationX = zoom.offset.x
                            translationY = zoom.offset.y
                        })
            }
            state.error != null -> Column(Modifier.padding(30.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Text(state.error, color = Color.White, textAlign = TextAlign.Center)
                Spacer(Modifier.height(12.dp))
                Primary("重新加载", { retry++ })
            }
            else -> CircularProgressIndicator(color = Color.White)
        }
    }
}

private class Zoom {
    var scale by mutableFloatStateOf(1f)
    var offset by mutableStateOf(Offset.Zero)
    var viewport = IntSize.Zero
    var aspect = 1f
    fun reset() {
        scale = 1f
        offset = Offset.Zero
    }
    fun toggle(at: Offset = Offset.Zero) {
        if (scale > 1f) reset() else apply(2.5f, Offset.Zero, at)
    }
    fun apply(factor: Float, pan: Offset, focal: Offset) {
        val newScale = (scale * factor).coerceIn(1f, 5f)
        if (newScale <= 1.005f) return reset()
        val w = viewport.width.toFloat()
        val h = viewport.height.toFloat()
        val limitX = ((minOf(w, h * aspect) * newScale - w) / 2).coerceAtLeast(0f)
        val limitY = ((minOf(h, w / aspect) * newScale - h) / 2).coerceAtLeast(0f)
        val result = (offset - focal) * (newScale / scale) + focal + pan
        scale = newScale
        offset = Offset(result.x.coerceIn(-limitX, limitX), result.y.coerceIn(-limitY, limitY))
    }
}

@Composable
private fun Filmstrip(images: Images, volume: Volume, page: Int, select: (Int) -> Unit) {
    val first = (page - 2).coerceIn(1, maxOf(1, volume.book.count - 4))
    Row(Modifier.height(68.dp), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
        for (n in first..minOf(volume.book.count, first + 4)) {
            key(n) {
                val chosen = n == page
                Box(Modifier.width(49.dp).height(68.dp).clip(RoundedCornerShape(9.dp))
                    .clickable { select(n) }.actionLabel("预览第 $n 页"), contentAlignment = Alignment.Center) {
                    val width = if (chosen) 46.dp else 36.dp
                    Poster(images, volume, Modifier.width(width).aspectRatio(.72f)
                        .shadow(4.dp, RoundedCornerShape(6.dp))
                        .border(if (chosen) 2.dp else .5.dp, if (chosen) Color.White else Color.Gray,
                            RoundedCornerShape(6.dp)), n - 1, Artwork.Strip, 6)
                }
            }
        }
    }
}

@Composable
private fun JumpDialog(page: Int, total: Int, close: () -> Unit, jump: (Int) -> Unit) {
    val start = page.toString()
    var field by remember { mutableStateOf(TextFieldValue(start, TextRange(0, start.length))) }
    val focus = remember { FocusRequester() }
    val value = field.text.toIntOrNull()?.takeIf { it in 1..total }
    AlertDialog(onDismissRequest = close, containerColor = tones.surface, title = { Text("跳到指定页") }, text = {
        OutlinedTextField(
            value = field, onValueChange = { if (it.text.length <= 6 && it.text.all(Char::isDigit)) field = it },
            label = { Text("页码（1 – $total）") }, singleLine = true, isError = field.text.isNotBlank() && value == null,
            supportingText = if (field.text.isNotBlank() && value == null) {
                { Text("请输入 1 到 $total 之间的页码") }
            } else null,
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number, imeAction = ImeAction.Go),
            keyboardActions = KeyboardActions(onGo = { value?.let(jump) }),
            modifier = Modifier.fillMaxWidth().focusRequester(focus)
        )
        LaunchedEffect(Unit) { focus.requestFocus() }
    }, confirmButton = {
        TextButton({ value?.let(jump) }, enabled = value != null) { Text("跳转") }
    }, dismissButton = { TextButton(close) { Text("取消") } })
}
