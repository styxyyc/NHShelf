package io.github.styxyyc.nhshelf

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

internal enum class ReaderPanel(val title:String) { More("本页操作"), Pages("全部页面"), Options("阅读设置"), End("已读至末页") }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ReaderSheet(model: ShelfModel,volume: Volume,page: Int,panel: ReaderPanel,
                         set: (ReaderPanel?) -> Unit, jump:(Int)->Unit,change:(ReaderStyle)->Unit,
                         exit:()->Unit,nextBook:(Book)->Unit) {
    val context = LocalContext.current
    val book=volume.book
    val state = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val hidden = model.privacy.options.privateMode
    ModalBottomSheet({set(null)}, sheetState=state,containerColor=tones.background,
        shape = RoundedCornerShape(topStart=28.dp,topEnd=28.dp)) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 18.dp).navigationBarsPadding()) {
            Row(Modifier.fillMaxWidth().padding(bottom = 12.dp),verticalAlignment = Alignment.CenterVertically) {
                Text(panel.title,fontSize = 23.sp,fontWeight=FontWeight.Bold,modifier=Modifier.weight(1f))
                Text("$page / ${book.count}",fontSize=14.sp,color=tones.onSurfaceVariant)
            }
            when(panel) {
                ReaderPanel.Pages -> {
                    val grid=rememberLazyGridState(initialFirstVisibleItemIndex=(page-1).coerceAtLeast(0))
                    LazyVerticalGrid(GridCells.Adaptive(79.dp),state=grid,
                        contentPadding=PaddingValues(bottom=20.dp),horizontalArrangement=Arrangement.spacedBy(10.dp),
                        verticalArrangement=Arrangement.spacedBy(12.dp),modifier=Modifier.fillMaxHeight(.8f)) {
                        items(book.count) { index ->
                            val shape = RoundedCornerShape(11.dp)
                            Box(Modifier.aspectRatio(.72f).clip(shape).clickable {set(null);jump(index+1)}
                                .actionLabel("跳至第 ${index+1} 页")) {
                                Poster(model.images,volume,Modifier.fillMaxSize(),index,Artwork.Preview,11)
                                if(index+1 == page) Box(Modifier.matchParentSize().border(3.dp,tones.primary,shape))
                                Text((index+1).toString(),color=Color.White,fontSize=13.sp,modifier=Modifier
                                    .align(Alignment.BottomStart).background(if(index+1==page) Berry else Color.Black.copy(.61f),
                                        RoundedCornerShape(topEnd=10.dp)).padding(horizontal=7.dp,vertical=3.dp))
                                if(!hidden && index+1 in book.notes.bookmarks)
                                    Symbol(Glyph.Mark,Berry,Modifier.align(Alignment.TopEnd).padding(6.dp).size(19.dp),true)
                            }
                        }
                    }
                }
                ReaderPanel.Options -> Column(Modifier.fillMaxWidth().weight(1f,false)
                    .padding(bottom=12.dp),
                    verticalArrangement=Arrangement.spacedBy(10.dp)) {
                    StyleEditor(model,book) { change(it);set(null) }
                }
                ReaderPanel.More -> Column(Modifier.verticalScroll(rememberScrollState()).padding(bottom=20.dp),
                    verticalArrangement=Arrangement.spacedBy(11.dp)) {
                    Panel {
                        MenuItem("全部页面",Glyph.Grid,Ocean,"${book.count} 页"){set(ReaderPanel.Pages)}
                        MenuItem("阅读设置",Glyph.Tune,Plum,"布局与亮度"){set(ReaderPanel.Options)}
                        if(!hidden) {
                            MenuItem(if(book.notes.coverPage==page) "还原默认封面" else "用本页作封面",Glyph.Books,Amber) {
                                model.annotate(book) { it.copy(coverPage = if(it.coverPage==page) 0 else page) }
                                set(null)
                                model.notify("封面已更新")
                            }
                        }
                    }
                    if((book.sample || book.online && model.signedIn) && !hidden && model.downloads.coverage[book.id]?.complete!=true) {
                        Panel {
                            MenuItem("从本页保存到结尾",Glyph.Save,Ocean,"第 $page 页起") {
                                model.downloads.enqueue(book,page)
                                set(null)
                            }
                        }
                    }
                    Panel {
                        MenuItem("保存原图到相册",Glyph.Save,Pine){set(null);model.exportImage(context,volume,page,ExportType.Save)}
                        MenuItem("复制原图",Glyph.Layers,Ocean){set(null);model.exportImage(context,volume,page,ExportType.Copy)}
                        MenuItem("分享原图",Glyph.Link,tones.primary){set(null);model.exportImage(context,volume,page,ExportType.Share)}
                    }
                    Hint("保存和分享会把原图交给相册或其他应用。画面效果不会改动原文件。")
                }
                ReaderPanel.End -> Column(Modifier.verticalScroll(rememberScrollState()).padding(bottom=21.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    val books = if(book.sample)DemoCatalog.listing(Feed.Latest,"").books.map {b->model.visibleBooks.find{it.id==b.id}?:b}
                        else model.visibleBooks.filter { it.online == book.online && !it.sample }
                    val next = books.drop(books.indexOfFirst { it.id == book.id } + 1).firstOrNull {it.id!=book.id}
                        ?: books.firstOrNull { it.id!=book.id && it.page<it.count }
                    if(next!=null) {
                        Hint("接下来")
                        Panel { ShelfRow(model,next) {set(null);nextBook(next)} }
                    }
                    Primary("返回作品列表",{set(null);exit()},Modifier.fillMaxWidth())
                    OutlinedButton({set(null);jump(1)},Modifier.fillMaxWidth().heightIn(min=50.dp)) {Text("从头回看")}
                }
            }
        }
    }
}
