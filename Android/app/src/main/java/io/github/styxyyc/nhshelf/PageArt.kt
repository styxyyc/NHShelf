package io.github.styxyyc.nhshelf

import android.graphics.Bitmap
import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.*
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.*
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

internal fun ReaderStyle.filter(): ColorFilter? {
    if (tone==0 && dim==0) return null
    val weight = (100-dim)/100f
    val invert = tone==2
    val k = weight * if(invert) -.94f else if (tone==3) .66f else 1f
    val b = if(invert) 235f*weight else 0f
    val gray = tone == 1 || invert
    val data = FloatArray(20)
    for (i in 0..2) {
        if(gray) {
            data[i*5] = .299f*k
            data[i*5+1] = .587f*k
            data[i*5+2] = .114f*k
        } else data[i*5+i] = if (tone==3 && i==2) k*.85f else k
        data[i*5+4] = b
    }
    data[18] = 1f
    return ColorFilter.colorMatrix(ColorMatrix(data))
}

internal data class Region(val left:Int,val top:Int,val right:Int,val bottom:Int) {
    val width get() = right-left
    val height get() = bottom-top
}

/** Skip narrow black or white borders and split only along empty gutters. */
internal fun panelRegions(width: Int,height: Int,trim: Boolean, panels: Boolean, rightFirst: Boolean,
                          pixel: (Int,Int) -> Int): List<Region> {
    val whole = Region(0,0,width,height)
    if ((!trim && !panels) || width<60 || height<60) return listOf(whole)
    fun plain(r:Region,horizontal:Boolean,pos:Int): Boolean {
        val extent=if(horizontal) r.width else r.height
        var light=0
        var dark=0
        for(i in 0 until 48) {
            val t=(2*i+1)*extent/96
            val value=if(horizontal) pixel(r.left+t,pos) else pixel(pos,r.top+t)
            val red=value shr 16 and 255
            val green=value shr 8 and 255
            val blue=value and 255
            if (minOf(red,green,blue)>244 || (value ushr 24)<12) light++
            else if (maxOf(red,green,blue)<13) dark++
        }
        return light>=47 || dark>=47
    }
    fun edge(horizontal:Boolean,after:Boolean): Int {
        val n=if(horizontal) height else width
        val step=maxOf(1,n/500)
        var gap=0
        while (gap < n/5 && plain(whole,horizontal,if(after) n-gap-1 else gap)) gap+=step
        return if (gap >= n/5 || gap<=step*2) 0 else gap-step
    }
    val frame = if (trim) Region(edge(false,false),edge(true,false),width-edge(false,true),height-edge(true,true)) else whole
    if (!panels) return listOf(frame)
    fun cuts(region:Region,horizontal:Boolean): List<Region> {
        val from=if(horizontal) region.top else region.left
        val to=if(horizontal) region.bottom else region.right
        val step=maxOf(1,(to-from)/400)
        val min=(to-from)/6
        val borders=mutableListOf(from)
        var start=-1
        for(p in from until to step step) {
            if(plain(region,horizontal,p)) {
                if(start<0) start=p
            } else if(start>=0) {
                val middle=(start+p)/2
                if(p-start>=step*2 && middle-borders.last()>=min && to-middle>=min) borders.add(middle)
                start=-1
            }
        }
        borders.add(to)
        return borders.zipWithNext { a,b ->
            if(horizontal) region.copy(top=a,bottom=b) else region.copy(left=a,right=b)
        }
    }
    return cuts(frame,true).flatMap { row -> cuts(row,false).let { if(rightFirst) it.reversed() else it } }
}

internal data class Paper(val bitmap:Bitmap?,val count:Int = 1)

@Composable
internal fun paper(bitmap: Bitmap?,style:ReaderStyle,part:Int=0,allowPanels:Boolean=false): Paper {
    val panels = allowPanels && style.panel && style.layout==0
    if (bitmap==null || (!style.trim && !panels)) return Paper(bitmap)
    var regions by remember(bitmap,style.trim,panels,style.right) { mutableStateOf<List<Region>?>(null) }
    LaunchedEffect(bitmap,style.trim,panels,style.right) {
        regions=withContext(Dispatchers.Default) {
            panelRegions(bitmap.width,bitmap.height,style.trim,panels,style.right,bitmap::getPixel)
        }
    }
    val current=regions ?: return Paper(null)
    val r=current.getOrElse(part) {current.first()}
    var result by remember(bitmap,r) { mutableStateOf<Bitmap?>(null) }
    LaunchedEffect(bitmap,r) {
        result=withContext(Dispatchers.Default) {
            try { Bitmap.createBitmap(bitmap,r.left,r.top,r.width,r.height) }
            catch(_:OutOfMemoryError) { bitmap }
        }
    }
    return Paper(result,current.size)
}

@Composable
internal fun ContinuousPages(model:ShelfModel,volume:Volume,state:LazyListState,style:ReaderStyle,
                             page:Int, restore:Float, loaded:(Int?)->Unit, tap:()->Unit, more:(Int)->Unit) {
    var restored by remember { mutableStateOf(restore<=0f) }
    val color=remember(style) { style.filter() }
    val currentMore by rememberUpdatedState(more)
    val currentTap by rememberUpdatedState(tap)
    LazyColumn(Modifier.fillMaxSize(),state=state) {
        items(volume.book.count,key={it}) { index ->
            var retry by remember {mutableIntStateOf(0)}
            val picture=picture(model.images,volume,index,Artwork.Reader,retry)
            val bmp=paper(picture.bitmap,style).bitmap
            val active = index+1==page
            LaunchedEffect(active,bmp) {
                if (!active) return@LaunchedEffect
                if (bmp!=null && !restored) {
                    withFrameNanos { }
                    val h=state.layoutInfo.visibleItemsInfo.firstOrNull {it.index==index}?.size ?: 0
                    if (h>0 && state.firstVisibleItemIndex==index) state.scrollToItem(index,(h*restore).toInt())
                    restored = true
                }
                loaded(if(bmp==null) null else index+1)
            }
            if(bmp!=null) {
                Image(bmp.asImageBitmap(),"第 ${index+1} 页",colorFilter=color,contentScale=ContentScale.FillWidth,
                    modifier=Modifier.fillMaxWidth().aspectRatio(bmp.width.toFloat()/bmp.height)
                        .pointerInput(index) {detectTapGestures(onTap={currentTap()},onLongPress={currentMore(index+1)})})
            } else Box(Modifier.fillMaxWidth().aspectRatio(.72f),contentAlignment=Alignment.Center) {
                if (picture.error!=null) Primary("重新加载第 ${index+1} 页",{retry++}) else CircularProgressIndicator()
            }
        }
        item { Spacer(Modifier.fillParentMaxHeight(.76f)) }
    }
}
