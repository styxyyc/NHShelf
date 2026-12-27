package io.github.styxyyc.nhshelf

import android.content.Context
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.MutableStateFlow

internal class Operations(private val model: ShelfModel) {
    val label = MutableStateFlow<String?>(null)
    var job: Job? = null
    fun <T> run(message: String, work: suspend () -> T, done: (T) -> Unit) {
        if (job?.isActive == true || model.importing.value != null) { model.notify("请等待当前操作完成"); return }
        label.value = message
        job = model.viewModelScope.launch {
            var staged: RestorePlan? = null
            try {
                val result = withContext(model.writer) { work().also { if (it is RestorePlan) staged = it } }
                done(result)
                staged = null
            } catch (_: CancellationException) {
                model.reload()
                model.notify("操作已取消")
            } catch (e: Exception) {
                model.notify(e.explain("操作失败，请检查文件内容和访问权限"))
            } catch (_: OutOfMemoryError) {
                model.images.clear()
                model.notify("内容过大，请减少本次处理数量")
            } finally {
                label.value = null
                val orphan = staged
                if (orphan != null) withContext(NonCancellable + Dispatchers.IO) { orphan.close() }
            }
        }
    }
}

internal fun <T> ShelfModel.operation(message: String, work: suspend () -> T, done: (T) -> Unit) =
    tasks.run(message,work,done)
