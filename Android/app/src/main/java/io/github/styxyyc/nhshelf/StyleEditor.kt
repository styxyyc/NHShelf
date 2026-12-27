package io.github.styxyyc.nhshelf

import androidx.activity.compose.LocalActivity
import android.view.WindowManager
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.delay
import org.json.JSONObject
import kotlin.math.roundToInt

@Composable
internal fun ColumnScope.StyleEditor(model: ShelfModel, book: Book?, done: ((ReaderStyle) -> Unit)? = null) {
    val singleAllowed = book != null && !model.privacy.options.privateMode
    var single by remember { mutableStateOf(singleAllowed) }
    var setting by remember { mutableStateOf(model.styleFor(book)) }
    var named by remember { mutableStateOf(runCatching { JSONObject(model.preference("schemes")) }.getOrElse { JSONObject() }) }
    var naming by remember { mutableStateOf(false) }
    var name by remember { mutableStateOf("") }
    val s = setting
    Column(if (done!=null) Modifier.fillMaxWidth().weight(1f).verticalScroll(rememberScrollState()).padding(bottom=12.dp)
        else Modifier.fillMaxWidth(),verticalArrangement=Arrangement.spacedBy(10.dp)) {
    if(singleAllowed) {
        Choices(listOf("所有作品","仅此作品"), if(single) 1 else 0) {
            single = it == 1
            setting = model.styleFor(if(single) book else null)
        }
        if (single && book!!.notes.style.isNotBlank()) {
            TextButton({
                model.annotate(book) { it.copy(style = "") }
                setting = model.styleFor()
                done?.invoke(setting)
            }) { Text("清除本书设置，跟随默认") }
        }
    }
    Panel("翻页方式") {
        Column(Modifier.padding(horizontal=14.dp,vertical=9.dp)) {
            Choices(listOf("单页","条漫","双页","横屏双页"),s.layout) { setting=s.copy(layout=it) }
            if(!s.vertical) {
                Choices(listOf("从左到右","从右到左"),if(s.right) 1 else 0) { setting=s.copy(right=it==1) }
                Hint("两侧点击范围")
                Choices(listOf("窄","标准","宽"),s.tapArea) { setting=s.copy(tapArea=it) }
            }
        }
        if (s.layout >= 2) {
            SwitchRow("封面单独一页",s.coverAlone) { setting=s.copy(coverAlone=it) }
            SwitchRow("配对起点后移一页",s.pairStart == 1) { setting=s.copy(pairStart=if(it) 1 else 0) }
        }
        if(!s.vertical) {
            SwitchRow("优先适合宽度",s.fitWidth) { setting=s.copy(fitWidth=it) }
            SwitchRow("下拉退出阅读",s.pullExit) { setting=s.copy(pullExit=it) }
        }
    }
    Panel("画面与亮度") {
        Column(Modifier.padding(horizontal=14.dp,vertical=9.dp)) {
            Choices(listOf("黑底","纸白","暖灰"),s.background) {setting=s.copy(background=it)}
            Choices(listOf("原图","灰度","黑白夜间","彩色夜间"),s.tone) {setting=s.copy(tone=it)}
            Adjust("屏幕亮度",s.brightness,100,"跟随系统") {setting=s.copy(brightness=it)}
            Adjust("亮白压暗",s.dim,70,"关闭") {setting=s.copy(dim=it)}
        }
        SwitchRow("裁去纯色黑白边",s.trim) {setting=s.copy(trim=it)}
        if(!s.vertical && s.layout==0) SwitchRow("分镜阅读",s.panel) {setting=s.copy(panel=it)}
    }
    Panel("工具栏与阅读辅助") {
        SwitchRow("进入时显示工具栏",s.controls) {setting=s.copy(controls=it)}
        SwitchRow("显示缩略图带",s.strip) {setting=s.copy(strip=it)}
        SwitchRow("阅读时常亮",s.keepOn) {setting=s.copy(keepOn=it)}
        Column(Modifier.padding(horizontal=14.dp,vertical=12.dp)) {
            Hint("前后预载页数")
            Choices(listOf("0 页","1 页","2 页","3 页"),s.prefetch) { setting=s.copy(prefetch=it) }
            Hint("休息提醒")
            Choices(listOf("关闭","15 分","30 分","60 分"),s.interval) {setting=s.copy(interval=it)}
        }
    }
    Panel("阅读方案") {
        named.keys().asSequence().toList().sorted().forEach { title ->
            Row(Modifier.fillMaxWidth(),verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.weight(1f)) { ToolRow(title) {setting = ReaderStyle.parse(named.optString(title))} }
                TextButton({
                    named=JSONObject(named.toString()).also {it.remove(title)}
                    model.store("schemes",named.toString())
                }) {Text("移除")}
            }
        }
        MenuItem("将当前设置存为方案",Glyph.Save,Ocean) {name="";naming=true}
    }
    Hint("轻点中央显隐工具栏，双指缩放，长按可保存原图。工具栏顶部也能左右滑动翻页。")
    }
    Primary(if(done == null) "保存阅读偏好" else "应用并返回",{
        if(single && book != null) model.annotate(book) { it.copy(style = setting.encode()) }
        else {
            model.store("reader",setting.encode())
            if(book != null && singleAllowed && book.notes.style.isNotBlank()) {
                model.annotate(book) { it.copy(style="") }
            }
        }
        if(done == null) model.notify("已保存阅读偏好") else done(setting)
    },Modifier.fillMaxWidth())
    if(naming) AlertDialog(onDismissRequest = {naming=false},title={Text("保存阅读方案")},
        text = { OutlinedTextField(name,{name=it.take(30)},label={Text("方案名称")},singleLine=true) },
        confirmButton = {TextButton({
            named = JSONObject(named.toString()).put(name.trim(),setting.encode())
            model.store("schemes",named.toString())
            naming=false
        },enabled = name.isNotBlank()) { Text(if (named.has(name.trim())) "替换" else "保存") }},
        dismissButton = { TextButton({naming=false}) {Text("取消")} })
}

@Composable
private fun Adjust(label:String, value:Int, max:Int, empty:String, set:(Int)->Unit) {
    Row(Modifier.fillMaxWidth().padding(top=9.dp),horizontalArrangement=Arrangement.SpaceBetween) {
        Text(label,fontSize=15.sp)
        Text(if(value==0) empty else "$value%",color=tones.primary,fontSize=14.sp)
    }
    Slider(value.toFloat(),{set(it.roundToInt())},valueRange=0f..max.toFloat())
}

@Composable
internal fun ReadingDisplay(style:ReaderStyle) {
    val window = LocalActivity.current?.window ?: return
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    var rest by remember { mutableStateOf(false) }
    DisposableEffect(window,style.brightness,style.keepOn) {
        val previous = window.attributes.screenBrightness
        val flag = WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
        val hadFlag = window.attributes.flags and flag != 0
        if(style.keepOn) window.addFlags(flag)
        if(style.brightness>0) window.attributes = window.attributes.apply { screenBrightness=style.brightness/100f }
        onDispose {
            if(!hadFlag) window.clearFlags(flag)
            window.attributes = window.attributes.apply {screenBrightness=previous}
        }
    }
    LaunchedEffect(lifecycle,style.interval) {
        if(style.interval > 0) lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            while(true) {
                delay(listOf(0L,15L,30L,60L)[style.interval] * 60000L)
                rest = true
            }
        }
    }
    if(rest) AlertDialog(onDismissRequest = {rest=false}, title = { Text("休息一下") },
        text = {Text("已连续阅读一段时间，看看远处，让眼睛放松一会儿。")},
        confirmButton = {TextButton({rest=false}){ Text("继续阅读") }})
}
