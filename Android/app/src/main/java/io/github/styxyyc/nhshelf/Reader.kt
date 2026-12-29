package io.github.styxyyc.nhshelf

import android.app.Activity
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.Saver
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.isSpecified
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.*
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import kotlinx.coroutines.launch
import androidx.lifecycle.viewModelScope
import kotlin.math.abs
import kotlin.math.roundToInt

internal val ToolBackground = Color(0xE62A292C)

private val VisitSaver = Saver<ReadingVisit, IntArray>(
    save = { intArrayOf(it.page, if (it.preview) 1 else 0, it.anchor ?: 0) },
    restore = { ReadingVisit(it[0], it[1] == 1, it[2].takeIf { n -> n > 0 }) }
)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun Reader(
    model: ShelfModel, volume: Volume, start: Int, opening: Opening, incognito: Boolean, exit: () -> Unit, toList: () -> Unit, nextBook: (Book) -> Unit
) {
    val book = volume.book
    val upcoming=remember(book.id) { mutableMapOf<Int,kotlinx.coroutines.Job>() }
    DisposableEffect(model.images,book.id) {
        model.lan.reader(true)
        val session=model.images.beginReading(book.id)
        onDispose {
            upcoming.values.forEach { it.cancel() }
            model.images.endReading(session)
            model.lan.reader(false)
            kotlinx.coroutines.CoroutineScope(kotlinx.coroutines.Dispatchers.IO).launch { model.images.discardPages(session) }
        }
    }
    var visit by rememberSaveable(book.id, stateSaver = VisitSaver) {
        mutableStateOf(ReadingVisit(start.coerceIn(1, book.count), opening == Opening.Preview))
    }
    var style by remember(book.id) { mutableStateOf(model.styleFor(book)) }
    val orientation = androidx.compose.ui.platform.LocalConfiguration.current.orientation
    val landscape = orientation == android.content.res.Configuration.ORIENTATION_LANDSCAPE
    val dual = style.dual(landscape)
    val vertical = style.vertical
    var wide by remember(book.id) { mutableStateOf(emptySet<Int>()) }
    val frames = remember(book.count,dual,style.coverAlone,style.pairStart,wide) {
        readingSpreads(book.count,dual,style,wide)
    }
    val pager = key(frames,vertical) {
        rememberPagerState(initialPage = frames.positionOf(visit.page)) { frames.size }
    }
    val scroll = key(vertical) { rememberLazyListState(initialFirstVisibleItemIndex = visit.page-1) }
    val frame = frames[pager.settledPage.coerceIn(frames.indices)]
    val first = remember(scroll) { derivedStateOf { scroll.firstVisibleItemIndex } }
    val page = if(vertical) (first.value+1).coerceAtMost(book.count)
        else if(visit.page in frame) visit.page else frame.first
    val restore = remember(book.id,vertical) {
        if (page == book.page && !visit.preview && !incognito) book.notes.offset else 0f
    }
    var decoded by remember(vertical,dual) { mutableStateOf<Int?>(null) }
    var recorded by rememberSaveable(book.id) { mutableIntStateOf(0) }
    val scope = rememberCoroutineScope()
    var controls by rememberSaveable { mutableStateOf(style.controls) }
    var jumping by rememberSaveable { mutableStateOf(false) }
    var slider by remember { mutableStateOf<Float?>(null) }
    var sheet by remember { mutableStateOf<ReaderPanel?>(null) }
    var actionPage by remember { mutableIntStateOf(0) }
    var part by remember(page,style.panel) { mutableIntStateOf(0) }
    var parts by remember(page,style.panel) { mutableIntStateOf(1) }
    val selected = slider?.roundToInt() ?: page
    val moving = if(vertical) scroll.isScrollInProgress else pager.isScrollInProgress
    val ready = decoded == page && visit.page == page && !moving
    var previousPage by remember(book.id) { mutableIntStateOf(page) }
    var forward by remember(book.id) { mutableStateOf(true) }
    LaunchedEffect(book.id,page,ready,vertical,frame,style.prefetch,incognito) {
        if(!ready) return@LaunchedEffect
        if(previousPage!=page) forward=page>previousPage
        previousPage=page
        kotlinx.coroutines.delay(80)
        val start=if(vertical) page else frame.first
        val end=if(vertical) scroll.layoutInfo.visibleItemsInfo.lastOrNull()?.index?.plus(1) ?: page else frame.last
        val order=neighbors(start,end,book.count,style.prefetch,forward)
        val visible=start..end
        val priority=order.sortedBy { if((it>end)==forward) 0 else 1 }
        upcoming.keys.toList().forEach { n ->
            if(style.prefetch==0 || (n !in visible && n !in order)) upcoming.remove(n)?.cancel()
        }
        priority.forEachIndexed { rank,n ->
            if(n !in upcoming) upcoming[n]=scope.launch {
                model.images.warmPage(volume,n,rank==0)
            }
        }
    }
    val temporary = visit.preview || visit.anchor != null
    LaunchedEffect(page) {
        if (page != visit.page) visit = visit.turn(page)
    }
    LaunchedEffect(page, ready, visit, incognito, vertical) {
        if (ready && visit.canRecord(decoded, incognito) && (vertical || recorded != page)) {
            val offset = if(vertical) {
                val h = scroll.layoutInfo.visibleItemsInfo.firstOrNull { it.index==page-1 }?.size ?: 1
                (scroll.firstVisibleItemScrollOffset.toFloat()/h.coerceAtLeast(1)).coerceIn(0f,.999f)
            } else 0f
            model.record(book, page, offset)
            recorded = page
        }
    }
    ReadingTime(model,book.id,visit.canRecord(page,incognito) && decoded == page && sheet==null)
    ReadingDisplay(style)
    val zoom = remember(page,style,part) { Zoom() }
    val activeZoom by rememberUpdatedState(zoom)
    fun navigate(next: ReadingVisit) {
        if (next.page !in 1..book.count) return
        activeZoom.reset()
        slider = null
        visit = next
        part=0
        if(vertical) scroll.requestScrollToItem(next.page - 1)
        else {
            val target = frames.positionOf(next.page)
            if(pager.settledPage != target || pager.isScrollInProgress) pager.requestScrollToPage(target)
        }
    }
    fun seek(n: Int) {
        if (n in 1..book.count) navigate(visit.seek(n))
    }
    fun openMenu(which: ReaderPanel, number: Int = page) {
        actionPage = number
        sheet = which
    }
    fun turn(direction: Int) {
        if (part+direction in 0 until parts) { part+=direction;return }
        if (direction>0 && !vertical && frame.last==book.count) {
            if(page<book.count) navigate(visit.turn(book.count))
            else openMenu(ReaderPanel.End)
            return
        }
        val n = if (vertical) page+direction else if(direction>0) frame.last+1 else frame.first-1
        if (n !in 1..book.count) {
            if(direction>0) openMenu(ReaderPanel.End)
            return
        }
        zoom.reset()
        slider=null
        scope.launch {
            if(vertical) scroll.animateScrollToItem(n-1)
            else pager.animateScrollToPage(frames.positionOf(n))
        }
    }
    val gestureBack by rememberUpdatedState(exit)
    val toolbarTurn by rememberUpdatedState<(Int)->Unit> { turn(if(style.right) -it else it) }
    fun tap(fraction:Float) {
        val x = if(style.right) 1f-fraction else fraction
        when {
            zoom.scale>1f -> controls=!controls
            x < style.edge && (page>1 || part>0) -> turn(-1)
            x > 1f-style.edge -> turn(1)
            else -> controls=!controls
        }
    }
    ReaderBars(controls || jumping || sheet!=null)
    BackHandler(zoom.scale > 1f && !jumping && sheet==null) { zoom.reset() }
    val paperColor = listOf(Color.Black,Color(0xFFFAFAFC),Color(0xFFE2DAD2))[style.background]
    Box(Modifier.fillMaxSize().background(paperColor)) {
        if(vertical) {
            ContinuousPages(model,volume,scroll,style,page,restore,{decoded=it},{controls=!controls},
                { openMenu(ReaderPanel.More,it) })
        } else HorizontalPager(
            state = pager, modifier = Modifier.fillMaxSize().pointerInput(style.pullExit,zoom) {
                if (style.pullExit) {
                    var dy=0f
                    detectVerticalDragGestures(onDragStart={dy=0f},onDragEnd={
                        if(dy>110.dp.toPx() && zoom.scale<=1f) gestureBack()
                    }) { change,delta ->
                        if(zoom.scale<=1f) {dy+=delta;change.consume()}
                    }
                }
            },
            beyondViewportPageCount = 0,
            reverseLayout = style.right, userScrollEnabled = zoom.scale<=1f, key = { frames[it].first }
        ) { slot ->
            val range=frames[slot]
            val pair = range.first!=range.last
            Row(Modifier.fillMaxSize(),verticalAlignment=Alignment.CenterVertically) {
                for (number in if (style.right) range.reversed() else range) {
                    key(number) {
                        val active = pager.settledPage == slot && page == number
                        Box(Modifier.weight(1f).fillMaxHeight()) {
                            PageSurface(model,volume,number-1,active,if(active) zoom else remember(number) { Zoom() },
                                style, if(active) part else 0, { parts=it },{ decoded=it },
                                { if (dual && number !in wide) wide=wide+number },
                                { openMenu(ReaderPanel.More,number) }) { x ->
                                val firstHalf = number == if(style.right) range.last else range.first
                                tap(if(!pair) x else (if(firstHalf) 0f else .5f)+x*.5f)
                            }
                        }
                    }
                }
            }
        }
        if (controls) {
            Box(Modifier.align(Alignment.TopCenter).fillMaxWidth().height(114.dp)
                .background(Brush.verticalGradient(listOf(Color.Black.copy(.6f), Color.Transparent))))
            Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(if (temporary) 305.dp else 226.dp)
                .background(Brush.verticalGradient(listOf(Color.Transparent, Color.Black.copy(.74f)))))
            // Three-button navigation follows the system theme on some launchers.
            // Gesture navigation has no bottom tappable elements and keeps the black canvas.
            Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth()
                .windowInsetsBottomHeight(WindowInsets.tappableElement).background(tones.surface))
            Row(Modifier.align(Alignment.TopCenter).fillMaxWidth().statusBarsPadding()
                .displayCutoutPadding().padding(horizontal = 12.dp, vertical = 7.dp)
                .pointerInput(Unit) {
                    var drag=0f
                    detectHorizontalDragGestures(onDragStart={drag=0f},onDragEnd={
                        if (abs(drag)>55.dp.toPx()) toolbarTurn(if(drag<0) 1 else -1)
                    }) { change,dx-> drag+=dx;change.consume() }
                },
                horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                RoundAction(if (visit.preview) "退出试读" else "退出阅读", exit, background = ToolBackground, tint = Color.White) {
                    Icon(Icons.Default.Close, null)
                }
                Box(Modifier.weight(1f).padding(start=if(!model.privacy.options.privateMode) 52.dp else 0.dp), contentAlignment = Alignment.Center) {
                    Row(Modifier.background(Color.Black.copy(alpha = .68f), CircleShape)
                        .padding(horizontal = 12.dp, vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        if (incognito) PrivateIcon(Color.White)
                        Text(when {
                            incognito && visit.preview -> "无痕试读"
                            incognito -> "无痕阅读"
                            visit.preview -> "试读 · ${book.title}"
                            parts>1 -> "分镜 ${part+1} / $parts"
                            else -> book.title
                        }, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center,
                            fontWeight = FontWeight.SemiBold, color = Color.White, fontSize = 15.sp)
                    }
                }
                if (!model.privacy.options.privateMode) {
                    val marked = page in book.notes.bookmarks
                    RoundAction(if (marked) "移除书签" else "添加书签", { model.markPage(book,page) },
                        background = if (marked) Berry else ToolBackground, tint = Color.White) {
                        Symbol(Glyph.Mark,Color.White,filled=marked)
                    }
                }
                if (!vertical && zoom.scale>1f) RoundAction("恢复原比例",
                    {zoom.reset()},background=ToolBackground,tint=Color.White){ZoomIcon(true)}
                RoundAction("阅读选项",{openMenu(ReaderPanel.More)},background=ToolBackground,tint=Color.White) {
                    Text("•••",color=Color.White)
                }
            }
            Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth()
                .navigationBarsPadding().displayCutoutPadding()
                .pointerInput(Unit) { detectTapGestures { } }
                .padding(start = 14.dp, end = 14.dp, bottom = 12.dp),
                horizontalAlignment = Alignment.CenterHorizontally) {
                if (temporary) {
                    VisitActions(visit, incognito, ready, { navigate(visit.resume()) }, { navigate(visit.confirm()) })
                }
                if (book.count > 1) {
                    if (!landscape && style.strip && (!book.online || volume.pages.getOrNull(page - 1)?.thumb != null)) {
                        Filmstrip(model.images, volume, selected, ::seek)
                    }
                    Slider(
                        value = slider ?: page.toFloat(), onValueChange = { slider = it },
                        onValueChangeFinished = { slider?.roundToInt()?.let(::seek) },
                        valueRange = 1f..book.count.toFloat(),
                        thumb = {
                            Box(Modifier.width(17.dp).height(48.dp), contentAlignment = Alignment.Center) {
                                Box(Modifier.size(17.dp).shadow(2.dp, CircleShape).background(Color.White, CircleShape))
                            }
                        },
                        track = {
                            Canvas(Modifier.fillMaxWidth().height(4.dp)) {
                                val y = size.height / 2
                                val fraction = ((slider ?: page.toFloat()) - 1f) / (book.count - 1)
                                drawLine(Color.White.copy(.34f), Offset(0f, y), Offset(size.width, y),
                                    size.height, StrokeCap.Round)
                                drawLine(Color.White, Offset(0f, y), Offset(size.width * fraction, y),
                                    size.height, StrokeCap.Round)
                            }
                        },
                        modifier = Modifier.fillMaxWidth()
                            .windowInsetsPadding(WindowInsets.systemGestures.only(WindowInsetsSides.Horizontal))
                            .height(34.dp).actionLabel("阅读进度")
                    )
                }
                Row(Modifier.fillMaxWidth().background(ToolBackground, CircleShape)
                    .padding(horizontal = 8.dp, vertical = 2.dp), horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically) {
                    IconButton({openMenu(ReaderPanel.Pages)},modifier=Modifier.actionLabel("全部页面")){
                        Symbol(Glyph.Grid,Color.White,Modifier.size(19.dp))
                    }
                    IconButton({model.annotate(book){it.copy(favorite=!it.favorite)}},modifier=Modifier.actionLabel(if(book.notes.favorite)"取消收藏" else "收藏")){
                        Symbol(Glyph.Heart,if(book.notes.favorite)Coral else Color.White,Modifier.size(20.dp),book.notes.favorite)
                    }
                    TextButton({ jumping = true }, modifier = Modifier.weight(1f).heightIn(min = 48.dp).actionLabel("跳页")) {
                        val text = if(dual && slider==null && frame.first!=frame.last)
                            "${frame.first}–${frame.last} / ${book.count}" else "$selected / ${book.count}"
                        Text(text, color = Color.White, fontSize = 16.sp,
                            fontWeight = FontWeight.SemiBold, maxLines = 1)
                    }
                    SaveBook(model,book,Color.White)
                    IconButton({openMenu(ReaderPanel.Options)},modifier=Modifier.actionLabel("阅读设置")){
                        Symbol(Glyph.Tune,Color.White,Modifier.size(20.dp))
                    }
                }
            }
        }
    }
    sheet?.let { current ->
        ReaderSheet(model,volume,actionPage.coerceIn(1,book.count),current,{sheet=it},::seek,
            { style=it; controls=it.controls; part=0; parts=1 },toList,nextBook)
    }
    if (jumping) JumpDialog(page, book.count, { jumping = false }) { jumping = false; seek(it) }
}

@Composable
private fun PageSurface(
    model: ShelfModel, volume: Volume, index: Int, active: Boolean, zoom: Zoom,
    style: ReaderStyle, part: Int, sections: (Int) -> Unit, displayed: (Int?) -> Unit,
    wide: () -> Unit, more: () -> Unit, tap: (Float) -> Unit
) {
    var retry by remember { mutableIntStateOf(0) }
    val state = picture(model.images, volume, index, Artwork.Reader, retry)
    val currentTap by rememberUpdatedState(tap)
    val currentMore by rememberUpdatedState(more)
    val sheet = paper(state.bitmap,style,part,true)
    val bitmap=sheet.bitmap
    val filter=remember(style) {style.filter()}
    LaunchedEffect(active,bitmap,sheet.count,style.layout) {
        if (bitmap!=null && bitmap.width>bitmap.height) wide()
        if (active) {
            displayed(if (bitmap != null) index + 1 else null)
            sections(sheet.count)
        }
    }
    Box(Modifier.fillMaxSize().clip(androidx.compose.ui.graphics.RectangleShape)
        .pointerInput(zoom) {
            detectTapGestures(
                onDoubleTap = { zoom.toggle(it - Offset(size.width / 2f, size.height / 2f)) },
                onLongPress = { currentMore() },
                onTap = { currentTap(it.x / size.width) }
            )
        }, contentAlignment = Alignment.Center) {
        when {
            bitmap != null -> {
                Image(bitmap.asImageBitmap(), "第 ${index + 1} 页", contentScale = ContentScale.Fit,colorFilter = filter,
                    modifier = Modifier.fillMaxSize()
                        .pointerInput(zoom, bitmap) {
                            zoom.viewport = size
                            zoom.aspect = bitmap.width.toFloat() / bitmap.height
                            if (style.fitWidth && zoom.scale==1f && size.height>0) {
                                val target = (size.width.toFloat()/size.height/zoom.aspect).coerceIn(1f,5f)
                                if (target>1.01f) zoom.apply(target,Offset(0f,size.height.toFloat()*3),Offset.Zero)
                            }
                            awaitEachGesture {
                                awaitFirstDown(requireUnconsumed = false, pass = PointerEventPass.Initial)
                                var panning = false
                                var distance = Offset.Zero
                                do {
                                    val event = awaitPointerEvent(PointerEventPass.Initial)
                                    val count = event.changes.count { it.pressed }
                                    val pan = event.calculatePan()
                                    distance += pan
                                    if (count >= 2 || (zoom.scale > 1f && distance.getDistance() > viewConfiguration.touchSlop))
                                        panning = true
                                    if (panning && count > 0) {
                                        val center = event.calculateCentroid(useCurrent = false)
                                        if (center.isSpecified) {
                                            zoom.apply(event.calculateZoom(), pan,
                                                center - Offset(size.width / 2f, size.height / 2f))
                                        }
                                        event.changes.forEach { it.consume() }
                                    }
                                } while (event.changes.any { it.pressed })
                            }
                        }.graphicsLayer {
                            scaleX = zoom.scale
                            scaleY = zoom.scale
                            translationX = zoom.offset.x
                            translationY = zoom.offset.y
                        })
            }
            state.error != null -> Column(Modifier.padding(30.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Text(state.error, color = Color.White, textAlign = TextAlign.Center)
                Spacer(Modifier.height(12.dp))
                Primary("重新加载", { retry++ })
            }
            else -> CircularProgressIndicator(color = Color.White)
        }
    }
}

private class Zoom {
    var scale by mutableFloatStateOf(1f)
    var offset by mutableStateOf(Offset.Zero)
    var viewport = IntSize.Zero
    var aspect = 1f
    fun reset() {
        scale = 1f
        offset = Offset.Zero
    }
    fun toggle(at: Offset = Offset.Zero) {
        if (scale > 1f) reset() else apply(2.5f, Offset.Zero, at)
    }
    fun apply(factor: Float, pan: Offset, focal: Offset) {
        val newScale = (scale * factor).coerceIn(1f, 5f)
        if (newScale <= 1.005f) return reset()
        val w = viewport.width.toFloat()
        val h = viewport.height.toFloat()
        val limitX = ((minOf(w, h * aspect) * newScale - w) / 2).coerceAtLeast(0f)
        val limitY = ((minOf(h, w / aspect) * newScale - h) / 2).coerceAtLeast(0f)
        val result = (offset - focal) * (newScale / scale) + focal + pan
        scale = newScale
        offset = Offset(result.x.coerceIn(-limitX, limitX), result.y.coerceIn(-limitY, limitY))
    }
}
