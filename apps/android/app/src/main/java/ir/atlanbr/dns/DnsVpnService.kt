package ir.atlanbr.dns

import android.content.Intent
import android.net.VpnService
import android.os.ParcelFileDescriptor
import android.util.Log
import java.io.FileInputStream
import java.io.FileOutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress

/**
 * DNS-only VPN: only packets addressed to [SERVER_IP] are routed into the
 * tunnel, and this service forwards their UDP payload to the server (via a
 * protected socket that bypasses the tunnel) and writes replies back.
 * All other traffic stays on the underlying network untouched.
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

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopTunnel()
            stopSelf()
            return START_NOT_STICKY
        }
        try {
            startTunnel()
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
            .setMtu(1500)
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
        if (packet[9].toInt() != 17) return // UDP only
        val totalLen = ((packet[2].toInt() and 0xFF) shl 8) or (packet[3].toInt() and 0xFF)
        val payloadLen = (totalLen - ihl - 8).coerceIn(0, length - ihl - 8)
        val dstIp = packet.copyOfRange(16, 20)
        if (!dstIp.contentEquals(serverIpBytes())) return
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
                val response = buildUdpPacket(reply, SERVER_IP_BYTES, srcIp, 53, srcPort, ipId)
                synchronized(out) { out.write(response) }
            } catch (e: Exception) {
                Log.w(TAG, "DNS forward failed: ${e.message}")
            }
        }.apply { isDaemon = true }.start()
    }

    private fun exchange(payload: ByteArray): ByteArray? {
        val socket = DatagramSocket()
        try {
            if (!protect(socket)) return null
            socket.soTimeout = 5000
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

    private fun serverIpBytes(): ByteArray = SERVER_IP_BYTES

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
        private val SERVER_IP_BYTES = byteArrayOf(94, -72, 37, 126)
    }
}
