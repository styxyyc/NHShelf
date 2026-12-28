package io.github.styxyyc.nhshelf

import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.text.DateFormat
import java.time.LocalDate
import java.util.Date

@Composable
internal fun NetworkSettings(model:ShelfModel) {
    val prefs=model.netPrefs
    var smart by remember { mutableStateOf(prefs.getBoolean("smart",true)) }
    var line by remember { mutableIntStateOf(prefs.getInt("line",0)) }
    var active by remember { mutableStateOf(prefs.getString("mirror",null)) }
    var hosts by remember { mutableStateOf(prefs.getStringSet("hosts",emptySet()).orEmpty().toSortedSet().toList()) }
    var editing by remember { mutableStateOf(false) }
    fun select(host:String?) {
        active=host
        prefs.edit().putString("mirror",host).putStringSet("hosts",hosts.toSet()).apply()
        model.resetNetwork()
    }
    Panel {
        NetworkCheck(model)
        SwitchRow("智能 DNS 直连",smart) {
            smart=it
            prefs.edit().putBoolean("smart",it).apply()
            model.resetNetwork()
        }
        if(smart) {
            SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth().padding(horizontal=16.dp)) {
                listOf("自动","线路一","线路二").forEachIndexed { index,name ->
                    SegmentedButton(selected=line==index,onClick={
                        line=index
                        prefs.edit().putInt("line",index).apply()
                        model.resetNetwork()
                    },shape=SegmentedButtonDefaults.itemShape(index,3)) { Text(name) }
                }
            }
            Spacer(Modifier.height(8.dp))
        }
        Text("优先连接内置官方节点，失败时自动换线，再尝试系统和腾讯公共 DNS。",Modifier.padding(start=16.dp,end=16.dp,bottom=14.dp),lineHeight=20.sp,fontSize=13.sp,color=tones.onSurfaceVariant)
    }
    Panel {
        Text("访客备用镜像",Modifier.padding(start=16.dp,top=14.dp,bottom=6.dp),fontWeight=FontWeight.SemiBold)
        Text("仅访客模式生效。官方连接失败时，所选第三方可看到搜索词、作品和图片路径。请只使用可信镜像。",Modifier.padding(horizontal=16.dp),lineHeight=20.sp,fontSize=13.sp,color=tones.onSurfaceVariant)
        (listOf<String?>(null)+hosts).forEach { host ->
            Row(Modifier.fillMaxWidth().padding(horizontal=6.dp).clickable { select(host) },verticalAlignment=Alignment.CenterVertically) {
                RadioButton(selected=host==active,onClick={select(host)})
                Text(host ?: "不使用镜像",Modifier.weight(1f))
                if(host!=null) TextButton(onClick={
                    hosts=hosts-host
                    select(active?.takeUnless { it==host })
                }) { Text("移除") }
            }
        }
        TextButton(modifier=Modifier.padding(start=4.dp),onClick={editing=true}) { Text("添加 HTTPS 镜像") }
    }
    if(editing) {
        var input by remember { mutableStateOf("") }
        val host=mirrorHost(input)
        AlertDialog(onDismissRequest={editing=false},title={Text("添加备用镜像")},text={
            Column {
                Text("需兼容 /api/v2/ 和 /galleries/ 原路径。普通网页镜像无法使用。")
                OutlinedTextField(input,{input=it.take(270)},singleLine=true,label={Text("HTTPS 域名")},
                    isError=input.isNotBlank() && host==null,placeholder={Text("https://mirror.example.org")})
            }
        },confirmButton={TextButton(enabled=host!=null,onClick={
            hosts=(hosts+checkNotNull(host)).distinct().sorted()
            select(host)
            editing=false
        }) {Text("保存并启用")}},dismissButton={TextButton(onClick={editing=false}){Text("取消")}})
    }
}
