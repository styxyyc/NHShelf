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
import androidx.compose.runtime.saveable.Saver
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

@Composable
internal fun VisitActions(
    visit: ReadingVisit, incognito: Boolean, ready: Boolean, back: () -> Unit, accept: () -> Unit
) {
    Row(Modifier.fillMaxWidth().padding(bottom = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
        if (visit.anchor != null) {
            Button(back, modifier = Modifier.weight(1f).heightIn(min = 48.dp),
                colors = ButtonDefaults.buttonColors(containerColor = ToolBackground, contentColor = Color.White),
                contentPadding = PaddingValues(horizontal = 6.dp, vertical = 7.dp)) {
                Chevron(false, Color.White)
                Text("返回第 ${visit.anchor} 页", fontSize = 14.sp, textAlign = TextAlign.Center)
            }
        }
        val label = when {
            visit.preview && incognito -> "从此页无痕阅读"
            visit.preview -> "从此页开始阅读"
            incognito -> "留在此页"
            else -> "从此页继续"
        }
        Button(accept, modifier = Modifier.weight(1f).heightIn(min = 48.dp), enabled = ready,
            colors = ButtonDefaults.buttonColors(containerColor = Berry, contentColor = Color.White,
                disabledContainerColor = ToolBackground, disabledContentColor = Color.LightGray),
            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 7.dp)) {
            if (visit.preview) {
                OpenBook(Color.White)
                Spacer(Modifier.width(8.dp))
            }
            Text(label, fontSize = 15.sp, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center)
        }
    }
}

@Composable
internal fun ReaderBars(visible: Boolean) {
    val view = LocalView.current
    val useLightNavigation = !isSystemInDarkTheme() &&
        WindowInsets.tappableElement.getBottom(androidx.compose.ui.platform.LocalDensity.current) > 0
    val controller = remember(view) {
        WindowCompat.getInsetsController((view.context as Activity).window, view)
    }
    DisposableEffect(controller, useLightNavigation) {
        val window = (view.context as Activity).window
        val contrast = window.isNavigationBarContrastEnforced
        window.isNavigationBarContrastEnforced = false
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
            window.isNavigationBarContrastEnforced = contrast
        }
    }
    LaunchedEffect(visible) {
        if (visible) controller.show(WindowInsetsCompat.Type.systemBars())
        else controller.hide(WindowInsetsCompat.Type.systemBars())
    }
}

@Composable
internal fun ZoomIcon(enlarged: Boolean) {
    Canvas(Modifier.size(24.dp)) {
        val u = size.width / 24
        drawCircle(Color.White, 7*u, Offset(10*u, 10*u), style = Stroke(2*u))
        drawLine(Color.White, Offset(15*u, 15*u), Offset(21*u, 21*u), 2*u, StrokeCap.Round)
        drawLine(Color.White, Offset(7*u, 10*u), Offset(13*u, 10*u), 1.7f*u, StrokeCap.Round)
        if (!enlarged) drawLine(Color.White, Offset(10*u, 7*u), Offset(10*u, 13*u), 1.7f*u, StrokeCap.Round)
    }
}

@Composable
internal fun Filmstrip(images: Images, volume: Volume, page: Int, select: (Int) -> Unit) {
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
internal fun JumpDialog(page: Int, total: Int, close: () -> Unit, jump: (Int) -> Unit) {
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
