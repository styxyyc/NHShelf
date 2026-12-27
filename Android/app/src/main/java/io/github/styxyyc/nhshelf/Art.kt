package io.github.styxyyc.nhshelf

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

internal enum class Glyph { Mark, Heart, Time, Folder, List, Shelf, Books, Save, Shield, Sun, Tune, File, Grid, User, Cloud, Eye, Link, Layers, Crop }

@Composable
internal fun Symbol(glyph: Glyph, color: Color = LocalContentColor.current, modifier: Modifier = Modifier.size(22.dp),
                    filled: Boolean = false) {
    Canvas(modifier) {
        val unit = size.minDimension/24f
        val pen = Stroke(1.9f*unit,cap = StrokeCap.Round,join = StrokeJoin.Round)
        fun p(x:Int,y:Int) = Offset(x*unit,y*unit)
        fun line(x:Int,y:Int,u:Int,v:Int) = drawLine(color,p(x,y),p(u,v),pen.width,StrokeCap.Round)
        fun ellipse(x:Int,y:Int,r:Float) = drawCircle(color,r*unit,p(x,y),style = pen)
        fun rect(x:Int,y:Int,w:Int,h:Int) = drawRoundRect(color,p(x,y),Size(w*unit,h*unit),CornerRadius(2*unit),style = pen)
        fun shape(vararg points:Int) {
            val path = Path().apply {
                moveTo(points[0]*unit,points[1]*unit)
                for (i in 2 until points.size step 2) lineTo(points[i]*unit,points[i+1]*unit)
                close()
            }
            if (filled) drawPath(path,color) else drawPath(path,color,style = pen)
        }
        when(glyph) {
            Glyph.Mark -> shape(5,3,19,3,19,21,12,16,5,21)
            Glyph.Heart -> {
                val path = Path().apply {
                    moveTo(12*unit,21*unit)
                    cubicTo(-7*unit,9*unit,6*unit,-2*unit,12*unit,7*unit)
                    cubicTo(18*unit,-2*unit,31*unit,9*unit,12*unit,21*unit)
                    close()
                }
                if(filled) drawPath(path,color) else drawPath(path,color,style = pen)
            }
            Glyph.Time -> { ellipse(12,12,9f); line(12,6,12,12); line(12,12,16,14) }
            Glyph.Folder -> { shape(2,5,9,5,12,8,22,8,22,20,2,20); line(6,12,15,12) }
            Glyph.List -> { for(y in listOf(5,12,19)) {line(4,y,5,y);line(10,y,20,y)} }
            Glyph.Books -> { rect(3,4,8,16); rect(11,4,10,16); line(15,8,18,8) }
            Glyph.Shelf -> { rect(3,4,5,16); rect(9,4,5,16); rotate(-13f,p(18,13)) { rect(16,6,4,14) } }
            Glyph.Save -> { line(12,3,12,15);line(7,10,12,15);line(17,10,12,15);line(3,15,3,20);line(3,20,21,20);line(21,15,21,20) }
            Glyph.Shield -> { shape(12,2,20,5,20,13,18,17,12,22,6,17,4,13,4,5); line(9,12,11,14);line(11,14,16,9) }
            Glyph.Sun -> { ellipse(12,12,4f);repeat(8) { rotate(45f*it) { line(12,2,12,4) } } }
            Glyph.Tune -> { line(3,7,6,7);ellipse(9,7,2.6f);line(12,7,21,7);line(3,17,12,17);ellipse(15,17,2.6f);line(18,17,21,17) }
            Glyph.File -> { shape(5,3,14,3,19,8,19,21,5,21);line(9,12,15,12);line(9,16,14,16) }
            Glyph.Grid -> { for(x in listOf(3,14)) for(y in listOf(3,14)) rect(x,y,7,7) }
            Glyph.User -> { ellipse(12,8,4.4f);drawArc(color,180f,180f,false,p(4,14),Size(16*unit,13*unit),style=pen) }
            Glyph.Cloud -> {
                val cloud = Path().apply {
                    moveTo(6*unit,19*unit)
                    cubicTo(0f,19*unit,0f,11*unit,6*unit,10*unit)
                    cubicTo(6*unit,2*unit,17*unit,2*unit,18*unit,10*unit)
                    cubicTo(24*unit,11*unit,24*unit,19*unit,18*unit,19*unit)
                    close()
                }
                drawPath(cloud,color,style=pen)
            }
            Glyph.Eye -> { shape(2,12,7,7,12,5,17,7,22,12,17,17,12,19,7,17);ellipse(12,12,3f) }
            Glyph.Link -> { rotate(-40f) { rect(1,8,9,8);rect(14,8,9,8);line(7,12,17,12) } }
            Glyph.Layers -> { shape(2,8,12,3,22,8,12,13);line(3,13,12,18);line(12,18,21,13);line(4,18,12,22);line(12,22,20,18) }
            Glyph.Crop -> {line(2,6,18,6);line(18,6,18,22);line(6,2,6,18);line(6,18,22,18)}
        }
    }
}

@Composable
internal fun PageHeading(title: String, actions: @Composable RowScope.() -> Unit = {}) {
    Row(Modifier.fillMaxWidth().heightIn(min = 68.dp),verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(7.dp)) {
        Text(title, Modifier.weight(1f).padding(start = 2.dp),fontSize = 29.sp, fontWeight = FontWeight.Bold,
            letterSpacing = (-.6).sp)
        actions()
    }
}

@Composable
internal fun MenuItem(label: String, glyph: Glyph, tint: Color, right: String = "", click: () -> Unit) {
    Row(Modifier.fillMaxWidth().clickable(onClick = click).heightIn(min = 58.dp).padding(horizontal = 14.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),verticalAlignment = Alignment.CenterVertically) {
        val ink = if (isSystemInDarkTheme()) lerp(tint,Color.White,.42f) else tint
        Box(Modifier.size(34.dp).background(ink.copy(.12f), RoundedCornerShape(11.dp)),contentAlignment = Alignment.Center) {
            Symbol(glyph,ink, Modifier.size(20.dp))
        }
        Text(label,Modifier.weight(1f),fontSize = 16.sp,fontWeight = FontWeight.Medium,maxLines = 2,
            overflow = TextOverflow.Ellipsis)
        if(right.isNotBlank()) Text(right,color = tones.onSurfaceVariant,fontSize = 13.sp)
        Chevron(true,tones.onSurfaceVariant.copy(.65f))
    }
}

internal val Ocean = Color(0xFF3263C7)
internal val Pine = Color(0xFF127B6C)
internal val Amber = Color(0xFFB36019)
internal val Plum = Color(0xFF8051BB)

@Composable
internal fun ProfileCard(books: List<Book>, reader: String, open: () -> Unit) {
    val focus = tones.primary
    val dark = isSystemInDarkTheme()
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(26.dp))
        .background(Brush.linearGradient(if(dark) listOf(Color(0xff42232D),Color(0xff291F2A))
            else listOf(Color(0xffffe7ed), Color(0xfffff3e9))))
        .clickable(onClick = open).padding(horizontal = 19.dp, vertical = 19.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically,horizontalArrangement = Arrangement.spacedBy(13.dp)) {
            Image(painterResource(R.drawable.ic_launcher),null,Modifier.size(54.dp).clip(RoundedCornerShape(15.dp)))
            Column(Modifier.weight(1f)) {
                Text(reader,fontSize = 20.sp,fontWeight = FontWeight.Bold,lineHeight = 26.sp,maxLines = 1,overflow = TextOverflow.Ellipsis)
                Text("NHShelf  ·  阅读概览",color = tones.onSurfaceVariant,fontSize = 13.sp)
            }
            Chevron(true,focus)
        }
        Spacer(Modifier.height(17.dp))
        val stats = listOf(books.count { !it.online } to "本机作品",books.count { it.inProgress } to "在读",
            books.sumOf { it.notes.bookmarks.size } to "书签",books.count { it.page == it.count } to "已读完")
        Row(Modifier.fillMaxWidth()) {
            for ((n,label) in stats) Column(Modifier.weight(1f),horizontalAlignment = Alignment.CenterHorizontally) {
                Text(n.toString(),fontWeight = FontWeight.Bold,fontSize = 22.sp, color = tones.onSurface)
                Text(label,fontSize = 12.sp,color = tones.onSurfaceVariant)
            }
        }
    }
}
