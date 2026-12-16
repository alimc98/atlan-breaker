package ir.atlanbr.dns

import java.net.URI

/**
 * Extracts the account token from user input, mirroring the Windows Core
 * ParseToken exactly: a pasted DDNS/portal link
 * (https://my.atlanbr.ir/ddns/<token> or /my/<token>, any case), a bare
 * token, or text containing one. Previously the raw field text was used as
 * the token, so a full link produced a nested URL at the panel and the
 * announce always failed for link users.
 */
object TokenParser {

    fun parseToken(input: String?): String? {
        if (input == null) return null
        val s = input.trim()
        if (s.isEmpty()) return null
        for (raw in s.split(WS_REGEX)) {
            if (raw.contains("/ddns/", ignoreCase = true) || raw.contains("/my/", ignoreCase = true)) {
                try {
                    val p = URI(raw).path ?: continue
                    var segLen = 6
                    var i = p.indexOf("/ddns/", ignoreCase = true)
                    if (i < 0) {
                        i = p.indexOf("/my/", ignoreCase = true)
                        segLen = 4
                    }
                    if (i >= 0 && i + segLen <= p.length) {
                        val tok = p.substring(i + segLen).split("/")[0].trim()
                        if (tok.length >= 4) return tok
                    }
                } catch (_: Exception) {
                }
            }
        }
        for (t in s.split(WS_REGEX)) {
            val tok = t.trim().trim('"', '\'')
            if (tok.length in 8..64 && !tok.contains("/") && !tok.contains(WS_REGEX)) return tok
        }
        return null
    }

    private val WS_REGEX = Regex("\\s+")
}
