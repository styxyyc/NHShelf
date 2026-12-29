package io.github.styxyyc.nhshelf

import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.*
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest

internal fun coverWindow(first:Int,last:Int,total:Int,columns:Int,forward:Boolean):List<Int> {
    if(first<0 || last<first || last>=total) return emptyList()
    val amount=(columns*2).coerceIn(3,6)
    return if(forward) (last+1 until minOf(total,last+1+amount)).toList()
        else (first-1 downTo maxOf(0,first-amount)).toList()
}

@Composable
internal fun PrefetchCovers(images:Images,grid:LazyGridState,books:List<Book>,columns:Int,allowed:()->Boolean={true},more:(()->Unit)?=null) {
    val nextPage by rememberUpdatedState(more)
    val current by rememberUpdatedState(books)
    LaunchedEffect(grid,images,columns) {
        var previous=-1
        fun visible():Pair<String,String>? {
            val items=grid.layoutInfo.visibleItemsInfo
            val first=items.firstOrNull { it.key is String }?.key as? String ?: return null
            val last=items.lastOrNull { it.key is String }?.key as? String ?: return null
            return first to last
        }
        snapshotFlow { visible() to current.size }.collectLatest { (keys,_) ->
            if(keys==null) return@collectLatest
            delay(160)
            if(keys!=visible()) return@collectLatest
            val rows=current
            val first=rows.indexOfFirst { it.id==keys.first }
            val last=rows.indexOfFirst { it.id==keys.second }
            val forward=first>=previous
            previous=first
            if(!allowed()) return@collectLatest
            val (next,near)=if(nextPage==null) coverWindow(first,last,rows.size,columns,forward) to false
                else DiscoveryCore.window(first,last,rows.size,!forward)
            if(near && forward && first>0) nextPage?.invoke()
            images.warmCovers(next.map(rows::get)) { keys==visible() && allowed() }
        }
    }
}
