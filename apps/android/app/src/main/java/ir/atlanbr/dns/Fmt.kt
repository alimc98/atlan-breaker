package ir.atlanbr.dns

import java.util.Locale

/** Small formatting helpers shared by the UI pages. */
object Fmt {

    /** Same scale as Core FormatBytes: B, KB (1 decimal), MB (1), GB (2). */
    fun formatBytes(b: Long): String {
        if (b < 1024) return "$b B"
        if (b < 1024L * 1024) return String.format(Locale.US, "%.1f KB", b / 1024.0)
        if (b < 1024L * 1024 * 1024) return String.format(Locale.US, "%.1f MB", b / 1048576.0)
        return String.format(Locale.US, "%.2f GB", b / 1073741824.0)
    }

    /** ASCII digits -> Persian digits when the UI language is FA. */
    fun faDigits(s: String, isFa: Boolean): String {
        if (!isFa) return s
        val sb = StringBuilder(s.length)
        for (c in s) {
            if (c in '0'..'9') sb.append(('۰'.code + (c - '0')).toChar()) else sb.append(c)
        }
        return sb.toString()
    }

    /** Keeps the first 4 and last 4 characters of a token for display. */
    fun maskToken(token: String): String {
        if (token.length <= 8) return token
        return token.substring(0, 4) + "…" + token.substring(token.length - 4)
    }
}
