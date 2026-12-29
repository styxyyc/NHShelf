package io.github.styxyyc.nhshelf
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.pager.*
import androidx.compose.foundation.lazy.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.*
import kotlinx.coroutines.launch

@Composable
internal fun Explore(model:ShelfModel,detail:(String)->Unit,read:(String,Int)->Unit){
    val saved=model.visibleBooks.associateBy{it.id}
    val pool=(if(model.demo) DemoCatalog.all.reversed() else model.online.listing?.books.orEmpty())+saved.values
    var seed by remember{mutableStateOf<Book?>(null)}
    var choosing by remember{mutableStateOf(false)}
    val rows=remember(pool,seed){DiscoveryCore.explore(pool,seed)}
    val state=rememberPagerState{rows.size}
    LaunchedEffect(rows,state.settledPage) {
        kotlinx.coroutines.delay(120)
        val i=state.settledPage
        if(!model.canWarmBrowse() || i !in rows.indices) return@LaunchedEffect
        val plan=DiscoveryCore.window(i,i,rows.size,explore=true)
        model.images.warmCovers(plan.first.map {saved[rows[it].id]?:rows[it]},hero=true) {
            state.settledPage==i && model.canWarmBrowse()
        }
    }
    val scope=rememberCoroutineScope()
    Column(Modifier.fillMaxSize().padding(horizontal=16.dp)){
        Header(seed?.title?:"今日推荐",start={TextButton({choosing=true}){Text("选书")}}){
            if(seed!=null)TextButton({seed=null}){Text("重置")}
        }
        if(rows.isEmpty())Hint("请先在发现中浏览作品，或从书架导入文件")
        else HorizontalPager(state,Modifier.fillMaxSize()){i->
            val b=saved[rows[i].id]?:rows[i]
            Column(Modifier.fillMaxSize(),horizontalAlignment=Alignment.CenterHorizontally){
                Box(Modifier.weight(1f),Alignment.Center){
                    Box(Modifier.fillMaxWidth(.8f).aspectRatio(.72f).clickable{detail(b.id)}){Poster(model.images,Volume(b),Modifier.fillMaxSize(),kind=Artwork.Hero,radius=16);LanguageBadge(b)}
                }
                Hint("${i+1} / ${rows.size}")
                Text(b.title,Modifier.clickable{detail(b.id)},fontWeight=FontWeight.Bold,fontSize=20.sp,maxLines=1)
                Hint(b.info.author+" · "+b.count+" 页")
                TextButton({model.annotate(b){it.copy(later=!it.later)}}){Text(if(b.notes.later)"已加入待读" else "待读")}
                Row(verticalAlignment=Alignment.CenterVertically){
                    IconButton({scope.launch{state.animateScrollToPage(i-1)}},enabled=i>0){Chevron(false)}
                    Primary("阅读",{read(b.id,b.current)},Modifier.weight(1f)){OpenBook()}
                    IconButton({model.annotate(b){it.copy(favorite=!it.favorite)}}){Symbol(Glyph.Heart,tones.primary,filled=b.notes.favorite)}
                    IconButton({scope.launch{state.animateScrollToPage(i+1)}},enabled=i<rows.lastIndex){Chevron(true)}
                }
            }
        }
    }
    if(choosing)Sheet("选书",{choosing=false}){
        LazyColumn{items(pool.distinctBy{it.id}){b->ShelfRow(model,b){seed=b;choosing=false;scope.launch{state.scrollToPage(0)}}}}
    }
}
