package io.github.styxyyc.nhshelf

import java.io.File
import java.io.IOException
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference
import kotlinx.coroutines.suspendCancellableCoroutine
import okhttp3.*

/** Race the real APK streams and keep the winner open, without restarting its download. */
internal suspend fun raceDownload(client:OkHttpClient,urls:List<String>,size:Long,file:File,
                                  winner:AtomicReference<String?>,progress:(Float)->Unit) =
    suspendCancellableCoroutine<Unit> { task ->
        require(urls.isNotEmpty())
        val calls=urls.map { url ->
            client.newCall(Request.Builder().url(url).header("Accept","application/octet-stream").build())
        }
        val left=AtomicInteger(calls.size)
        task.invokeOnCancellation { calls.forEach(Call::cancel) }
        calls.forEach { request ->
            val url=request.request().url.toString()
            request.enqueue(object:Callback {
                private fun fail(e:Exception) {
                    if(left.decrementAndGet()==0 && winner.get()==null || winner.get()==url)
                        task.resumeWith(Result.failure(e))
                }
                override fun onFailure(call:Call,e:IOException)=fail(e)
                override fun onResponse(call:Call,response:Response) {
                    try {
                        response.use {
                            val body=checkNotNull(it.body)
                            require(it.code==200 && body.contentLength() in listOf(-1L,size))
                            val source=body.source()
                            val probe=minOf(size,96L*1024)
                            require(source.request(probe) && source.buffer[0L]==80.toByte() &&
                                source.buffer[1L]==75.toByte())
                            if(!task.isActive || !winner.compareAndSet(null,url)) return
                            calls.filterNot { other -> other===call }.forEach(Call::cancel)
                            val buffer=ByteArray(65536)
                            var total=0L
                            file.outputStream().use { out ->
                                while(task.isActive) {
                                    val n=source.read(buffer)
                                    if(n<0) break
                                    total+=n
                                    require(total<=size)
                                    out.write(buffer,0,n)
                                    progress(total.toFloat()/size)
                                }
                            }
                            require(total==size)
                        }
                    } catch(e:Exception) { fail(e);return }
                    task.resumeWith(Result.success(Unit))
                }
            })
        }
    }
