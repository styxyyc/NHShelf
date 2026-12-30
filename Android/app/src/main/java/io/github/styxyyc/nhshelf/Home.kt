package io.github.styxyyc.nhshelf

import kotlinx.coroutines.launch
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
import androidx.compose.material.icons.filled.Search
import androidx.compose.ui.draw.blur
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
    val section=model.ui.tab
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
    BackHandler(section != 0) { model.ui.select(0) }
    Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)) {
        Box(Modifier.weight(1f).fillMaxWidth()) {
            when {
                model.loadError != null -> Box(Modifier.fillMaxSize(), Alignment.Center) {
                    Message(model.loadError!!, "重试", model::reload)
                }
                model.books == null -> CircularProgressIndicator(Modifier.align(Alignment.Center))
                else -> tabs.SaveableStateProvider(section) {
                    when (section) {
                        0 -> Discovery(model, privacy, detail, read)
                        1 -> Explore(model,detail,read)
                        3 -> DownloadScreen(model,::pick,detail,read)
                        4 -> Manager(model, privacy, detail, read)
                        else -> Shelf(model, privacy, ::pick, detail, read)
                    }
                }
            }
        }
        if (!WindowInsets.isImeVisible) {
            Dock(section){focus.clearFocus();model.ui.select(it)}
        }
    }
}

@Composable
internal fun ColumnScope.Dock(section:Int, select:(Int)->Unit){
            Row(Modifier.align(Alignment.CenterHorizontally).padding(vertical = 9.dp)
                .widthIn(max = 390.dp).fillMaxWidth(.93f)
                .shadow(8.dp, CircleShape, ambientColor = Color.Black.copy(.13f), spotColor = Color.Black.copy(.12f))
                .background(tones.surface, CircleShape)
                .border(.8.dp, tones.outlineVariant, CircleShape).padding(4.dp)) {
                for (tab in 0..4) {
                    val selected = section == tab
                    val color = if (selected) tones.primary else tones.onSurface
                    Column(Modifier.weight(1f).clip(CircleShape)
                        .background(if (selected) tones.primaryContainer else Color.Transparent)
                        .selectable(selected, role = Role.Tab) { select(tab) }
                        .heightIn(min=49.dp), horizontalAlignment=Alignment.CenterHorizontally,
                        verticalArrangement=Arrangement.Center) {
                        when(tab) {
                            0 -> Compass(color)
                            1 -> Text("✦",fontSize=22.sp,lineHeight=24.sp,color=color)
                            2 -> ShelfMark(tint=color)
                            3 -> Symbol(Glyph.Save,color)
                            else -> Symbol(Glyph.User,color)
                        }
                        Text(listOf("发现","探索","书架","下载","我的")[tab],color=color,fontSize=11.sp,lineHeight=15.sp)
                    }
                }
            }
}

private val filters=listOf("在读","收藏","待读","本机","书签","历史")

@Composable
private fun Shelf(model:ShelfModel,privacy:()->Unit,pick:()->Unit,detail:(String)->Unit,read:(String,Int)->Unit) {
    var panel by rememberSaveable { mutableStateOf("") }
    val close={panel=""}
    BackHandler(panel.isNotEmpty(),close)
    if(panel=="智能筛选"){SmartShelf(model,close,detail);return}
    if(panel=="文件"){FilesScreen(model,close,detail);return}
    if(panel=="书单"){PersonalLibrary(model,"书单",close,detail,read);return}
    val pager=remember{androidx.compose.foundation.pager.PagerState(currentPage=model.ui.section){6}}
    LaunchedEffect(pager){snapshotFlow{pager.settledPage}.collect{if(pager.currentPage==it && !pager.isScrollInProgress){model.ui.section=it;if(!model.privacy.options.privateMode)model.store("shelfSection",it.toString())}}}
    var search by rememberSaveable {mutableStateOf(false)}
    var menu by remember {mutableStateOf(false)}
    var batch by remember {mutableStateOf(false)}
    var list by rememberSaveable {mutableStateOf(false)}
    Column(Modifier.fillMaxSize().padding(horizontal=16.dp)){
        Header("书架",start={TextButton({batch=true}){Text("选择")}}){
            Row {
                RoundAction("搜索书架",{search=!search}){Icon(androidx.compose.material.icons.Icons.Default.Search,null)}
                RoundAction("浏览方式",{menu=true}){Symbol(Glyph.Grid)}
                DropdownMenu(menu,{menu=false}){
                    DropdownMenuItem({Text(if(list)"封面" else "列表")},{list=!list;menu=false})
                    Column(Modifier.padding(horizontal=14.dp)) {
                        CoverSizes(model) { list=false;menu=false }
                    }
                    HorizontalDivider()
                    DropdownMenuItem({Text("书单")},{panel="书单";menu=false})
                    DropdownMenuItem({Text("检查重复与失效文件")},{panel="文件";menu=false})
                }
            }
        }
        val scope=rememberCoroutineScope()
        Segments(filters,pager.currentPage){scope.launch{pager.scrollToPage(it)}}
        androidx.compose.foundation.pager.HorizontalPager(pager,Modifier.weight(1f)){index->
            var query by rememberSaveable { mutableStateOf("") }
            var sort by rememberSaveable {mutableIntStateOf(model.value("order$index",0..3))}
            var ordering by remember {mutableStateOf(false)}
            val books=model.visibleBooks.filter { book ->
                (!search || book.matches(query)) && when(index){
                    0->book.inProgress
                    1->book.notes.favorite || book.notes.siteOrder>=0
                    2->book.notes.later
                    3->book.fileBook || model.downloads.coverage[book.id]?.saved?.isNotEmpty()==true
                    4->book.notes.bookmarks.isNotEmpty()
                    else->book.page>0
                }
            }.let{rows->when(sort){
                1->rows.sortedBy{it.title}
                2->rows.sortedByDescending{it.count}
                3->rows.sortedByDescending{it.progress}
                else->if(index==0 || index==5)rows.sortedByDescending{it.opened} else rows
            }}
            if(batch && index==pager.currentPage)BatchDialog(model,books,emptySet()){batch=false}
            Column(Modifier.fillMaxSize()){
                if(search) SearchBox(query,"搜索书架",{query=it})
                if(index==3)Row {
                    TextButton(pick){Text("导入文件")}
                    TextButton({panel="文件"}){Text("挂载文件夹")}
                }
                Row(verticalAlignment=Alignment.CenterVertically){
                    Hint("${books.size} 本")
                    TextButton({panel="智能筛选"}){Text("智能筛选")}
                    Spacer(Modifier.weight(1f))
                    if(index==1 && model.signedIn)TextButton(model.favorites::sync){Text("同步收藏")}
                    val orders=listOf("最近","标题","页数","进度")
                    Box {
                        TextButton({ordering=true}){Text(orders[sort]+" ﹀")}
                        DropdownMenu(ordering,{ordering=false}){orders.forEachIndexed {n,label->
                            DropdownMenuItem({Text(label)},{sort=n;model.store("order$index",n.toString());ordering=false})
                        }}
                    }
                }
                if(books.isEmpty()) Box(Modifier.fillMaxSize(),Alignment.Center){Hint("暂无"+filters[index]+"作品")}
                val shelfGrid=rememberLazyGridState()
                if(index==pager.settledPage && index<4)
                    PrefetchCovers(model.images,shelfGrid,books,if(list) 1 else model.coverColumns)
                LazyVerticalGrid(if(list || index>=4)GridCells.Fixed(1) else GridCells.Fixed(model.coverColumns),state=shelfGrid,
                    horizontalArrangement=Arrangement.spacedBy(12.dp),verticalArrangement=Arrangement.spacedBy(14.dp)){
                    items(books,key={it.id}){book->
                        if(index==4)Column { book.notes.bookmarks.sorted().forEach {n->
                            ShelfRow(model,book,"第 $n 页",n-1){read(book.id,n)}
                        }} else if(list || index==5)ShelfRow(model,book){detail(book.id)}
                        else BookTile(model.images,book,favorite={model.annotate(book){it.copy(favorite=!it.favorite)}}){detail(book.id)}
                    }
                }
            }
        }
    }
}

@Composable
internal fun Segments(labels:List<String>,active:Int,onSelect:(Int)->Unit){
    Row(Modifier.fillMaxWidth().height(42.dp).padding(vertical=4.dp).background(tones.surfaceVariant,CircleShape).padding(2.dp)){
        labels.forEachIndexed {i,t->
            Box(Modifier.weight(1f).fillMaxHeight().clip(CircleShape).background(if(i==active)tones.surface else Color.Transparent)
                .selectable(i==active,role=Role.Tab){onSelect(i)},Alignment.Center){
                Text(t,fontSize=13.sp,maxLines=1,fontWeight=if(i==active)FontWeight.SemiBold else FontWeight.Normal)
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
internal fun ContinueRow(model:ShelfModel, books: List<Book>, read: (String, Int) -> Unit, detail: (String) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
        val images=model.images
        Row(verticalAlignment=Alignment.CenterVertically){
            Section("继续阅读")
            Spacer(Modifier.weight(1f))
            TextButton({model.ui.shelf(0)}){Text("查看全部  ›")}
        }
        BoxWithConstraints(Modifier.fillMaxWidth()) {
            val width = if (books.size == 1) maxWidth else maxWidth * .93f
            LazyRow(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                items(books, key = { it.id }) { book ->
                    val shape = RoundedCornerShape(21.dp)
                    Box(Modifier.width(width).clip(shape).background(Color.DarkGray).clickable{detail(book.id)}){
                    Poster(images,Volume(book),Modifier.matchParentSize().blur(22.dp))
                    Row(Modifier.fillMaxWidth().background(Color.Black.copy(.59f)).padding(13.dp),
                        horizontalArrangement=Arrangement.spacedBy(12.dp),verticalAlignment=Alignment.CenterVertically){
                        Poster(images,Volume(book),Modifier.width(74.dp).aspectRatio(.72f),radius=7)
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            Text((if (book.notes.pinned) "置顶 · " else "") + book.title,color=Color.White, fontSize = 16.sp, lineHeight = 20.sp,
                                fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                            Text("第 ${book.page} 页，共 ${book.count} 页", fontSize = 13.sp, color = Color.White)
                            ProgressLine(book)
                        }
                        Box(Modifier.size(48.dp).clip(CircleShape).clickable{read(book.id,book.current)}.actionLabel("继续阅读第 ${book.page} 页").padding(4.dp).background(Color.White.copy(.22f), CircleShape), contentAlignment = Alignment.Center) {
                            OpenBook(Color.White)
                        }
                        }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun BookTile(images: Images, book: Book, hold: (() -> Unit)? = null, favorite:(()->Unit)?=null, click: () -> Unit) {
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(13.dp)).combinedClickable(onClick = click, onLongClick = hold)) {
        Box {
            Poster(images, Volume(book), Modifier.fillMaxWidth().aspectRatio(.72f), radius = 13)
            LanguageBadge(book)
            if(favorite!=null){
                Box(Modifier.align(Alignment.TopEnd).size(44.dp).clickable(onClick=favorite)
                    .actionLabel(if(book.notes.favorite)"取消收藏" else "收藏").background(Brush.radialGradient(listOf(Color.Black.copy(.32f),Color.Transparent))),Alignment.Center){
                    Symbol(Glyph.Heart,if(book.notes.favorite)Coral else Color.White,Modifier.size(17.dp),book.notes.favorite)
                }
            } else if (book.notes.favorite || book.notes.later) {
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
        Text(if(book.info.author.isBlank())book.label else "${book.info.author} · ${book.count} 页",maxLines=1,overflow=TextOverflow.Ellipsis, fontSize = 12.sp, color = tones.onSurfaceVariant)
    }
}
