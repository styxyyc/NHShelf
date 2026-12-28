package io.github.styxyyc.nhshelf

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

@Composable
internal fun SaveBook(model:ShelfModel,book:Book,tint:androidx.compose.ui.graphics.Color=tones.onSurface) {
    val files=model.downloads
    val queued=files.queue.any{it.id==book.id}
    val ready=book.fileBook || files.coverage[book.id]?.complete==true
    val label=when{ready->"已保存";queued->"下载中";else->"下载"}
    IconButton({
        when{
            ready->model.notify(if(book.mounted)"原位置只读挂载" else "已保存在本机")
            queued->model.notify("已在下载队列")
            else->files.enqueue(book,if(files.coverage.containsKey(book.id))1 else 0)
        }
    },modifier=Modifier.actionLabel(label)){
        if(ready)Text("✓",color=tint,fontSize=21.sp)
        else if(queued)CircularProgressIndicator(Modifier.size(18.dp),color=tint,strokeWidth=2.dp)
        else Symbol(Glyph.Save,tint,Modifier.size(20.dp))
    }
}

@Composable
internal fun DownloadScreen(model:ShelfModel,back:()->Unit,detail:(String)->Unit,read:(String,Int)->Unit) {
    val files=model.downloads
    val books=model.visibleBooks.associateBy {it.id}
    var exporting by rememberSaveable {mutableStateOf("")}
    var removing by remember {mutableStateOf<Book?>(null)}
    val save=rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/vnd.comicbook+zip")) {uri->
        val book=books[exporting]
        if(book!=null && uri!=null) files.export(book,uri)
        exporting=""
    }
    val items=books.values.mapNotNull {b->files.coverage[b.id]?.let {b to it}}
    Column(Modifier.fillMaxSize().padding(horizontal=16.dp)) {
        Header("下载"){TextButton(back){Text("导入文件")}}
        LazyColumn(verticalArrangement=Arrangement.spacedBy(10.dp),contentPadding=PaddingValues(vertical=10.dp)) {

            if(model.signedIn) item {
                Panel {SwitchRow("仅 Wi-Fi 下载",files.wifi,files::onlyWifi)}
                Hint("在应用前台保存，离开后暂停。按页任务回来后续存，整包可能需要重新获取。")
            }
            if(files.queue.isNotEmpty()) {
                item {
                    Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically) {
                        Box(Modifier.weight(1f)){Section("队列",files.queue.size)}
                        TextButton(files::pauseAll){Text("暂停全部")}
                        TextButton(files::resumeAll){Text("继续全部")}
                    }
                    if(files.blocked.isNotEmpty()) Hint(files.blocked)
                }
                items(files.queue,key={"job-"+it.id}) {job->
                    val active=job.id==files.running
                    val title=books[job.id]?.title ?: "#"+job.id.substringAfter('-')
                    Panel {
                        Column(Modifier.padding(start=15.dp,end=15.dp,top=13.dp)) {
                            Text(title,maxLines=2,overflow=TextOverflow.Ellipsis,fontWeight=FontWeight.SemiBold)
                            Hint(if(active)files.status else job.label)
                            if(active) LinearProgressIndicator(Modifier.fillMaxWidth())
                        }
                        Row(Modifier.padding(horizontal=8.dp).horizontalScroll(rememberScrollState())) {
                            if(job.runnable) TextButton({files.pause(job.id)}){Text("暂停")}
                            else TextButton({files.resume(job.id)}){Text(if(job.paused)"继续" else "重试")}
                            TextButton({files.first(job.id)}){Text("优先下载")}
                            TextButton({files.cancel(job.id)}){Text("取消任务",color=tones.error)}
                        }
                    }
                }
            }
            item {
                Section("已保存",items.size+books.values.count{it.hasCopy})
                if(items.isEmpty() && books.values.none{it.hasCopy}) Hint("在详情页点下载，或导入本机文件。")
            }
            items(books.values.filter{it.hasCopy},key={it.id}){b->ShelfRow(model,b){read(b.id,b.current)}}
            items(items,key={it.first.id}) { (book,coverage)->
                Panel {
                    Row(Modifier.fillMaxWidth().clickable {detail(book.id)}.padding(13.dp),
                        horizontalArrangement=Arrangement.spacedBy(13.dp),verticalAlignment=Alignment.CenterVertically) {
                        Poster(model.images,Volume(book),Modifier.width(66.dp).aspectRatio(.72f),radius=9)
                        Column(Modifier.weight(1f)) {
                            Text(book.title,maxLines=2,overflow=TextOverflow.Ellipsis,fontWeight=FontWeight.SemiBold)
                            Hint(coverage.label)
                            if(!coverage.complete && coverage.saved.isNotEmpty()) Hint("可读 ${coverage.ranges()}")
                        }
                    }
                    LinearProgressIndicator(progress={coverage.saved.size.toFloat()/coverage.total.coerceAtLeast(1)},
                        modifier=Modifier.fillMaxWidth().padding(horizontal=14.dp).clip(RoundedCornerShape(4.dp)))
                    Row(Modifier.padding(horizontal=7.dp).horizontalScroll(rememberScrollState())) {
                        if(coverage.saved.isNotEmpty()) TextButton({read(book.id,coverage.first(book.current))}){Text("阅读")}
                        TextButton({files.inspect(book)}){Text("检查")}
                        if(coverage.complete) TextButton({
                            exporting=book.id;save.launch("NHShelf-${book.number}.cbz")
                        }) {Text("导出 CBZ")}
                        else TextButton({files.enqueue(book,1)}){Text("补齐")}
                        TextButton({removing=book}){Text("移除",color=tones.error)}
                    }
                }
            }
        }
    }
    removing?.let { b->
        AlertDialog(onDismissRequest={removing=null},title={Text("移除离线文件？")},
            text={Text("仅移除当前账号中这本书的下载内容，收藏、书签与进度保留。")},
            confirmButton={TextButton({removing=null;files.remove(b)}){Text("移除",color=tones.error)}},
            dismissButton={TextButton({removing=null}){Text("取消")}})
    }
}
