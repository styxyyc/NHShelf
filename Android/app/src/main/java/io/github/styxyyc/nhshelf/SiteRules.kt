package io.github.styxyyc.nhshelf

import org.json.JSONObject
import java.net.URI

internal object SiteRules {
    private const val unconfirmed="站点未确认收藏状态，请重新检查"
    fun credential(input:String):String {
        val value=input.trim {it.isWhitespace() || it=='\uFEFF' || it=='\u200B'}
            .replaceFirst(Regex("""^(?:Authorization:\s*)?Key\s+""",RegexOption.IGNORE_CASE),"")
        if(value.length !in 1..512 || value.any {it.code !in 33..126}) problem("请检查 API Key 格式")
        return value
    }

    fun publicFile(raw:String,relative:Boolean=false):String {
        if(raw.isBlank() || raw.length>4096 || '\\' in raw) problem("站点文件地址无效")
        val uri=runCatching {
            if(relative) URI("https://nhentai.net/").resolve(raw) else URI(raw)
        }.getOrNull() ?: problem("站点文件地址无效")
        val host=uri.host?.lowercase() ?: problem("站点文件地址无效")
        if(!uri.scheme.equals("https",true) || uri.port !in listOf(-1,443) || uri.userInfo!=null ||
            uri.fragment!=null || (host!="nhentai.net" && !host.endsWith(".nhentai.net")) ||
            uri.path.isNullOrEmpty() || uri.path.startsWith("/api/",true) || ".." in uri.path || '\\' in uri.path)
            problem("站点文件地址无效")
        return uri.toASCIIString()
    }

    fun profile(json:JSONObject):Profile {
        val id=json.optLong("id")
        val name=json.word("username",120)
        if(id<=0 || name.isEmpty()) problem("站点未确认账号，请检查 API Key")
        return Profile(id,name,json.word("avatar_url",2048))
    }
    fun grant(json:JSONObject,seconds:Long):String {
        if(json.optLong("expires_at")<=seconds) problem("下载授权已过期，请重试")
        return publicFile(json.optString("url"))
    }
    fun confirmed(raw:String,desired:Boolean?):Boolean? {
        if(raw.isBlank()) return if(desired!=null) null else problem(unconfirmed)
        val data=runCatching {JSONObject(raw)}.getOrNull() ?: problem(unconfirmed)
        if(data.opt("success")==false || data.word("error").isNotBlank()) problem(unconfirmed)
        val flag=data.opt("favorited") as? Boolean ?: data.opt("is_favorited") as? Boolean
        if(flag!=null) {
            if(desired!=null && flag!=desired) problem(unconfirmed)
            return flag
        }
        if(desired!=null && data.opt("success")==true) return null
        problem(unconfirmed)
    }
}
