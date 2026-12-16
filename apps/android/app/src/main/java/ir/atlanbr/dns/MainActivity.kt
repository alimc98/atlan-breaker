package ir.atlanbr.dns

import android.app.Activity
import android.content.Intent
import android.graphics.Color
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.VpnService
import android.os.Build
import android.os.Bundle
import android.view.Gravity
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import java.io.BufferedReader
import java.io.InputStreamReader
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.SocketTimeoutException
import java.net.URL

/**
 * Atlan DNS helper.
 *
 * Android has no public API for an app to set the system Private DNS host,
 * so this app does two honest things instead:
 *
 * 1. It registers the phone's current public IP with the panel, so the
 *    panel accepts DNS answers for this line (the "ثبت IP" button).
 * 2. It opens a DNS-only VPN profile ([DnsVpnService]) that points the
 *    device DNS at the Atlan server while the helper is on.
 *
 * The app does not set Private DNS (DoT); the DNS-only VPN profile above
 * is the supported path, pointing at the server by IP.
 */
class MainActivity : Activity() {

    private lateinit var status: TextView
    private lateinit var tokenField: EditText
    private lateinit var privateDnsWarning: TextView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_HORIZONTAL
            setPadding(48, 64, 48, 64)
            setBackgroundColor(Color.WHITE)
        }

        val title = TextView(this).apply {
            text = "DNS آتلان"
            textSize = 26f
            gravity = Gravity.CENTER
        }
        root.addView(title)

        status = TextView(this).apply {
            text = "وضعیت: آماده"
            textSize = 16f
            gravity = Gravity.CENTER
            setPadding(0, 32, 0, 32)
        }
        root.addView(status)

        privateDnsWarning = TextView(this).apply {
            textSize = 15f
            gravity = Gravity.RIGHT
            setTextColor(Color.rgb(0xB0, 0x3A, 0x00))
            setPadding(0, 0, 0, 16)
            visibility = android.view.View.GONE
        }
        root.addView(privateDnsWarning)

        fmtNote(root, "۱) توکن حساب کاربر را بگذارید (از صفحه «حساب من» در پنل).")
        tokenField = EditText(this).apply {
            hint = "توکن"
            isSingleLine = true
        }
        root.addView(tokenField)
        // Restore the saved token so the user types it once.
        val prefs = getSharedPreferences("atlan", MODE_PRIVATE)
        tokenField.setText(prefs.getString("token", ""))

        fmtNote(root, "۲) IP فعلی خط را در پنل ثبت کنید تا سرور DNS به این خط پاسخ بدهد. (قبل از روشن کردن بزنید.)")
        addButton(root, "ثبت IP فعلی") {
            // Accept a bare token or the full panel link; store the token.
            val token = TokenParser.parseToken(tokenField.text.toString())
            if (token == null || token.length < 8) {
                say("توکن را اول بگذارید.")
                return@addButton
            }
            prefs.edit().putString("token", token).apply()
            status.text = "وضعیت: در حال بررسی..."
            Thread {
                val result = announceIp(token)
                runOnUiThread {
                    status.text = "وضعیت: $result"
                    Toast.makeText(this, result, Toast.LENGTH_LONG).show()
                }
            }.start()
        }

        fmtNote(root, "۳) این دکمه DNS دستگاه را از راه تونل به سرور آتلان می‌دهد.")
        addButton(root, "روشن کردن DNS آتلان") {
            val intent = VpnService.prepare(this)
            if (intent != null) {
                startActivityForResult(intent, VPN_REQUEST)
            } else {
                startVpn()
            }
        }
        addButton(root, "خاموش کردن") {
            // Ask the service itself to close the tunnel first: the system
            // keeps a VpnService bound while its tunnel is up, so a bare
            // stopService would not destroy it.
            startService(Intent(this, DnsVpnService::class.java).setAction(DnsVpnService.ACTION_STOP))
            stopService(Intent(this, DnsVpnService::class.java))
            status.text = "وضعیت: خاموش"
        }

        fmtNote(root, "آدرس DNS سرور: ${DnsVpnService.SERVER_IP}")
        setContentView(root)
        refreshPrivateDnsWarning()
    }

    override fun onResume() {
        super.onResume()
        refreshPrivateDnsWarning()
    }

    /** A strict (hostname) Private DNS setting makes Android resolve via
     *  DNS-over-TLS instead of this tunnel's DNS server; when that DoT
     *  endpoint is the panel itself its traffic is swallowed by the tunnel
     *  route and every name lookup dies. There is no API to change the
     *  user's Private DNS mode, so warn while it is active. */
    private fun refreshPrivateDnsWarning() {
        if (!::privateDnsWarning.isInitialized) return
        var name: String? = null
        if (Build.VERSION.SDK_INT >= 31) {
            val cm = getSystemService(ConnectivityManager::class.java)
            if (cm != null) {
                for (network in cm.allNetworks) {
                    val caps = cm.getNetworkCapabilities(network) ?: continue
                    if (caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) continue
                    val lp = cm.getLinkProperties(network) ?: continue
                    if (lp.isPrivateDnsActive) {
                        name = lp.privateDnsServerName
                        break
                    }
                }
            }
        }
        if (name != null) {
            privateDnsWarning.text =
                "توجه: «DNS خصوصی» دستگاه روی «$name» فعال است. اگر سایت‌ها باز نشدند، در تنظیمات اندروید آن را روی «خودکار» بگذارید."
            privateDnsWarning.visibility = android.view.View.VISIBLE
        } else {
            privateDnsWarning.visibility = android.view.View.GONE
        }
    }

    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == VPN_REQUEST) {
            if (resultCode == RESULT_OK) {
                startVpn()
            } else {
                say("اجازه تونل داده نشد.")
            }
        }
    }

    private fun startVpn() {
        // Re-register the current IP at turn-on time and verify the DNS
        // server actually answers through the tunnel. The panel only
        // answers registered IPs, and a carrier IP can change between the
        // manual registration step and now; without this the tunnel comes
        // up but name resolution silently dies.
        //
        // The announcement must run BEFORE the tunnel is established: the
        // panel sits at the routed server IP, so once the tunnel is up an
        // unprotected HTTPS request to it would loop into the tunnel and
        // be dropped (only the service's own sockets are protect()ed).
        status.text = "وضعیت: در حال ثبت IP و روشن کردن..."
        val prefs = getSharedPreferences("atlan", MODE_PRIVATE)
        val token = prefs.getString("token", "") ?: ""
        Thread {
            val ann = if (token.length >= 8) announceIp(token) else ""
            runOnUiThread {
                startService(Intent(this, DnsVpnService::class.java))
                status.text = "وضعیت: روشن (DNS آتلان)"
                refreshPrivateDnsWarning()
            }
            try { Thread.sleep(700) } catch (_: InterruptedException) {}
            val code = dnsSelfTestWithRetry()
            runOnUiThread { status.text = selfTestStatus(code, ann) }
        }.start()
    }

    private fun selfTestStatus(code: Int, ann: String): String {
        return when (code) {
            0 -> "وضعیت: روشن (DNS آتلان)"
            5 -> "وضعیت: روشن ولی پنل این IP را قبول نکرد — اول «ثبت IP فعلی» را بزنید"
            2 -> "وضعیت: روشن ولی سرور خطای DNS داد — $ann"
            -1 -> "وضعیت: روشن ولی DNS پاسخ نداد — $ann"
            else -> "وضعیت: روشن ولی DNS درست جواب نداد (کد $code) — $ann"
        }
    }

    /** Sends one real DNS question through the tunnel (unprotected socket,
     *  routed /32 to the server like apps' traffic, so the tunnel
     *  forwarder handles it) and returns the reply RCODE: 0 = answered,
     *  5 = REFUSED (IP not accepted), -1 = timeout, -2 = other failure. */
    private fun dnsSelfTest(): Int {
        var socket: DatagramSocket? = null
        return try {
            val query = buildDnsQuery("google.com")
            socket = DatagramSocket()
            socket.soTimeout = 9000
            socket.connect(InetAddress.getByName(DnsVpnService.SERVER_IP), 53)
            socket.send(DatagramPacket(query, query.size))
            val buf = ByteArray(4096)
            val resp = DatagramPacket(buf, buf.size)
            socket.receive(resp)
            DnsWire.rcode(resp.data.copyOf(resp.length))
        } catch (_: SocketTimeoutException) {
            -1
        } catch (_: Exception) {
            -2
        } finally {
            try { socket?.close() } catch (_: Exception) {}
        }
    }

    private fun dnsSelfTestWithRetry(): Int {
        val first = dnsSelfTest()
        if (first == 0) return first
        // The tunnel may still have been coming up on the first attempt.
        try { Thread.sleep(900) } catch (_: InterruptedException) {}
        return dnsSelfTest()
    }

    private fun buildDnsQuery(name: String): ByteArray {
        val out = mutableListOf<Byte>()
        out.addAll(listOf<Byte>(0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00))
        for (label in name.split(".")) {
            out.add(label.length.toByte())
            for (c in label) out.add(c.code.toByte())
        }
        out.add(0)
        out.addAll(listOf<Byte>(0x00, 0x01, 0x00, 0x01)) // A, IN
        return out.toByteArray()
    }

    private fun fmtNote(root: LinearLayout, text: String) {
        root.addView(TextView(this).apply {
            this.text = text
            textSize = 15f
            gravity = Gravity.RIGHT
            setPadding(0, 24, 0, 8)
        })
    }

    private fun addButton(root: LinearLayout, label: String, onClick: () -> Unit) {
        root.addView(Button(this).apply {
            text = label
            setOnClickListener { onClick() }
        })
    }

    private fun say(message: String) {
        Toast.makeText(this, message, Toast.LENGTH_LONG).show()
    }

    /** Registers the phone's current public IP with the panel. Returns a short Persian result. */
    private fun announceIp(token: String): String {
        // Ask several outside services in parallel what public address they
        // see (same sources as the Windows build); some networks block any
        // single one of them, so one dead source must not fail the step.
        val ip = PublicIpProbe.probe { url -> fetchText(url, 6000) }
            ?: return "آدرس عمومی فعلی پیدا نشد."
        val body = fetchText("https://$PANEL_HOST/ddns/$token", 15000)
            ?: return "به پنل وصل نشد."
        return if (body.contains(ip)) "IP ثبت شد: $ip" else "پنل پاسخ داد ولی IP دیده نشد."
    }

    private fun fetchText(url: String, timeoutMs: Int): String? {
        return try {
            val conn = URL(url).openConnection() as HttpURLConnection
            conn.connectTimeout = timeoutMs
            conn.readTimeout = timeoutMs
            conn.instanceFollowRedirects = true
            conn.setRequestProperty("User-Agent", "AtlanBreaker/1.0")
            conn.setRequestProperty("Accept", "*/*")
            val stream = if (conn.responseCode in 200..299) conn.inputStream else conn.errorStream
            BufferedReader(InputStreamReader(stream)).use { it.readText() }
        } catch (_: Exception) {
            null
        }
    }

    companion object {
        private const val VPN_REQUEST = 41
        private const val PANEL_HOST = "my.atlanbr.ir"
    }
}
