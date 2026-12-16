package ir.atlanbr.dns

import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicReference

/**
 * Public-IP detection mirroring the Windows Core ProbePublicIP: query many
 * echo services in parallel, first plausible public IPv4 wins. The previous
 * Android code tried only one.one.one.one and api.ipify.org sequentially,
 * both unreachable from some networks (e.g. filtering), which made panel
 * registration impossible there even though other services answer.
 */
object PublicIpProbe {

    val SOURCES = listOf(
        "https://checkip.amazonaws.com",
        "https://api64.ipify.org",
        "https://api.ipify.org",
        "https://one.one.one.one/cdn-cgi/trace",
        "https://ident.me",
        "https://icanhazip.com",
        "https://ifconfig.me/ip",
        "http://checkip.amazonaws.com",
        "http://api64.ipify.org"
    )

    private val IPV4_REGEX = Regex("""\b(?:[0-9]{1,3}\.){3}[0-9]{1,3}\b""")

    fun parsePublicIp(text: String?): String? {
        if (text.isNullOrBlank()) return null
        for (line in text.lineSequence()) {
            val t = line.trim()
            if (t.startsWith("ip=")) {
                val ip = t.substring(3).trim()
                if (isPublicIpv4(ip)) return ip
            }
        }
        for (m in IPV4_REGEX.findAll(text)) {
            if (isPublicIpv4(m.value)) return m.value
        }
        return null
    }

    fun isPublicIpv4(s: String): Boolean {
        val parts = s.split(".")
        if (parts.size != 4) return false
        val nums = parts.map { it.toIntOrNull() ?: return false }
        if (nums.any { it < 0 || it > 255 }) return false
        val a = nums[0]
        val b = nums[1]
        val priv = a == 10 || (a == 172 && b in 16..31) || (a == 192 && b == 168) || a == 127 || a == 0
        return !priv
    }

    fun probe(
        sources: List<String> = SOURCES,
        timeoutMs: Long = 9000,
        fetch: (String) -> String?
    ): String? {
        if (sources.isEmpty()) return null
        val found = AtomicReference<String?>(null)
        val latch = CountDownLatch(sources.size)
        val pool = Executors.newFixedThreadPool(minOf(sources.size, 9))
        try {
            for (url in sources) {
                pool.execute {
                    try {
                        val ip = parsePublicIp(fetch(url))
                        if (ip != null) found.compareAndSet(null, ip)
                    } catch (_: Exception) {
                    } finally {
                        latch.countDown()
                    }
                }
            }
            latch.await(timeoutMs, TimeUnit.MILLISECONDS)
        } catch (_: InterruptedException) {
            Thread.currentThread().interrupt()
        } finally {
            pool.shutdownNow()
        }
        return found.get()
    }
}
