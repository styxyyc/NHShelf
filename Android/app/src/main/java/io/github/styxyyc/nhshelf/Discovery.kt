package io.github.styxyyc.nhshelf

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

@Composable
internal fun GuestNotice(enter: () -> Unit) {
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 14.dp, vertical = 28.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
        Surface(shape = CircleShape, color = tones.primaryContainer) {
            Text("18+", color = tones.primary, modifier = Modifier.padding(horizontal = 20.dp, vertical = 10.dp),
                fontWeight = FontWeight.Bold, fontSize = 21.sp)
        }
        Spacer(Modifier.height(18.dp))
        Text("在线目录", fontWeight = FontWeight.Bold, fontSize = 24.sp)
        Spacer(Modifier.height(12.dp))
        Text("第三方站点 nHentai 可能包含成人内容。仅限年满 18 岁且达到当地法定年龄的用户访问有权阅读的作品。",
            color = tones.onSurfaceVariant, lineHeight = 24.sp, textAlign = TextAlign.Center, fontSize = 15.sp)
        Spacer(Modifier.height(12.dp))
        Text("访客模式无需登录。搜索词和图片请求会发送到站点，本机文件不会上传。阅读进度仅存于本机。",
            color = tones.onSurfaceVariant, lineHeight = 22.sp, textAlign = TextAlign.Center, fontSize = 14.sp)
        Spacer(Modifier.height(26.dp))
        Primary("已成年，以访客身份进入", enter, Modifier.fillMaxWidth())
    }
}

@Composable
internal fun Discovery(model: ShelfModel, privacy: () -> Unit, detail: (String) -> Unit, read: (String, Int) -> Unit) {
    var text by rememberSaveable { mutableStateOf(model.searchTerm) }
    val focus = LocalFocusManager.current
    val grid = rememberLazyGridState()
    val listing = model.listing
    val history = model.visibleBooks.filter { it.online }.sortedByDescending { it.opened }
    fun submit(page: Int = 1, term: String = text) {
        focus.clearFocus()
        val value = term.trim()
        val id = value.removePrefix("#").toIntOrNull()
        if (id != null && id > 0) detail("site-$id") else {
            grid.requestScrollToItem(0)
            model.search(value, page)
        }
    }
    val hasQuery = model.searchError != null || listing != null || model.searching
    BackHandler(hasQuery && model.guest) {
        model.clearSearch()
        text = ""
        focus.clearFocus()
    }
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        Header("发现", if (hasQuery && model.guest) { { model.clearSearch(); text = ""; focus.clearFocus() } } else null,
            start = { PrivacyAction(model.privacy, privacy) })
        if (!model.guest) {
            GuestNotice(model::enableGuest)
            return@Column
        }
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.weight(1f)) {
                SearchBox(text, "书名、关键词或编号", { text = it }) { submit() }
            }
            Spacer(Modifier.width(7.dp))
            RoundAction("搜索站点", { submit() }, background = Berry, tint = androidx.compose.ui.graphics.Color.White) {
                Icon(Icons.Default.Search, null)
            }
        }
        Spacer(Modifier.height(14.dp))
        when {
            model.searching -> Box(Modifier.fillMaxSize(), Alignment.Center) { CircularProgressIndicator() }
            model.searchError != null -> Message(model.searchError!!, "重试", { submit(model.requestedPage, model.searchTerm) })
            else -> LazyVerticalGrid(
                GridCells.Adaptive(96.dp), state = grid, modifier = Modifier.fillMaxSize(),
                horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(16.dp),
                contentPadding = PaddingValues(bottom = 20.dp)
            ) {
                if (listing == null) {
                    if (history.any { it.inProgress }) item(span = { GridItemSpan(maxLineSpan) }) {
                        ContinueRow(model.images, history.filter { it.inProgress }, read)
                    }
                    item(span = { GridItemSpan(maxLineSpan) }) {
                        OutlinedButton({ text = ""; submit(1, "") }, modifier = Modifier.fillMaxWidth().heightIn(min = 50.dp)) {
                            Text("查看最新上架", fontSize = 15.sp)
                        }
                    }
                    if (history.isNotEmpty()) {
                        item(span = { GridItemSpan(maxLineSpan) }) { Section("最近读过", history.size) }
                        items(history, key = { it.id }) { book -> BookTile(model.images, book) { detail(book.id) } }
                    } else item(span = { GridItemSpan(maxLineSpan) }) {
                        Text(if (model.privacy.options.privateMode) "隐私模式 · 已隐藏最近阅读" else "访客模式 · 在线阅读需要网络", color = tones.onSurfaceVariant, fontSize = 13.sp,
                            modifier = Modifier.fillMaxWidth(), textAlign = TextAlign.Center)
                    }
                } else {
                    item(span = { GridItemSpan(maxLineSpan) }) {
                        Row(Modifier.fillMaxWidth(), Arrangement.SpaceBetween, Alignment.CenterVertically) {
                            Section(if (model.searchTerm.isEmpty()) "最新上架" else "搜索结果")
                            Text("第 ${listing.page} / ${listing.pageCount} 页", fontSize = 13.sp, color = tones.onSurfaceVariant)
                        }
                    }
                    if (listing.books.isEmpty()) item(span = { GridItemSpan(maxLineSpan) }) {
                        Message("没有找到符合条件的作品", "清除搜索", { text = ""; model.clearSearch() })
                    }
                    items(listing.books, key = { it.id }) { item ->
                        val progress = history.firstOrNull { it.id == item.id }?.page ?: 0
                        BookTile(model.images, item.copy(page = minOf(progress, item.count))) { detail(item.id) }
                    }
                    if (listing.pageCount > 1) item(span = { GridItemSpan(maxLineSpan) }) {
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly) {
                            TextButton({ submit(listing.page - 1, model.searchTerm) }, enabled = listing.page > 1) { Text("上一页") }
                            TextButton({ submit(listing.page + 1, model.searchTerm) }, enabled = listing.page < listing.pageCount) { Text("下一页") }
                        }
                    }
                }
            }
        }
    }
}
