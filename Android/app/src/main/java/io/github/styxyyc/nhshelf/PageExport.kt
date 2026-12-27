package io.github.styxyyc.nhshelf

import android.content.ClipData
import android.content.ClipboardManager
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.graphics.BitmapFactory
import android.net.Uri
import android.provider.MediaStore
import androidx.core.content.FileProvider
import java.io.File
import java.io.InputStream
import java.util.UUID

internal fun Context.shareText(text: String) {
    startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).apply {
        type = "text/plain"
        putExtra(Intent.EXTRA_TEXT,text)
    },"分享链接"))
}

internal fun Context.copyText(text: String) {
    getSystemService(ClipboardManager::class.java)?.setPrimaryClip(ClipData.newPlainText("NHShelf",text))
}

internal enum class ExportType { Save, Copy, Share }

internal suspend fun <T> ShelfModel.original(volume: Volume, index:Int, block:(InputStream)->T): T {
    if(!volume.book.online) return library.page(volume.book.id,index,block)
    offline.page(volume.book.id,index+1)?.let {return it.inputStream().use(block)}
    val remote = volume.pages.getOrNull(index) ?: problem("没有原图地址")
    return catalog.image(remote.image,false) { file -> file.inputStream().use(block) }
}

internal fun ShelfModel.exportImage(context: Context, volume: Volume, page: Int, action: ExportType) {
    val title = "NHShelf-${System.currentTimeMillis()}-$page"
    operation("正在准备原图", {
        val folder = File(app.cacheDir,"outbox").apply { mkdirs() }
        folder.listFiles()?.filter { it.lastModified() < System.currentTimeMillis()-86400000L }?.forEach {it.delete()}
        val copy = File.createTempFile("image-",".part",folder)
        try {
            original(volume,page-1) { input -> copy.outputStream().use { copyBounded(input,it,ComicArchive.IMAGE) } }
            val opts = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeFile(copy.path,opts)
            val mime = opts.outMimeType?.takeIf { it.startsWith("image/") } ?: problem("无法识别原图格式")
            val ext = android.webkit.MimeTypeMap.getSingleton().getExtensionFromMimeType(mime)
                ?.takeIf { it.matches(Regex("[a-zA-Z0-9]+")) } ?: "img"
            if(action == ExportType.Save) {
                val table = MediaStore.Images.Media.EXTERNAL_CONTENT_URI
                val resolver = app.contentResolver
                val row = ContentValues().apply {
                    put(MediaStore.Images.Media.DISPLAY_NAME,"$title.$ext")
                    put(MediaStore.Images.Media.MIME_TYPE,mime)
                    put(MediaStore.Images.Media.RELATIVE_PATH,"Pictures/NHShelf")
                    put(MediaStore.Images.Media.IS_PENDING,1)
                }
                val uri = resolver.insert(table,row) ?: problem("无法新增相册图片")
                try {
                    val output = resolver.openOutputStream(uri) ?: problem("相册不可写")
                    output.use { out -> copy.inputStream().use { it.copyTo(out) } }
                    resolver.update(uri,ContentValues().apply { put(MediaStore.Images.Media.IS_PENDING,0) },null,null)
                } catch(e:Exception) { resolver.delete(uri,null,null); throw e }
                uri to mime
            } else {
                val file = File(folder,"${UUID.randomUUID()}.$ext")
                if(!copy.renameTo(file)) problem("无法生成分享文件")
                FileProvider.getUriForFile(app,app.packageName+".share",file) to mime
            }
        } finally {copy.delete()}
    }) { (uri,mime) ->
        val clip = ClipData.newUri(context.contentResolver,"NHShelf",uri)
        when(action) {
            ExportType.Copy -> {
                context.getSystemService(ClipboardManager::class.java)?.setPrimaryClip(clip)
                notify("已复制图片")
            }
            ExportType.Share -> {
                val share = Intent(Intent.ACTION_SEND).apply {
                    type=mime
                    putExtra(Intent.EXTRA_STREAM,uri)
                    clipData=clip
                    addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                }
                context.startActivity(Intent.createChooser(share,"分享原图"))
            }
            ExportType.Save -> notify("原图已保存到相册")
        }
    }
}
