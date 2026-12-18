package ir.atlanbr.dns

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DnsWireTest {

    private fun header(flags2: Int, flags3: Int, ancount: Int): ByteArray {
        val b = ByteArray(12)
        b[2] = flags2.toByte()
        b[3] = flags3.toByte()
        b[6] = (ancount shr 8).toByte()
        b[7] = ancount.toByte()
        return b
    }

    @Test
    fun rcodeValues() {
        assertEquals(0, DnsWire.rcode(header(0x81, 0x80, 1)))
        assertEquals(5, DnsWire.rcode(header(0x81, 0x85, 0))) // REFUSED
        assertEquals(2, DnsWire.rcode(header(0x81, 0x82, 0))) // SERVFAIL
        assertEquals(3, DnsWire.rcode(header(0x81, 0x83, 0))) // NXDOMAIN
        assertEquals(-1, DnsWire.rcode(ByteArray(4)))
    }

    @Test
    fun truncatedBit() {
        assertTrue(DnsWire.truncated(header(0x83, 0x80, 0))) // QR+RD+TC+RA style flags
        assertFalse(DnsWire.truncated(header(0x81, 0x80, 1)))
        assertFalse(DnsWire.truncated(ByteArray(4)))
    }

    @Test
    fun answerCountValues() {
        assertEquals(1, DnsWire.answerCount(header(0x81, 0x80, 1)))
        assertEquals(0, DnsWire.answerCount(header(0x81, 0x83, 0)))
        assertEquals(300, DnsWire.answerCount(header(0x81, 0x80, 300)))
        assertEquals(-1, DnsWire.answerCount(ByteArray(4)))
    }

    @Test
    fun clearTruncatedOnlyClearsTc() {
        val orig = header(0x83, 0x80, 2)
        val cleared = DnsWire.clearTruncated(orig)
        assertFalse(DnsWire.truncated(cleared))
        assertEquals(0x81, cleared[2].toInt() and 0xFF)
        assertEquals(0x83, orig[2].toInt() and 0xFF) // original untouched
        assertArrayEquals(orig.copyOfRange(3, 12), cleared.copyOfRange(3, 12))
    }

    @Test
    fun tcpFramingRoundTrip() {
        val payload = byteArrayOf(0x12, 0x34, 0x01, 0x00)
        val framed = DnsWire.frameTcp(payload)
        assertEquals(6, framed.size)
        assertEquals(0, framed[0].toInt())
        assertEquals(4, framed[1].toInt())
        assertArrayEquals(payload, DnsWire.unframeTcp(framed))
        assertNull(DnsWire.unframeTcp(byteArrayOf(0, 9, 1)))
        assertNull(DnsWire.unframeTcp(byteArrayOf(1)))
    }
}
