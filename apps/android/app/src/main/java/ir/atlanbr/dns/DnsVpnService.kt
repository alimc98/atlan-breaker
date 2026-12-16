package ir.atlanbr.dns

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import android.util.Log
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import android.system.StructPollfd
import java.io.BufferedInputStream
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.FileDescriptor
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.util.TreeMap
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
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
    private val tcpFlows = ConcurrentHashMap<String, TcpFlow>()
    private val ipIdCounter = AtomicInteger(0x1000)
    private val dohOkLogged = AtomicBoolean(false)
    private var networkCallback: ConnectivityManager.NetworkCallback? = null

    override fun onCreate() {
        super.onCreate()
        // Keep this process bound to the underlying (non-VPN) network so
        // every socket the app itself opens (DNS forwarding, TCP relay,
        // DoH, panel announce) bypasses the tunnel by the public
        // bindProcessToNetwork route. VpnService.protect() alone is not
        // reliable: it returns false for stream sockets on some builds
        // (observed on the API 34 emulator), which silently killed the
        // DoH fallback and the TCP relay while plain UDP kept working.
        val cm = getSystemService(ConnectivityManager::class.java) ?: return
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                bindProcessToUnderlying(network)
            }
        }
        networkCallback = callback
        try {
            cm.registerNetworkCallback(
                NetworkRequest.Builder().addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET).build(),
                callback
            )
        } catch (_: Exception) {
        }
        bindProcessToUnderlying(null)
    }

    private fun bindProcessToUnderlying(only: Network?) {
        val cm = getSystemService(ConnectivityManager::class.java) ?: return
        val candidates = if (only != null) listOf(only) else cm.allNetworks.toList()
        for (network in candidates) {
            val caps = cm.getNetworkCapabilities(network) ?: continue
            if (caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) continue
            if (!caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) continue
            if (cm.bindProcessToNetwork(network)) {
                Log.i(TAG, "process bound to underlying network")
                return
            }
        }
    }

    private fun unbindProcess() {
        try {
            getSystemService(ConnectivityManager::class.java)?.bindProcessToNetwork(null)
        } catch (_: Exception) {
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopTunnel()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        try {
            startTunnel()
            if (tunnel != null) {
                bindProcessToUnderlying(null)
                startForegroundServiceNotification()
            }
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
        networkCallback?.let {
            try { getSystemService(ConnectivityManager::class.java)?.unregisterNetworkCallback(it) } catch (_: Exception) {}
        }
        networkCallback = null
        unbindProcess()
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
        VpnStatus.running = true
        VpnStatus.transport = ""
        AppLog.log(this, "tunnel up (UDP/53 first, DoH fallback)")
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
            NotificationChannel(CHANNEL_ID, "Atlan Breaker", NotificationManager.IMPORTANCE_LOW)
        )
        val notification = Notification.Builder(this, CHANNEL_ID)
            .setSmallIcon(android.R.drawable.ic_lock_idle_lock)
            .setContentTitle("Atlan Breaker is on")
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
                sweepIdleFlows()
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
        val totalLen = ((packet[2].toInt() and 0xFF) shl 8) or (packet[3].toInt() and 0xFF)
        val proto = packet[9].toInt() and 0xFF
        if (proto == 6) {
            handleTcpPacket(packet, length, ihl, totalLen, out)
            return
        }
        if (proto != 17) return // UDP (DNS) and TCP (relay below) only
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
            val wasDoh = preferDoh
            preferDoh = transport == "doh"
            VpnStatus.transport = transport
            if (wasDoh != preferDoh) {
                Log.i(TAG, "DNS transport -> $transport")
                AppLog.log(this, "DNS transport -> $transport")
            }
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
            protect(socket) // best effort; the process binding is the bypass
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
        // Raw IPv4 fd + protect(fd): protect(Socket) is unreliable (see
        // startTcpConnect). Output goes over a dup()ed fd so closing the
        // two streams never double-closes the same descriptor number.
        val fd = Os.socket(OsConstants.AF_INET, OsConstants.SOCK_STREAM, OsConstants.IPPROTO_TCP)
        var input: FileInputStream? = null
        var output: FileOutputStream? = null
        try {
            protectFd(fd) // best effort; the process binding is the bypass
            if (!connectFdTimeout(fd, SERVER_IP_BYTES, 53, IO_TIMEOUT_MS)) return null
            output = FileOutputStream(Os.dup(fd))
            input = FileInputStream(fd)
            output.write(DnsWire.frameTcp(payload))
            output.flush()
            val lenBytes = readExact(input, 2)
            if (lenBytes.size < 2) return null
            val len = ((lenBytes[0].toInt() and 0xFF) shl 8) or (lenBytes[1].toInt() and 0xFF)
            val body = readExact(input, len)
            if (body.size < len) return null
            return DnsWire.unframeTcp(byteArrayOf(lenBytes[0], lenBytes[1]) + body)
        } finally {
            try { input?.close() } catch (_: Exception) {}
            try { output?.close() } catch (_: Exception) {}
        }
    }

    /** One DNS-over-HTTPS round trip to the panel (POST /dns-query).
     *  Connects to the server IP literal with SNI for the DoH host, so no
     *  hostname resolution can loop back into this tunnel; the process
     *  binding to the underlying network keeps the socket out of it. */
    private fun exchangeDoh(payload: ByteArray): ByteArray? {
        // Plain socket to the server IP literal (no resolution loop into
        // the tunnel); the process binding to the underlying network is
        // what keeps it out of the tunnel, protect() is best effort.
        val plain = Socket()
        try {
            protect(plain)
            plain.connect(InetSocketAddress(InetAddress.getByAddress(SERVER_IP_BYTES), 443), IO_TIMEOUT_MS)
            plain.soTimeout = IO_TIMEOUT_MS
            val factory = SSLSocketFactory.getDefault() as SSLSocketFactory
            val ssl = factory.createSocket(plain, DOH_HOST, 443, true) as SSLSocket
            ssl.soTimeout = IO_TIMEOUT_MS
            ssl.sslParameters = ssl.sslParameters.apply {
                serverNames = listOf(SNIHostName(DOH_HOST))
                endpointIdentificationAlgorithm = "HTTPS"
            }
            ssl.startHandshake()
            verifyDohCertificate(ssl.session.peerCertificates)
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
            val body = readHttpResponse(BufferedInputStream(ssl.inputStream))
            if (dohOkLogged.compareAndSet(false, true)) Log.i(TAG, "DoH exchange ok")
            return body
        } finally {
            try { plain.close() } catch (_: Exception) {}
        }
    }

    /** Checks the leaf certificate's SANs against the DoH host. The
     *  endpoint-identification algorithm above already asks Conscrypt to
     *  verify the hostname during the handshake; this is belt and braces
     *  (and fails closed when no certificate was presented). */
    private fun verifyDohCertificate(certs: Array<out java.security.cert.Certificate>) {
        val peer = certs.firstOrNull() as? java.security.cert.X509Certificate
            ?: throw IOException("no peer certificate")
        val names = peer.subjectAlternativeNames?.mapNotNull { it.getOrNull(1)?.toString() } ?: emptyList()
        if (names.none { it.equals(DOH_HOST, ignoreCase = true) }) {
            throw IOException("certificate host mismatch: $names")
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
                val body = readExact(input, contentLength)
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
            out.write(readExact(input, size))
            readExact(input, 2) // trailing CRLF
        }
        return out.toByteArray()
    }

    // ---- TCP relay ----------------------------------------------------
    // TCP addressed to the panel server (DNS-over-TCP retries on port 53,
    // Android Private DNS / DoT on port 853, plain HTTPS on 443) is
    // relayed to a protect()ed socket and answers are synthesized back
    // into the tunnel. Without this, a device with strict Private DNS
    // routed its DoT traffic into the tunnel, where it was dropped, and
    // every name lookup died while the tunnel was on.

    private inner class TcpFlow(
        val key: String,
        val clientIp: ByteArray,
        val clientPort: Int,
        val serverPort: Int,
        val out: FileOutputStream
    ) {
        val lock = Any()
        val ourIsn: Long = (java.util.Random().nextLong() and 0xFFFFFFFFL)
        var ourSeqNext: Long = ourIsn + 1 // first data seq (after our SYN)
        var clientIsn: Long = 0
        var clientSeqExpected: Long = 0 // contiguous frontier from the client
        var synSeen = false
        var synAckSent = false
        var connected = false
        var socketFd: FileDescriptor? = null
        var socketIn: FileInputStream? = null
        var socketOut: OutputStream? = null
        val pending = TreeMap<Long, ByteArray>() // seq -> buffered segment
        var pendingFinSeq: Long = -1
        var clientFin = false
        var clientFinDelivered = false
        var serverFin = false
        var ourFinSent = false
        var doneAck = false
        @Volatile var closed = false
        @Volatile var lastActivity: Long = System.currentTimeMillis()
    }

    private fun tcpKey(clientIp: ByteArray, clientPort: Int, serverPort: Int): String {
        val ip = clientIp.joinToString(".") { (it.toInt() and 0xFF).toString() }
        return "$ip:$clientPort->$serverPort"
    }

    private fun handleTcpPacket(packet: ByteArray, length: Int, ihl: Int, totalLen: Int, out: FileOutputStream) {
        val tcpHdrLen = ((packet[ihl + 12].toInt() and 0xF0) shr 4) * 4
        if (tcpHdrLen < 20 || ihl + tcpHdrLen > length) return
        val dstIp = packet.copyOfRange(16, 20)
        if (!dstIp.contentEquals(SERVER_IP_BYTES)) return
        val srcIp = packet.copyOfRange(12, 16)
        val srcPort = ((packet[ihl].toInt() and 0xFF) shl 8) or (packet[ihl + 1].toInt() and 0xFF)
        val dstPort = ((packet[ihl + 2].toInt() and 0xFF) shl 8) or (packet[ihl + 3].toInt() and 0xFF)
        val flags = packet[ihl + 13].toInt() and 0xFF
        val seq = uint32(packet, ihl + 4)
        val ackNum = uint32(packet, ihl + 8)
        val payloadLen = (totalLen - ihl - tcpHdrLen).coerceIn(0, length - ihl - tcpHdrLen)
        val payload = packet.copyOfRange(ihl + tcpHdrLen, ihl + tcpHdrLen + payloadLen)
        val key = tcpKey(srcIp, srcPort, dstPort)

        if (flags and TcpWire.FLAG_SYN != 0 && flags and TcpWire.FLAG_ACK == 0) {
            onTcpSyn(key, srcIp, srcPort, dstPort, seq, out)
            return
        }
        val flow = tcpFlows[key] ?: return
        if (flags and TcpWire.FLAG_RST != 0) {
            closeFlow(flow)
            return
        }
        var needAck = false
        synchronized(flow.lock) {
            flow.lastActivity = System.currentTimeMillis()
            if (payload.isNotEmpty()) {
                deliverLocked(flow, seq, payload)
                needAck = true
            }
            if (flags and TcpWire.FLAG_FIN != 0) {
                flow.pendingFinSeq = seq + payload.size
                checkFinLocked(flow)
                needAck = true
            }
            if (flow.clientFin && flow.connected && !flow.clientFinDelivered) {
                flushPendingLocked(flow)
                shutdownWrite(flow)
                flow.clientFinDelivered = true
            }
            if (flags and TcpWire.FLAG_ACK != 0 && flow.ourFinSent && flow.serverFin && ackNum >= flow.ourSeqNext) {
                flow.doneAck = true
            }
        }
        if (needAck) {
            val (s, a) = synchronized(flow.lock) { flow.ourSeqNext to flow.clientSeqExpected }
            writeTcp(flow, ByteArray(0), s, a, TcpWire.FLAG_ACK)
        }
        if (flow.doneAck) closeFlow(flow)
    }

    private fun onTcpSyn(key: String, clientIp: ByteArray, clientPort: Int, serverPort: Int, seq: Long, out: FileOutputStream) {
        var flow = tcpFlows[key]
        if (flow == null) {
            flow = TcpFlow(key, clientIp, clientPort, serverPort, out)
            synchronized(flow.lock) {
                flow.clientIsn = seq
                flow.clientSeqExpected = seq + 1
                flow.synSeen = true
            }
            tcpFlows[key] = flow
            startTcpConnect(flow)
        } else {
            synchronized(flow.lock) {
                if (!flow.synSeen) {
                    flow.clientIsn = seq
                    flow.clientSeqExpected = seq + 1
                    flow.synSeen = true
                }
            }
        }
        if (flow.connected) sendSynAck(flow)
    }

    private fun startTcpConnect(flow: TcpFlow) {
        Thread {
            var fd: FileDescriptor? = null
            var handedOver = false
            try {
                // VpnService.protect(Socket) returns false for stream
                // sockets on some Android builds (notably the emulator);
                // an explicit IPv4 fd + protect(fd) is the reliable form.
                fd = Os.socket(OsConstants.AF_INET, OsConstants.SOCK_STREAM, OsConstants.IPPROTO_TCP)
                protectFd(fd) // best effort; the process binding is the bypass
                Os.connect(fd, InetSocketAddress(InetAddress.getByAddress(SERVER_IP_BYTES), flow.serverPort))
                val fin = FileInputStream(fd)
                val fout = FileOutputStream(Os.dup(fd))
                synchronized(flow.lock) {
                    flow.socketFd = fd
                    flow.socketIn = fin
                    flow.socketOut = fout
                    flow.connected = true
                    handedOver = true
                }
                sendSynAck(flow)
                synchronized(flow.lock) {
                    flushPendingLocked(flow)
                    if (flow.clientFin && !flow.clientFinDelivered) {
                        shutdownWrite(flow)
                        flow.clientFinDelivered = true
                    }
                }
                tcpReadLoop(flow, fin)
            } catch (e: Exception) {
                Log.w(TAG, "TCP connect to :${flow.serverPort} failed: ${e.message}")
                try {
                    val (s, a) = synchronized(flow.lock) { flow.ourSeqNext to flow.clientSeqExpected }
                    writeTcp(flow, ByteArray(0), s, a, TcpWire.FLAG_RST or TcpWire.FLAG_ACK)
                } catch (_: Exception) {}
                closeFlow(flow)
            } finally {
                if (fd != null && !handedOver) {
                    try { Os.close(fd) } catch (_: Exception) {}
                }
            }
        }.apply { isDaemon = true; name = "atlan-tcp-connect" }.start()
    }

    private fun shutdownWrite(flow: TcpFlow) {
        try {
            flow.socketFd?.let { Os.shutdown(it, OsConstants.SHUT_WR) }
        } catch (_: Exception) {}
    }

    /** protect() by raw fd number (see startTcpConnect for why). The
     *  number is read from FileDescriptor's fd field; there is no public
     *  getter, and ParcelFileDescriptor has no public fd constructor. */
    private fun protectFd(fd: FileDescriptor): Boolean {
        return try {
            val field = FileDescriptor::class.java.getDeclaredField("fd")
            field.isAccessible = true
            protect(field.getInt(fd))
        } catch (_: Exception) {
            false
        }
    }

    /** Connects a raw fd with a timeout (non-blocking connect + poll),
     *  restoring blocking mode on success. */
    private fun connectFdTimeout(fd: FileDescriptor, ip: ByteArray, port: Int, timeoutMs: Int): Boolean {
        val flags = Os.fcntlInt(fd, OsConstants.F_GETFL, 0)
        Os.fcntlInt(fd, OsConstants.F_SETFL, flags or OsConstants.O_NONBLOCK)
        var connectedInstantly = false
        try {
            Os.connect(fd, InetSocketAddress(InetAddress.getByAddress(ip), port))
            connectedInstantly = true
        } catch (e: ErrnoException) {
            if (e.errno != OsConstants.EINPROGRESS) throw e
        }
        if (!connectedInstantly) {
            val pfd = StructPollfd().apply {
                this.fd = fd
                events = OsConstants.POLLOUT.toShort()
            }
            val ready = Os.poll(arrayOf(pfd), timeoutMs)
            if (ready <= 0) return false
            // A second connect() reports EISCONN when the connection is
            // up and EINPROGRESS/EALREADY while still pending.
            try {
                Os.connect(fd, InetSocketAddress(InetAddress.getByAddress(ip), port))
            } catch (e: ErrnoException) {
                if (e.errno != OsConstants.EISCONN) return false
            }
        }
        Os.fcntlInt(fd, OsConstants.F_SETFL, flags)
        return true
    }

    private fun tcpReadLoop(flow: TcpFlow, input: InputStream) {
        val buf = ByteArray(16384)
        try {
            while (!flow.closed) {
                val n = input.read(buf)
                if (n < 0) break
                if (n == 0) continue
                var off = 0
                while (off < n && !flow.closed) {
                    val chunkLen = minOf(1300, n - off)
                    val (s, a) = synchronized(flow.lock) {
                        flow.lastActivity = System.currentTimeMillis()
                        val r = flow.ourSeqNext to flow.clientSeqExpected
                        flow.ourSeqNext += chunkLen
                        r
                    }
                    writeTcp(flow, buf.copyOfRange(off, off + chunkLen), s, a, TcpWire.FLAG_PSH or TcpWire.FLAG_ACK)
                    off += chunkLen
                }
            }
        } catch (_: Exception) {
            // Socket error/EOF: fall through and FIN the client side.
        }
        if (!flow.closed) {
            var finSeq = -1L
            var finAck = 0L
            synchronized(flow.lock) {
                if (!flow.ourFinSent) {
                    flow.serverFin = true
                    flow.ourFinSent = true
                    finSeq = flow.ourSeqNext
                    finAck = flow.clientSeqExpected
                    flow.ourSeqNext += 1
                }
            }
            if (finSeq >= 0) {
                writeTcp(flow, ByteArray(0), finSeq, finAck, TcpWire.FLAG_FIN or TcpWire.FLAG_ACK)
            }
        }
    }

    private fun sendSynAck(flow: TcpFlow) {
        val ack = synchronized(flow.lock) {
            flow.synAckSent = true
            flow.clientSeqExpected
        }
        writeTcp(flow, ByteArray(0), flow.ourIsn, ack, TcpWire.FLAG_SYN or TcpWire.FLAG_ACK)
    }

    /** Caller holds flow.lock. Buffers/orders client payload and writes
     *  whatever is now contiguous to the server socket when connected. */
    private fun deliverLocked(flow: TcpFlow, seqIn: Long, dataIn: ByteArray) {
        var seq = seqIn
        var data = dataIn
        if (seq < flow.clientSeqExpected) {
            val trim = (flow.clientSeqExpected - seq).toInt()
            if (trim >= data.size) return
            data = data.copyOfRange(trim, data.size)
            seq = flow.clientSeqExpected
        }
        if (seq == flow.clientSeqExpected) {
            flow.pending[seq] = data
            flow.clientSeqExpected += data.size
            while (true) {
                val nxt = flow.pending[flow.clientSeqExpected] ?: break
                flow.clientSeqExpected += nxt.size
            }
        } else {
            val buffered = flow.pending.values.sumOf { it.size }
            if (buffered < 256 * 1024) flow.pending[seq] = data
        }
        checkFinLocked(flow)
        flushPendingLocked(flow)
    }

    /** Caller holds flow.lock. Writes buffered segments below the
     *  contiguous frontier to the server socket, in order. */
    private fun flushPendingLocked(flow: TcpFlow) {
        if (!flow.connected) return
        val outStream = flow.socketOut ?: return
        while (true) {
            val first = flow.pending.firstEntry() ?: return
            if (first.key >= flow.clientSeqExpected && !(first.key + first.value.size == flow.clientSeqExpected)) {
                // Segment starts at/after the frontier but is not the
                // contiguous head: stop at the gap. (Head segments were
                // stored at their seq and the frontier passed them.)
                if (first.key > flow.clientSeqExpected) return
            }
            outStream.write(first.value)
            outStream.flush()
            flow.pending.remove(first.key)
        }
    }

    private fun checkFinLocked(flow: TcpFlow) {
        if (flow.pendingFinSeq >= 0 && flow.pendingFinSeq == flow.clientSeqExpected) {
            flow.clientSeqExpected += 1
            flow.clientFin = true
            flow.pendingFinSeq = -1
        }
    }

    private fun writeTcp(flow: TcpFlow, payload: ByteArray, seq: Long, ack: Long, flags: Int) {
        val pkt = TcpWire.buildTcpPacket(
            payload, SERVER_IP_BYTES, flow.clientIp,
            flow.serverPort, flow.clientPort, seq, ack, flags, 65535,
            ipIdCounter.getAndIncrement() and 0xFFFF
        )
        try {
            synchronized(flow.out) { flow.out.write(pkt) }
        } catch (_: Exception) {
        }
    }

    private fun closeFlow(flow: TcpFlow) {
        if (flow.closed) return
        flow.closed = true
        tcpFlows.remove(flow.key, flow)
        try { flow.socketIn?.close() } catch (_: Exception) {}
        try { flow.socketOut?.close() } catch (_: Exception) {}
    }

    private fun sweepIdleFlows() {
        if (tcpFlows.isEmpty()) return
        val now = System.currentTimeMillis()
        for (flow in tcpFlows.values) {
            if (now - flow.lastActivity > TCP_IDLE_TIMEOUT_MS) closeFlow(flow)
        }
    }

    private fun uint32(data: ByteArray, offset: Int): Long {
        return ((data[offset].toLong() and 0xFF) shl 24) or
            ((data[offset + 1].toLong() and 0xFF) shl 16) or
            ((data[offset + 2].toLong() and 0xFF) shl 8) or
            (data[offset + 3].toLong() and 0xFF)
    }

    /** Exact-length read looping over InputStream.read (readNBytes is
     *  API 33+ and crashes the thread on older Android). */
    private fun readExact(input: InputStream, len: Int): ByteArray {
        val buf = ByteArray(len)
        var off = 0
        while (off < len) {
            val n = input.read(buf, off, len - off)
            if (n < 0) break
            off += n
        }
        return if (off == len) buf else buf.copyOf(off)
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
        val wasRunning = running
        running = false
        VpnStatus.running = false
        VpnStatus.transport = ""
        if (wasRunning) AppLog.log(this, "tunnel stopped")
        for (flow in tcpFlows.values.toList()) closeFlow(flow)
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
        private const val TCP_IDLE_TIMEOUT_MS = 300_000L
        private const val CHANNEL_ID = "atlan-dns"
        private const val NOTIF_ID = 41
        private val SERVER_IP_BYTES = byteArrayOf(94, -72, 37, 126)
    }
}
