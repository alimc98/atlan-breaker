package ir.atlanbr.dns

/**
 * Live status of the DNS tunnel, written by [DnsVpnService] and read by the
 * UI. The service runs in the same process as the activity, so plain
 * volatile fields are enough (no IPC/broadcast needed).
 */
object VpnStatus {
    @Volatile var running = false
    /** "" until the first query settles, then "udp" or "doh". */
    @Volatile var transport = ""
}
