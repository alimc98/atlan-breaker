package ir.atlanbr.dns

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class PublicIpProbeTest {

    @Test
    fun parseTraceFormat() {
        val trace = "fl=29f157\nip=203.0.113.7\nts=1760000000\nvisit_scheme=https\n"
        assertEquals("203.0.113.7", PublicIpProbe.parsePublicIp(trace))
    }

    @Test
    fun parsePlainIpWithWhitespace() {
        assertEquals("192.227.211.124", PublicIpProbe.parsePublicIp(" 192.227.211.124\r\n"))
    }

    @Test
    fun parseSkipsPrivateIpsInJunkText() {
        val html = "<html><body>10.0.0.5 and 192.168.1.9 then public 8.8.8.8 end</body></html>"
        assertEquals("8.8.8.8", PublicIpProbe.parsePublicIp(html))
    }

    @Test
    fun parseOnlyPrivateReturnsNull() {
        assertNull(PublicIpProbe.parsePublicIp("127.0.0.1 172.16.0.1 10.1.2.3"))
    }

    @Test
    fun parseRejectsInvalidOctets() {
        assertEquals("8.8.4.4", PublicIpProbe.parsePublicIp("999.1.1.1 then 8.8.4.4"))
    }

    @Test
    fun parseNullAndBlank() {
        assertNull(PublicIpProbe.parsePublicIp(null))
        assertNull(PublicIpProbe.parsePublicIp("   "))
        assertNull(PublicIpProbe.parsePublicIp("no addresses here"))
    }

    @Test
    fun probeFirstSuccessWinsDespiteDeadSources() {
        val bodies = mapOf(
            "dead-a" to null,
            "dead-b" to "",
            "good" to "198.51.100.23\n"
        )
        val ip = PublicIpProbe.probe(listOf("dead-a", "dead-b", "good"), 5000) { url -> bodies[url] }
        assertEquals("198.51.100.23", ip)
    }

    @Test
    fun probeAllDeadReturnsNull() {
        val ip = PublicIpProbe.probe(listOf("a", "b"), 5000) { null }
        assertNull(ip)
    }
}
