package io.github.styxyyc.nhshelf

import androidx.compose.foundation.layout.*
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
                        TextButton({ menu = true }, enabled = rules.isNotEmpty()) { Text("已保存") }
                        DropdownMenu(menu, { menu = false }) {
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
                        label = { Text(if (name.trim() in rules) "名称已存在" else "规则名称") })
                },
                confirmButton = {
                    TextButton({
                        save(rules + (name.trim() to rule))
                        naming = false
                    }, enabled = name.isNotBlank() && name.trim() !in rules) { Text("保存") }
                },
                dismissButton = { TextButton({ naming = false }) { Text("取消") } })
        }
    }
}
