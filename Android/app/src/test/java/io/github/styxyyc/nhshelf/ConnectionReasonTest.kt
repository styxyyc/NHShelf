package io.github.styxyyc.nhshelf

import org.junit.Assert.assertEquals
import org.junit.Test
import java.net.SocketException
import javax.net.ssl.SSLHandshakeException

class ConnectionReasonTest {
    @Test fun classifyWithoutLeakingDetails() {
        assertEquals("连接被重置",networkReason(SSLHandshakeException("private").apply {
            initCause(SocketException("Connection reset by peer"))
        }))
        assertEquals("证书异常",networkReason(SSLHandshakeException("private").apply {
            initCause(java.security.cert.CertificateException())
        }))
        assertEquals("解析失败",networkReason(java.net.UnknownHostException("private")))
    }
}
