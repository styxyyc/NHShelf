package io.github.styxyyc.nhshelf

import androidx.compose.ui.platform.LocalContext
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
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun Details(model: ShelfModel, volume: Volume, back: () -> Unit, detail: (String) -> Unit,
                     aligned:(String,Int)->Unit, select:(Int)->Unit, read: (Int, Opening) -> Unit) {
    val book = volume.book
    val related=remember(volume){DiscoveryCore.related(book,volume.related)}
    val offline=model.downloads.coverage[book.id]
    val context = LocalContext.current
    var showTags by rememberSaveable { mutableStateOf(false) }
    var topic by rememberSaveable { mutableStateOf("") }
    if(topic.isNotEmpty()){
        val candidates=(if(model.demo)DemoCatalog.all else emptyList())+model.visibleBooks
        Sheet(topic.substringAfter(':'),{topic=""}){
            val matched=candidates.distinctBy{it.id}.filter{topic in it.info.tags || it.matches(topic.substringAfter(':'))}
            if(!model.demo)TextButton({model.online.search(topic);topic="";select(0)}){Text("在发现中搜索")}
            if(matched.isEmpty())Hint("本机暂无同类作品")
            androidx.compose.foundation.lazy.LazyColumn{
                items(matched.size){n->val row=matched[n];ShelfRow(model,row){topic="";if(row.id!=book.id)detail(row.id)}}
            }
        }
    }
    var all by rememberSaveable { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    var confirm by remember { mutableStateOf(false) }
    var edit by remember {mutableStateOf(false)}
    var lists by remember {mutableStateOf(false)}
    if(lists) BatchDialog(model,listOf(book),setOf(book.id)){lists=false}
    var versions by remember {mutableStateOf(false)}
    val peers=model.visibleBooks.filter { it.id!=book.id && it.notes.group.isNotBlank() && it.notes.group==book.notes.group }
    val hidden = model.privacy.options.privateMode
    val noHistory = model.privacy.options.skipHistory
    val removable = book.fileBook || (!hidden && book.page > 0)
    val remove = if (!book.fileBook) "清除阅读记录" else "从书架移除"
    Column(Modifier.fillMaxSize()
        .background(Brush.verticalGradient(listOf(if(book.sample)Color(0x1978CBEC) else tones.surfaceVariant,tones.background),
            endY = with(androidx.compose.ui.platform.LocalDensity.current) { 390.dp.toPx() }))
        .safeDrawingPadding().padding(horizontal = 16.dp)) {
        Header("", back) {
            if (removable || !noHistory || book.online) {
                RoundAction("更多操作", { menu = true }) { Text("•••") }
                DropdownMenu(menu, onDismissRequest = { menu = false }) {
                    if (!noHistory) DropdownMenuItem(text = { Text("无痕阅读") }, leadingIcon = { PrivateIcon() },
                        onClick = { menu = false; read(if (book.inProgress) book.page else 1, Opening.Private) })
                    if (book.page > 0) DropdownMenuItem(text = { Text("从第一页阅读") },
                        onClick = { menu = false; read(1, Opening.Normal) })
                    if (book.inProgress && !hidden) {
                        DropdownMenuItem(text = { Text(if (book.notes.pinned) "取消置顶" else "置顶继续阅读") },
                            onClick = { menu = false; model.annotate(book) { it.copy(pinned = !it.pinned,hidden = false) } })
                        DropdownMenuItem(text = { Text(if (book.notes.hidden) "恢复继续阅读" else "从继续阅读隐藏") },
                            onClick = { menu = false; model.annotate(book) { it.copy(hidden = !it.hidden) } })
                    }
                    if(!hidden && book.fileBook) DropdownMenuItem(text={Text("编辑作品信息")},
                        onClick={menu=false;edit=true})
                    if(!hidden) DropdownMenuItem({Text(if(book.notes.later)"移出待读" else "加入待读")},{menu=false;model.annotate(book){it.copy(later=!it.later)}})
                    if(!hidden) DropdownMenuItem({Text("加入书单")},{menu=false;lists=true})
                    if(!hidden) DropdownMenuItem(text={Text("管理版本")},onClick={menu=false;versions=true})
                    if(book.online) {
                        DropdownMenuItem(text={Text("复制作品编号")},onClick={
                            menu=false
                            context.copyText(book.number)
                        })
                        DropdownMenuItem(text={Text("分享作品链接")},onClick={
                            menu=false
                            runCatching {context.shareText("https://nhentai.net/g/${book.number}/")}
                                .onFailure {model.notify("没有可用的分享应用")}
                        })
                    }
                    if (removable) DropdownMenuItem(text = { Text(remove, color = tones.error) },
                        onClick = { menu = false; confirm = true })
                }
            }
        }
        val columns = model.coverColumns
        LazyVerticalGrid(
            GridCells.Adaptive(74.dp), horizontalArrangement = Arrangement.spacedBy(11.dp),
            verticalArrangement = Arrangement.spacedBy(9.dp), modifier = Modifier.weight(1f).fillMaxWidth(),
            contentPadding = PaddingValues(top = 6.dp, bottom = 32.dp)
        ) {
            item(span = { GridItemSpan(maxLineSpan) }) {
                Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                    Box(Modifier.widthIn(max=355.dp).fillMaxWidth(.53f)){
                    Poster(model.images, volume, Modifier.fillMaxWidth()
                        .aspectRatio(.72f).shadow(15.dp, RoundedCornerShape(14.dp),
                            ambientColor = Color.Black.copy(.18f), spotColor = Color.Black.copy(.2f)),
                        kind = Artwork.Hero, radius = 13)
                    LanguageBadge(book)
                    }
                    Spacer(Modifier.height(10.dp))
                    Text(book.title, fontWeight = FontWeight.Bold, fontSize = 18.sp, lineHeight = 28.sp,
                        textAlign = TextAlign.Center, maxLines = 4, overflow = TextOverflow.Ellipsis)
                    if (!book.sample && book.subtitle.isNotBlank()) {
                        Spacer(Modifier.height(5.dp))
                        Text(book.subtitle, color = tones.onSurfaceVariant, fontSize = 15.sp,
                            lineHeight = 20.sp, maxLines = 2, textAlign = TextAlign.Center, overflow = TextOverflow.Ellipsis)
                    }
                    Spacer(Modifier.height(6.dp))
                    val source = when {
                        book.sample -> book.info.author
                        book.online -> "在线 · #${book.id.substringAfter('-')}"
                        book.mounted -> "外部文件"
                        else -> "本机"
                    }
                    val lang = book.info.language.split('、').filter {it.isNotBlank() && it!="translated"}.joinToString(" · ") {
                        when(it.lowercase()) {"chinese","zh"->"中文";"japanese","ja"->"日文";"english","en"->"英文";else->it}
                    }
                    Text(listOf(source,"${book.count} 页").filter(String::isNotBlank).joinToString("  ·  "), fontSize = 14.sp, color = tones.onSurfaceVariant)
                    Spacer(Modifier.height(14.dp))
                    val label = when {
                        noHistory && book.inProgress -> "无痕阅读  ·  第 ${book.page} 页"
                        noHistory -> "无痕阅读"
                        book.inProgress -> "继续阅读"
                        book.page == 0 -> "开始阅读"
                        else -> "重新阅读"
                    }
                    Row(Modifier.widthIn(max=450.dp).fillMaxWidth(),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(7.dp)){
                        Button({read(if(book.inProgress)book.page else 1,Opening.Normal)},Modifier.weight(1f).height(46.dp)){
                            if(noHistory)PrivateIcon() else OpenBook()
                            Spacer(Modifier.width(8.dp))
                            Text(label,maxLines=1)
                        }
                        if(!hidden){
                            RoundAction(if(book.notes.favorite)"取消收藏" else "收藏",{model.annotate(book){it.copy(favorite=!it.favorite)}},background=tones.surfaceVariant){
                                Symbol(Glyph.Heart,if(book.notes.favorite)tones.primary else tones.onSurface,filled=book.notes.favorite)
                            }
                            Box(Modifier.background(tones.surfaceVariant,CircleShape)){SaveBook(model,book)}
                        }
                    }
                    DetailActions(model,book,read)
                    if(book.online && model.signedIn)FavoriteButton(model,volume)
                    if(offline!=null && !hidden) {
                        Hint(offline.label)
                        if(!offline.complete && offline.saved.isNotEmpty()) {
                            val n=offline.first(book.current)
                            TextButton({read(n,Opening.Normal)}) {Text("从已存第 $n 页阅读")}
                        }
                    }
                    if(peers.isNotEmpty() && !hidden) OutlinedButton({versions=true}) {
                        Symbol(Glyph.Layers,modifier=Modifier.size(18.dp))
                        Spacer(Modifier.width(7.dp))
                        Text("切换版本 · 共 ${peers.size+1} 个来源")
                    }
                    if(book.info.tags.isNotEmpty()) {
                        Row(Modifier.fillMaxWidth().padding(top=12.dp),horizontalArrangement=Arrangement.spacedBy(12.dp)){
                            if(book.info.author.isNotBlank()) Box(Modifier.clickable{topic="artist:"+book.info.author.substringBefore('、')}){Hint("作者    "+book.info.author.take(18))}
                            if(lang.isNotBlank())Box(Modifier.clickable{topic="language:"+book.info.language.substringBefore('、')}){Hint("语言    "+lang)}
                        }
                        TextButton({showTags=!showTags},Modifier.align(Alignment.Start)) {
                            Text(if(showTags) "收起标签" else "›  其他标签   "+book.info.tags.count{!it.startsWith("artist:")&&!it.startsWith("language:")})
                        }
                        if(showTags) Column(Modifier.fillMaxWidth().background(tones.surfaceVariant,
                            RoundedCornerShape(16.dp)).padding(15.dp),verticalArrangement=Arrangement.spacedBy(9.dp)) {
                            for((key,tags) in book.info.tags.groupBy {it.substringBefore(':',"tag")}) {
                                Row {
                                    Text(tagGroups[key] ?: "标签",Modifier.width(50.dp),fontSize=14.sp,color=tones.primary)
                                    Column{tags.forEach{tag->Text(tag.substringAfter(':'),Modifier.clickable{topic=tag}.padding(vertical=6.dp),fontSize=14.sp,lineHeight=21.sp)}}
                                }
                            }
                        }
                    }
                }
            }
            item(span = { GridItemSpan(maxLineSpan) }) {
                Row(Modifier.fillMaxWidth().heightIn(min = 48.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) {
                    Text("预览",fontSize=19.sp,fontWeight=FontWeight.Bold,modifier=Modifier.clickable{all=!all})
                    if (book.count > 4) TextButton({ all = !all }) { Text(if (all) "收起" else "展开全部") }
                }
            }
            items(if (all) book.count else minOf(4, book.count)) { index ->
                val shape = RoundedCornerShape(9.dp)
                Box(Modifier.fillMaxWidth().aspectRatio(.72f).clip(shape)
                    .combinedClickable(onClick = { read(index + 1, Opening.Preview) },
                        onLongClickLabel = "切换书签", onLongClick = if (hidden) null else ({ model.markPage(book,index+1) }))
                    .actionLabel("试读第 ${index + 1} 页")) {
                    Poster(model.images, volume, Modifier.fillMaxSize(), index, Artwork.Preview, 9)
                    if (!hidden && index+1 in book.notes.bookmarks) {
                        Text("书签",color = Color.White,fontSize = 12.sp,modifier = Modifier.align(Alignment.TopEnd)
                            .background(Berry,RoundedCornerShape(bottomStart = 8.dp)).padding(horizontal = 7.dp,vertical = 3.dp))
                    }
                    Text((index + 1).toString(), color = Color.White, fontSize = 12.sp,
                        modifier = Modifier.align(Alignment.BottomStart).padding(6.dp)
                            .background(Color.Black.copy(.6f), CircleShape).padding(horizontal = 8.dp, vertical = 2.dp))
                }
            }
            if(volume.related.isNotEmpty()) {
                item(span={GridItemSpan(maxLineSpan)}) { Section("相关作品") }
                val rows = related.chunked(columns)
                items(rows, key = { it.first().id }, span = { GridItemSpan(maxLineSpan) }) { row ->
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        row.forEach { item ->
                            Box(Modifier.weight(1f)) { BookTile(model.images,item) { detail(item.id) } }
                        }
                        repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                    }
                }
            }
        }
        Dock(model.ui.tab,select)
    }
    if(edit) EditBook(model,book) {edit=false}
    if(versions) VersionSheet(model,book,detail,aligned) {versions=false}
    if (confirm) {
        AlertDialog(onDismissRequest = { confirm = false },
            title = { Text("$remove？") },
            text = { Text(if (!book.fileBook) "将清除这本作品在本机的阅读进度。" else if(book.mounted) "将清除此书的挂载记录和进度，外部原文件会保留。" else "将删除应用内的副本和进度，文件管理器中的原文件会保留。") },
            confirmButton = { TextButton({ confirm = false; model.remove(book, back) }) { Text("确认", color = tones.error) } },
            dismissButton = { TextButton({ confirm = false }) { Text("取消") } })
    }
}
