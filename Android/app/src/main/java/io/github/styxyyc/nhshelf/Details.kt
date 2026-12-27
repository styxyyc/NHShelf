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
                     aligned:(String,Int)->Unit, read: (Int, Opening) -> Unit) {
    val book = volume.book
    val offline=model.downloads.coverage[book.id]
    val context = LocalContext.current
    var showTags by rememberSaveable { mutableStateOf(false) }
    var all by rememberSaveable { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    var confirm by remember { mutableStateOf(false) }
    var edit by remember {mutableStateOf(false)}
    var versions by remember {mutableStateOf(false)}
    val peers=model.visibleBooks.filter { it.id!=book.id && it.notes.group.isNotBlank() && it.notes.group==book.notes.group }
    val hidden = model.privacy.options.privateMode
    val noHistory = model.privacy.options.skipHistory
    val removable = !book.online || (!hidden && book.page > 0)
    val remove = if (book.online) "清除阅读记录" else "从书架移除"
    Column(Modifier.fillMaxSize()
        .background(Brush.verticalGradient(listOf(tones.primaryContainer.copy(.68f),tones.background),
            endY = with(androidx.compose.ui.platform.LocalDensity.current) { 390.dp.toPx() }))
        .safeDrawingPadding().padding(horizontal = 16.dp)) {
        Header("", back) {
            if (removable || !noHistory || book.online) {
                RoundAction("更多操作", { menu = true }) { Icon(Icons.Default.MoreVert, null) }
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
                    if(!hidden && !book.online) DropdownMenuItem(text={Text("编辑作品信息")},
                        onClick={menu=false;edit=true})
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
        LazyVerticalGrid(
            GridCells.Adaptive(94.dp), horizontalArrangement = Arrangement.spacedBy(11.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(top = 6.dp, bottom = 32.dp)
        ) {
            item(span = { GridItemSpan(maxLineSpan) }) {
                Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                    Poster(model.images, volume, Modifier.widthIn(max = 384.dp).fillMaxWidth(.54f)
                        .aspectRatio(.72f).shadow(15.dp, RoundedCornerShape(14.dp),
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
                    val source = when {
                        book.online -> "在线 · #${book.id.substringAfter('-')}"
                        book.mounted -> "外部文件"
                        else -> "本机"
                    }
                    val lang = book.info.language.split('、').filter {it.isNotBlank() && it!="translated"}.joinToString(" · ") {
                        when(it.lowercase()) {"chinese","zh"->"中文";"japanese","ja"->"日文";"english","en"->"英文";else->it}
                    }
                    Text(listOf(source,"${book.count} 页",lang).filter(String::isNotBlank).joinToString("  ·  "), fontSize = 14.sp, color = tones.onSurfaceVariant)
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
                    DetailActions(model,book,read)
                    if(book.online && model.signedIn) Row(verticalAlignment=Alignment.CenterVertically) {
                        FavoriteButton(model,volume)
                        DownloadButton(model,book)
                    }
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
                        TextButton({showTags=!showTags}) {
                            Text(if(showTags) "收起标签" else "查看 ${book.info.tags.size} 个标签")
                        }
                        if(showTags) Column(Modifier.fillMaxWidth().background(tones.surfaceVariant,
                            RoundedCornerShape(16.dp)).padding(15.dp),verticalArrangement=Arrangement.spacedBy(9.dp)) {
                            for((key,tags) in book.info.tags.groupBy {it.substringBefore(':',"tag")}) {
                                Row {
                                    Text(tagGroups[key] ?: "标签",Modifier.width(50.dp),fontSize=14.sp,color=tones.primary)
                                    Text(tags.joinToString("  ·  "){it.substringAfter(':')},fontSize=14.sp,lineHeight=21.sp)
                                }
                            }
                        }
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
                items(volume.related,key={it.id}) { item-> BookTile(model.images,item) {detail(item.id)} }
            }
        }
    }
    if(edit) EditBook(model,book) {edit=false}
    if(versions) VersionSheet(model,book,detail,aligned) {versions=false}
    if (confirm) {
        AlertDialog(onDismissRequest = { confirm = false },
            title = { Text("$remove？") },
            text = { Text(if (book.online) "将清除这本作品在本机的阅读进度。" else if(book.mounted) "将清除此书的挂载记录和进度，外部原文件会保留。" else "将删除应用内的副本和进度，文件管理器中的原文件会保留。") },
            confirmButton = { TextButton({ confirm = false; model.remove(book, back) }) { Text("确认", color = tones.error) } },
            dismissButton = { TextButton({ confirm = false }) { Text("取消") } })
    }
}
