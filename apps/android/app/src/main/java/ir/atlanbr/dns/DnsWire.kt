package ir.atlanbr.dns

/** Minimal DNS wire-header helpers shared by the tunnel forwarder and the
 *  in-app self-test. Kept free of Android APIs so plain unit tests cover it. */
object DnsWire {

    /** RCODE of a DNS message (low nibble of the flags), or -1 if malformed. */
    fun rcode(packet: ByteArray): Int {
        if (packet.size < 12) return -1
        return packet[3].toInt() and 0x0F
    }

    /** True when the TC (truncated) bit is set: the client must retry over TCP. */
    fun truncated(packet: ByteArray): Boolean {
        if (packet.size < 12) return false
        return packet[2].toInt() and 0x02 != 0
    }

    /** Number of answers in the answer section, or -1 if malformed. */
    fun answerCount(packet: ByteArray): Int {
        if (packet.size < 12) return -1
        return ((packet[6].toInt() and 0xFF) shl 8) or (packet[7].toInt() and 0xFF)
    }

    /** Copy of [packet] with the TC bit cleared (a full answer was fetched
     *  out of band, so the client must not retry over TCP). */
    fun clearTruncated(packet: ByteArray): ByteArray {
        if (packet.size < 12) return packet
        val copy = packet.copyOf()
        copy[2] = (copy[2].toInt() and 0x02.inv()).toByte()
        return copy
    }

    /** Prefixes a DNS message with its 2-byte TCP length (DNS over TCP framing). */
    fun frameTcp(payload: ByteArray): ByteArray {
        val framed = ByteArray(payload.size + 2)
        framed[0] = (payload.size shr 8).toByte()
        framed[1] = payload.size.toByte()
        System.arraycopy(payload, 0, framed, 2, payload.size)
        return framed
    }

    /** Strips the 2-byte TCP length prefix; null when the frame is inconsistent. */
    fun unframeTcp(framed: ByteArray): ByteArray? {
        if (framed.size < 2) return null
        val len = ((framed[0].toInt() and 0xFF) shl 8) or (framed[1].toInt() and 0xFF)
        if (len != framed.size - 2) return null
        return framed.copyOfRange(2, framed.size)
    }
}
