package ir.atlanbr.dns

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TokenParserTest {

    @Test
    fun ddnsLink() {
        assertEquals("TOKEN12345", TokenParser.parseToken("https://my.atlanbr.ir/ddns/TOKEN12345"))
    }

    @Test
    fun portalLink() {
        assertEquals("TOK123456", TokenParser.parseToken("https://my.atlanbr.ir/my/TOK123456"))
    }

    @Test
    fun uppercasePath() {
        assertEquals("TOKEN12345", TokenParser.parseToken("https://my.atlanbr.ir/DDNS/TOKEN12345"))
        assertEquals("TOK123456", TokenParser.parseToken("https://my.atlanbr.ir/My/TOK123456"))
    }

    @Test
    fun linkWithTrailingPath() {
        assertEquals("TOKEN12345", TokenParser.parseToken("https://my.atlanbr.ir/ddns/TOKEN12345/extra"))
    }

    @Test
    fun bareToken() {
        assertEquals("abcd1234efgh", TokenParser.parseToken("abcd1234efgh"))
        assertEquals("abcd1234efgh", TokenParser.parseToken("\"abcd1234efgh\""))
    }

    @Test
    fun tokenInText() {
        assertEquals("zzzz9999yyyy", TokenParser.parseToken("link: zzzz9999yyyy end"))
    }

    @Test
    fun junkReturnsNull() {
        assertNull(TokenParser.parseToken(null))
        assertNull(TokenParser.parseToken("  "))
        assertNull(TokenParser.parseToken("abc"))
        assertNull(TokenParser.parseToken("https://example.com/nothing"))
    }
}
