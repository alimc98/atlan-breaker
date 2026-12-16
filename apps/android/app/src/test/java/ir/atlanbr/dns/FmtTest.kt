package ir.atlanbr.dns

import org.junit.Assert.assertEquals
import org.junit.Test

class FmtTest {

    @Test
    fun bytesUseHumanUnits() {
        assertEquals("512 B", Fmt.formatBytes(512))
        assertEquals("1.5 KB", Fmt.formatBytes(1536))
        assertEquals("29.10 GB", Fmt.formatBytes((29.1 * 1073741824.0).toLong()))
        assertEquals("300.0 MB", Fmt.formatBytes((300.0 * 1048576.0).toLong()))
    }

    @Test
    fun faDigitsOnlyInFa() {
        assertEquals("۱۲۳ درخواست ۴۵", Fmt.faDigits("123 درخواست 45", true))
        assertEquals("123 abc 45", Fmt.faDigits("123 abc 45", false))
    }

    @Test
    fun maskTokenKeepsEnds() {
        assertEquals("toke…3456", Fmt.maskToken("token123456"))
        assertEquals("abcd", Fmt.maskToken("abcd"))
    }
}
