package io.github.styxyyc.nhshelf

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.graphics.asImageBitmap
import android.graphics.Bitmap
import kotlinx.coroutines.CancellationException

internal val Berry = Color(0xFFC92548)
internal val Coral = Color(0xFFED2B4F)
internal val tones @Composable get() = MaterialTheme.colorScheme

@Composable
internal fun Header(
    title: String, back: (() -> Unit)? = null, start: (@Composable () -> Unit)? = null,
    end: @Composable () -> Unit = {}
) {
    Box(Modifier.fillMaxWidth().heightIn(min = 60.dp), contentAlignment = Alignment.Center) {
        if (back != null) {
            RoundAction("返回", back, Modifier.align(Alignment.CenterStart)) { Chevron(false) }
        } else if (start != null) {
            Box(Modifier.align(Alignment.CenterStart)) { start() }
        }
        Text(title, fontSize = 18.sp, fontWeight = FontWeight.SemiBold, maxLines = 1,
            modifier = Modifier.padding(horizontal = 54.dp), overflow = TextOverflow.Ellipsis)
        Box(Modifier.align(Alignment.CenterEnd)) { end() }
    }
}

@Composable
internal fun RoundAction(
    label: String, click: () -> Unit, modifier: Modifier = Modifier,
    background: Color = tones.surface, tint: Color = tones.onSurface,
    icon: @Composable () -> Unit
) {
    Box(modifier.size(48.dp).clip(CircleShape).clickable(onClickLabel = label, onClick = click)
        .padding(2.dp).background(background, CircleShape)
        .border(0.8.dp, tint.copy(alpha = .09f), CircleShape)
        .then(Modifier.actionLabel(label)), contentAlignment = Alignment.Center) {
        CompositionLocalProvider(LocalContentColor provides tint) { icon() }
    }
}

@Composable
internal fun Chevron(right: Boolean, color: Color = LocalContentColor.current) {
    Canvas(Modifier.size(24.dp)) {
        val a = if (right) .38f else .62f
        val b = 1f - a
        val p = Path().apply {
            moveTo(size.width * a, size.height * .19f)
            lineTo(size.width * b, size.height * .5f)
            lineTo(size.width * a, size.height * .81f)
        }
        drawPath(p, color, style = Stroke(2.5.dp.toPx(), cap = StrokeCap.Round,
            join = androidx.compose.ui.graphics.StrokeJoin.Round))
    }
}

@Composable
internal fun ShelfMark(modifier: Modifier = Modifier.size(24.dp), tint: Color = LocalContentColor.current) {
    val detail = tones.surface.copy(alpha = .87f)
    Canvas(modifier) {
        val u = size.minDimension / 24f
        val corner = CornerRadius(1.35f * u)
        drawRoundRect(tint, Offset(u, 3*u), Size(5*u, 18*u), corner)
        drawRoundRect(tint, Offset(7.5f*u, 6*u), Size(6*u, 15*u), corner)
        drawLine(detail, Offset(9*u, 10*u), Offset(12*u, 10*u), 1.4f*u)
        drawLine(detail, Offset(9*u, 17*u), Offset(12*u, 17*u), 1.4f*u)
        rotate(-11f, Offset(18.5f*u, 12*u)) {
            drawRoundRect(tint, Offset(16*u, 2.5f*u), Size(5*u, 18.5f*u), corner)
        }
    }
}

@Composable
internal fun Compass(tint: Color) {
    val contrast = tones.surface
    Canvas(Modifier.size(24.dp)) {
        val u = size.minDimension / 24f
        drawCircle(tint, radius = 10.5f*u)
        val needle = Path().apply {
            moveTo(18*u, 6*u)
            lineTo(14*u, 14*u)
            lineTo(6*u, 18*u)
            lineTo(10*u, 10*u)
            close()
        }
        drawPath(needle, contrast)
        drawCircle(tint, radius = 1.25f*u)
    }
}

@Composable
internal fun OpenBook(tint: Color = LocalContentColor.current) {
    Canvas(Modifier.size(22.dp)) {
        val u = size.width / 24
        val p = Path().apply {
            moveTo(1*u, 4*u)
            quadraticTo(6*u, 2*u, 11*u, 5*u)
            lineTo(11*u, 21*u)
            quadraticTo(6*u, 17*u, 1*u, 19*u)
            close()
            moveTo(23*u, 4*u)
            quadraticTo(18*u, 2*u, 13*u, 5*u)
            lineTo(13*u, 21*u)
            quadraticTo(18*u, 17*u, 23*u, 19*u)
            close()
        }
        drawPath(p, tint)
    }
}

@Composable
internal fun SearchBox(
    text: String, placeholder: String, change: (String) -> Unit,
    submit: () -> Unit = {}
) {
    val focus = LocalFocusManager.current
    BasicTextField(
        value = text, onValueChange = { change(it.take(512)) }, singleLine = true,
        textStyle = LocalTextStyle.current.copy(color = tones.onSurface, fontSize = 16.sp),
        cursorBrush = SolidColor(tones.primary),
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
        keyboardActions = KeyboardActions(onSearch = { focus.clearFocus(); submit() }),
        modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)
            .background(tones.surfaceVariant, RoundedCornerShape(16.dp)),
        decorationBox = { input ->
            Row(Modifier.padding(start = 14.dp).heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Default.Search, null, tint = tones.onSurfaceVariant)
                Spacer(Modifier.width(8.dp))
                Box(Modifier.weight(1f)) {
                    if (text.isEmpty()) Text(placeholder, color = tones.onSurfaceVariant, fontSize = 16.sp, maxLines = 1)
                    input()
                }
                if (text.isNotEmpty()) IconButton(onClick = { change(""); focus.clearFocus() }) {
                    Icon(Icons.Default.Close, "清空搜索", Modifier.size(20.dp))
                }
            }
        }
    )
}

@Composable
internal fun Message(text: String, button: String, click: () -> Unit) {
    Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 28.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(text, color = tones.onSurfaceVariant, textAlign = TextAlign.Center, lineHeight = 23.sp)
        TextButton(onClick = click, modifier = Modifier.heightIn(min = 48.dp)) { Text(button) }
    }
}

@Composable
internal fun Primary(label: String, click: () -> Unit, modifier: Modifier = Modifier,
                     icon: @Composable () -> Unit = {}) {
    Button(onClick = click, shape = CircleShape, modifier = modifier.heightIn(min = 54.dp),
        colors = ButtonDefaults.buttonColors(containerColor = Berry, contentColor = Color.White)) {
        icon()
        Text(label, fontWeight = FontWeight.SemiBold, fontSize = 16.sp,
            maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

internal data class Picture(val bitmap: Bitmap? = null, val error: String? = null)

@Composable
internal fun picture(
    images: Images, volume: Volume, index: Int, kind: Artwork, retry: Int = 0
): Picture {
    val cover=volume.book.cover.takeIf { kind==Artwork.Cover }
    var state by remember(volume.book.id, index, kind, retry,cover) {
        mutableStateOf(Picture(if(kind==Artwork.Cover) images.peekCover(volume.book) else null))
    }
    LaunchedEffect(volume.book.id, index, kind, retry,cover) {
        if(state.bitmap!=null) return@LaunchedEffect
        state = try {
            Picture(images.get(volume, index, kind))
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Picture(error = e.explain("图片加载失败，请检查文件或网络"))
        }
    }
    return state
}

@Composable
internal fun Poster(
    images: Images, volume: Volume, modifier: Modifier, index: Int = 0, kind: Artwork = Artwork.Cover,
    radius: Int = 10, scale: ContentScale = ContentScale.Crop
) {
    val shape = RoundedCornerShape(radius.dp)
    val cover = volume.book.notes.coverPage
    val custom = cover in 1..volume.book.count && kind in setOf(Artwork.Cover, Artwork.Hero) &&
        (!volume.book.online || volume.pages.isNotEmpty())
    val photo = if (custom) picture(images,volume,
            if (CorePage.available) CorePage.cover(volume.book.count,cover) else cover-1,if(kind == Artwork.Hero) Artwork.Reader else Artwork.Preview)
        else picture(images, volume, index, kind)
    Box(modifier.clip(shape).background(tones.surfaceVariant)
        .border(.7.dp, tones.onSurface.copy(alpha = .075f), shape),
        contentAlignment = Alignment.Center) {
        when {
            photo.bitmap != null -> Image(photo.bitmap.asImageBitmap(), null, Modifier.fillMaxSize(), contentScale = scale)
            photo.error != null -> OpenBook(tones.onSurfaceVariant)
            kind == Artwork.Hero -> CircularProgressIndicator(Modifier.size(26.dp), strokeWidth = 2.dp)
        }
    }
}

@Composable
internal fun ProgressLine(book: Book, modifier: Modifier = Modifier) {
    val color = tones.onSurface
    Canvas(modifier.fillMaxWidth().height(4.dp)) {
        drawRoundRect(color.copy(.10f), cornerRadius = CornerRadius(size.height / 2))
        drawRoundRect(Coral, size = Size(size.width * book.progress, size.height), cornerRadius = CornerRadius(size.height / 2))
    }
}
