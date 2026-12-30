package io.github.styxyyc.nhshelf

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.runtime.saveable.rememberSaveable
import kotlinx.coroutines.launch
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext

private const val RULES = "smartShelfRules"

@Composable
internal fun SmartShelf(model: ShelfModel, back: () -> Unit, detail: (String) -> Unit) {
    val privateMode = model.privacy.options.privateMode
    key(model, privateMode) {
        val books = model.visibleBooks
        var rules by remember { mutableStateOf(if (privateMode) emptyMap() else
            ShelfRule.decode(model.preference(RULES, "{}"))) }
        fun save(next: Map<String, ShelfRule>) {
            model.store(RULES, ShelfRule.encode(next))
            rules = next
        }
        fun taken(name: String) = rules.keys.any { it.trim().equals(name.trim(), ignoreCase = true) }
        var rule by remember { mutableStateOf(ShelfRule()) }
        var naming by remember { mutableStateOf(false) }
        var menu by remember { mutableStateOf(false) }
        var result by remember(books, rule) { mutableStateOf<Result<List<Book>>?>(null) }
        LaunchedEffect(books, rule) {
            delay(180)
            val applied = rule
            result = withContext(Dispatchers.Default) {
                runCatching { DiscoveryCore.smart(books, applied) }
            }
        }
        Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
            Header("智能筛选", back) {
                if (!privateMode) {
                    Box {
                        TextButton({ menu = true }) { Text("更多") }
                        RuleFiles(model, rules, menu, { menu = false }, { additions ->
                            save(rules + additions.filterKeys { !taken(it) })
                        }) {
                            rules.forEach { (name, saved) ->
                                DropdownMenuItem(text = { Text(name) }, onClick = {
                                    rule = saved
                                    menu = false
                                }, trailingIcon = {
                                    TextButton({ save(rules - name); menu = false }) { Text("移除") }
                                })
                            }
                        }
                    }
                }
            }
            LazyColumn(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                item {
                    Choices(listOf("全部","未读","在读","已读"), smartStates.indexOf(rule.state)) {
                        rule = rule.copy(state = smartStates[it])
                    }
                }
                item {
                    OutlinedTextField(rule.query, { rule = rule.copy(query = it) }, Modifier.fillMaxWidth(),
                        label = { Text("标题或作者") }, singleLine = true)
                }
                item {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedTextField(rule.language, { rule = rule.copy(language = it) }, Modifier.weight(1f),
                            label = { Text("语言（精确匹配）") }, singleLine = true)
                        OutlinedTextField(rule.minPages.takeIf { it > 0 }?.toString().orEmpty(), {
                            if (it.isEmpty()) rule = rule.copy(minPages = 0)
                            else it.toIntOrNull()?.takeIf { n -> n >= 0 }?.let { n -> rule = rule.copy(minPages = n) }
                        }, Modifier.weight(1f), label = { Text("最少页数") }, singleLine = true,
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number))
                    }
                }
                item {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Hint(when {
                            result == null -> "正在筛选…"
                            result?.isFailure == true -> "筛选不可用，请检查内核版本"
                            result?.getOrNull()?.isEmpty() == true -> "没有匹配的作品"
                            else -> "共 ${result?.getOrNull()?.size} 本"
                        })
                        Spacer(Modifier.weight(1f))
                        if (!privateMode) TextButton({ naming = true }, enabled = rule != ShelfRule()) {
                            Text("保存规则")
                        }
                        TextButton({ rule = ShelfRule() }) { Text("重置") }
                    }
                }
                items(result?.getOrNull().orEmpty(), key = { it.id }) { book ->
                    ShelfRow(model, book) { detail(book.id) }
                }
            }
        }
        if (naming) {
            var name by remember { mutableStateOf("") }
            AlertDialog(onDismissRequest = { naming = false }, title = { Text("保存筛选规则") },
                text = {
                    OutlinedTextField(name, { name = it.take(48) }, singleLine = true,
                        label = { Text(if (taken(name)) "名称已存在" else "规则名称") })
                },
                confirmButton = {
                    TextButton({
                        save(rules + (name.trim() to rule))
                        naming = false
                    }, enabled = name.isNotBlank() && !taken(name)) { Text("保存") }
                },
                dismissButton = { TextButton({ naming = false }) { Text("取消") } })
        }
    }
}

@Composable
private fun RuleFiles(model: ShelfModel, rules: Map<String, ShelfRule>, expanded: Boolean,
                      dismiss: () -> Unit, add: (Map<String, ShelfRule>) -> Unit,
                      savedItems: @Composable ColumnScope.() -> Unit) {
    val scope = rememberCoroutineScope()
    val resolver = model.app.contentResolver
    var preview by remember { mutableStateOf<RulePreview?>(null) }
    var owner by rememberSaveable { mutableStateOf("") }
    fun allowed() = owner == model.space.settings && !model.privacy.options.privateMode
    val open = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null && allowed()) scope.launch {
            val result = withContext(Dispatchers.IO) {
                runCatching {
                    val bytes = checkNotNull(resolver.openInputStream(uri)).use { it.readNBytes(RuleExchange.LIMIT + 1) }
                    require(bytes.size <= RuleExchange.LIMIT)
                    RuleExchange.preview(bytes.decodeToString(throwOnInvalidSequence = true), rules.keys)
                }
            }
            if (allowed()) result.onSuccess { preview = it }.onFailure { model.notify("规则文件无效、版本不支持或超过 4 MiB") }
        }
    }
    val create = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri ->
        if (uri != null && allowed()) scope.launch {
            val result = withContext(Dispatchers.IO) {
                runCatching {
                    val portable = RuleExchange.portable(rules)
                    val bytes = RuleExchange.export(portable).encodeToByteArray()
                    require(bytes.size <= RuleExchange.LIMIT)
                    checkNotNull(resolver.openOutputStream(uri, "wt")).use { it.write(bytes) }
                    "已导出 ${portable.size} 条，跳过 ${rules.size - portable.size} 条"
                }
            }
            if (allowed()) model.notify(result.getOrDefault("导出失败，请检查文件权限和大小"))
        }
    }
    DropdownMenu(expanded, dismiss) {
        DropdownMenuItem({ Text("导入规则…") }, {
            dismiss()
            owner = model.space.settings
            open.launch(arrayOf("application/json", "text/plain"))
        })
        DropdownMenuItem({ Text("导出规则…") }, {
            dismiss()
            owner = model.space.settings
            if (RuleExchange.portable(rules).isEmpty()) model.notify("没有符合交换格式的规则")
            else create.launch("NHShelf-rules.json")
        }, enabled = rules.isNotEmpty())
        if (rules.isNotEmpty()) HorizontalDivider()
        savedItems()
    }
    preview?.let { plan ->
        AlertDialog(onDismissRequest = { preview = null }, title = { Text("导入筛选规则") },
            text = {
                LazyColumn(Modifier.heightIn(max = 320.dp)) {
                    item { Text("新增 ${plan.additions.size} 条，同名跳过 ${plan.conflicts} 条，不支持 ${plan.unsupported} 条") }
                    items(plan.additions.toList()) { (name, rule) ->
                        Text(name, Modifier.padding(top = 12.dp), style = MaterialTheme.typography.titleSmall)
                        val state = listOf("全部","未读","在读","已读")[smartStates.indexOf(rule.state)]
                        Text(listOf(state,rule.query,rule.language,if (rule.minPages > 0) "至少 ${rule.minPages} 页" else "")
                            .filter { it.isNotBlank() }.joinToString(" · "))
                    }
                }
            },
            confirmButton = {
                TextButton({
                    if (allowed()) add(plan.additions)
                    preview = null
                }, enabled = plan.additions.isNotEmpty()) { Text("确认导入") }
            },
            dismissButton = { TextButton({ preview = null }) { Text("取消") } })
    }
}
