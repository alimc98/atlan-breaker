package ir.atlanbr.dns

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import android.util.Log
import java.io.BufferedInputStream
import java.io.ByteArrayOutputStream
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import javax.net.ssl.SNIHostName
import javax.net.ssl.SSLSocket
import javax.net.ssl.SSLSocketFactory

/**
 * DNS-only VPN: only packets addressed to [SERVER_IP] are routed into the
 * tunnel. This service forwards the DNS payloads to the panel server and
 * writes the replies back. All other traffic stays on the underlying
 * network untouched.
 *
 * Transport: plain UDP/53 first, DNS-over-HTTPS (POST /dns-query on the
 * panel host) as fallback, remembering whichever works. Some carrier
 * networks drop outbound UDP/53 or NAT it to a different address than the
 * HTTPS registration request, in which case UDP answers never come back
 * (or come back REFUSED) while the same server answers fine over TCP/443.
 * Short/truncated UDP answers are re-fetched in full over DoH or TCP/53.
 * Every upstream socket is protect()ed (and the DoH connection goes
 * straight to the server IP literal, so no name resolution can loop back
 * into this tunnel).
 *
 * Stopping: the system keeps a VpnService bound while the tunnel is up, so
 * stopService alone does not destroy it. The activity therefore sends
 * [ACTION_STOP]; the service closes the tunnel and stops itself, which
 * releases the system binding (same pattern as the ToyVpn sample).
 */
class DnsVpnService : VpnService() {

    private var tunnel: ParcelFileDescriptor? = null
    private var input: FileInputStream? = null
    private var output: FileOutputStream? = null
    private var forwardThread: Thread? = null
    @Volatile private var running = false
    @Volatile private var preferDoh = false

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopTunnel()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        try {
            startTunnel()
            if (tunnel != null) startForegroundServiceNotification()
        } catch (e: Exception) {
            Log.e(TAG, "startTunnel failed", e)
        }
        return START_STICKY
    }

    override fun onRevoke() {
        stopTunnel()
        stopSelf()
    }

    override fun onDestroy() {
        stopTunnel()
        super.onDestroy()
    }

    private fun startTunnel() {
        stopTunnel()
        val builder = Builder()
            .setSession("Atlan DNS")
            .setMtu(TUN_MTU)
            .addAddress("10.0.0.2", 32)
            .addRoute(SERVER_IP, 32)
            .addDnsServer(SERVER_IP)
        try {
            tunnel = builder.establish()
        } catch (_: IllegalStateException) {
            tunnel = null
        }
        val tun = tunnel ?: return
        val inp = FileInputStream(tun.fileDescriptor)
        val out = FileOutputStream(tun.fileDescriptor)
        input = inp
        output = out
        running = true
        forwardThread = Thread({ forwardLoop(inp, out) }, "atlan-dns-forward").apply {
            isDaemon = true
            start()
        }
    }

    /** Foreground notification so aggressive OEM battery managers do not
     *  kill the process (and with it the forwarding thread) the moment the
     *  user switches to the browser. */
    private fun startForegroundServiceNotification() {
        val manager = getSystemService(NotificationManager::class.java)
        manager?.createNotificationChannel(
            NotificationChannel(CHANNEL_ID, "DNS آتلان", NotificationManager.IMPORTANCE_LOW)
        )
        val notification = Notification.Builder(this, CHANNEL_ID)
            .setSmallIcon(android.R.drawable.ic_lock_idle_lock)
            .setContentTitle("DNS آتلان روشن است")
            .setContentText("فقط کوئری‌های DNS از تونل عبور می‌کنند")
            .setOngoing(true)
            .build()
        if (Build.VERSION.SDK_INT >= 34) {
            startForeground(NOTIF_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(NOTIF_ID, notification)
        }
    }

    private fun forwardLoop(inp: FileInputStream, out: FileOutputStream) {
        // Blocking read on the TUN fd (ToyVpn pattern): wakes per packet.
        // available() on a TUN fd does not reliably report pending packets.
        val buf = ByteArray(65535)
        while (running) {
            try {
                val n = inp.read(buf)
                if (n <= 0) continue
                handlePacket(buf, n, out)
            } catch (_: Exception) {
                if (!running) break
                try { Thread.sleep(5) } catch (_: InterruptedException) { break }
            }
        }
    }

    private fun handlePacket(packet: ByteArray, length: Int, out: FileOutputStream) {
        // Parse just enough of IPv4/UDP to forward DNS queries to SERVER_IP:53.
        if (length < 28) return
        val version = (packet[0].toInt() shr 4) and 0x0F
        if (version != 4) return
        val ihl = (packet[0].toInt() and 0x0F) * 4
        if (ihl < 20 || length < ihl + 8) return
        if (packet[9].toInt() != 17) return // UDP only; see exchange() for TCP fallback fetching
        val totalLen = ((packet[2].toInt() and 0xFF) shl 8) or (packet[3].toInt() and 0xFF)
        val payloadLen = (totalLen - ihl - 8).coerceIn(0, length - ihl - 8)
        val dstIp = packet.copyOfRange(16, 20)
        if (!dstIp.contentEquals(SERVER_IP_BYTES)) return
        val srcPort = ((packet[ihl].toInt() and 0xFF) shl 8) or (packet[ihl + 1].toInt() and 0xFF)
        val dstPort = ((packet[ihl + 2].toInt() and 0xFF) shl 8) or (packet[ihl + 3].toInt() and 0xFF)
        if (dstPort != 53) return
        val srcIp = packet.copyOfRange(12, 16)
        val ipId = packet.copyOfRange(4, 6)
        val payload = packet.copyOfRange(ihl + 8, ihl + 8 + payloadLen)
        // DNS queries are independent (transaction id in payload); answer
        // each on its own thread so replies can arrive out of order.
        Thread {
            try {
                val reply = exchange(payload) ?: return@Thread
                if (reply.size + 28 > TUN_MTU) {
                    Log.w(TAG, "DNS reply ${reply.size}B does not fit TUN MTU $TUN_MTU; dropped")
                    return@Thread
                }
                val response = buildUdpPacket(reply, SERVER_IP_BYTES, srcIp, 53, srcPort, ipId)
                synchronized(out) { out.write(response) }
            } catch (e: Exception) {
                Log.w(TAG, "DNS forward failed: ${e.message}")
            }
        }.apply { isDaemon = true }.start()
    }

    /**
     * Answers one DNS payload via the panel server. Tries the preferred
     * transport first, then the other; a REFUSED/SERVFAIL answer counts as
     * failure (one transport can be refused while the other, coming from
     * the registered address, is accepted). A truncated answer is
     * re-fetched in full so the client never needs TCP/53 through the
     * tunnel, which this forwarder cannot carry.
     */
    private fun exchange(payload: ByteArray): ByteArray? {
        val order = if (preferDoh) listOf("doh", "udp") else listOf("udp", "doh")
        var errorReply: ByteArray? = null
        for (transport in order) {
            val reply = try {
                if (transport == "doh") exchangeDoh(payload) else exchangeUdp(payload)
            } catch (e: Exception) {
                Log.w(TAG, "$transport exchange failed: ${e.message}")
                null
            } ?: continue
            val rcode = DnsWire.rcode(reply)
            if (rcode == 5 || rcode == 2) { // REFUSED / SERVFAIL: try the other transport
                Log.w(TAG, "$transport answered rcode=$rcode; trying next transport")
                errorReply = reply
                continue
            }
            preferDoh = transport == "doh"
            if (DnsWire.truncated(reply)) {
                val full = fetchFull(payload)
                if (full != null && full.size + 28 <= TUN_MTU) return DnsWire.clearTruncated(full)
                return reply
            }
            return reply
        }
        return errorReply
    }

    /** Re-fetches a complete answer after a truncated UDP reply. */
    private fun fetchFull(payload: ByteArray): ByteArray? {
        try {
            exchangeDoh(payload)?.let { return it }
        } catch (e: Exception) {
            Log.w(TAG, "DoH full fetch failed: ${e.message}")
        }
        try {
            return exchangeTcp(payload)
        } catch (e: Exception) {
            Log.w(TAG, "TCP full fetch failed: ${e.message}")
            return null
        }
    }

    private fun exchangeUdp(payload: ByteArray): ByteArray? {
        val socket = DatagramSocket()
        try {
            if (!protect(socket)) return null
            socket.soTimeout = UDP_TIMEOUT_MS
            socket.connect(InetAddress.getByAddress(SERVER_IP_BYTES), 53)
            socket.send(DatagramPacket(payload, payload.size))
            val buf = ByteArray(65535)
            val resp = DatagramPacket(buf, buf.size)
            socket.receive(resp)
            return resp.data.copyOf(resp.length)
        } finally {
            socket.close()
        }
    }

    private fun exchangeTcp(payload: ByteArray): ByteArray? {
        val socket = Socket()
        try {
            if (!protect(socket)) return null
            socket.connect(InetSocketAddress(InetAddress.getByAddress(SERVER_IP_BYTES), 53), IO_TIMEOUT_MS)
            socket.soTimeout = IO_TIMEOUT_MS
            socket.getOutputStream().write(DnsWire.frameTcp(payload))
            socket.getOutputStream().flush()
            val input = socket.getInputStream()
            val lenBytes = input.readNBytes(2)
            if (lenBytes.size < 2) return null
            val len = ((lenBytes[0].toInt() and 0xFF) shl 8) or (lenBytes[1].toInt() and 0xFF)
            val body = input.readNBytes(len)
            if (body.size < len) return null
            return DnsWire.unframeTcp(byteArrayOf(lenBytes[0], lenBytes[1]) + body)
        } finally {
            socket.close()
        }
    }

    /** One DNS-over-HTTPS round trip to the panel (POST /dns-query).
     *  Connects to the server IP literal over a protected socket and does
     *  the TLS handshake by hand, so no hostname resolution can loop back
     *  into this tunnel. */
    private fun exchangeDoh(payload: ByteArray): ByteArray? {
        val plain = Socket()
        try {
            if (!protect(plain)) return null
            plain.connect(InetSocketAddress(InetAddress.getByAddress(SERVER_IP_BYTES), 443), IO_TIMEOUT_MS)
            plain.soTimeout = IO_TIMEOUT_MS
            val factory = SSLSocketFactory.getDefault() as SSLSocketFactory
            val ssl = factory.createSocket(plain, DOH_HOST, 443, true) as SSLSocket
            ssl.soTimeout = IO_TIMEOUT_MS
            ssl.sslParameters = ssl.sslParameters.apply {
                serverNames = listOf(SNIHostName(DOH_HOST))
            }
            ssl.startHandshake()
            val head = "POST $DOH_PATH HTTP/1.1\r\n" +
                "Host: $DOH_HOST\r\n" +
                "Content-Type: application/dns-message\r\n" +
                "Accept: application/dns-message\r\n" +
                "Content-Length: ${payload.size}\r\n" +
                "Connection: close\r\n\r\n"
            val out = ssl.outputStream
            out.write(head.toByteArray(Charsets.US_ASCII))
            out.write(payload)
            out.flush()
            return readHttpResponse(BufferedInputStream(ssl.inputStream))
        } finally {
            try { plain.close() } catch (_: Exception) {}
        }
    }

    /** Reads one HTTP/1.1 response (we asked for Connection: close) and
     *  returns its body; throws unless the status is 200. */
    private fun readHttpResponse(input: BufferedInputStream): ByteArray {
        val headerBytes = ByteArrayOutputStream()
        var matched = 0 // bytes of "\r\n\r\n" matched so far
        val terminator = byteArrayOf(13, 10, 13, 10)
        while (true) {
            val b = input.read()
            if (b < 0) throw IOException("EOF in HTTP headers")
            headerBytes.write(b)
            matched = if (b == terminator[matched].toInt()) matched + 1 else if (b == 13) 1 else 0
            if (matched == 4) break
            if (headerBytes.size() > 65536) throw IOException("HTTP headers too large")
        }
        val lines = String(headerBytes.toByteArray(), Charsets.ISO_8859_1).split("\r\n")
        val statusLine = lines.firstOrNull() ?: throw IOException("empty HTTP response")
        if (!statusLine.contains(" 200")) throw IOException("HTTP status: $statusLine")
        var contentLength = -1
        var chunked = false
        for (line in lines.drop(1)) {
            val idx = line.indexOf(':')
            if (idx <= 0) continue
            when (line.substring(0, idx).trim().lowercase()) {
                "content-length" -> contentLength = line.substring(idx + 1).trim().toIntOrNull() ?: -1
                "transfer-encoding" -> if (line.substring(idx + 1).contains("chunked", true)) chunked = true
            }
        }
        return when {
            chunked -> readChunked(input)
            contentLength >= 0 -> {
                val body = input.readNBytes(contentLength)
                if (body.size < contentLength) throw IOException("short DoH body")
                body
            }
            else -> input.readBytes()
        }
    }

    private fun readChunked(input: BufferedInputStream): ByteArray {
        val out = ByteArrayOutputStream()
        while (true) {
            val sizeLine = StringBuilder()
            var b: Int
            while (input.read().also { b = it } >= 0) {
                if (b == 10) break
                if (b != 13) sizeLine.append(b.toChar())
            }
            val size = sizeLine.toString().trim().substringBefore(';').toIntOrNull(16) ?: -1
            if (size < 0) throw IOException("bad chunk size")
            if (size == 0) {
                // Trailer lines until the empty line.
                var prevCr = false
                while (input.read().also { b = it } >= 0) {
                    if (prevCr && b == 10) break
                    prevCr = b == 13
                }
                break
            }
            out.write(input.readNBytes(size))
            input.readNBytes(2) // trailing CRLF
        }
        return out.toByteArray()
    }

    private fun buildUdpPacket(
        payload: ByteArray, srcIp: ByteArray, dstIp: ByteArray,
        srcPort: Int, dstPort: Int, ipId: ByteArray
    ): ByteArray {
        val totalLen = 20 + 8 + payload.size
        val pkt = ByteArray(totalLen)
        pkt[0] = 0x45
        pkt[2] = (totalLen shr 8).toByte()
        pkt[3] = totalLen.toByte()
        pkt[4] = ipId[0]
        pkt[5] = ipId[1]
        pkt[6] = 0x40 // DF
        pkt[8] = 64 // TTL
        pkt[9] = 17 // UDP
        System.arraycopy(srcIp, 0, pkt, 12, 4)
        System.arraycopy(dstIp, 0, pkt, 16, 4)
        pkt[10] = 0
        pkt[11] = 0
        val ipSum = checksum(pkt, 0, 20)
        pkt[10] = (ipSum shr 8).toByte()
        pkt[11] = ipSum.toByte()
        pkt[20] = (srcPort shr 8).toByte()
        pkt[21] = srcPort.toByte()
        pkt[22] = (dstPort shr 8).toByte()
        pkt[23] = dstPort.toByte()
        val udpLen = 8 + payload.size
        pkt[24] = (udpLen shr 8).toByte()
        pkt[25] = udpLen.toByte()
        // UDP checksum left 0 (optional in IPv4); payload follows.
        System.arraycopy(payload, 0, pkt, 28, payload.size)
        return pkt
    }

    private fun checksum(data: ByteArray, offset: Int, length: Int): Int {
        var sum = 0
        var i = offset
        val end = offset + length
        while (i + 1 < end) {
            sum += ((data[i].toInt() and 0xFF) shl 8) or (data[i + 1].toInt() and 0xFF)
            i += 2
        }
        if (i < end) sum += (data[i].toInt() and 0xFF) shl 8
        while (sum shr 16 != 0) sum = (sum and 0xFFFF) + (sum shr 16)
        return sum.inv() and 0xFFFF
    }

    private fun stopTunnel() {
        running = false
        try { input?.close() } catch (_: Exception) {}
        try { output?.close() } catch (_: Exception) {}
        input = null
        output = null
        try { tunnel?.close() } catch (_: Exception) {}
        tunnel = null
        try { forwardThread?.join(300) } catch (_: Exception) {}
        forwardThread = null
    }

    companion object {
        const val SERVER_IP = "94.184.37.126"
        const val ACTION_STOP = "ir.atlanbr.dns.STOP_VPN"
        private const val TAG = "AtlanDnsVpn"
        private const val DOH_HOST = "plus.atlanbr.ir"
        private const val DOH_PATH = "/dns-query"
        private const val TUN_MTU = 4096
        private const val UDP_TIMEOUT_MS = 2500
        private const val IO_TIMEOUT_MS = 4000
        private const val CHANNEL_ID = "atlan-dns"
        private const val NOTIF_ID = 41
        private val SERVER_IP_BYTES = byteArrayOf(94, -72, 37, 126)
    }
}
