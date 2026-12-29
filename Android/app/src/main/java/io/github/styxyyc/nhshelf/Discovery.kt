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

@OptIn(ExperimentalMaterial3Api::class,ExperimentalLayoutApi::class)
@Composable
internal fun Discovery(model: ShelfModel, privacy: () -> Unit, detail: (String) -> Unit, read: (String, Int) -> Unit,
                       grid:LazyGridState=rememberLazyGridState()) {
    val online=model.online
    var text by rememberSaveable {mutableStateOf(if(online.feed==Feed.Search)online.term else "")}
    var sheet by rememberSaveable {mutableStateOf("")}
    val focus=LocalFocusManager.current
    val listing=online.listing
    val all=model.visibleBooks
    val saved=remember(all){all.associateBy { it.id }}
    val history=all.filter{it.inProgress && !it.notes.hidden}.sortedByDescending{it.opened}.sortedByDescending{it.notes.pinned}
    val main=online.feed in listOf(Feed.Latest,Feed.Hot,Feed.Follow)
    var list by rememberSaveable{mutableStateOf(false)}
    var searching by rememberSaveable{mutableStateOf(false)}
    LaunchedEffect(online.active){if(!online.active)online.search("")}
    fun search(term:String=text) {
        focus.clearFocus()
        val query=term.trim()
        val link=GalleryLink.parse(query)
        if(link!=null && !model.demo) {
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
    fun clear(){searching=false;text="";open(Feed.Latest)}
    BackHandler(!main || searching){clear()}
    Column(Modifier.fillMaxSize().padding(horizontal=16.dp)){
        if(main && !searching) Header("发现",start={
            Row {
                RoundAction("标签目录",{sheet="标签"}){Symbol(Glyph.Tag)}
                RoundAction("排行榜",{open(Feed.Day)},tint=tones.primary){Symbol(Glyph.Trophy,filled=true)}
            }
        }){
            Row{
                RoundAction("筛选",{sheet="筛选"}){Symbol(Glyph.Tune)}
                RoundAction("搜索",{searching=true}){Icon(Icons.Default.Search,null)}
            }
        } else Header(if(searching)"搜索" else if(online.feed.ranked)"排行榜" else online.name,::clear){
            RoundAction("筛选",{sheet="筛选"}){Symbol(Glyph.Tune)}
        }
        if(searching) {
            SearchBox(text,if(BuildConfig.DEBUG && model.demo)"搜索演示作品" else "标题、关键词、编号或链接",{text=it}){search()}
            if(!online.isPrivate && text.isEmpty())Row(Modifier.horizontalScroll(rememberScrollState())){
                online.recent.forEach{q->TextButton({search(q)}){Text(q)}}
            }
        }
        if(listing==null){
            if(main && history.isNotEmpty())ContinueRow(model,history.take(8),read,detail)
            if(online.loading) Box(Modifier.fillMaxSize(),Alignment.Center) {
                Column(horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.spacedBy(12.dp)) {
                    CircularProgressIndicator();Hint(online.queue);TextButton({clear()}) {Text("取消")}
                }
            } else if(online.error!=null) {
                Column(Modifier.fillMaxWidth(),horizontalAlignment=Alignment.CenterHorizontally) {
                    Text(online.error.orEmpty(),Modifier.padding(16.dp))
                    Row(verticalAlignment=Alignment.CenterVertically) {
                        FilledTonalButton(onClick=online::retry) { Text("重试") }
                        NetworkCheck(model)
                    }
                }
            } else Message("没有找到匹配的作品","重试",online::retry)
        } else {
            val results=remember(listing,online.filter,online.blocked,saved) {
                DiscoveryCore.filter(listing.books,saved,online.filter,online.blocked)
            }
            PrefetchCovers(model.images,grid,results,if(list) 1 else model.coverColumns,model::canWarmBrowse) {
                if(online.listing===listing && online.error==null && !online.filter.active && !online.isPrivate)
                    online.next()
            }
            PullToRefreshBox(isRefreshing=online.loading && listing.page==1 && !grid.canScrollBackward,
                onRefresh=online::refresh,modifier=Modifier.fillMaxSize()) {
                LazyVerticalGrid(if(list)GridCells.Fixed(1) else GridCells.Fixed(model.coverColumns),state=grid,modifier=Modifier.fillMaxSize(),
                    horizontalArrangement=Arrangement.spacedBy(12.dp),verticalArrangement=Arrangement.spacedBy(10.dp),
                    contentPadding=PaddingValues(bottom=18.dp)) {
                    if(main && !searching && history.isNotEmpty())item(span={GridItemSpan(maxLineSpan)}){
                        ContinueRow(model,history.take(8),read,detail)
                    }
                    item(span={GridItemSpan(maxLineSpan)}) {
                        Row(verticalAlignment=Alignment.CenterVertically){
                            val feeds=if(main) listOf(Feed.Latest,Feed.Hot)+if(online.subscriptions.isNotEmpty()&&!online.isPrivate)listOf(Feed.Follow) else emptyList()
                                else if(online.feed.ranked)listOf(Feed.Day,Feed.Week,Feed.Month,Feed.All) else emptyList()
                            Box(Modifier.weight(1f)){
                                if(feeds.isNotEmpty())Segments(feeds.map{if(it==Feed.Follow)"关注" else it.label},feeds.indexOf(online.feed)){open(feeds[it])}
                                else Hint("${results.size} 本")
                            }
                            if(!main && !online.isPrivate)TextButton({sheet="关注条件"}){Text("关注")}
                            if(online.feed==Feed.Follow)TextButton({sheet="关注"}){Text("管理")}
                            RoundAction("切换显示",{list=!list}){Symbol(if(list)Glyph.List else Glyph.Grid)}
                        }
                    }
                    if(results.isEmpty()) item(span={GridItemSpan(maxLineSpan)}) {
                        Message("本页暂无符合条件的作品","调整筛选",{sheet="筛选"})
                    }
                    items(results,key={it.id}) { item ->
                        val progress=saved[item.id]
                        Box {
                            if(list)ShelfRow(model,progress?:item){detail(item.id)} else BookTile(model.images,item.copy(page=minOf(progress?.page ?: 0,item.count),notes=progress?.notes ?: Notes()),favorite={model.annotate(progress?:item){it.copy(favorite=!it.favorite)}}) {
                                detail(item.id)
                            }
                            val badge=when {
                                online.feed.ranked && online.feed!=Feed.Hot -> listing.ranks[item.id]?.let {"#$it"}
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
