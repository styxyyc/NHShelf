package io.github.styxyyc.nhshelf

import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.text.DateFormat
import java.time.LocalDate
import java.util.Date

@Composable
internal fun ToolScreen(title: String, back: (() -> Unit)? = null, content: @Composable ColumnScope.() -> Unit) {
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        if (back == null) PageHeading(title) else Header(title, back)
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(top = 6.dp,bottom = 22.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp), content = content)
    }
}

@Composable
internal fun Panel(label: String = "", body: @Composable ColumnScope.() -> Unit) {
    if (label.isNotEmpty()) Text(label, fontSize = 16.sp, fontWeight = FontWeight.SemiBold,
        modifier = Modifier.padding(start = 5.dp, top = 5.dp))
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(19.dp)).background(tones.surfaceVariant), content = body)
}

@Composable
internal fun Hint(text: String) {
    Text(text, fontSize = 13.sp, color = tones.onSurfaceVariant, lineHeight = 20.sp,
        modifier = Modifier.padding(horizontal = 5.dp))
}

@Composable
internal fun ToolRow(label: String, note: String = "", destructive: Boolean = false, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().clickable(onClick = onClick).heightIn(min = 57.dp)
        .padding(horizontal = 16.dp,vertical = 11.dp), verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(14.dp)) {
        Column(Modifier.weight(1f)) {
            Text(label, fontSize = 16.sp, lineHeight = 22.sp, color = if (destructive) tones.error else tones.onSurface)
            if (note.isNotEmpty()) Text(note, fontSize = 13.sp, lineHeight = 19.sp, color = tones.onSurfaceVariant,
                maxLines = 3, overflow = TextOverflow.Ellipsis)
        }
        Chevron(true, tones.onSurfaceVariant)
    }
}

@Composable
internal fun SwitchRow(label: String, value: Boolean, onClick: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().toggleable(value, role = Role.Switch, onValueChange = onClick)
        .heightIn(min = 56.dp).padding(horizontal = 15.dp),verticalAlignment = Alignment.CenterVertically) {
        Text(label,Modifier.weight(1f),fontSize = 15.sp,lineHeight = 22.sp)
        Switch(value,null)
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun Choices(values: List<String>, active: Int, choose: (Int) -> Unit) {
    FlowRow(horizontalArrangement = Arrangement.spacedBy(7.dp)) {
        values.forEachIndexed { i, name ->
            FilterChip(active == i, { choose(i) }, label = {
                Text(name,fontWeight = if (active==i) FontWeight.SemiBold else FontWeight.Normal)
            }, shape = RoundedCornerShape(13.dp), colors = FilterChipDefaults.filterChipColors(
                containerColor = tones.surface,selectedContainerColor = tones.primary,
                selectedLabelColor = tones.onPrimary,labelColor = tones.onSurface),
                border=FilterChipDefaults.filterChipBorder(true,active==i,borderColor=tones.outlineVariant))
        }
    }
}

@Composable
internal fun Manager(model: ShelfModel, privacy: () -> Unit, detail: (String) -> Unit, read: (String,Int) -> Unit) {
    var section by rememberSaveable { mutableStateOf("") }
    val back = { section = "" }
    BackHandler(section.isNotEmpty(), onBack = back)
    val hidden = model.privacy.options.privateMode
    when {
        hidden -> ToolScreen("我的") {
            Hint("隐私模式下不展示历史和个人记录，退出后可管理书库。")
            Panel { ToolRow("隐私与记录", onClick = privacy) }
        }
        section == "账号" -> AccountScreen(model,back)
        section == "下载" && model.signedIn -> DownloadScreen(model,back,detail,read)
        section == "官网" && model.signedIn -> FavoritesScreen(model,back,detail)
        section == "文件" -> FilesScreen(model,back,detail)
        section == "备份" -> BackupScreen(model,back)
        section == "历史" -> HistoryScreen(model,back,read)
        section == "阅读" -> ToolScreen("阅读偏好",back) { StyleEditor(model, null) }
        section in listOf("书签","收藏","待读","书单") -> PersonalLibrary(model,section,back,detail,read)
        else -> ToolScreen("我的") {
            val books = model.visibleBooks
            ProfileCard(books,model.profile?.name ?: "我的书库") { section = "历史" }
            Panel {
                MenuItem("逐页书签",Glyph.Mark,tones.primary,books.sumOf { it.notes.bookmarks.size }.toString()) { section="书签" }
                MenuItem("本机收藏",Glyph.Heart,Amber,books.count { it.notes.favorite }.toString()) { section="收藏" }
                MenuItem("待读",Glyph.Time,Ocean,books.count { it.notes.later }.toString()) { section="待读" }
                MenuItem("我的书单",Glyph.List,Pine) { section = "书单" }
                MenuItem("阅读历史与统计",Glyph.Layers,Plum) { section = "历史" }
            }
            Panel("阅读与数据") {
                MenuItem("阅读偏好",Glyph.Books,Amber) { section = "阅读" }
                MenuItem("文件与存储",Glyph.Folder,Plum) { section = "文件" }
                MenuItem("备份与恢复",Glyph.Cloud,Ocean) { section = "备份" }
                MenuItem("隐私与记录",Glyph.Shield,Pine,click = privacy)
            }
            Panel("在线服务") {
                MenuItem("账号与书库",Glyph.User,Ocean,model.profile?.name?.take(10) ?: "访客") {section="账号"}
                if(model.signedIn) MenuItem("下载与离线",Glyph.Save,Pine,model.downloads.queue.size.toString()) {section="下载"}
                if(model.signedIn) MenuItem("官网收藏",Glyph.Heart,tones.primary,model.favorites.rows.size.toString()) {section="官网"}
            }
            Hint("NHShelf Android · 1.2.0")
        }
    }
}

@Composable
private fun BackupScreen(model: ShelfModel, back: () -> Unit) {
    val vault = model.vault
    var code by remember { mutableStateOf("") }
    var decrypt by remember { mutableStateOf("") }
    val create = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/zip"),vault::export)
    val open = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument(),vault::preview)
    val folder = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree(),vault::enable)
    val browse = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree(),vault::browse)
    ToolScreen("备份与恢复",back) {
        Panel("完整备份") {
            SwitchRow("加密阅读记录",code.isNotBlank()) { code = if (it) Backup.newCode() else "" }
        }
        if (code.isNotBlank()) {
            Hint("请长按复制恢复码，单独保管。此码只显示在这里，丢失后无法恢复加密记录。")
            SelectionContainer {
                Text(code, color = tones.primary, modifier = Modifier.padding(8.dp), fontWeight = FontWeight.SemiBold)
            }
        }
        Primary("导出完整备份", {
            vault.transferCode = code
            create.launch("NHShelf-${LocalDate.now()}.zip")
        }, Modifier.fillMaxWidth())
        Hint("包含本机导入的漫画、进度、书签和书单。加密只保护记录，漫画副本仍为原格式。外部挂载、在线下载、凭据和应用锁不会复制。")
        Panel("自动增量备份") {
            if (vault.directory == null) ToolRow("选择备份目录","请选择专用的空目录") { folder.launch(null) }
            else {
                ToolRow("立即增量备份", vault.last) { vault.saveIncrement() }
                ToolRow("停止自动备份",destructive = true) { vault.disable() }
            }
        }
        Hint("开启后，离开应用时尝试复制新书并保留变化的记录快照。增量目录未加密，请勿使用公共目录。" +
            if (vault.directory == null && vault.last.isNotEmpty()) "  ${vault.last}" else "")
        Section("恢复")
        OutlinedTextField(decrypt,{ decrypt = it.take(80) }, Modifier.fillMaxWidth(),singleLine = true,
            label = { Text("恢复码（未加密时留空）") },
            visualTransformation = androidx.compose.ui.text.input.PasswordVisualTransformation())
        Panel {
            ToolRow("选择备份文件","检查内容后再决定是否恢复") {
                vault.transferCode = decrypt.trim()
                open.launch(arrayOf("*/*"))
            }
            ToolRow("从增量目录恢复") { browse.launch(null) }
        }
    }
    if (vault.choices.isNotEmpty()) AlertDialog(onDismissRequest = { vault.pick(null) },title = { Text("选择记录快照") },
        text = {
            LazyColumn(Modifier.heightIn(max = 340.dp)) {
                items(vault.choices) { file ->
                    ToolRow(DateFormat.getDateTimeInstance().format(Date(file.modified)),file.name.take(17)) { vault.pick(file) }
                }
            }
        },confirmButton = { TextButton({ vault.pick(null) }) { Text("取消") } })
    vault.plan?.let { plan ->
        val current = model.books.orEmpty().mapTo(mutableSetOf()) { it.id }
        var replace by remember(plan) { mutableStateOf(false) }
        val conflicts = plan.books.count { it.id in current }
        val missing = plan.books.count { it.mounted && it.id !in current }
        val count = plan.books.size - missing - if (replace) 0 else conflicts
        AlertDialog(onDismissRequest = vault::cancelPlan,title = { Text("恢复预览") },text = {
            Column(Modifier.fillMaxWidth()) {
                Text("已校验 ${plan.files.size} 份副本，$conflicts 本已在书库")
                if (missing > 0) Hint("跳过 $missing 本未挂载的作品")
                if (conflicts > 0) SwitchRow("覆盖已有作品的记录",replace) { replace = it }
                LazyColumn(Modifier.heightIn(max = 245.dp)) {
                    items(plan.books) { item ->
                        Text(item.title,maxLines = 2,overflow = TextOverflow.Ellipsis,fontWeight = FontWeight.SemiBold,
                            modifier = Modifier.padding(top = 9.dp))
                        Text((if (item.id in current) (if (replace) "覆盖" else "保留现有") else "新增") +
                            " · ${item.label} · ${item.notes.bookmarks.size} 个书签",fontSize = 13.sp,color = tones.onSurfaceVariant)
                    }
                }
            }
        }, confirmButton = { TextButton({ vault.restore(replace) },enabled = count > 0) { Text("恢复 $count 本") } },
            dismissButton = { TextButton(vault::cancelPlan) { Text("取消") } })
    }
}
