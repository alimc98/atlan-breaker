package ir.atlanbr.dns

import java.time.LocalDate
import java.time.temporal.ChronoUnit

/**
 * Remaining subscription data for the linked account, parsed from the client
 * portal page (https://my.atlanbr.ir/my/<token>, shape defined by
 * internal/panel/portal.go). Kotlin port of Core ServiceInfo/ServiceInfoParser
 * so Android shows the same subscription facts as Windows/Linux.
 */
class ServiceInfo {
    var hasData = false
    var blocked = false
    var expiresText = ""
    var expiresDay: LocalDate? = null
    var daysLeft: Int? = null

    // volume quota
    var volumeLimited = false
    var remainingBytes = 0L
    var limitBytes = 0L
    var volumeUsedPct = -1
    var downBytes = 0L
    var upBytes = 0L
    var hasDownUp = false

    // per-day DNS request quota
    var requestsLimited = false
    var dailyReqLimit = 0L
    var usedReqToday = 0L
    var remainingReqToday = 0L
    var hasReqToday = false
    var reqUsedPct = -1
}

object ServiceInfoParser {

    private fun normalize(s: String?): String {
        if (s == null) return ""
        val sb = StringBuilder(s.length)
        for (c in s) {
            when {
                c == '\u200C' || c == '\u200D' -> {}
                c == 'ي' -> sb.append('ی')
                c == 'ك' -> sb.append('ک')
                c in '۰'..'۹' -> sb.append(('0'.code + (c - '۰')).toChar())
                c in '٠'..'٩' -> sb.append(('0'.code + (c - '٠')).toChar())
                c == '٫' -> sb.append('.')
                else -> sb.append(c)
            }
        }
        return sb.toString()
    }

    private fun stripTags(html: String?): String {
        if (html == null) return ""
        var t = Regex("(?is)<(script|style)[^>]*>.*?</\\1>").replace(html, " ")
        t = Regex("(?s)<[^>]+>").replace(t, " ")
        return t.replace("&nbsp;", " ").replace("&amp;", "&").replace("&lt;", "<")
            .replace("&gt;", ">").replace("&quot;", "\"").replace("&#39;", "'")
    }

    private val HUMAN_RX = Regex("([0-9]+(?:\\.[0-9]+)?)\\s*(GB|MB|KB|B)\\b")

    private fun parseHumanBytes(num: String, unit: String): Long {
        val v = num.toDoubleOrNull() ?: return 0L
        val mult = when (unit) {
            "GB" -> 1073741824.0
            "MB" -> 1048576.0
            "KB" -> 1024.0
            else -> 1.0
        }
        return (v * mult).toLong()
    }

    private fun humanAfter(text: String, start: Int): Long? {
        if (start < 0 || start >= text.length) return null
        val m = HUMAN_RX.find(text, start) ?: return null
        return parseHumanBytes(m.groupValues[1], m.groupValues[2])
    }

    // All needles pass through normalize() so a ZWNJ typed in either place
    // (label or page) cannot break matching.
    private val L_REMAIN = normalize("ترافیک باقی‌مانده")
    private val L_EXPIRY = normalize("تاریخ انقضا")
    private val L_BLOCKED = normalize("غیرفعال یا تمام‌شده")
    private val L_UNLIMITED = normalize("بدون محدودیت")
    private val L_DOWN = normalize("دانلود")
    private val L_UP = normalize("آپلود")
    private val L_USED_PCT_RX = Regex(Regex.escape(normalize("مصرف این دوره")) + "\\s*([0-9]+)\\s*%")
    private val L_DAILY_RX = Regex("([0-9]+) " + Regex.escape(normalize("درخواست در روز")))
    private val L_TODAY_RX = Regex(
        "([0-9]+) " + Regex.escape(normalize("درخواست امروز")) + "،\\s*([0-9]+) " + Regex.escape(normalize("باقی‌مانده"))
    )
    private val L_NONE_TODAY_RX = Regex(
        Regex.escape(normalize("امروز هنوز درخواستی ثبت نشده")) + "\\s*\\(\\s*([0-9]+) " + Regex.escape(normalize("مجاز")) + "\\s*\\)"
    )
    private val L_TODAY_ONLY_RX = Regex("([0-9]+) " + Regex.escape(normalize("درخواست امروز")) + "(?!،)")
    private val L_REQ_PCT_RX = Regex(
        Regex.escape(normalize("درخواست DNS امروز")) + "\\s*([0-9]+)\\s*%"
    )
    private val DATE_RX = Regex("([0-9]{4}-[0-9]{2}-[0-9]{2})")

    fun parsePortal(html: String?, today: LocalDate = LocalDate.now()): ServiceInfo {
        val info = ServiceInfo()
        if (html.isNullOrEmpty()) return info
        val t = normalize(stripTags(html))

        val remainIx = t.indexOf(L_REMAIN)
        val expiryIx = t.indexOf(L_EXPIRY)
        if (remainIx < 0 && expiryIx < 0) return info // not a portal account page
        info.hasData = true
        info.blocked = t.indexOf(L_BLOCKED) >= 0

        // --- volume quota: remaining value right after its label ---
        if (remainIx >= 0) {
            val after = t.substring(remainIx)
            if (after.startsWith(L_REMAIN)) {
                val tail = after.substring(L_REMAIN.length).trimStart()
                if (tail.startsWith(L_UNLIMITED)) {
                    info.volumeLimited = false
                } else {
                    val rem = humanAfter(t, remainIx + L_REMAIN.length)
                    if (rem != null) {
                        info.volumeLimited = true
                        info.remainingBytes = rem
                    }
                }
            }
            // download / upload of this period
            val dlIx = t.indexOf(L_DOWN, remainIx)
            if (dlIx >= 0) {
                val dl = humanAfter(t, dlIx + L_DOWN.length)
                if (dl != null) {
                    val upIx = t.indexOf(L_UP, dlIx)
                    if (upIx >= 0) {
                        val up = humanAfter(t, upIx + L_UP.length)
                        if (up != null) {
                            info.downBytes = dl
                            info.upBytes = up
                            info.hasDownUp = true
                        }
                    }
                }
            }
        }

        // used percent + total limit: "مصرف این دوره 42% از 50.0 GB"
        val um = L_USED_PCT_RX.find(t)
        if (um != null) {
            info.volumeUsedPct = um.groupValues[1].toIntOrNull() ?: -1
            val lim = humanAfter(t, um.range.last + 1)
            if (lim != null && lim > 0) info.limitBytes = lim
        }

        // --- DNS request quota ---
        val dm = L_DAILY_RX.find(t)
        if (dm != null) {
            info.requestsLimited = true
            info.dailyReqLimit = dm.groupValues[1].toLongOrNull() ?: 0L
        }
        val tm = L_TODAY_RX.find(t)
        if (tm != null) {
            info.hasReqToday = true
            info.usedReqToday = tm.groupValues[1].toLongOrNull() ?: 0L
            info.remainingReqToday = tm.groupValues[2].toLongOrNull() ?: 0L
        } else {
            val nm = L_NONE_TODAY_RX.find(t)
            if (nm != null) {
                info.hasReqToday = true
                info.usedReqToday = 0L
                info.remainingReqToday = nm.groupValues[1].toLongOrNull() ?: 0L
                if (!info.requestsLimited && info.dailyReqLimit == 0L) {
                    info.dailyReqLimit = info.remainingReqToday
                }
            } else {
                val om = L_TODAY_ONLY_RX.find(t)
                if (om != null && !info.hasReqToday) {
                    info.hasReqToday = true
                    info.usedReqToday = om.groupValues[1].toLongOrNull() ?: 0L
                }
            }
        }
        val pm = L_REQ_PCT_RX.find(t)
        if (pm != null) {
            info.reqUsedPct = pm.groupValues[1].toIntOrNull() ?: -1
        } else if (info.requestsLimited && info.dailyReqLimit > 0 && info.hasReqToday) {
            val pct = info.usedReqToday * 100 / info.dailyReqLimit
            info.reqUsedPct = minOf(100L, pct).toInt()
        }

        // --- expiry ---
        if (expiryIx >= 0) {
            val tail = t.substring(expiryIx + L_EXPIRY.length)
            val d = DATE_RX.find(tail)
            if (d != null) {
                info.expiresText = d.groupValues[1]
                try {
                    val day = LocalDate.parse(info.expiresText)
                    info.expiresDay = day
                    info.daysLeft = ChronoUnit.DAYS.between(today, day).toInt()
                } catch (_: Exception) {
                }
            }
        }
        return info
    }
}
