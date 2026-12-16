package ir.atlanbr.dns

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class TcpWireTest {

    private val src = byteArrayOf(94, -72, 37, 126)
    private val dst = byteArrayOf(10, 0, 0, 2)

    private fun u16(data: ByteArray, off: Int): Int =
        ((data[off].toInt() and 0xFF) shl 8) or (data[off + 1].toInt() and 0xFF)

    private fun u32(data: ByteArray, off: Int): Long =
        ((data[off].toLong() and 0xFF) shl 24) or ((data[off + 1].toLong() and 0xFF) shl 16) or
            ((data[off + 2].toLong() and 0xFF) shl 8) or (data[off + 3].toLong() and 0xFF)

    @Test
    fun packetLayoutAndFields() {
        val payload = byteArrayOf(1, 2, 3, 4, 5)
        val pkt = TcpWire.buildTcpPacket(
            payload, src, dst, 853, 54321, 0x11223344L, 0xA0B0C0D0L,
            TcpWire.FLAG_PSH or TcpWire.FLAG_ACK, 65535, 0x4242
        )
        assertEquals(45, pkt.size)
        assertEquals(0x45, pkt[0].toInt() and 0xFF)
        assertEquals(45, u16(pkt, 2))
        assertEquals(0x4242, u16(pkt, 4))
        assertEquals(6, pkt[9].toInt() and 0xFF)
        assertEquals(853, u16(pkt, 20))
        assertEquals(54321, u16(pkt, 22))
        assertEquals(0x11223344L, u32(pkt, 24))
        assertEquals(0xA0B0C0D0L, u32(pkt, 28))
        assertEquals(0x50, pkt[32].toInt() and 0xFF)
        assertEquals(0x18, pkt[33].toInt() and 0xFF)
        assertEquals(65535, u16(pkt, 34))
        assertEquals(0, u16(pkt, 36)) // urgent pointer
        assertTrue(payload.contentEquals(pkt.copyOfRange(40, 45)))
    }

    @Test
    fun ipChecksumVerifies() {
        val pkt = TcpWire.buildTcpPacket(
            byteArrayOf(9, 9), src, dst, 53, 40000, 7L, 9L, TcpWire.FLAG_ACK, 65535, 1
        )
        assertEquals(0, TcpWire.ipChecksum(pkt, 0, 20).let {
            // Recompute with the checksum field zeroed: must reproduce it.
            val copy = pkt.copyOf()
            copy[10] = 0; copy[11] = 0
            u16(pkt, 10) - TcpWire.ipChecksum(copy, 0, 20)
        })
        assertTrue(u16(pkt, 10) != 0)
    }

    @Test
    fun tcpChecksumVerifies() {
        val payload = byteArrayOf(0x17, 0x03, 0x03, 0x00, 0x2A) // TLS-ish odd length
        val pkt = TcpWire.buildTcpPacket(
            payload, src, dst, 853, 51111, 0xFFFFFFF0L, 12345L,
            TcpWire.FLAG_PSH or TcpWire.FLAG_ACK, 65535, 7
        )
        val copy = pkt.copyOf()
        copy[38] = 0; copy[39] = 0
        val expected = TcpWire.tcpChecksum(copy, 20, copy.size - 20, src, dst)
        assertEquals(expected, u16(pkt, 38))
        // Even length payload and empty payload also verify.
        val empty = TcpWire.buildTcpPacket(
            ByteArray(0), src, dst, 53, 51112, 1L, 2L,
            TcpWire.FLAG_SYN or TcpWire.FLAG_ACK, 65535, 8
        )
        val emptyCopy = empty.copyOf()
        emptyCopy[38] = 0; emptyCopy[39] = 0
        assertEquals(
            TcpWire.tcpChecksum(emptyCopy, 20, emptyCopy.size - 20, src, dst),
            u16(empty, 38)
        )
    }
}
