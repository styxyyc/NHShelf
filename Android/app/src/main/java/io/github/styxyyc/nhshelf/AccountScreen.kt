package io.github.styxyyc.nhshelf

import android.graphics.BitmapFactory
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.*

@Composable
private fun Avatar(model:ShelfModel,profile:Profile) {
    var bitmap by remember(profile.id) {mutableStateOf<androidx.compose.ui.graphics.ImageBitmap?>(null)}
    LaunchedEffect(profile.id) {
        bitmap=withContext(Dispatchers.IO) {
            val file=model.accounts.avatar(profile)
            if(file.exists()) BitmapFactory.decodeFile(file.absolutePath)?.asImageBitmap() else null
        }
    }
    Box(Modifier.size(44.dp).clip(CircleShape).background(tones.primaryContainer),contentAlignment=Alignment.Center) {
        val icon=bitmap
        if(icon==null) Text(profile.name.take(1).uppercase(),color=tones.primary,fontWeight=FontWeight.Bold)
        else Image(icon,null,Modifier.fillMaxSize(),contentScale=ContentScale.Crop)
    }
}

@Composable
internal fun AccountScreen(model:ShelfModel,back:()->Unit) {
    val accounts=model.accounts
    var entries by remember {mutableStateOf(accounts.all)}
    var remove by remember {mutableStateOf<Profile?>(null)}
    var connecting by remember {mutableStateOf(false)}
    var value by remember {mutableStateOf("")}
    var consent by remember {mutableStateOf(false)}
    fun switch(target:Profile?) {
        model.operation("正在切换书库",{accounts.activate(target)}) {model.restart()}
    }
    DisposableEffect(connecting) {
        model.privacy.credentials=connecting
        onDispose {model.privacy.credentials=false}
    }
    ToolScreen("书库与账号",back) {
        Panel("本机书库") {
            if(BuildConfig.DEBUG) ToolRow("演示书库",if(model.demo)"使用中" else "离线演示") {
                if(!model.demo)model.operation("正在切换书库",{accounts.activateDemo()}){model.restart()}
            }
            ToolRow("访客",if(!model.demo && model.profile==null)"使用中" else "切换到独立的访客书库") {
                if(model.demo || model.profile!=null) switch(null)
            }
        }
        if(entries.isNotEmpty()) Panel("站点账号") {
            for(p in entries) {
                val current=p.id==model.profile?.id
                Row(Modifier.fillMaxWidth().padding(horizontal=14.dp,vertical=10.dp),
                    verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(9.dp)) {
                    Avatar(model,p)
                    Text(p.name,Modifier.weight(1f),maxLines=2,overflow=TextOverflow.Ellipsis)
                    if(current) Hint("使用中") else TextButton({switch(p)}) {Text("切换")}
                    TextButton({remove=p}) {Text("移除",color=tones.error)}
                }
            }
        }
        Hint("每个账号有独立的书籍、进度、收藏和下载。切换后会重新打开书架。应用锁和隐私开关对所有书库生效。")
        if(!connecting) Primary("连接站点账号",{connecting=true},Modifier.fillMaxWidth())
        else {
            Panel("手动连接") {
                Column(Modifier.padding(14.dp),verticalArrangement=Arrangement.spacedBy(10.dp)) {
                    Hint("从 nhentai.net 个人设置获取自己的 API Key。仅用于该站点的接口验证，连接后使用系统密钥库保护凭据。")
                    OutlinedTextField(value,{value=it.take(600)},Modifier.fillMaxWidth(),label={Text("API Key")},
                        singleLine=true,visualTransformation=PasswordVisualTransformation(),
                        keyboardOptions=KeyboardOptions(keyboardType=KeyboardType.Password,autoCorrectEnabled=false))
                    SwitchRow("我已成年且有权访问该站点",consent) {consent=it}
                    Button({
                        val key=runCatching {SiteRules.credential(value)}.getOrNull()
                        if(key==null) model.notify("请检查 API Key 格式")
                        else {
                            value=""
                            model.operation("正在验证账号",{
                                val account=model.catalog.profile(key)
                                currentCoroutineContext().ensureActive()
                                val photo=accounts.avatar(account)
                                try {model.catalog.avatar(account,photo)}
                                catch(e:CancellationException){throw e}
                                catch(_:Exception){photo.delete()}
                                currentCoroutineContext().ensureActive()
                                accounts.connect(account,key)
                                accounts.activate(account)
                            }) {model.restart()}
                        }
                    },Modifier.fillMaxWidth().heightIn(min=48.dp),enabled=value.isNotBlank() && consent) {
                        Text("验证并切换")
                    }
                    TextButton({value="";connecting=false}) {Text("取消连接")}
                }
            }
        }
    }
    remove?.let {profile->
        AlertDialog({remove=null}, title={Text("移除 ${profile.name}？")},
            text={Text("将删除本机凭据与头像。本机书库会保留，重新连接同一账号后可继续使用。")},
            confirmButton={TextButton({
                remove=null
                model.operation("正在移除账号",{accounts.remove(profile)}) {
                    if(model.profile?.id==profile.id) model.restart() else entries=accounts.all
                }
            }) {Text("移除",color=tones.error)}},dismissButton={TextButton({remove=null}){Text("取消")}})
    }
}

@Composable
internal fun FavoritesScreen(model:ShelfModel,back:()->Unit,detail:(String)->Unit) {
    val favorites=model.favorites
    val books=favorites.rows
    Column(Modifier.fillMaxSize().padding(horizontal=16.dp)) {
        Header("官网收藏",back)
        Row(Modifier.fillMaxWidth(),Arrangement.SpaceBetween,Alignment.CenterVertically) {
            Hint("${books.size} 部 · 站点顺序")
            if(favorites.busy.isBlank()) TextButton(favorites::sync){Text("立即同步")}
            else TextButton({favorites.cancel()}) {Text("${favorites.busy} · 取消")}
        }
        if(favorites.busy.isNotEmpty()) LinearProgressIndicator(Modifier.fillMaxWidth())
        if(favorites.issue.isNotEmpty()) Hint(favorites.issue)
        if(books.isEmpty()) Hint("同步后会在这里展示当前账号的官网收藏。本机收藏不受影响。")
        val favoritesGrid=androidx.compose.foundation.lazy.grid.rememberLazyGridState()
        PrefetchCovers(model.images,favoritesGrid,books,model.coverColumns)
        LazyVerticalGrid(GridCells.Fixed(model.coverColumns),Modifier.fillMaxSize(),state=favoritesGrid,
            horizontalArrangement=Arrangement.spacedBy(12.dp),verticalArrangement=Arrangement.spacedBy(15.dp),
            contentPadding=PaddingValues(vertical=12.dp)) {
            items(books,key={it.id}) { b->BookTile(model.images,b){detail(b.id)} }
        }
    }
}

@Composable
internal fun FavoriteButton(model:ShelfModel,volume:Volume) {
    val f=model.favorites
    val b=volume.book
    val value=f.state[b.id] ?: volume.siteFavorite ?: (b.notes.siteOrder>=0)
    val pending=f.uncertain==b.id
    TextButton({f.change(b,if(pending)null else !value)},enabled=f.busy.isBlank()) {
        Symbol(Glyph.Heart,modifier=Modifier.size(17.dp),filled=value)
        Spacer(Modifier.width(6.dp))
        Text(when {f.busy.isNotEmpty()->f.busy;pending->"重查收藏状态";value->"取消官网收藏";else->"官网收藏"})
    }
}
