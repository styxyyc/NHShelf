package io.github.styxyyc.nhshelf

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import org.json.JSONArray

internal fun ShelfModel.preference(key: String, default: String = "") = prefs.getString(key,default) ?: default
internal fun ShelfModel.store(key: String, value: String) = prefs.edit().putString(key,value).apply()
internal fun ShelfModel.value(key: String, range: IntRange, default: Int = range.first) =
    preference(key).toIntOrNull()?.takeIf { it in range } ?: default
internal fun ShelfModel.list(key: String) = runCatching { JSONArray(preference(key,"[]")).strings() }.getOrDefault(emptyList())
internal fun ShelfModel.storeList(key: String, entries: Collection<String>) = store(key,JSONArray(entries.distinct()).toString())

internal fun ShelfModel.annotate(book: Book, change: (Notes) -> Notes) {
    update(book) { it.copy(notes = change(it.notes)) }
}

internal fun ShelfModel.markPage(book: Book, number: Int) {
    if (number !in 1..book.count) return
    annotate(book) { old ->
        val marked = number in old.bookmarks
        old.copy(bookmarks = if (marked) old.bookmarks - number else old.bookmarks + number)
    }
}

internal fun ShelfModel.collections(): List<String> =
    (list("collections") + books.orEmpty().flatMap { it.notes.lists }).distinct().sorted()

internal fun ShelfModel.renameCollection(from: String?, title: String?): Boolean {
    val original = collections()
    val to = title?.trim()?.take(60)
    if (to != null && (to.isEmpty() || (to != from && to in original))) {
        notify("书单名称为空或已存在")
        return false
    }
    storeList("collections",original.filter { it != from } + listOfNotNull(to))
    if (from != null && from != to) {
        saveBooks(books.orEmpty().filter { from in it.notes.lists }.map { b ->
            b.copy(notes = b.notes.copy(lists = (b.notes.lists - from) + listOfNotNull(to)))
        })
    }
    return true
}

@Composable
internal fun ReadingTime(model: ShelfModel, id: String, recording: Boolean) {
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    DisposableEffect(lifecycle, id, recording) {
        var started = 0L
        fun stop() {
            if (started == 0L) return
            val interval = (android.os.SystemClock.elapsedRealtime() - started).coerceAtLeast(0)
            started = 0
            model.addReadingTime(id,interval)
        }
        val observer = LifecycleEventObserver { _,event ->
            if (event == Lifecycle.Event.ON_RESUME && recording) started = android.os.SystemClock.elapsedRealtime()
            if (event == Lifecycle.Event.ON_PAUSE) stop()
        }
        lifecycle.addObserver(observer)
        onDispose { lifecycle.removeObserver(observer); stop() }
    }
}

@Composable
internal fun ShelfRow(model: ShelfModel, book: Book, note: String = book.label, index: Int = 0,
                      suffix: @Composable () -> Unit = {}, click: () -> Unit) {
    Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(13.dp)).clickable(onClick = click)
        .padding(horizontal = 8.dp,vertical = 7.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(13.dp)) {
        Poster(model.images, Volume(book), Modifier.width(55.dp).aspectRatio(.72f), index,
            if (index > 0 && !book.online) Artwork.Preview else Artwork.Cover, radius = 7)
        Column(Modifier.weight(1f),verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(book.title,fontWeight = FontWeight.SemiBold,fontSize = 15.sp,lineHeight = 20.sp,
                maxLines = 2,overflow = TextOverflow.Ellipsis)
            Text(note,fontSize = 13.sp,lineHeight = 18.sp,color = tones.onSurfaceVariant,maxLines = 3,overflow = TextOverflow.Ellipsis)
            if(book.inProgress) ProgressLine(book)
        }
        suffix()
    }
}

@Composable
internal fun BatchDialog(model: ShelfModel, books: List<Book>, initial: Set<String>, close: () -> Unit) {
    var chosen by remember { mutableStateOf(initial) }
    val all = books.mapTo(mutableSetOf()) { it.id }
    var destination by remember { mutableStateOf(false) }
    var name by remember { mutableStateOf("") }
    val listNames = remember { model.collections() }
    fun apply(map: (Book) -> Book) {
        if (chosen.isEmpty()) return
        model.saveBooks(books.filter { it.id in chosen }.map(map))
        model.notify("已更新 ${chosen.size} 本")
        close()
    }
    AlertDialog(onDismissRequest = close,title = { Text(if (destination) "加入书单" else "已选 ${chosen.size} 本") },
        text = {
            Column {
                if (destination) {
                    OutlinedTextField(name,{ name=it.take(60) }, Modifier.fillMaxWidth(),
                        label = { Text("新书单名称") },singleLine = true)
                    TextButton({
                        if (model.renameCollection(null,name)) {
                            val title = name.trim()
                            apply { b -> b.copy(notes = b.notes.copy(lists = b.notes.lists + title)) }
                        }
                    },enabled = name.isNotBlank()) { Text("新建并加入") }
                    LazyColumn(Modifier.heightIn(max = 270.dp)) {
                        items(listNames) { title ->
                            ToolRow(title) { apply { b -> b.copy(notes = b.notes.copy(lists = b.notes.lists + title)) } }
                        }
                    }
                } else {
                    TextButton({ chosen = if (all == chosen) emptySet() else all }) {
                        Text(if (all == chosen) "取消全选" else "全选")
                    }
                    LazyColumn(Modifier.heightIn(max = 230.dp)) {
                        items(books,key = {it.id}) { b ->
                            Row(Modifier.fillMaxWidth().clickable {
                                chosen = if (b.id in chosen) chosen - b.id else chosen + b.id
                            }.heightIn(min = 48.dp),verticalAlignment = Alignment.CenterVertically) {
                                Checkbox(b.id in chosen,null,Modifier.padding(horizontal = 8.dp))
                                Text(b.title,maxLines = 2,overflow = TextOverflow.Ellipsis,fontSize = 14.sp)
                            }
                        }
                    }
                    Row {
                        TextButton({ apply { it.copy(page = it.count,notes = it.notes.copy(offset = 0f)) } },
                            enabled = chosen.isNotEmpty()) { Text("标为已读") }
                        TextButton({ apply { it.copy(page = 0,opened = 0,notes = it.notes.copy(offset = 0f)) } },
                            enabled = chosen.isNotEmpty()) { Text("标为未读") }
                    }
                    Row {
                        TextButton({ apply { it.copy(notes = it.notes.copy(favorite = true)) } },
                            enabled = chosen.isNotEmpty()) { Text("收藏") }
                        TextButton({ apply { it.copy(notes = it.notes.copy(later = true)) } },
                            enabled = chosen.isNotEmpty()) { Text("加入待读") }
                    }
                }
            }
        },confirmButton = {
            if (!destination) TextButton({ destination = true },enabled = chosen.isNotEmpty()) { Text("加入书单") }
        },dismissButton = { TextButton({ if (destination) destination = false else close() }) { Text("取消") } })
}

@Composable
internal fun DetailActions(model: ShelfModel, book: Book, read: (Int,Opening) -> Unit) {
    var edit by remember { mutableStateOf(false) }
    val notes = book.notes
    if (!model.privacy.options.privateMode) {
        Row(Modifier.fillMaxWidth().padding(top = 9.dp),horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            fun label(i: Int) = when(i) {
                0 -> if (notes.favorite) "已收藏" else "收藏"
                1 -> if (notes.later) "已加待读" else "待读"
                else -> "加入书单"
            }
            listOf(Glyph.Heart,Glyph.Time,Glyph.List).forEachIndexed { i,glyph ->
                val on = i == 0 && notes.favorite || i == 1 && notes.later || i == 2 && notes.lists.isNotEmpty()
                val color = if (on) tones.primary else tones.onSurface
                Row(Modifier.weight(if(i==2) 1.13f else 1f).clip(RoundedCornerShape(16.dp))
                    .background(if (on) tones.primaryContainer else tones.surfaceVariant).clickable {
                        when(i) {
                            0 -> model.annotate(book) { it.copy(favorite = !it.favorite) }
                            1 -> model.annotate(book) { it.copy(later = !it.later) }
                            else -> edit = true
                        }
                    }.heightIn(min=49.dp),verticalAlignment=Alignment.CenterVertically,
                    horizontalArrangement=Arrangement.spacedBy(6.dp,Alignment.CenterHorizontally)) {
                    Symbol(glyph,color,Modifier.size(18.dp),on)
                    Text(label(i),color=color,fontSize=14.sp,maxLines=1)
                }
            }
        }
        if (notes.bookmarks.isNotEmpty()) {
            Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
                verticalAlignment = Alignment.CenterVertically,horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("书签",fontWeight = FontWeight.SemiBold)
                for (page in notes.bookmarks.sorted()) {
                    InputChip(selected = false,onClick = { read(page,Opening.Normal) },label = { Text("第 $page 页") })
                }
            }
        }
        if (edit) BatchDialog(model,listOf(book),setOf(book.id)) { edit = false }
    }
}
