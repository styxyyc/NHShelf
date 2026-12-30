package io.github.styxyyc.nhshelf

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.*

@Composable
internal fun WebDavScreen(model: ShelfModel, back: () -> Unit) {
    BackHandler(onBack = back)
    val profile = model.profile ?: return
    val scope = rememberCoroutineScope()
    // User input is scoped to this screen, never saved in preferences or instance state.
    var folder by remember { mutableStateOf("") }
    var user by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var code by remember { mutableStateOf("") }
    var uploadCode by remember { mutableStateOf("") }
    var selected by remember { mutableStateOf("") }
    var files by remember { mutableStateOf<List<String>>(emptyList()) }
    var plan by remember { mutableStateOf<DavPreview?>(null) }
    var busy by remember { mutableStateOf(false) }
    var status by remember { mutableStateOf("") }

    fun reset() {
        selected = ""
        files = emptyList()
        status = ""
        code = ""
    }

    fun <T> request(work: (WebDavBackup) -> T, done: (T) -> Unit) {
        if (busy || !model.signedIn) return
        val server = try { WebDavBackup(folder, user, password) } catch (e: Exception) {
            status = e.explain("请检查目录地址")
            return
        }
        busy = true
        status = ""
        scope.launch {
            try {
                val result = withContext(Dispatchers.IO) { work(server) }
                if (model.signedIn) done(result)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                status = e.explain("请检查 HTTPS 证书、WebDAV 目录和备份内容")
            } finally { busy = false }
        }
    }

    ToolScreen("WebDAV 加密备份", back) {
        Hint("当前书库 · ${profile.name}。仅手动传输在线作品阅读进度和本地收藏。请使用同一账号恢复。不会上传漫画、站点凭据或书库路径。")
        OutlinedTextField(folder, { folder = it.trim(); reset() }, Modifier.fillMaxWidth(), enabled = !busy,
            singleLine = true, label = { Text("HTTPS 目录地址") }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri))
        OutlinedTextField(user, { user = it; reset() }, Modifier.fillMaxWidth(), enabled = !busy,
            singleLine = true, label = { Text("WebDAV 用户名") })
        OutlinedTextField(password, { password = it; reset() }, Modifier.fillMaxWidth(), enabled = !busy,
            singleLine = true, label = { Text("应用密码") }, visualTransformation = PasswordVisualTransformation(),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password))
        Hint("使用已有目录。离开此页后需重新填写 WebDAV 凭据。")
        val ready = !busy && folder.isNotBlank() && user.isNotBlank() && password.isNotEmpty()
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button({ uploadCode = Backup.newExchangeCode() }, enabled = ready) { Text("新建备份") }
            OutlinedButton({
                reset()
                request({ it.list() }) {
                    files = it
                    status = if (it.isEmpty()) "目录中没有备份" else "请选择要恢复的备份"
                }
            }, enabled = ready) { Text("列出备份") }
        }
        if (busy) LinearProgressIndicator(Modifier.fillMaxWidth())
        if (status.isNotBlank()) Hint(status)
        if (selected.isNotEmpty()) {
            Hint(selected)
            OutlinedTextField(code, { code = it.trim() }, Modifier.fillMaxWidth(), enabled = !busy,
                label = { Text("此备份的恢复码") }, singleLine = true,
                visualTransformation = PasswordVisualTransformation(),
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password))
            Button({
                val key = code
                val name = selected
                code = ""
                request({ it.preview(name, key, model.vault.davSnapshot, model.database.books()) }) { plan = it }
            }, enabled = ready && code.isNotBlank()) { Text("验证并预览") }
        }
        if (files.isNotEmpty()) LazyColumn(Modifier.heightIn(max = 280.dp)) {
            items(files, key = { it }) { name ->
                TextButton({ selected = name; code = "" }, enabled = !busy) { Text(name) }
            }
        }
    }
    if (uploadCode.isNotEmpty()) {
        AlertDialog(onDismissRequest = { uploadCode = "" }, title = { Text("单独保存恢复码") },
            text = {
                Column {
                    Hint("长按复制，丢失后无法恢复。确认后将新建加密文件。")
                    SelectionContainer { Text(uploadCode) }
                }
            },
            confirmButton = {
                TextButton({
                    val key = uploadCode
                    uploadCode = ""
                    request({ it.upload(model.vault.davSnapshot, model.database.books(), key) }) {
                        reset()
                        status = "已新建 $it"
                    }
                }) { Text("已保存，上传") }
            },
            dismissButton = { TextButton({ uploadCode = "" }) { Text("取消") } })
    }
    plan?.let { preview ->
        AlertDialog(onDismissRequest = { plan = null }, title = { Text("恢复预览") },
            text = {
                LazyColumn(Modifier.heightIn(max = 320.dp)) {
                    item { Text("将合并 ${preview.changes.size} 本，跳过 ${preview.skipped} 条不适用记录。其他作品保留。") }
                    items(preview.changes) { book ->
                        val old = preview.before[book.id]
                        Text(book.title, Modifier.padding(top = 10.dp), maxLines = 2)
                        Hint("第 ${old?.page ?: 0} → ${book.page} 页，最远 ${book.notes.furthest} 页" +
                            if (book.notes.favorite && old?.notes?.favorite != true) " · 新增本地收藏" else "")
                    }
                }
            },
            confirmButton = {
                TextButton({
                    plan = null
                    if (model.signedIn) model.operation("正在合并书架", {
                        val changes = preview.checked(model.database.books())
                        currentCoroutineContext().ensureActive()
                        model.database.saveAll(changes)
                        model.database.books()
                    }) {
                        model.replaceBooks(it)
                        model.notify("已合并 ${preview.changes.size} 本")
                    }
                }, enabled = preview.changes.isNotEmpty()) { Text("确认合并") }
            },
            dismissButton = { TextButton({ plan = null }) { Text("取消") } })
    }
}
