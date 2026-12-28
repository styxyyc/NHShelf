package io.github.styxyyc.nhshelf

import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.*
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.conflate

internal fun coverWindow(first:Int,last:Int,total:Int,columns:Int,forward:Boolean):List<Int> {
    if(first<0 || last<first || last>=total) return emptyList()
    val amount=(columns*2).coerceIn(3,6)
    return if(forward) (last+1 until minOf(total,last+1+amount)).toList()
        else (first-1 downTo maxOf(0,first-amount)).toList()
}

@Composable
internal fun PrefetchCovers(images:Images,grid:LazyGridState,books:List<Book>,columns:Int) {
    val current by rememberUpdatedState(books)
    LaunchedEffect(grid,images,columns) {
        var previous=-1
        fun visible():Pair<String,String>? {
            val items=grid.layoutInfo.visibleItemsInfo
            val first=items.firstOrNull { it.key is String }?.key as? String ?: return null
            val last=items.lastOrNull { it.key is String }?.key as? String ?: return null
            return first to last
        }
        snapshotFlow { visible() to current.size }.conflate().collect { (keys,_) ->
            if(keys==null) return@collect
            delay(160)
            if(keys!=visible()) return@collect
            val rows=current
            val first=rows.indexOfFirst { it.id==keys.first }
            val last=rows.indexOfFirst { it.id==keys.second }
            val forward=first>=previous
            previous=first
            val next=coverWindow(first,last,rows.size,columns,forward)
            images.warmCovers(next.map(rows::get)) { keys==visible() }
        }
    }
}
