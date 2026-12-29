package io.github.styxyyc.nhshelf

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import java.io.File
import java.security.KeyStore
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

internal data class Profile(val id:Long,val name:String,val avatar:String="") {
    init {require(id>0 && name.isNotBlank())}
}

internal class ShelfSpace(context:Context,owner:Long?,demo:Boolean=false) {
    private val scope=if(demo && owner==null) "demo" else owner?.also {require(it>0)}?.let {"account-$it"}
    val database=scope?.let {"shelf-$it.db"} ?: "shelf.db"
    val settings=scope?.let {"shelf-options-$it"} ?: "shelf-options"
    val files=scope?.let {File(context.filesDir,it).apply {mkdirs()}} ?: context.filesDir
    val cache=scope?.let {File(context.cacheDir,it).apply {mkdirs()}} ?: context.cacheDir
}

internal class Accounts(private val context:Context,private val name:String="accounts") {
    private val prefs=context.getSharedPreferences(name,Context.MODE_PRIVATE)
    val all:List<Profile> get()=prefs.all.keys.filter {it.startsWith("name-")}.mapNotNull {key->
        val id=key.removePrefix("name-").toLongOrNull() ?: return@mapNotNull null
        val name=prefs.getString(key,null) ?: return@mapNotNull null
        if(id<=0 || name.isBlank()) null else Profile(id,name)
    }.sortedBy {it.name}
    val current=all.find {it.id==prefs.getLong("active",0L)}

    // A legacy install already has a guest database. Never show sample data in place of it.
    val demo get() = BuildConfig.DEBUG && current == null && prefs.getBoolean("demo",
        !context.getDatabasePath("shelf.db").exists() && all.isEmpty())
    fun activateDemo() {
        if(!prefs.edit().putBoolean("demo",true).remove("active").commit()) problem("无法切换演示书库")
    }

    private fun alias(id:Long)="nhshelf.$name.api.$id"
    private fun vault()=KeyStore.getInstance("AndroidKeyStore").apply {load(null)}
    private fun secret(id:Long,create:Boolean):SecretKey {
        val tag=alias(id)
        (vault().getKey(tag,null) as? SecretKey)?.let {return it}
        if(!create) problem("凭据已失效，请重新连接账号")
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES,"AndroidKeyStore").run {
            init(KeyGenParameterSpec.Builder(tag,KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256).build())
            generateKey()
        }
    }
    fun connect(profile:Profile,value:String) {
        val cipher=Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE,secret(profile.id,true))
        cipher.updateAAD(alias(profile.id).toByteArray())
        val encrypted=cipher.doFinal(value.toByteArray())
        val encode=Base64.getEncoder()
        if(!prefs.edit().putString("name-${profile.id}",profile.name)
            .putString("iv-${profile.id}",encode.encodeToString(cipher.iv))
            .putString("cipher-${profile.id}",encode.encodeToString(encrypted)).commit())
            problem("无法保存账号，请检查存储空间")
    }
    fun access(profile:Profile):String = try {
        val id=profile.id
        fun field(key:String)=Base64.getDecoder().decode(prefs.getString("$key-$id",null) ?: error("absent"))
        val cipher=Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE,secret(id,false),GCMParameterSpec(128,field("iv")))
        cipher.updateAAD(alias(id).toByteArray())
        String(cipher.doFinal(field("cipher")),Charsets.UTF_8)
    } catch(_:Exception) {problem("读取凭据失败，请在账号管理中重新连接")}
    fun activate(profile:Profile?) {
        if(profile!=null) access(profile)
        if(!prefs.edit().putBoolean("demo",false).putLong("active",profile?.id ?: 0L).commit()) problem("无法切换账号")
    }
    fun avatar(profile:Profile)=File(ShelfSpace(context,profile.id).files,"avatar.png")
    fun remove(profile:Profile) {
        forgetCredential(profile)
        avatar(profile).delete()
    }
    fun forgetCredential(profile:Profile) {
        val id=profile.id
        val edit=prefs.edit().remove("name-$id").remove("iv-$id").remove("cipher-$id")
        if(prefs.getLong("active",0L)==id) edit.remove("active")
        if(!edit.commit()) problem("账号移除失败")
        runCatching {vault().deleteEntry(alias(id))}
    }
}
