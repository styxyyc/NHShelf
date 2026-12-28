package io.github.styxyyc.nhshelf

import okhttp3.*
import java.io.IOException
import java.util.concurrent.CompletableFuture
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

internal fun networkReason(e:Throwable):String {
    val causes=generateSequence(e) { it.cause }.take(10).toList()
    return when {
        causes.any { it is java.security.cert.CertificateException || it is javax.net.ssl.SSLPeerUnverifiedException } -> "证书异常"
        causes.any { it is java.net.SocketTimeoutException } -> "超时"
        causes.any { it is java.net.UnknownHostException } -> "解析失败"
        causes.any { it is SecurityException } -> "权限受限"
        causes.any { it.message?.contains("reset",true)==true } -> "连接被重置"
        causes.any { it is java.io.EOFException || it.message?.contains("closed",true)==true } -> "连接关闭"
        causes.any { it is javax.net.ssl.SSLProtocolException } -> "协议错误"
        causes.any { it is javax.net.ssl.SSLHandshakeException } -> "TLS 协商失败"
        causes.any { it is java.net.ConnectException } -> "无法连接"
        else -> "失败"
    }
}

// Select after TLS verification, before sending any HTTP headers. Only one request reaches the site.
internal fun raceConnection(primary:OkHttpClient,other:OkHttpClient,request:Request,
                           track:(Call)->Unit):Pair<OkHttpClient,Response> {
    val chosen=AtomicReference<OkHttpClient>()
    val result=CompletableFuture<Pair<OkHttpClient,Response>>()
    val pending=AtomicInteger(2)
    val firstError=AtomicReference<IOException>()
    val calls=listOf(primary,other).map { client ->
        client.newBuilder().addNetworkInterceptor { chain ->
            if(!chosen.compareAndSet(null,client)) throw IOException("Alternate route selected")
            chain.proceed(chain.request())
        }.build().newCall(request)
    }
    track(object:Call by calls.first() {
        override fun cancel() { calls.forEach { it.cancel() } }
    })
    calls.forEachIndexed { index,call ->
        val client=if(index==0) primary else other
        call.enqueue(object:Callback {
            override fun onFailure(call:Call,e:IOException) {
                if(index==0) firstError.set(e)
                if(chosen.get()===client || (pending.decrementAndGet()==0 && chosen.get()==null))
                    result.completeExceptionally(if(chosen.get()==null) firstError.get() ?: e else e)
            }
            override fun onResponse(call:Call,response:Response) {
                if(!result.complete(client to response)) response.close()
            }
        })
    }
    try { return result.join() }
    catch(e:java.util.concurrent.CompletionException) { throw (e.cause as? IOException ?: IOException(e)) }
    finally { calls.forEachIndexed { i,c -> if(chosen.get()!== (if(i==0) primary else other)) c.cancel() } }
}
