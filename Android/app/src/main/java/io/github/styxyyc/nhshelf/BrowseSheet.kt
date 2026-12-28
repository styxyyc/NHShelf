package io.github.styxyyc.nhshelf

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.*
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.CancellationException

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun Sheet(title:String, close:()->Unit, content:@Composable ColumnScope.()->Unit) {
    ModalBottomSheet(onDismissRequest=close, sheetState=rememberModalBottomSheetState(skipPartiallyExpanded=true),
        containerColor=tones.background) {
        Column(Modifier.fillMaxWidth().fillMaxHeight(.9f).padding(horizontal=20.dp)
            .imePadding().padding(bottom=15.dp),verticalArrangement=Arrangement.spacedBy(10.dp)) {
            Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.SpaceBetween,
                verticalAlignment=Alignment.CenterVertically) {
                Section(title)
                TextButton(close){Text("关闭")}
            }
            content()
        }
    }
}

@Composable
internal fun InputField(label:String, value:String, modifier:Modifier=Modifier,
                        digits:Boolean=false, change:(String)->Unit) {
    OutlinedTextField(value,{change(if(digits) it.filter(Char::isDigit).take(8) else it.take(500))},
        modifier.fillMaxWidth(),label={Text(label)},singleLine=true,
        keyboardOptions=KeyboardOptions(keyboardType=if(digits) KeyboardType.Number else KeyboardType.Text),
        shape=androidx.compose.foundation.shape.RoundedCornerShape(14.dp))
}

@Composable
internal fun BrowseSheet(model:ShelfModel,sheet:String,close:()->Unit) {
    val online=model.online
    if(sheet=="关注条件") {
        var name by remember {mutableStateOf(if(online.feed==Feed.Search)online.term else online.name)}
        AlertDialog(onDismissRequest=close,title={Text("关注当前条件")},
            text={Column(verticalArrangement=Arrangement.spacedBy(10.dp)) {
                InputField("名称",name){name=it.take(80)}
                Hint("保存当前来源和筛选条件。同名关注将被更新。")
            }},confirmButton={ TextButton({online.subscribe(name);close()},enabled=name.isNotBlank()){Text("关注")} },
            dismissButton={TextButton(close){Text("取消")}})
        return
    }
    Sheet(when(sheet){"标签"->"标签目录";"关注"->"我的关注";else->"组合筛选"},close) {
        when(sheet) {
            "筛选" -> Filters(online,close)
            "标签" -> Directory(model,close)
            else -> {
                if(online.subscriptions.isEmpty()) Hint("在搜索、榜单或标签的作品列表中点「关注条件」，就能在这里查看新作。")
                else {
                    Primary("查看关注更新",{online.search("",Feed.Follow);close()},Modifier.fillMaxWidth())
                    Hint("合并每项关注的首页，去重后标记新作。")
                    LazyColumn {
                        items(online.subscriptions,key={it.name}) { rule ->
                            Row(verticalAlignment=Alignment.CenterVertically) {
                                Column(Modifier.weight(1f).clickable {
                                    online.search(rule.keyword,rule.feed,rule.name,rule.filter);close()
                                }.padding(vertical=12.dp)) {
                                    Text(rule.name)
                                    Hint(rule.feed.label+if(rule.filter.active)" · 已筛选" else "")
                                }
                                TextButton({online.remove(rule)}) { Text("取消关注") }
                            }
                            HorizontalDivider(color=tones.outlineVariant)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun ColumnScope.Filters(online:Online, close:()->Unit) {
    var f by remember {mutableStateOf(online.filter)}
    val lang=listOf("不限","中文","日文","英文")
    fun number(n:Int)=if(n==0) "" else n.toString()
    Column(Modifier.weight(1f).verticalScroll(rememberScrollState()),verticalArrangement=Arrangement.spacedBy(10.dp)) {
        Hint("语言")
        Choices(lang,lang.indexOf(f.language).coerceAtLeast(0)) { f=f.copy(language=if(it==0) "" else lang[it]) }
        InputField("作者",f.author){ f=f.copy(author=it) }
        Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(12.dp)) {
            InputField("最少页数",number(f.min),Modifier.weight(1f),true){f=f.copy(min=it.toIntOrNull() ?: 0)}
            InputField("最多页数",number(f.max),Modifier.weight(1f),true){f=f.copy(max=it.toIntOrNull() ?: 0)}
        }
        InputField("最低收藏数",number(f.favorites),digits=true){f=f.copy(favorites=it.toIntOrNull() ?: 0)}
        InputField("包含全部标签，用逗号分隔",f.include){ f=f.copy(include=it) }
        InputField("排除任一标签，用逗号分隔",f.exclude){ f=f.copy(exclude=it) }
        Hint("阅读进度")
        Choices(listOf("不限","未读","在读","读完"),f.progress){ f=f.copy(progress=it) }
        Hint("本机书库")
        Choices(listOf("不限","收藏","待读","书签","未入库"),f.shelf){ f=f.copy(shelf=it) }
        Hint("仅在已加载的作品中筛选。翻到下一页后继续应用。")
    }
    if(f.max>0 && f.min>f.max) Text("最多页数不能小于最少页数",color=tones.error)
    Row(verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(12.dp)) {
        TextButton({f=Narrow()}) {Text("重置")}
        Primary("应用筛选",{if(f.max==0 || f.min<=f.max) {online.apply(f);close()}},Modifier.weight(1f))
    }
}

@Composable
private fun ColumnScope.Directory(model:ShelfModel,close:()->Unit) {
    val online=model.online
    val groups=tagGroups.keys.toList()
    var type by remember {mutableStateOf("tag")}
    var query by remember {mutableStateOf("")}
    var page by remember {mutableIntStateOf(1)}
    var retry by remember {mutableIntStateOf(0)}
    var result by remember {mutableStateOf<TagPage?>(null)}
    var error by remember {mutableStateOf<String?>(null)}
    val list=rememberLazyListState()
    LaunchedEffect(type,page,retry) {
        list.requestScrollToItem(0);result=null;error=null
        if(type in tagGroups) try { result=if(model.demo) TagPage(DemoCatalog.directory.filter { it.type==type },1)
            else model.catalog.directory(type,page) }
        catch(e:CancellationException){throw e}
        catch(e:Exception){error=e.explain("标签加载失败")}
    }
    Row(Modifier.horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(7.dp)) {
        val all=if(online.isPrivate) groups else listOf("pin","hide")+groups
        for(g in all) FilterChip(type==g,{type=g;page=1;query=""},
            {Text(tagGroups[g] ?: if(g=="pin") "置顶" else "已排除")})
    }
    SearchBox(query,"查找当前页标签",{query=it}) {}
    val tags=when(type) {
        "pin" -> online.pinned.mapNotNull { row ->
            val bits=row.split('|',limit=3)
            if(bits.size==3) bits[0].toIntOrNull()?.let {SiteTag(it,bits[1],bits[2])} else null
        }
        "hide" -> online.excluded.map {SiteTag(0,it.substringBefore(':'),it.substringAfter(':'))}
        else -> result?.tags
    }
    if(tags!=null) {
        val found=tags.filter {it.name.contains(query.trim(),true)}
        if(found.isEmpty()) Hint("暂无符合条件的标签")
        LazyColumn(Modifier.weight(1f),state=list) {
            items(found) { tag ->
                Row(verticalAlignment=Alignment.CenterVertically) {
                    Text(tag.name,Modifier.weight(1f).clickable(enabled=tag.id>0){online.source(tag);close()}.padding(vertical=14.dp))
                    if(!online.isPrivate) {
                        if(tag.id>0) TextButton({online.switchTag(tag,true)}) {
                            Text(if(online.pinned.any{it.startsWith("${tag.id}|")}) "取消置顶" else "置顶")
                        }
                        TextButton({online.switchTag(tag,false)}) {
                            Text(if(tag.value in online.excluded)"恢复" else "排除",color=tones.onSurfaceVariant)
                        }
                    }
                }
                HorizontalDivider(color=tones.outlineVariant)
            }
        }
        if(type in tagGroups) Row(Modifier.fillMaxWidth(),Arrangement.SpaceBetween,Alignment.CenterVertically) {
            TextButton({page--},enabled=page>1){Text("上一页")}
            Hint("$page / ${result?.total ?: 1}")
            TextButton({page++},enabled=page<(result?.total ?: 1)){Text("下一页")}
        }
    } else if(error!=null) Message(error!!,"重试",{retry++})
    else LinearProgressIndicator(Modifier.fillMaxWidth())
}
