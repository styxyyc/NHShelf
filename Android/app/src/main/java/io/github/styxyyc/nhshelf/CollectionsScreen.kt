package io.github.styxyyc.nhshelf

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.time.Instant
import java.time.ZoneId

private fun Long.day(): String = Instant.ofEpochMilli(this).atZone(ZoneId.systemDefault()).toLocalDate().toString()

internal fun Book.activityLog(): List<ReadingDay> =
    if(notes.days.isEmpty() && opened > 0 && page > 0) listOf(ReadingDay(opened.day(),page)) else notes.days

internal fun Book.inSmartList(which: String, now: Long): Boolean = when (which) {
    "收藏" -> notes.favorite
    "待读" -> notes.later
    "书签" -> notes.bookmarks.isNotEmpty()
    "收藏未读" -> notes.favorite && page == 0
    "搁置超过两周" -> inProgress && opened > 0 && now - opened >= 14*86400000L
    "已隐藏续读" -> notes.hidden
    else -> false
}

@Composable
internal fun PersonalLibrary(model: ShelfModel, initial: String, back: () -> Unit, detail: (String) -> Unit,
                             read: (String,Int) -> Unit) {
    var mode by rememberSaveable { mutableStateOf(initial) }
    var custom by rememberSaveable { mutableStateOf<String?>(null) }
    var rename by remember { mutableStateOf<String?>(null) }
    var input by remember { mutableStateOf("") }
    var remove by remember { mutableStateOf(false) }
    var selection by remember { mutableStateOf(false) }
    var revision by remember { mutableIntStateOf(0) }
    val now = remember { System.currentTimeMillis() }
    val books = model.visibleBooks
    val lists = remember(books,revision) { model.collections() }
    fun goBack() {
        if (custom != null || mode != initial) { custom = null; mode = initial }
        else back()
    }
    BackHandler(onBack = ::goBack)
    if (custom == null && mode == "智能筛选") {
        SmartShelf(model, ::goBack, detail)
        return
    }
    if (custom == null && mode == "书单") {
        ToolScreen("我的书单",::goBack) {
            Panel("智能书单") {
                MenuItem("智能筛选",Glyph.Layers,Plum,"阅读状态、作者与页数") { mode = "智能筛选" }
                listOf("收藏未读","搁置超过两周","已隐藏续读").forEach { name ->
                    MenuItem(name,Glyph.Layers,Plum,books.count { it.inSmartList(name,now) }.toString()) { mode = name }
                }
            }
            Panel("自建书单") {
                MenuItem("新建书单",Glyph.Folder,tones.primary) { input = ""; rename = "" }
                for (name in lists) MenuItem(name,Glyph.List,Ocean,books.count { name in it.notes.lists }.toString()) { custom = name }
            }
        }
    } else {
        val name = custom
        val items = books.filter { if (name != null) name in it.notes.lists else it.inSmartList(mode,now) }
        Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
            Header(name ?: mode,::goBack) {
                if (name != null) TextButton({ selection = true }) { Text("编辑") }
            }
            if (name != null) Row {
                TextButton({ input = name; rename = name }) { Text("重命名") }
                TextButton({remove = true}) { Text("删除书单",color = tones.error) }
            }
            if (items.isEmpty()) {
                Message(when {
                    name != null -> "还没有作品，点编辑加入图书"
                    mode == "书签" -> "阅读时点书签图标，或长按详情里的缩略图"
                    else -> "这里还没有作品"
                },if(name != null) "加入图书" else "返回",{ if (name == null) goBack() else selection = true })
            } else LazyColumn(Modifier.fillMaxSize(),contentPadding = PaddingValues(bottom = 24.dp)) {
                items(items,key = { it.id }) { book ->
                    ShelfRow(model,book,suffix = {
                        if (mode == "已隐藏续读" && name == null) {
                            TextButton({model.annotate(book) { it.copy(hidden = false) }}) { Text("恢复") }
                        } else Chevron(true,tones.onSurfaceVariant)
                    }) { detail(book.id) }
                    if (mode == "书签" && name == null) {
                        LazyRow(Modifier.fillMaxWidth().padding(start = 6.dp),horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            items(book.notes.bookmarks.sorted()) { number ->
                                InputChip(selected = false, onClick = {read(book.id,number)},
                                    label = { Text("第 $number 页") })
                            }
                        }
                    }
                    HorizontalDivider(color = tones.outlineVariant.copy(.5f))
                }
            }
        }
        if (name != null && selection) {
            var chosen by remember { mutableStateOf(items.mapTo(mutableSetOf()) { it.id }.toSet()) }
            AlertDialog(onDismissRequest = {selection=false},title = {Text("编辑书单 · ${chosen.size} 本")},text = {
                LazyColumn(Modifier.heightIn(max = 380.dp)) {
                    items(books,key = { it.id }) { b ->
                        Row(Modifier.fillMaxWidth().clickable {
                            chosen = if(b.id in chosen) chosen-b.id else chosen+b.id
                        }.heightIn(min = 52.dp), verticalAlignment = Alignment.CenterVertically) {
                            Checkbox(b.id in chosen,null,Modifier.padding(end=9.dp))
                            Text(b.title,maxLines = 2,fontSize = 15.sp)
                        }
                    }
                }
            },confirmButton = { TextButton({
                model.saveBooks(books.filter { (it.id in chosen) != (name in it.notes.lists) }.map { b ->
                    val listsNow = b.notes.lists
                    b.copy(notes = b.notes.copy(lists = if (b.id in chosen) listsNow+name else listsNow-name))
                })
                selection=false
            }) { Text("保存") } }, dismissButton = { TextButton({selection=false}) {Text("取消")} })
        }
    }
    rename?.let { prev ->
        AlertDialog(onDismissRequest = {rename=null},title = {Text(if(prev.isBlank()) "新建书单" else "重命名")},
            text = {OutlinedTextField(input,{input=it.take(60)},singleLine = true,label = { Text("书单名称") })},
            confirmButton = {TextButton({
                if(model.renameCollection(prev.ifBlank { null },input)) {
                    custom = input.trim()
                    rename = null
                    revision++
                }
            },enabled = input.isNotBlank()) {Text("保存")}},
            dismissButton = {TextButton({rename=null}){Text("取消")}})
    }
    if(remove) AlertDialog(onDismissRequest = {remove=false},title = {Text("删除书单？")},
        text = {Text("书架里的作品和阅读进度都会保留。")},
        confirmButton = {TextButton({
            model.renameCollection(custom,null)
            revision++
            remove=false
            custom=null
        }) {Text("删除",color=tones.error)}}, dismissButton = {TextButton({remove=false}) {Text("取消")}})
}

private fun timeLabel(seconds: Long) = when {
    seconds >= 3600 -> "${seconds/3600} 时 ${seconds/60%60} 分"
    seconds >= 60 -> "${seconds/60} 分"
    else -> "$seconds 秒"
}

@Composable
internal fun HistoryScreen(model: ShelfModel, back: () -> Unit, read: (String,Int) -> Unit) {
    val books = model.visibleBooks
    val grouped = remember(books) {
        books.sortedByDescending { it.opened }.flatMap { b -> b.activityLog().map { b to it } }
            .groupBy { it.second.date }.toSortedMap(reverseOrder())
    }
    val all = grouped.values.flatten()
    var editing by remember { mutableStateOf(false) }
    var selected by remember { mutableStateOf(emptySet<String>()) }
    var confirm by remember { mutableStateOf(false) }
    val ids = all.map { it.first.id }.toSet()
    BackHandler(editing) { editing = false; selected = emptySet() }
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        Header("阅读历史",back) {
            if (ids.isNotEmpty()) TextButton({editing=!editing; selected=emptySet()}) {Text(if(editing) "取消" else "管理")}
        }
        if (editing) Row(Modifier.fillMaxWidth(),horizontalArrangement = Arrangement.SpaceBetween) {
            TextButton({selected = if(selected == ids) emptySet() else ids}) {Text(if(selected==ids) "取消全选" else "全选")}
            TextButton({confirm=true},enabled=selected.isNotEmpty()) {Text("清理 ${selected.size} 本",color=tones.error)}
        }
        LazyColumn(Modifier.fillMaxSize(),contentPadding = PaddingValues(bottom=18.dp)) {
            item {
                Column(Modifier.fillMaxWidth().background(Brush.horizontalGradient(listOf(tones.primaryContainer,
                    tones.surfaceVariant)),RoundedCornerShape(22.dp)).padding(20.dp)) {
                    Hint("累计前台阅读")
                    Text(timeLabel(all.sumOf { it.second.seconds }),fontSize = 30.sp,fontWeight = FontWeight.Bold,
                        modifier = Modifier.padding(vertical=9.dp))
                    Text("${grouped.size} 天   ·   ${ids.size} 本   ·   完读 ${all.sumOf { it.second.finishes }} 次",
                        color=tones.onSurfaceVariant,fontSize=14.sp)
                }
            }
            if (grouped.isEmpty()) item { Spacer(Modifier.height(25.dp)); Hint("开始正式阅读后，阅读记录会按日期显示在这里。") }
            for ((date,visits) in grouped) {
                item { Text(date,fontWeight = FontWeight.SemiBold,modifier=Modifier.padding(vertical=13.dp)) }
                items(visits) { (b,day) ->
                    ShelfRow(model,b,"第 ${day.page} 页  ·  "+timeLabel(day.seconds),day.page-1,
                        suffix={ if(editing) Checkbox(b.id in selected,null) else Chevron(true,tones.onSurfaceVariant) }) {
                        if(editing) selected = if (b.id in selected) selected-b.id else selected+b.id
                        else read(b.id,day.page)
                    }
                }
            }
        }
    }
    if(confirm) AlertDialog(onDismissRequest = {confirm=false},title = { Text("清理阅读记录？") },
        text = { Text("选中作品的历史、续读进度和时长将清空。书籍、收藏和书签都会保留。") },
        confirmButton = {TextButton({
            model.saveBooks(books.filter { it.id in selected }.map { it.copy(page=0,opened=0,notes=it.notes.cleanHistory()) })
            selected= emptySet()
            confirm=false
            editing=false
        }) {Text("确认清理",color=tones.error)}},dismissButton = {TextButton({confirm=false}) {Text("取消")}})
}
