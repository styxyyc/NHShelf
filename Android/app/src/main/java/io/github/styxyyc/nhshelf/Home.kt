package io.github.styxyyc.nhshelf

import android.content.ActivityNotFoundException
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.*
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun Home(model: ShelfModel, privacy: () -> Unit, detail: (String) -> Unit, read: (String, Int) -> Unit) {
    var online by rememberSaveable { mutableStateOf(false) }
    val focus = LocalFocusManager.current
    val tabs = key(model.displaySession) { rememberSaveableStateHolder() }
    val chooser = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument(), model::importFile)
    fun pick() {
        focus.clearFocus()
        try {
            // Many providers identify CBZ as octet-stream or give it no MIME type at all.
            chooser.launch(arrayOf("*/*"))
        } catch (_: ActivityNotFoundException) {
            model.notify("无法打开文件选择器，请启用系统文件管理器")
        }
    }
    BackHandler(online) { online = false }
    Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)) {
        Box(Modifier.weight(1f).fillMaxWidth()) {
            when {
                model.loadError != null -> Box(Modifier.fillMaxSize(), Alignment.Center) {
                    Message(model.loadError!!, "重试", model::reload)
                }
                model.books == null -> CircularProgressIndicator(Modifier.align(Alignment.Center))
                else -> tabs.SaveableStateProvider(online) {
                    if (online) Discovery(model, privacy, detail, read)
                    else Shelf(model, privacy, ::pick, detail, read)
                }
            }
        }
        if (!WindowInsets.isImeVisible) {
            Row(Modifier.align(Alignment.CenterHorizontally).padding(vertical = 9.dp)
                .widthIn(max = 284.dp).fillMaxWidth(.78f)
                .shadow(8.dp, CircleShape, ambientColor = Color.Black.copy(.13f), spotColor = Color.Black.copy(.12f))
                .background(tones.surface, CircleShape)
                .border(.8.dp, tones.outlineVariant, CircleShape).padding(4.dp)) {
                for (tab in listOf(false, true)) {
                    val selected = online == tab
                    val color = if (selected) tones.primary else tones.onSurface
                    Row(Modifier.weight(1f).clip(CircleShape)
                        .background(if (selected) tones.primaryContainer else Color.Transparent)
                        .selectable(selected, role = Role.Tab) { focus.clearFocus(); online = tab }
                        .heightIn(min = 50.dp), horizontalArrangement = Arrangement.spacedBy(7.dp, Alignment.CenterHorizontally),
                        verticalAlignment = Alignment.CenterVertically) {
                        if (tab) Compass(color) else ShelfMark(tint = color)
                        Text(if (tab) "发现" else "书架", color = color, fontSize = 14.sp, fontWeight = FontWeight.Medium)
                    }
                }
            }
        }
    }
}

private val filters = listOf("全部", "在读", "未读", "已读完")

@Composable
private fun Shelf(model: ShelfModel, privacy: () -> Unit, pick: () -> Unit, detail: (String) -> Unit, read: (String, Int) -> Unit) {
    var query by rememberSaveable { mutableStateOf("") }
    var filter by rememberSaveable { mutableIntStateOf(0) }
    val hidden = model.privacy.options.privateMode
    val books = model.visibleBooks.filterNot { it.online }
    val current = books.filter { it.inProgress }.sortedByDescending { it.opened }
    val shown = when (filter) {
        1 -> current
        2 -> books.filter { it.page == 0 }
        3 -> books.filter { it.page == it.count }
        else -> books
    }.filter { it.matches(query) }
    val focus = LocalFocusManager.current
    val grid = rememberLazyGridState()
    BackHandler(query.isNotEmpty()) { query = ""; focus.clearFocus() }
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        Header("书架", start = { PrivacyAction(model.privacy, privacy) }) {
            RoundAction("导入作品", pick) { Icon(Icons.Default.Add, null, Modifier.size(25.dp)) }
        }
        if (books.isEmpty()) {
            EmptyShelf(pick)
            return@Column
        }
        SearchBox(query, "搜索书架", { query = it; grid.requestScrollToItem(0) })
        if (hidden) {
            Text("隐私模式 · 本次阅读不保存进度", color = tones.primary, fontSize = 14.sp,
                modifier = Modifier.padding(top = 14.dp, bottom = 10.dp))
        } else Row(Modifier.fillMaxWidth().padding(top = 7.dp, bottom = 4.dp).heightIn(min = 48.dp)
            .padding(vertical = 4.dp).background(tones.surfaceVariant, CircleShape).padding(3.dp)) {
            filters.forEachIndexed { index, title ->
                val active = filter == index
                Box(Modifier.weight(1f).clip(CircleShape).background(if (active) tones.surface else Color.Transparent)
                    .selectable(active, role = Role.Tab) { filter = index; grid.requestScrollToItem(0); focus.clearFocus() }
                    .heightIn(min = 48.dp), contentAlignment = Alignment.Center) {
                    Text(title, fontSize = 14.sp, fontWeight = if (active) FontWeight.Bold else FontWeight.Normal,
                        color = if (active) tones.onSurface else tones.onSurfaceVariant, maxLines = 1)
                }
            }
        }
        val resume = query.isBlank() && filter == 0 && current.isNotEmpty()
        LazyVerticalGrid(
            columns = GridCells.Adaptive(96.dp),
            state = grid,
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(top = 6.dp, bottom = 18.dp),
            horizontalArrangement = Arrangement.spacedBy(12.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp)
        ) {
            if (resume) {
                item("resume", span = { GridItemSpan(maxLineSpan) }) {
                    ContinueRow(model.images, current, read)
                }
            }
            if (filter == 0 && query.isBlank()) {
                item("count", span = { GridItemSpan(maxLineSpan) }) { Section("本机作品", books.size) }
            }
            if (shown.isEmpty()) {
                item("empty", span = { GridItemSpan(maxLineSpan) }) {
                    if (query.isNotBlank()) Message("没有找到匹配的书名", "清除搜索", { query = ""; focus.clearFocus() })
                    else Message("暂无“${filters[filter]}”作品", "查看全部", { filter = 0 })
                }
            }
            items(shown, key = { it.id }) { book ->
                BookTile(model.images, book) { focus.clearFocus(); detail(book.id) }
            }
        }
    }
}

@Composable
internal fun Section(title: String, count: Int? = null) {
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(title, fontSize = 20.sp, fontWeight = FontWeight.Bold)
        if (count != null) Text(count.toString(), fontSize = 14.sp, color = tones.onSurfaceVariant)
    }
}

@Composable
private fun EmptyShelf(pick: () -> Unit) {
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(20.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
        Box(Modifier.size(124.dp).background(
            Brush.radialGradient(listOf(tones.primaryContainer, tones.primaryContainer.copy(alpha = .35f))), CircleShape),
            contentAlignment = Alignment.Center) { ShelfMark(Modifier.size(60.dp), tones.primary) }
        Spacer(Modifier.height(26.dp))
        Text("把第一本漫画放上书架", fontSize = 22.sp, fontWeight = FontWeight.Bold,
            textAlign = TextAlign.Center)
        Spacer(Modifier.height(10.dp))
        Text("从手机选择 CBZ 或图片 ZIP。\n导入后可以离线阅读，进度会自动保存。", fontSize = 15.sp,
            lineHeight = 24.sp, color = tones.onSurfaceVariant, textAlign = TextAlign.Center)
        Spacer(Modifier.height(26.dp))
        Primary("导入文件", pick, Modifier.widthIn(min = 192.dp)) {
            Icon(Icons.Default.Add, null)
            Spacer(Modifier.width(6.dp))
        }
        Spacer(Modifier.height(42.dp))
    }
}

@Composable
internal fun ContinueRow(images: Images, books: List<Book>, read: (String, Int) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Section("继续阅读")
        BoxWithConstraints(Modifier.fillMaxWidth()) {
            val width = if (books.size == 1) maxWidth else maxWidth * .93f
            LazyRow(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                items(books, key = { it.id }) { book ->
                    val shape = RoundedCornerShape(21.dp)
                    Row(Modifier.width(width).clip(shape)
                        .background(Brush.horizontalGradient(listOf(tones.primaryContainer, tones.surfaceVariant)))
                        .clickable(onClickLabel = "继续阅读第 ${book.page} 页") { read(book.id, book.current) }
                        .padding(13.dp), horizontalArrangement = Arrangement.spacedBy(12.dp),
                        verticalAlignment = Alignment.CenterVertically) {
                        Poster(images, Volume(book), Modifier.width(64.dp).aspectRatio(.72f), radius = 7)
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            Text(book.title, fontSize = 16.sp, lineHeight = 20.sp,
                                fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                            Text("第 ${book.page} 页 · 共 ${book.count} 页", fontSize = 13.sp, color = tones.onSurfaceVariant)
                            ProgressLine(book)
                        }
                        Box(Modifier.size(38.dp).background(Berry, CircleShape), contentAlignment = Alignment.Center) {
                            Icon(Icons.Default.PlayArrow, null, tint = Color.White, modifier = Modifier.size(25.dp))
                        }
                    }
                }
            }
        }
    }
}

@Composable
internal fun BookTile(images: Images, book: Book, click: () -> Unit) {
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).clickable(onClick = click)) {
        Box {
            Poster(images, Volume(book), Modifier.fillMaxWidth().aspectRatio(.72f))
            if (book.inProgress) ProgressLine(book, Modifier.align(Alignment.BottomCenter).padding(horizontal = 6.dp, vertical = 7.dp))
        }
        Spacer(Modifier.height(6.dp))
        Text(book.title, fontSize = 14.sp, lineHeight = 18.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
        Spacer(Modifier.height(2.dp))
        Text(book.label, fontSize = 12.sp, color = if (book.inProgress) tones.primary else tones.onSurfaceVariant)
    }
}
