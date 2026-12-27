package io.github.styxyyc.nhshelf

import androidx.compose.runtime.*
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.*

internal fun mergeFavorites(saved:List<Book>,list:List<Book>):List<Book> {
    val byId=saved.associateBy {it.id}
    val seen=hashSetOf<String>()
    val result=mutableListOf<Book>()
    list.forEachIndexed {i,b->
        if(!b.online || !seen.add(b.id)) problem("站点收藏有重复，保留原列表，请稍后重试")
        val book=byId[b.id] ?: b.also { if(it.count<=0) problem("站点收藏信息不完整") }
        result+=book.copy(notes=book.notes.copy(siteOrder=i))
    }
    saved.filter {it.online && it.notes.siteOrder>=0 && it.id !in seen}.forEach {
        result+=it.copy(notes=it.notes.copy(siteOrder=-1))
    }
    return result
}

internal class SiteFavorites(private val model:ShelfModel) {
    var state by mutableStateOf<Map<String,Boolean>>(emptyMap())
        private set
    var busy by mutableStateOf("")
        private set
    var issue by mutableStateOf("")
        private set
    var uncertain by mutableStateOf<String?>(null)
        private set
    private var work:Job?=null
    val rows get()=model.visibleBooks.filter {it.online && it.notes.siteOrder>=0}.sortedBy {it.notes.siteOrder}

    fun sync() {
        if(!model.signedIn || busy.isNotEmpty()) return
        busy="正在同步"
        issue=""
        work=model.viewModelScope.launch {
            try {
                val result=mutableListOf<Book>()
                var total=1
                var page=1
                do {
                    busy="同步 $page / $total"
                    val list=model.catalog.listing(Feed.Favorites,"",page,true)
                    if(page>1 && total!=list.pageCount) problem("站点收藏已变化，请重新同步")
                    total=list.pageCount
                    result+=list.books
                    if(result.size>50000) problem("收藏数量过多，请使用在线分页浏览")
                    page++
                    if(page<=total) delay(2450)
                } while(page<=total)
                ensureActive()
                if(!model.signedIn) return@launch
                val edits=mergeFavorites(model.books.orEmpty(),result)
                model.saveBooks(edits)
                state=edits.associate {it.id to (it.notes.siteOrder>=0)}
                uncertain=null
                model.notify("已同步 ${result.size} 部官网收藏")
            } catch(e:CancellationException){throw e}
            catch(e:Exception) {issue=e.explain("同步失败，旧列表已保留，请重试")}
            finally {busy=""}
        }
    }

    fun cancel()=work?.cancel()

    fun change(book:Book,desired:Boolean?) {
        if(!book.online || !model.signedIn || busy.isNotEmpty()) return
        busy=if(desired==null) "正在检查" else "正在确认"
        issue=""
        work=model.viewModelScope.launch {
            try {
                val result=model.catalog.favorite(book.number.toInt(),desired)
                ensureActive()
                if(!model.signedIn) return@launch
                val next=if(result) {
                    if(rows.any {it.id==book.id}) rows else listOf(book)+rows
                } else rows.filterNot {it.id==book.id}
                model.saveBooks(mergeFavorites(model.books.orEmpty(),next))
                state=state+(book.id to result)
                uncertain=null
                model.notify(if(result)"已在官网收藏" else "未在官网收藏")
            } catch(e:CancellationException){throw e}
            catch(e:Exception) {
                issue=e.explain("暂时未能确认，请检查网络后重试")
                uncertain=book.id
                model.notify(issue)
            } finally {busy=""}
        }
    }
}
