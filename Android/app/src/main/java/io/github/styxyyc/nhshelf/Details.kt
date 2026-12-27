package io.github.styxyyc.nhshelf

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

@Composable
internal fun Details(model: ShelfModel, volume: Volume, back: () -> Unit, read: (Int, Opening) -> Unit) {
    val book = volume.book
    var all by rememberSaveable { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    var confirm by remember { mutableStateOf(false) }
    val hidden = model.privacy.options.privateMode
    val noHistory = model.privacy.options.skipHistory
    val removable = !book.online || (!hidden && book.page > 0)
    val remove = if (book.online) "清除阅读记录" else "从书架移除"
    Column(Modifier.fillMaxSize().safeDrawingPadding().padding(horizontal = 16.dp)) {
        Header("", back) {
            if (removable || !noHistory) {
                RoundAction("更多操作", { menu = true }) { Icon(Icons.Default.MoreVert, null) }
                DropdownMenu(menu, onDismissRequest = { menu = false }) {
                    if (!noHistory) DropdownMenuItem(text = { Text("无痕阅读") }, leadingIcon = { PrivateIcon() },
                        onClick = { menu = false; read(if (book.inProgress) book.page else 1, Opening.Private) })
                    if (book.page > 0) DropdownMenuItem(text = { Text("从第一页阅读") },
                        onClick = { menu = false; read(1, Opening.Normal) })
                    if (removable) DropdownMenuItem(text = { Text(remove, color = tones.error) },
                        onClick = { menu = false; confirm = true })
                }
            }
        }
        LazyVerticalGrid(
            GridCells.Adaptive(94.dp), horizontalArrangement = Arrangement.spacedBy(11.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(top = 6.dp, bottom = 32.dp)
        ) {
            item(span = { GridItemSpan(maxLineSpan) }) {
                Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                    Poster(model.images, volume, Modifier.widthIn(max = 384.dp).fillMaxWidth(.54f)
                        .aspectRatio(.72f).shadow(11.dp, RoundedCornerShape(13.dp),
                            ambientColor = Color.Black.copy(.18f), spotColor = Color.Black.copy(.2f)),
                        kind = Artwork.Hero, radius = 13)
                    Spacer(Modifier.height(20.dp))
                    Text(book.title, fontWeight = FontWeight.Bold, fontSize = 22.sp, lineHeight = 28.sp,
                        textAlign = TextAlign.Center, maxLines = 4, overflow = TextOverflow.Ellipsis)
                    if (book.subtitle.isNotBlank()) {
                        Spacer(Modifier.height(5.dp))
                        Text(book.subtitle, color = tones.onSurfaceVariant, fontSize = 15.sp,
                            lineHeight = 20.sp, maxLines = 2, textAlign = TextAlign.Center, overflow = TextOverflow.Ellipsis)
                    }
                    Spacer(Modifier.height(6.dp))
                    val source = if (book.online) "在线 · #${book.id.substringAfter('-')}" else "本机"
                    Text("$source  ·  ${book.count} 页", fontSize = 14.sp, color = tones.onSurfaceVariant)
                    Spacer(Modifier.height(14.dp))
                    val label = when {
                        noHistory && book.inProgress -> "无痕阅读  ·  第 ${book.page} 页"
                        noHistory -> "无痕阅读"
                        book.inProgress -> "继续阅读  ·  第 ${book.page} 页"
                        book.page == 0 -> "开始阅读"
                        else -> "重新阅读"
                    }
                    Primary(label, { read(if (book.inProgress) book.page else 1, Opening.Normal) }, Modifier.widthIn(max = 420.dp).fillMaxWidth()) {
                        if (noHistory) PrivateIcon() else OpenBook()
                        Spacer(Modifier.width(10.dp))
                    }
                    if (book.page > 0) {
                        Spacer(Modifier.height(12.dp))
                        ProgressLine(book, Modifier.widthIn(max = 420.dp))
                    }
                }
            }
            item(span = { GridItemSpan(maxLineSpan) }) {
                Row(Modifier.fillMaxWidth().heightIn(min = 48.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) {
                    Section("选页试读")
                    if (book.count > 6) TextButton({ all = !all }) { Text(if (all) "收起" else "展开全部") }
                }
            }
            items(if (all) book.count else minOf(6, book.count)) { index ->
                val shape = RoundedCornerShape(9.dp)
                Box(Modifier.fillMaxWidth().aspectRatio(.72f).clip(shape)
                    .clickable { read(index + 1, Opening.Preview) }.actionLabel("试读第 ${index + 1} 页")) {
                    Poster(model.images, volume, Modifier.fillMaxSize(), index, Artwork.Preview, 9)
                    Text((index + 1).toString(), color = Color.White, fontSize = 12.sp,
                        modifier = Modifier.align(Alignment.BottomStart).padding(6.dp)
                            .background(Color.Black.copy(.6f), CircleShape).padding(horizontal = 8.dp, vertical = 2.dp))
                }
            }
        }
    }
    if (confirm) {
        AlertDialog(onDismissRequest = { confirm = false },
            title = { Text("$remove？") },
            text = { Text(if (book.online) "将清除这本作品在本机的阅读进度。" else "将删除应用内的副本和进度，文件管理器中的原文件会保留。") },
            confirmButton = { TextButton({ confirm = false; model.remove(book, back) }) { Text("确认", color = tones.error) } },
            dismissButton = { TextButton({ confirm = false }) { Text("取消") } })
    }
}
