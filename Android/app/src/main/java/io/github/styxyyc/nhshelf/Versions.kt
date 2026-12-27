package io.github.styxyyc.nhshelf

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import java.util.UUID

internal fun List<Book>.foldVersions(enabled:Boolean)=if(!enabled) this else
    distinctBy { if(it.notes.group.isEmpty()) "id:"+it.id else "group:"+it.notes.group }

internal fun Book.alignedPage(other:Book):Int =
    (current-notes.alignment+other.notes.alignment).coerceIn(1,other.count.coerceAtLeast(1))

internal fun Book.linkVersion(other:Book,number:Int):List<Book> {
    require(id!=other.id && number in 1..other.count)
    require(notes.group.isEmpty() || other.notes.group.isEmpty() || notes.group==other.notes.group)
    val group=notes.group.ifBlank {other.notes.group.ifBlank { UUID.randomUUID().toString() }}
    if(notes.group.isBlank() && other.notes.group.isNotBlank())
        return listOf(copy(notes=notes.copy(group=group,alignment=other.notes.alignment+current-number)))
    val offset=number-current+notes.alignment
    require(offset in -20000..20000)
    return listOf(copy(notes=notes.copy(group=group)),other.copy(notes=other.notes.copy(group=group,alignment=offset)))
}

internal fun Book.unlink(all:List<Book>):List<Book> {
    val related=all.filter {it.id!=id && it.notes.group==notes.group}
    return (if(related.size==1) related+this else listOf(this)).map { it.copy(notes=it.notes.copy(group="",alignment=0)) }
}

@Composable
internal fun EditBook(model:ShelfModel,book:Book,close:()->Unit) {
    var name by remember {mutableStateOf(book.title)}
    var author by remember {mutableStateOf(book.info.author)}
    var series by remember {mutableStateOf(book.info.series)}
    var language by remember {mutableStateOf(book.info.language)}
    var number by remember {mutableStateOf(book.info.number)}
    var tags by remember {mutableStateOf(book.info.tags.joinToString("，"))}
    Sheet("编辑作品信息",close) {
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState()),verticalArrangement=Arrangement.spacedBy(10.dp)) {
            Hint("仅更新书架中的展示信息，原文件不会被改写。")
            InputField("书名",name){name=it.take(300)}
            InputField("作者",author){author=it.take(300)}
            InputField("系列",series){series=it.take(300)}
            Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(12.dp)) {
                InputField("语言",language,Modifier.weight(1f)){language=it.take(100)}
                InputField("编号",number,Modifier.weight(1f)){number=it.take(100)}
            }
            OutlinedTextField(tags,{tags=it.take(5000)},Modifier.fillMaxWidth(),label={Text("标签，逗号分隔")},minLines=2,
                shape=androidx.compose.foundation.shape.RoundedCornerShape(14.dp))
            if(name.isBlank()) Text("请填写书名",color=tones.error)
        }
        Primary("保存信息",{
            if(name.isNotBlank()) {
                model.update(book) { old ->
                    old.copy(title=name.trim(),subtitle=author.trim().ifBlank {series.trim()},
                        info=old.info.copy(author=author.trim(),series=series.trim(),language=language.trim(),number=number.trim(),
                            tags=tags.split(',','，').map {it.trim().take(100)}.filter(String::isNotEmpty).distinct().take(100),
                            edited=true))
                }
                close()
            }
        },Modifier.fillMaxWidth())
    }
}

@Composable
internal fun VersionSheet(model:ShelfModel,book:Book,detail:(String)->Unit,aligned:(String,Int)->Unit,close:()->Unit) {
    var query by remember {mutableStateOf("")}
    val others=model.visibleBooks.filter {it.id!=book.id && it.count>0}
    val peers=others.filter {book.notes.group.isNotEmpty() && it.notes.group==book.notes.group}
    var selected by remember {mutableStateOf<Book?>(null)}
    fun label(b:Book)=(if(b.online) "在线" else if(b.mounted)"挂载" else "本机")+" · "+b.label
    Sheet("版本与来源",close) {
        Hint("每个版本保留自己的进度。对齐后可从对应页试读，确认继续时再保存。")
        SearchBox(query,"查找其他版本",{query=it}) {}
        LazyColumn(Modifier.weight(1f)) {
            if(peers.isNotEmpty()) {
                item {
                    Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.SpaceBetween,verticalAlignment=Alignment.CenterVertically) {
                        Section("已关联",peers.size)
                        TextButton({model.saveBooks(book.unlink(model.visibleBooks));close()}) {Text("拆分当前版本")}
                    }
                }
                items(peers,key={it.id}) { item->
                    ToolRow(item.title,label(item)) {close();detail(item.id)}
                    Row(horizontalArrangement=Arrangement.spacedBy(10.dp)) {
                        TextButton({selected=item}) {Text("对齐页码")}
                        val target=book.alignedPage(item)
                        TextButton({close();aligned(item.id,target)}) {Text("试读第 $target 页")}
                    }
                }
            }
            item {Section("关联新版本")}
            val available=others.filter {it !in peers && it.matches(query) &&
                (book.notes.group.isEmpty() || it.notes.group.isEmpty())}
            if(available.isEmpty()) item {Hint("没有可关联的版本。可先导入其他版本，或在发现中收藏作品。")}
            items(available,key={it.id}) {item->ToolRow(item.title,label(item)) {selected=item}}
        }
    }
    selected?.let { item->
        var page by remember(item.id){mutableStateOf(book.alignedPage(item).toString())}
        val n=page.toIntOrNull() ?: 0
        AlertDialog(onDismissRequest={selected=null},title={Text("对齐第 ${book.current} 页")},text={
            Column(verticalArrangement=Arrangement.spacedBy(10.dp)) {
                Text(item.title)
                InputField("对应页码（1–${item.count}）",page,digits=true){page=it}
            }
        },confirmButton={TextButton({
            val linked=runCatching {book.linkVersion(item,n)}.getOrNull()
            if(linked!=null) {model.saveBooks(linked);selected=null;close()}
            else model.notify("对齐页差过大")
        },enabled=n in 1..item.count){Text("确认关联")}},dismissButton={TextButton({selected=null}) {Text("取消")}})
    }
}
