package io.github.styxyyc.nhshelf

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.text.style.TextOverflow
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


@OptIn(ExperimentalMaterial3Api::class,ExperimentalLayoutApi::class)
@Composable
internal fun Discovery(model: ShelfModel, privacy: () -> Unit, detail: (String) -> Unit, read: (String, Int) -> Unit) {
    val online=model.online
    var text by rememberSaveable {mutableStateOf(if(online.feed==Feed.Search)online.term else "")}
    var sheet by rememberSaveable {mutableStateOf("")}
    val focus=LocalFocusManager.current
    val grid=rememberLazyGridState()
    val listing=online.listing
    val all=model.visibleBooks
    val saved=remember(all){all.associateBy { it.id }}
    val history=all.filter { it.online && it.page>0 }.sortedByDescending { it.opened }
    fun search(term:String=text) {
        focus.clearFocus()
        val query=term.trim()
        val link=GalleryLink.parse(query)
        if(link!=null) {
            if(link.page!=null) read("site-${link.id}",link.page) else detail("site-${link.id}")
            return
        }
        grid.requestScrollToItem(0)
        text=query
        online.search(query)
    }
    fun open(feed:Feed) {
        grid.requestScrollToItem(0)
        focus.clearFocus()
        text=""
        online.search("",feed)
    }
    fun clear() {
        online.clear();focus.clearFocus();text=""
        grid.requestScrollToItem(0)
    }
    BackHandler(online.active && model.guest) {clear()}
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        if(online.active) Header(online.name,::clear) {
            RoundAction("筛选",{sheet="筛选"},tint=if(online.filter.active) tones.primary else tones.onSurface) {Symbol(Glyph.Tune)}
        } else PageHeading("发现") { PrivacyAction(model.privacy,privacy) }
        if(!model.guest) { GuestNotice(model::enableGuest);return@Column }
        Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically) {
            Box(Modifier.weight(1f)) {
                SearchBox(text,"书名、关键词、编号或链接",{text=it}) {search()}
            }
            Spacer(Modifier.width(7.dp))
            RoundAction("搜索站点",{search()},background=Berry,tint=Color.White) {Icon(Icons.Default.Search,null)}
        }
        Spacer(Modifier.height(12.dp))
        if (!online.active) {
            LazyVerticalGrid(GridCells.Adaptive(96.dp),state=grid,modifier=Modifier.fillMaxSize(),
                horizontalArrangement=Arrangement.spacedBy(12.dp),verticalArrangement=Arrangement.spacedBy(14.dp),
                contentPadding=PaddingValues(bottom=18.dp)) {
                item(span={GridItemSpan(maxLineSpan)}) {
                    Column(verticalArrangement=Arrangement.spacedBy(10.dp)) {
                        Row(horizontalArrangement=Arrangement.spacedBy(10.dp)) {
                            for (feed in listOf(Feed.Latest,Feed.Hot)) {
                                val hot=feed==Feed.Hot
                                val tint=if(hot) tones.primary else if(isSystemInDarkTheme()) Color(0xff91bbff) else Ocean
                                Row(Modifier.weight(1f).heightIn(min=71.dp).clip(RoundedCornerShape(20.dp))
                                    .background(Brush.linearGradient(listOf(tint.copy(.15f),tint.copy(.06f))))
                                    .clickable { open(feed) }.padding(horizontal=13.dp),verticalAlignment=Alignment.CenterVertically,
                                    horizontalArrangement=Arrangement.spacedBy(9.dp)) {
                                    Symbol(if(hot) Glyph.Sun else Glyph.Layers,tint,Modifier.size(25.dp))
                                    Text(feed.label,fontWeight=FontWeight.SemiBold,fontSize=16.sp)
                                }
                            }
                        }
                        Row(Modifier.fillMaxWidth().background(tones.surfaceVariant,RoundedCornerShape(17.dp))) {
                            listOf(Feed.Day,Feed.Week,Feed.Month,Feed.All).forEach { item ->
                                TextButton({open(item)},Modifier.weight(1f).heightIn(min=52.dp)) {
                                    Text(item.label,color=tones.onSurface,fontWeight=FontWeight.SemiBold)
                                }
                            }
                        }
                        Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(8.dp)) {
                            OutlinedButton({sheet="标签"},Modifier.weight(1f).heightIn(min=48.dp)) {
                                Symbol(Glyph.Grid,modifier=Modifier.size(18.dp)); Spacer(Modifier.width(7.dp));Text("标签目录")
                            }
                            if(!online.isPrivate) OutlinedButton({sheet="关注"},Modifier.weight(1f).heightIn(min=48.dp)) {
                                Symbol(Glyph.Heart,modifier=Modifier.size(18.dp));Spacer(Modifier.width(7.dp));Text("我的关注")
                            }
                        }
                        if(!online.isPrivate && online.recent.isNotEmpty()) {
                            Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically,
                                horizontalArrangement=Arrangement.SpaceBetween) {
                                Section("最近搜索")
                                TextButton(online::clearRecent) {Text("清除")}
                            }
                            Row(Modifier.horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(8.dp)) {
                                for(keyword in online.recent) AssistChip({search(keyword)},{Text(keyword.take(24),maxLines=1)})
                            }
                        }
                    }
                }
                val ongoing=history.filter { it.inProgress && !it.notes.hidden }.sortedByDescending {it.notes.pinned}
                if (ongoing.isNotEmpty()) item(span={GridItemSpan(maxLineSpan)}) {
                    ContinueRow(model.images,ongoing,read,detail)
                }
                if (history.isNotEmpty()) {
                    item(span={GridItemSpan(maxLineSpan)}) {Section("最近读过",history.size)}
                    items(history,key={it.id}) { b->BookTile(model.images,b) {detail(b.id)} }
                } else item(span={GridItemSpan(maxLineSpan)}) {
                    Hint(if (online.isPrivate) "隐私模式 · 已隐藏最近阅读" else "在线内容由第三方站点提供，需要可用的网络连接。")
                }
            }
        } else if (listing==null) {
            if(online.loading) Box(Modifier.fillMaxSize(),Alignment.Center) {
                Column(horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.spacedBy(12.dp)) {
                    CircularProgressIndicator();Hint(online.queue);TextButton({clear()}) {Text("取消")}
                }
            } else Message(online.error ?: "没有找到匹配的作品","重试",online::retry)
        } else {
            val results=remember(listing,online.filter,online.blocked,saved) {
                listing.books.filter {online.filter.accepts(it,saved[it.id],online.blocked)}
            }
            PullToRefreshBox(isRefreshing=online.loading && listing.page==1 && !grid.canScrollBackward,
                onRefresh=online::refresh,modifier=Modifier.fillMaxSize()) {
                LazyVerticalGrid(GridCells.Adaptive(96.dp),state=grid,modifier=Modifier.fillMaxSize(),
                    horizontalArrangement=Arrangement.spacedBy(12.dp),verticalArrangement=Arrangement.spacedBy(14.dp),
                    contentPadding=PaddingValues(bottom=18.dp)) {
                    item(span={GridItemSpan(maxLineSpan)}) {
                        Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically) {
                            Text("${results.size} 部  ·  第 ${listing.page}/${listing.pageCount} 页",
                                Modifier.weight(1f),fontSize=14.sp,color=tones.onSurfaceVariant)
                            if(!online.isPrivate && online.feed !in listOf(Feed.Follow,Feed.Favorites)) {
                                TextButton({sheet="关注条件"}) { Text("关注条件") }
                            }
                            TextButton(online::refresh) {Text("刷新")}
                        }
                    }
                    if(results.isEmpty()) item(span={GridItemSpan(maxLineSpan)}) {
                        Message("本页暂无符合条件的作品","调整筛选",{sheet="筛选"})
                    }
                    items(results,key={it.id}) { item ->
                        val progress=saved[item.id]
                        Box {
                            BookTile(model.images,item.copy(page=minOf(progress?.page ?: 0,item.count),notes=progress?.notes ?: Notes())) {
                                detail(item.id)
                            }
                            val badge=when {
                                online.feed.ranked -> listing.ranks[item.id]?.let {"#$it"}
                                online.feed==Feed.Follow && item.id in online.updates -> "新"
                                else -> null
                            }
                            if(badge!=null) Text(badge,color=Color.White,fontWeight=FontWeight.SemiBold,
                                modifier=Modifier.background(Berry,RoundedCornerShape(topStart=12.dp,bottomEnd=12.dp))
                                    .padding(horizontal=9.dp,vertical=4.dp),fontSize=13.sp)
                        }
                    }
                    item(span={GridItemSpan(maxLineSpan)}) {
                        Column(Modifier.fillMaxWidth(),horizontalAlignment=Alignment.CenterHorizontally) {
                            when {
                                online.error!=null -> Message(online.error!!,"重试",online::retry)
                                online.loading -> Hint(online.queue)
                                listing.page<listing.pageCount -> {
                                    if(results.isNotEmpty()) LaunchedEffect(listing.page) {
                                        if(grid.firstVisibleItemIndex>0) online.next()
                                    }
                                    TextButton(online::next){Text("下一页")}
                                }
                                results.isNotEmpty() -> Hint("已显示全部结果")
                            }
                        }
                    }
                }
            }
        }
    }
    if(sheet.isNotEmpty()) BrowseSheet(model,sheet) {sheet="";grid.requestScrollToItem(0)}
}
