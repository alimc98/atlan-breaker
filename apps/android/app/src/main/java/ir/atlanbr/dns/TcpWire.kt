package ir.atlanbr.dns

/**
 * Builds the IPv4/TCP segments the tunnel injects for relayed TCP flows
 * (DNS-over-TCP retries and Private DNS over TLS to the panel). Pure
 * Kotlin so the packet layout and checksums are unit-testable.
 */
object TcpWire {

    const val FLAG_FIN = 0x01
    const val FLAG_SYN = 0x02
    const val FLAG_RST = 0x04
    const val FLAG_PSH = 0x08
    const val FLAG_ACK = 0x10

    fun buildTcpPacket(
        payload: ByteArray,
        srcIp: ByteArray,
        dstIp: ByteArray,
        srcPort: Int,
        dstPort: Int,
        seq: Long,
        ack: Long,
        flags: Int,
        window: Int,
        ipId: Int
    ): ByteArray {
        val tcpLen = 20 + payload.size
        val totalLen = 20 + tcpLen
        val pkt = ByteArray(totalLen)
        // IPv4 header
        pkt[0] = 0x45
        pkt[2] = (totalLen shr 8).toByte()
        pkt[3] = totalLen.toByte()
        pkt[4] = (ipId shr 8).toByte()
        pkt[5] = ipId.toByte()
        pkt[6] = 0x40 // DF
        pkt[8] = 64 // TTL
        pkt[9] = 6 // TCP
        System.arraycopy(srcIp, 0, pkt, 12, 4)
        System.arraycopy(dstIp, 0, pkt, 16, 4)
        val ipSum = checksum(pkt, 0, 20, 0)
        pkt[10] = (ipSum shr 8).toByte()
        pkt[11] = ipSum.toByte()
        // TCP header
        pkt[20] = (srcPort shr 8).toByte()
        pkt[21] = srcPort.toByte()
        pkt[22] = (dstPort shr 8).toByte()
        pkt[23] = dstPort.toByte()
        pkt[24] = (seq shr 24).toByte()
        pkt[25] = (seq shr 16).toByte()
        pkt[26] = (seq shr 8).toByte()
        pkt[27] = seq.toByte()
        pkt[28] = (ack shr 24).toByte()
        pkt[29] = (ack shr 16).toByte()
        pkt[30] = (ack shr 8).toByte()
        pkt[31] = ack.toByte()
        pkt[32] = 0x50 // data offset 5 * 4 bytes, no options
        pkt[33] = flags.toByte()
        pkt[34] = (window shr 8).toByte()
        pkt[35] = window.toByte()
        System.arraycopy(payload, 0, pkt, 40, payload.size)
        val tcpSum = tcpChecksum(pkt, 20, tcpLen, srcIp, dstIp)
        pkt[38] = (tcpSum shr 8).toByte()
        pkt[39] = tcpSum.toByte()
        return pkt
    }

    /** TCP checksum over the pseudo-header plus the given segment slice. */
    fun tcpChecksum(data: ByteArray, offset: Int, length: Int, srcIp: ByteArray, dstIp: ByteArray): Int {
        var sum = 0
        sum += wordSum(srcIp, 0, 4)
        sum += wordSum(dstIp, 0, 4)
        sum += 6 // zero byte + protocol
        sum += length
        sum += wordSum(data, offset, length)
        while (sum ushr 16 != 0) {
            sum = (sum and 0xFFFF) + (sum ushr 16)
        }
        return sum.inv() and 0xFFFF
    }

    /** IPv4 header checksum over a slice (checksum field must be zeroed). */
    fun ipChecksum(data: ByteArray, offset: Int, length: Int): Int = checksum(data, offset, length, 0)

    private fun checksum(data: ByteArray, offset: Int, length: Int, seed: Int): Int {
        var sum = seed + wordSum(data, offset, length)
        while (sum ushr 16 != 0) {
            sum = (sum and 0xFFFF) + (sum ushr 16)
        }
        return sum.inv() and 0xFFFF
    }

    private fun wordSum(data: ByteArray, offset: Int, length: Int): Int {
        var sum = 0
        var i = offset
        val end = offset + length
        while (i + 1 < end) {
            sum += ((data[i].toInt() and 0xFF) shl 8) or (data[i + 1].toInt() and 0xFF)
            i += 2
        }
        if (i < end) sum += (data[i].toInt() and 0xFF) shl 8
        return sum
    }
}
