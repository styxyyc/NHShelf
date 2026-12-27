package io.github.styxyyc.nhshelf

import android.os.Build
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material3.*
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

@Composable
private fun Shield(tint: Color, modifier: Modifier = Modifier.size(24.dp)) {
    Canvas(modifier) {
        val u = size.minDimension / 24
        val line = Stroke(1.9f * u, cap = StrokeCap.Round, join = StrokeJoin.Round)
        val shield = Path().apply {
            moveTo(12*u, 2*u)
            cubicTo(15*u, 4*u, 18*u, 4.5f*u, 20.5f*u, 5*u)
            lineTo(20.5f*u, 10*u)
            cubicTo(20.5f*u, 16*u, 17*u, 20*u, 12*u, 22*u)
            cubicTo(7*u, 20*u, 3.5f*u, 16*u, 3.5f*u, 10*u)
            lineTo(3.5f*u, 5*u)
            quadraticTo(8*u, 4.3f*u, 12*u, 2*u)
            close()
        }
        drawPath(shield, tint, style = line)
        val tick = Path().apply {
            moveTo(8.5f*u, 11.6f*u)
            lineTo(11*u, 14*u)
            lineTo(15.7f*u, 9.2f*u)
        }
        drawPath(tick, tint, style = line)
    }
}

@Composable
internal fun PrivateIcon(color: Color = LocalContentColor.current) {
    Canvas(Modifier.size(22.dp)) {
        val u = size.minDimension / 24
        val path = Path().apply {
            moveTo(3*u, 3*u)
            lineTo(21*u, 21*u)
            moveTo(6*u, 6.4f*u)
            quadraticTo(3*u, 8.4f*u, 1.6f*u, 12*u)
            cubicTo(4*u, 17*u, 10*u, 21*u, 16.4f*u, 18*u)
            moveTo(10*u, 5.2f*u)
            quadraticTo(17.8f*u, 4*u, 22.4f*u, 12*u)
            quadraticTo(21.5f*u, 14.2f*u, 19.9f*u, 15.6f*u)
        }
        drawPath(path, color, style = Stroke(1.9f*u, cap = StrokeCap.Round))
        drawCircle(color, 2.8f*u, Offset(12*u, 12*u), style = Stroke(1.6f*u))
    }
}

@Composable
internal fun PrivacyAction(privacy: Privacy, open: () -> Unit) {
    val active = privacy.options.skipHistory
    val tint = if (active) tones.primary else tones.onSurface
    RoundAction("隐私与记录", open, background = if (active) tones.primaryContainer else tones.surface, tint = tint) {
        if (active) PrivateIcon() else Shield(tint)
    }
}

@Composable
internal fun LockScreen(privacy: Privacy, unlock: () -> Unit, leave: () -> Unit) {
    BackHandler(onBack = leave)
    Surface(Modifier.fillMaxSize(), color = tones.background) {
        Column(Modifier.safeDrawingPadding().padding(horizontal = 26.dp, vertical = 20.dp),
            horizontalAlignment = Alignment.CenterHorizontally) {
            Column(Modifier.fillMaxWidth().weight(1f).verticalScroll(rememberScrollState()),
                horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
                Box(Modifier.size(94.dp).background(tones.primaryContainer, CircleShape), contentAlignment = Alignment.Center) {
                    Icon(Icons.Default.Lock, null, Modifier.size(40.dp), tint = tones.primary)
                }
                Spacer(Modifier.height(22.dp))
                Text("书库已锁定", fontSize = 24.sp, fontWeight = FontWeight.Bold)
                Spacer(Modifier.height(9.dp))
                Text(privacy.error ?: "请验证设备身份后继续使用 NHShelf", color = tones.onSurfaceVariant,
                    fontSize = 15.sp, lineHeight = 23.sp, textAlign = TextAlign.Center)
                Spacer(Modifier.height(28.dp))
            }
            if (privacy.checking) {
                Row(Modifier.height(58.dp), verticalAlignment = Alignment.CenterVertically) {
                    CircularProgressIndicator(Modifier.size(21.dp), strokeWidth = 2.dp)
                    Spacer(Modifier.width(10.dp))
                    Text("正在验证")
                }
            } else Primary("解锁书库", unlock, Modifier.widthIn(max = 420.dp).fillMaxWidth())
        }
    }
}

@Composable
internal fun PrivacyScreen(model: ShelfModel, back: () -> Unit, request: (AuthAction) -> Unit) {
    val privacy = model.privacy
    val options = privacy.options
    Column(Modifier.fillMaxSize().safeDrawingPadding().padding(horizontal = 16.dp)) {
        Header("隐私与记录", back)
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(top = 8.dp, bottom = 32.dp)) {
            Column(Modifier.fillMaxWidth().background(tones.primaryContainer, RoundedCornerShape(22.dp))) {
                Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(22.dp))
                    .toggleable(options.privateMode, role = Role.Switch) { model.setPrivacy(options.copy(privateMode = it)) }
                    .padding(horizontal = 16.dp, vertical = 16.dp), verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(13.dp)) {
                    Box(Modifier.size(46.dp).background(Berry, CircleShape), contentAlignment = Alignment.Center) {
                        Shield(Color.White, Modifier.size(27.dp))
                    }
                    Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                        Text("全局隐私模式", fontWeight = FontWeight.Bold, fontSize = 17.sp)
                        Text(if (options.privateMode) "最近记录已隐藏" else "隐藏记录，不保存进度",
                            color = tones.onSurfaceVariant, fontSize = 13.sp, lineHeight = 19.sp)
                    }
                    Switch(options.privateMode, onCheckedChange = null)
                }
                if (options.privateMode) {
                    Rule()
                    Option("重启时退出隐私模式", options.resetOnRestart) {
                        model.setPrivacy(options.copy(resetOnRestart = it))
                    }
                }
            }
            Note("隐私模式仍可浏览本机作品。退出后原进度会恢复。在线请求仍会发送到站点。")
            GroupTitle("阅读记录")
            Group {
                Option("保存阅读记录", options.history && !options.privateMode, !options.privateMode) {
                    model.setPrivacy(options.copy(history = it))
                }
                Rule()
                Option("隐藏提示中的作品名", options.redactNotices, !options.privateMode) {
                    model.setPrivacy(options.copy(hideTitles = it))
                }
            }
            Note("关闭“保存阅读记录”后，阅读时会保留原进度。也可以在详情的更多菜单中选择单次无痕。")
            GroupTitle("应用锁与后台遮盖")
            Group {
                Option("使用应用锁", options.lockedOnLaunch, !privacy.checking) {
                    request(if (it) AuthAction.Enable else AuthAction.Disable)
                }
                privacy.error?.let {
                    Text(it, color = tones.error, fontSize = 14.sp, lineHeight = 20.sp,
                        modifier = Modifier.padding(start = 16.dp, end = 16.dp, bottom = 12.dp))
                }
                if (options.lockedOnLaunch) {
                    Rule()
                    Text("离开后重新验证", modifier = Modifier.padding(start = 16.dp, top = 13.dp, bottom = 10.dp))
                    Row(Modifier.fillMaxWidth().padding(horizontal = 10.dp).background(tones.background, CircleShape).padding(3.dp)) {
                        for (seconds in PrivacyOptions.delays) {
                            val selected = seconds == options.timeout
                            Box(Modifier.weight(1f).clip(CircleShape)
                                .background(if (selected) tones.primaryContainer else Color.Transparent)
                                .selectable(selected, role = Role.RadioButton) {
                                    model.setPrivacy(options.copy(timeout = seconds))
                                }.heightIn(min = 48.dp), contentAlignment = Alignment.Center) {
                                Text(if (seconds == 0) "立即" else "${seconds / 60} 分钟", fontSize = 13.sp,
                                    textAlign = TextAlign.Center, color = if (selected) tones.primary else tones.onSurface,
                                    fontWeight = if (selected) FontWeight.Bold else FontWeight.Normal)
                            }
                        }
                    }
                    TextButton({ privacy.lockNow() }, Modifier.fillMaxWidth().heightIn(min = 52.dp),
                        enabled = !privacy.checking) {
                        Icon(Icons.Default.Lock, null, Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text("立即锁定", fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                    }
                }
                Rule()
                Option("后台遮盖书库", options.effectiveCover, !options.forceCover) {
                    model.setPrivacy(options.copy(cover = it))
                }
            }
            Note("应用锁使用系统身份验证，每次重新启动都需解锁。开启应用锁或隐私模式后，最近任务中始终隐藏书库。" +
                if (Build.VERSION.SDK_INT < 33) "当前系统开启遮盖时也会限制截屏和投屏。" else "")
            Note("应用锁只限制进入应用，不加密文件管理器中的原件。无痕阅读时会限制截屏和投屏。")
        }
    }
}

@Composable
private fun GroupTitle(title: String) {
    Text(title, fontSize = 16.sp, fontWeight = FontWeight.SemiBold,
        modifier = Modifier.padding(start = 6.dp, top = 20.dp, bottom = 9.dp))
}

@Composable
private fun Group(content: @Composable ColumnScope.() -> Unit) {
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(18.dp)).background(tones.surfaceVariant), content = content)
}

@Composable
private fun Option(title: String, active: Boolean, enabled: Boolean = true, change: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().toggleable(active, enabled = enabled, role = Role.Switch, onValueChange = change)
        .heightIn(min = 59.dp).padding(horizontal = 16.dp, vertical = 7.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(14.dp)) {
        Text(title, modifier = Modifier.weight(1f), color = if (enabled) tones.onSurface else tones.onSurfaceVariant,
            fontSize = 15.sp, lineHeight = 21.sp)
        Switch(checked = active, onCheckedChange = null, enabled = enabled)
    }
}

@Composable
private fun Rule() = HorizontalDivider(Modifier.padding(horizontal = 16.dp), color = tones.outlineVariant.copy(.72f))

@Composable
private fun Note(text: String) {
    Text(text, color = tones.onSurfaceVariant, fontSize = 13.sp, lineHeight = 19.sp,
        modifier = Modifier.padding(start = 7.dp, end = 7.dp, top = 8.dp))
}
