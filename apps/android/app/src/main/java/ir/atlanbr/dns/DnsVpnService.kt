package ir.atlanbr.dns

import android.content.Intent
import android.net.VpnService
import android.os.ParcelFileDescriptor

/**
 * A DNS-only profile: the tunnel carries no traffic of its own. Android
 * sends the device's DNS questions to [SERVER_IP] and routes normal traffic
 * outside the tunnel. The service stays up while the app process lives;
 * "Always-on VPN" can keep it alive after that, from system settings.
 */
class DnsVpnService : VpnService() {

    private var tunnel: ParcelFileDescriptor? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        startTunnel()
        return START_STICKY
    }

    override fun onRevoke() {
        stopTunnel()
        stopSelf()
    }

    override fun onDestroy() {
        stopTunnel()
        super.onDestroy()
    }

    private fun startTunnel() {
        stopTunnel()
        val builder = Builder()
            .setSession("Atlan DNS")
            .addAddress("10.0.0.2", 32)
            .addRoute("0.0.0.0", 0)
            .addDnsServer(SERVER_IP)
            .setBlocking(false)
        try {
            tunnel = builder.establish()
        } catch (_: IllegalStateException) {
            tunnel = null
        }
    }

    private fun stopTunnel() {
        try {
            tunnel?.close()
        } catch (_: Exception) {
        }
        tunnel = null
    }

    companion object {
        const val SERVER_IP = "94.184.37.126"
    }
}
