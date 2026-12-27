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
    var section by rememberSaveable { mutableIntStateOf(0) }
    val focus = LocalFocusManager.current
    val tabs = key(model.displaySession) { rememberSaveableStateHolder() }
    val chooser = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { model.files.add(it) }
    fun pick() {
        focus.clearFocus()
        try {
            // Many providers identify CBZ as octet-stream or give it no MIME type at all.
            chooser.launch(arrayOf("*/*"))
        } catch (_: ActivityNotFoundException) {
            model.notify("无法打开文件选择器，请启用系统文件管理器")
        }
    }
    BackHandler(section != 0) { section = 0 }
    Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)) {
        Box(Modifier.weight(1f).fillMaxWidth()) {
            when {
                model.loadError != null -> Box(Modifier.fillMaxSize(), Alignment.Center) {
                    Message(model.loadError!!, "重试", model::reload)
                }
                model.books == null -> CircularProgressIndicator(Modifier.align(Alignment.Center))
                else -> tabs.SaveableStateProvider(section) {
                    when (section) {
                        1 -> Discovery(model, privacy, detail, read)
                        2 -> Manager(model, privacy, detail, read)
                        else -> Shelf(model, privacy, ::pick, detail, read)
                    }
                }
            }
        }
        if (!WindowInsets.isImeVisible) {
            Row(Modifier.align(Alignment.CenterHorizontally).padding(vertical = 9.dp)
                .widthIn(max = 390.dp).fillMaxWidth(.93f)
                .shadow(8.dp, CircleShape, ambientColor = Color.Black.copy(.13f), spotColor = Color.Black.copy(.12f))
                .background(tones.surface, CircleShape)
                .border(.8.dp, tones.outlineVariant, CircleShape).padding(4.dp)) {
                for (tab in 0..2) {
                    val selected = section == tab
                    val color = if (selected) tones.primary else tones.onSurface
                    Row(Modifier.weight(1f).clip(CircleShape)
                        .background(if (selected) tones.primaryContainer else Color.Transparent)
                        .selectable(selected, role = Role.Tab) { focus.clearFocus(); section = tab }
                        .heightIn(min = 50.dp), horizontalArrangement = Arrangement.spacedBy(7.dp, Alignment.CenterHorizontally),
                        verticalAlignment = Alignment.CenterVertically) {
                        when(tab) {
                            0 -> ShelfMark(tint = color)
                            1 -> Compass(color)
                            else -> Symbol(Glyph.User,color)
                        }
                        Text(listOf("书架","发现","我的")[tab], color = color, fontSize = 14.sp, fontWeight = FontWeight.Medium)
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
    val hidden = model.privacy.options.privateMode
    var filter by rememberSaveable { mutableIntStateOf(if (hidden) 0 else model.value("shelfTab",0..3)) }
    var sort by rememberSaveable { mutableIntStateOf(model.value("sort",0..3)) }
    var density by rememberSaveable { mutableIntStateOf(model.value("density",0..2,1)) }
    var presentation by rememberSaveable { mutableIntStateOf(model.value("presentation",0..1)) }
    var menu by remember { mutableStateOf(false) }
    var batch by remember { mutableStateOf<Set<String>?>(null) }
    var fold by rememberSaveable { mutableStateOf(model.preference("fold")!="0") }
    val offline=model.downloads.coverage
    val books = model.visibleBooks.filter { !it.online || offline[it.id]?.saved?.isNotEmpty()==true }
    val current = books.filter { it.inProgress && !it.notes.hidden }
        .sortedWith(compareByDescending<Book> { it.notes.pinned }.thenByDescending { it.opened }).foldVersions(fold)
    val matched = books.filter {
        it.matches(query) && when(filter) {
            1 -> it.inProgress
            2 -> it.page == 0
            3 -> it.page == it.count
            else -> true
        }
    }
    val shown = when (sort) {
        1 -> matched.sortedByDescending { it.opened }
        2 -> matched.sortedWith { a,b -> PageOrder.compare(a.title,b.title) }
        3 -> matched.sortedByDescending { it.count }
        else -> matched
    }.foldVersions(fold)
    val focus = LocalFocusManager.current
    val grid = rememberLazyGridState()
    BackHandler(query.isNotEmpty()) { query = ""; focus.clearFocus() }
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        PageHeading("书架") {
            PrivacyAction(model.privacy, privacy)
            RoundAction("导入作品", pick,background = Berry,tint = Color.White) {
                Icon(Icons.Default.Add, null, Modifier.size(26.dp))
            }
        }
        if (books.isEmpty()) {
            EmptyShelf(pick)
            return@Column
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.weight(1f)) { SearchBox(query, "搜索书架", { query = it; grid.requestScrollToItem(0) }) }
            Spacer(Modifier.width(6.dp))
            RoundAction("书架显示与管理", { focus.clearFocus(); menu = true }) { Symbol(Glyph.Tune) }
        }
        if (menu) AlertDialog(onDismissRequest = { menu = false },title = { Text("书架显示与管理") },text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                Hint("排列顺序")
                Choices(listOf("导入时间","最近阅读","书名","页数"),sort) {
                    sort = it; model.store("sort",it.toString()); grid.requestScrollToItem(0)
                }
                Hint("显示方式")
                Choices(listOf("封面","列表"),presentation) { presentation = it; model.store("presentation",it.toString()) }
                if (presentation == 0) Choices(listOf("大封面","标准","紧凑"),density) {
                    density = it; model.store("density",it.toString())
                }
                if(books.any {it.notes.group.isNotBlank()}) SwitchRow("折叠同一作品的版本",fold) {
                    fold=it;model.store("fold",if(it)"1" else "0")
                }
                if (shown.isNotEmpty()) {
                    ToolRow("随机读一本") { menu = false; detail(shown.random().id) }
                    if (!hidden) ToolRow("批量管理","标记进度、收藏、加入书单") { menu = false; batch = emptySet() }
                }
            }
        },confirmButton = { TextButton({ menu = false }) { Text("完成") } })
        batch?.let { initial -> BatchDialog(model,shown,initial) { batch = null } }
        if (hidden) {
            Text("隐私模式 · 本次阅读不保存进度", color = tones.primary, fontSize = 14.sp,
                modifier = Modifier.padding(top = 14.dp, bottom = 10.dp))
        } else Row(Modifier.fillMaxWidth().padding(top = 7.dp, bottom = 4.dp).heightIn(min = 48.dp)
            .padding(vertical = 4.dp).background(tones.surfaceVariant, CircleShape).padding(3.dp)) {
            filters.forEachIndexed { index, title ->
                val active = filter == index
                Box(Modifier.weight(1f).clip(CircleShape).background(if (active) tones.surface else Color.Transparent)
                    .selectable(active, role = Role.Tab) { filter = index; model.store("shelfTab",index.toString()); grid.requestScrollToItem(0); focus.clearFocus() }
                    .heightIn(min = 48.dp), contentAlignment = Alignment.Center) {
                    Text(title, fontSize = 14.sp, fontWeight = if (active) FontWeight.Bold else FontWeight.Normal,
                        color = if (active) tones.onSurface else tones.onSurfaceVariant, maxLines = 1)
                }
            }
        }
        val resume = query.isBlank() && filter == 0 && current.isNotEmpty()
        LazyVerticalGrid(
            columns = if (presentation == 1) GridCells.Fixed(1) else GridCells.Adaptive(listOf(128,96,73)[density].dp),
            state = grid,
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(top = 6.dp, bottom = 18.dp),
            horizontalArrangement = Arrangement.spacedBy(12.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp)
        ) {
            if (resume) {
                item("resume", span = { GridItemSpan(maxLineSpan) }) {
                    ContinueRow(model.images, current, read,detail)
                }
            }
            if (filter == 0 && query.isBlank()) {
                item("count", span = { GridItemSpan(maxLineSpan) }) { Section("本机作品", shown.size) }
            }
            if (shown.isEmpty()) {
                item("empty", span = { GridItemSpan(maxLineSpan) }) {
                    if (query.isNotBlank()) Message("没有找到匹配的作品", "清除搜索", { query = ""; focus.clearFocus() })
                    else Message("暂无“${filters[filter]}”作品", "查看全部", { filter = 0; model.store("shelfTab","0") })
                }
            }
            items(shown, key = { it.id }) { book ->
                val show = { focus.clearFocus(); detail(book.id) }
                if (presentation == 1) ShelfRow(model,book, click = show)
                else BookTile(model.images, book, hold = if(hidden) null else ({ batch = setOf(book.id) }), click = show)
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
        Text("可多选 CBZ、ZIP 或散图。\n导入后可以离线阅读，进度会自动保存。", fontSize = 15.sp,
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
internal fun ContinueRow(images: Images, books: List<Book>, read: (String, Int) -> Unit, detail: (String) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Section("继续阅读")
        BoxWithConstraints(Modifier.fillMaxWidth()) {
            val width = if (books.size == 1) maxWidth else maxWidth * .93f
            LazyRow(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                items(books, key = { it.id }) { book ->
                    val shape = RoundedCornerShape(21.dp)
                    Row(Modifier.width(width).clip(shape)
                        .background(Brush.linearGradient(listOf(tones.primaryContainer,
                            if (isSystemInDarkTheme()) Color(0xFF302029) else Color(0xFFFFF1E7))))
                        .clickable(onClickLabel = "继续阅读第 ${book.page} 页") { read(book.id, book.current) }
                        .padding(13.dp), horizontalArrangement = Arrangement.spacedBy(12.dp),
                        verticalAlignment = Alignment.CenterVertically) {
                        Poster(images, Volume(book), Modifier.width(69.dp).aspectRatio(.72f)
                            .clickable(onClickLabel = "作品详情") { detail(book.id) },
                            index = if (book.online) 0 else book.current-1,
                            kind = if (book.online) Artwork.Cover else Artwork.Preview, radius = 7)
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            Text((if (book.notes.pinned) "置顶 · " else "") + book.title, fontSize = 16.sp, lineHeight = 20.sp,
                                fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                            Text("第 ${book.page} 页 · 共 ${book.count} 页", fontSize = 13.sp, color = tones.onSurfaceVariant)
                            ProgressLine(book)
                        }
                        Box(Modifier.size(42.dp).background(Berry, CircleShape), contentAlignment = Alignment.Center) {
                            Icon(Icons.Default.PlayArrow, null, tint = Color.White, modifier = Modifier.size(25.dp))
                        }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun BookTile(images: Images, book: Book, hold: (() -> Unit)? = null, click: () -> Unit) {
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(13.dp)).combinedClickable(onClick = click, onLongClick = hold)) {
        Box {
            Poster(images, Volume(book), Modifier.fillMaxWidth().aspectRatio(.72f), radius = 13)
            if (book.notes.favorite || book.notes.later) {
                Box(Modifier.align(Alignment.TopEnd).padding(6.dp).size(25.dp)
                    .background(Color.Black.copy(.6f),CircleShape),contentAlignment=Alignment.Center) {
                    Symbol(if (book.notes.favorite) Glyph.Heart else Glyph.Time,Color.White,Modifier.size(15.dp),true)
                }
            }
            if (book.inProgress) ProgressLine(book, Modifier.align(Alignment.BottomCenter).padding(horizontal = 6.dp, vertical = 7.dp))
        }
        Spacer(Modifier.height(6.dp))
        Text(book.title, fontWeight = FontWeight.Medium, fontSize = 14.sp, lineHeight = 18.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
        Spacer(Modifier.height(2.dp))
        Text(book.label, fontSize = 12.sp, color = if (book.inProgress) tones.primary else tones.onSurfaceVariant)
    }
}
