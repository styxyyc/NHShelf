package io.github.styxyyc.nhshelf

import android.net.Uri
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

@Composable
internal fun FilesScreen(model:ShelfModel,back:()->Unit,detail:(String)->Unit) {
    val files=model.files
    val books=model.visibleBooks.filter {it.fileBook}
    var opened by rememberSaveable {mutableStateOf<Uri?>(null)}
    var repair by rememberSaveable {mutableStateOf("")}
    var remove by remember {mutableStateOf<Book?>(null)}
    var all by rememberSaveable {mutableStateOf(false)}
    var tick by remember {mutableIntStateOf(0)}
    var mediaBytes by remember {mutableStateOf(0L)}
    var usage by remember {mutableStateOf(0L to 0L)}
    var mb by remember {mutableIntStateOf(model.value("cacheMb",8..96,48))}
    val masses=listOf(16,32,48,64,96)
    val open=rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { if(it.isNotEmpty()) files.add(it) }
    val folder=rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree(),files::folderImages)
    val mount=rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) {
        if(it.isNotEmpty()) files.add(it,mount=true)
    }
    val relink=rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) {uri->
        val old=books.find {it.id==repair}
        if(uri!=null && old!=null) files.add(listOf(uri),mount=old.mounted,repair=old)
        repair=""
    }
    val mountRoot=rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) {uri->
        if(files.root(uri)) opened=uri
    }
    fun size(bytes:Long)=android.text.format.Formatter.formatShortFileSize(model.app,bytes)
    LaunchedEffect(books,tick) {
        mediaBytes=withContext(Dispatchers.IO) { model.catalog.media.size() }
        usage=withContext(Dispatchers.IO) {model.library.storage() to model.library.mounts.size()}
    }
    val duplicates=books.filter {it.info.fingerprint.isNotEmpty()}.groupBy {it.info.fingerprint}.filterValues {it.size>1}
    val lost=files.lost
    ToolScreen("文件与存储",back) {
        Panel("导入到本机") {
            ToolRow("选择文件","多选压缩包，或把散图按文件名合成一本") {open.launch(arrayOf("*/*"))}
            ToolRow("从图片文件夹导入","只读取当前目录的图片") {folder.launch(null)}
        }
        Panel("只读挂载") {
            ToolRow("挂载文件","直接阅读原位置的 CBZ 或 ZIP") { mount.launch(arrayOf("*/*")) }
            ToolRow("连接文件夹","浏览子目录，选择要加入书架的作品") {mountRoot.launch(null)}
            files.roots.forEach {root->
                ToolRow(root.lastPathSegment?.substringAfterLast(':').orEmpty().ifBlank {"已连接目录"},"打开目录") {opened=root}
            }
        }
        Panel("书库检查") {
            ToolRow("刷新与检查文件",if(!files.checked)"检查失联、损坏与重复内容" else "${lost.size} 本需修复 · ${duplicates.size} 组疑似重复") {
                files.review()
            }
            if(books.isNotEmpty()) ToolRow(if(all) "收起文件" else "管理本机与挂载文件","共 ${books.size} 本") {all=!all}
        }
        if(duplicates.isNotEmpty()) {
            Panel("疑似重复 · 未自动合并") {
                duplicates.values.forEach { rows->
                    rows.forEach { item -> ToolRow(item.title,"${item.count} 页 · ${item.info.fingerprint.take(6)}") {detail(item.id)} }
                }
            }
        }
        val visible=if(all) books else books.filter {it.id in lost}
        if(visible.isNotEmpty()) Panel {
            for(book in visible) {
                ToolRow(book.title,when {
                    book.id in lost->"失联或损坏，请重新关联"
                    book.mounted->"只读挂载 · ${size(book.bytes)}"
                    else->"本机副本 · ${size(book.bytes)}"
                }) {detail(book.id)}
                Row(Modifier.fillMaxWidth().padding(horizontal=9.dp),horizontalArrangement=Arrangement.End) {
                    TextButton({repair=book.id;relink.launch(arrayOf("*/*"))}) {Text(if(book.mounted)"重新授权" else "修复副本")}
                    TextButton({remove=book}) {Text(if(book.mounted)"卸载" else "移除",color=tones.error)}
                }
            }
        }
        Panel("存储占用") {
            Column(Modifier.padding(16.dp),verticalArrangement=Arrangement.spacedBy(9.dp)) {
                Text("本机副本  ${size(usage.first)}")
                if(model.signedIn) Text("离线下载  ${size(model.downloads.coverage.values.sumOf {it.bytes})}")
                Text("临时文件  ${size(usage.second)}")
                Text("在线图片缓存  ${size(mediaBytes)} / 192 MB")
                Text("图片内存  ${size(model.images.usage.toLong())} / ${size(model.images.limit.toLong())}")
                Hint("缓存上限 · 实际值受手机内存限制")
                Choices(masses.map {"$it MB"},masses.indexOf(mb)) {i->
                    mb=masses[i];model.images.resize(mb);model.store("cacheMb",mb.toString());tick++
                }
            }
            ToolRow("清理缓存","保留书籍、离线内容与阅读记录") {
                model.operation("正在清理缓存", {
                    model.library.mounts.clear()
                    model.images.clear()
                    model.catalog.media.clear()
                    model.catalog.clearLatest()
                    model.catalog.forget()
                }) {tick++;model.notify("已清理临时文件与图片缓存")}
            }
        }
        Hint("只读挂载不会修改原文件。部分文件提供方需要在打开时创建临时副本。")
    }
    opened?.let {root->TreeBrowser(model,root) {opened=null}}
    remove?.let {book->
        AlertDialog({remove=null},title={Text(if(book.mounted)"卸载这本书？" else "从书架移除？")},
            text={Text("此操作将移除应用内的记录与副本，外部原文件会保留。")},
            confirmButton={TextButton({model.remove(book) {remove=null} }) {Text("确认移除",color=tones.error)}},
            dismissButton={TextButton({remove=null}) {Text("取消")}})
    }
}

@Composable
private fun TreeBrowser(model:ShelfModel,root:Uri,close:()->Unit) {
    var stack by remember {mutableStateOf(listOf<TreeFile>())}
    var items by remember {mutableStateOf<List<TreeFile>?>(null)}
    var retry by remember {mutableIntStateOf(0)}
    var error by remember {mutableStateOf<String?>(null)}
    val path=stack.lastOrNull()
    val list=rememberLazyListState()
    LaunchedEffect(root,path,retry) {
        items=null;error=null
        try {
            items=withContext(Dispatchers.IO) {
                val tree=FilesTree(model.app,root)
                val result=if(path==null) tree.list() else tree.list(path.uri)
                result.filter {it.folder || it.name.substringAfterLast('.',"").lowercase() in setOf("cbz","zip")}
                    .sortedByDescending {it.folder}
            }
            list.requestScrollToItem(0)
        } catch(e:CancellationException){throw e}
        catch(e:Exception){error=e.explain("目录失效，请重新连接文件夹")}
    }
    Sheet("浏览文件夹",close) {
        BackHandler(path!=null){stack=stack.dropLast(1)}
        Row(Modifier.fillMaxWidth(),Arrangement.SpaceBetween,Alignment.CenterVertically) {
            if(path!=null) TextButton({stack=stack.dropLast(1)}) {Text("上一级")}
            else TextButton({model.files.root(root,false);close()}) {Text("移除目录入口")}
            TextButton({retry++}) {Text("刷新")}
        }
        Hint(path?.name ?: root.lastPathSegment?.substringAfterLast(':').orEmpty())
        val rows=items
        if(rows!=null) {
            val files=rows.filterNot {it.folder}
            if(rows.isEmpty()) Hint("当前目录没有可挂载的作品")
            LazyColumn(Modifier.weight(1f),state=list) {
                items(rows) { file ->
                    Row(Modifier.fillMaxWidth().clickable {
                        if(file.folder) stack=stack+file else {
                            model.files.add(listOf(file.uri),mount=true,fromFolder=true)
                            close()
                        }
                    }.padding(vertical=15.dp),verticalAlignment=Alignment.CenterVertically,
                        horizontalArrangement=Arrangement.spacedBy(12.dp)) {
                        Symbol(if(file.folder) Glyph.Folder else Glyph.Books,if(file.folder) Amber else Ocean)
                        Text(file.name,Modifier.weight(1f),maxLines=2,overflow=TextOverflow.Ellipsis)
                        if(file.folder) Chevron(true,tones.onSurfaceVariant) else Hint("挂载")
                    }
                    HorizontalDivider(color=tones.outlineVariant)
                }
            }
            if(files.isNotEmpty()) Primary("挂载当前目录 · ${files.size} 本",{
                model.files.add(files.map {it.uri},mount=true,fromFolder=true);close()
            },Modifier.fillMaxWidth())
        } else if(error!=null) Message(error!!,"重试",{retry++})
        else LinearProgressIndicator(Modifier.fillMaxWidth())
    }
}
