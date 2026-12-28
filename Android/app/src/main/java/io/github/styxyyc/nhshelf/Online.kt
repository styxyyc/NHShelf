package io.github.styxyyc.nhshelf

import androidx.compose.runtime.*
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.*
import org.json.JSONArray

internal class Online(private val model: ShelfModel) {
    private val api get() = model.catalog
    val isPrivate get() = model.privacy.options.privateMode
    var term by mutableStateOf("")
        private set
    var name by mutableStateOf("")
        private set
    var feed by mutableStateOf(Feed.Latest)
        private set
    var listing by mutableStateOf<Listing?>(null)
        private set
    var loading by mutableStateOf(false)
        private set
    var error by mutableStateOf<String?>(null)
        private set
    fun showMain() {
        if (active && feed !in listOf(Feed.Latest,Feed.Hot,Feed.Follow)) search("",Feed.Latest)
    }

    var recent by mutableStateOf(model.list("recent"))
        private set
    var pinned by mutableStateOf(model.list("pinnedTags"))
        private set
    var excluded by mutableStateOf(model.list("excludedTags"))
        private set
    var subscriptions by mutableStateOf(runCatching {
        val a=JSONArray(model.preference("subscriptions","[]"))
        (0 until a.length()).map { Subscription.parse(a.getJSONObject(it)) }
    }.getOrDefault(emptyList()))
        private set
    var filter by mutableStateOf(Narrow())
        private set
    var updates by mutableStateOf(emptySet<String>())
        private set
    var queue by mutableStateOf("")
        private set
    private var job:Job? = null
    private var lastPage=1
    private var appendLast=false

    val active get() = loading || listing!=null || error!=null
    val blocked get() = if(isPrivate) emptySet() else excluded.toSet()
    fun clearRecent() { recent = emptyList(); model.storeList("recent",recent) }
    fun switchTag(tag:SiteTag, pin:Boolean) {
        if(isPrivate) return
        if (pin) {
            val record = "${tag.id}|${tag.type}|${tag.name}"
            pinned = if(record in pinned) pinned-record else (listOf(record)+pinned).take(150)
            model.storeList("pinnedTags",pinned)
        } else {
            excluded = if(tag.value in excluded) excluded-tag.value else (excluded+tag.value).take(200)
            model.storeList("excludedTags",excluded)
        }
    }
    fun subscribe(title:String) {
        if (feed in listOf(Feed.Follow,Feed.Favorites) || isPrivate) return
        val item=Subscription(title.trim().take(80).ifEmpty {name},term,feed,filter)
        subscriptions= (listOf(item)+subscriptions.filterNot {it.name==item.name}).take(24)
        saveSubscriptions()
        model.notify("已关注 ${item.name}")
    }
    private fun saveSubscriptions() {
        model.store("subscriptions",JSONArray().also { a->subscriptions.forEach { a.put(it.encode()) } }.toString())
    }
    fun remove(item:Subscription) {subscriptions=subscriptions-item;saveSubscriptions()}
    fun source(tag:SiteTag) { search(tag.id.toString(),Feed.Tag,tag.name) }

    fun search(q:String, category:Feed = if(q.isBlank()) Feed.Latest else Feed.Search,
               label:String=category.label, applied:Narrow=Narrow()) {
        term=q.trim().take(512)
        feed=category
        name=label
        filter=applied
        if (category==Feed.Search && !isPrivate && !model.privacy.options.skipHistory && term.isNotBlank()) {
            recent=(listOf(term)+recent.filterNot {it==term}).take(12)
            model.storeList("recent",recent)
        }
        run(1)
    }

    fun refresh()=run(1,refresh=true,retain=true)
    fun retry()=run(lastPage,append=appendLast,refresh=true)
    fun apply(value:Narrow) {
        filter=value
        if(value.needsTags && listing!=null) run(1,retain=true)
    }
    fun next() {
        val rows=listing ?: return
        if (!loading && rows.page<rows.pageCount) run(rows.page+1,append=true)
    }

    private suspend fun request(group:Feed, query:String, page:Int, refresh:Boolean): Listing =
        if(model.demo) DemoCatalog.listing(group,query) else api.listing(group,query,page,refresh)

    private suspend fun followed(refresh:Boolean):Listing {
        val rows=linkedMapOf<String,Book>()
        val rules=subscriptions
        var errors=0
        for ((index,rule) in rules.withIndex()) {
            queue="检查关注  ${index+1} / ${rules.size}"
            try {
                var items=request(rule.feed,rule.keyword,1,refresh)
                if(!model.demo && (rule.filter.needsTags || blocked.isNotEmpty())) items=api.enriched(items)
                val saved=model.visibleBooks.associateBy { it.id }
                items.books.filter { rule.filter.accepts(it,saved[it.id],blocked) }.forEach {rows.putIfAbsent(it.id,it)}
            } catch (e:CancellationException) {throw e}
            catch (_:Exception) {errors++}
        }
        if(errors>0 && errors==rules.size) problem("关注更新暂时无法获取，请稍后重试")
        if(errors>0) model.notify("有 $errors 项关注暂时未能刷新")
        val seen=model.list("seen").toSet()
        updates=rows.keys-seen
        if(!isPrivate && model.privacy.options.history) model.storeList("seen",(rows.keys+seen).take(500))
        return Listing(rows.values.toList(),1,1)
    }

    private fun run(page:Int,append:Boolean=false,refresh:Boolean=false,retain:Boolean=false) {
        if(!model.demo && !model.guest) return
        job?.cancel()
        lastPage=page
        appendLast=append
        loading=true
        error=null
        queue=if(append) "正在续载第 $page 页" else "正在请求站点"
        val before=if(append) listing else null
        if(!append && !retain) listing=null
        job=model.viewModelScope.launch {
            try {
                if(!model.demo && !isPrivate && feed==Feed.Latest && page==1 && term.isBlank() &&
                    listing==null && !filter.needsTags && blocked.isEmpty()) listing=api.previewLatest()
                var response=if(feed==Feed.Follow) followed(refresh) else request(feed,term,page,refresh)
                if((filter.needsTags || blocked.isNotEmpty()) && response.tagIds.isNotEmpty()) {
                    queue="正在获取标签"
                    response=api.enriched(response)
                }
                ensureActive()
                listing=before?.plus(response) ?: response
                if(response.cached) model.notify("网络暂时不可用，正在显示上次成功加载的目录，下拉可刷新")
                if(!response.cached && !model.demo && !filter.needsTags && blocked.isEmpty() && response.tagIds.isNotEmpty()){
                    try {
                        val enriched=api.enriched(response)
                        ensureActive()
                        listing=before?.plus(enriched) ?: enriched
                    }catch(e:CancellationException){throw e}
                    catch(_:Exception){ /* Retain the immediately usable listing if tag lookup fails. */ }
                }
            } catch(e:CancellationException) {throw e}
            catch(e:Exception) {
                error=when(e) {
                    is SecurityException -> "联网权限受限，请检查应用的移动数据和 Wi-Fi 权限"
                    is CatalogConnectionFailure -> e.message
                    is org.json.JSONException -> "目录数据不完整，请重试"
                    is javax.net.ssl.SSLException -> "安全连接失败，请检查系统时间或更换网络"
                    is java.io.IOException -> if(e is ReadingError) e.message else
                        "目录连接失败（${e.javaClass.simpleName}），请重试"
                    else -> e.explain("目录加载失败（${e.javaClass.simpleName}），请重试")
                }
            }
            finally {if(isActive) {loading=false;queue=""}}
        }
    }

    fun clear() {
        job?.cancel()
        term="";name="";listing=null;error=null;loading=false;filter=Narrow();feed=Feed.Latest;queue="";updates=emptySet()
    }
}
