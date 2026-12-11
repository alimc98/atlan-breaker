package ir.atlanbr.dns

import android.app.Activity
import android.content.Intent
import android.graphics.Color
import android.net.VpnService
import android.os.Bundle
import android.provider.Settings
import android.view.Gravity
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import java.io.BufferedReader
import java.io.InputStreamReader
import java.net.HttpURLConnection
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
 * The user still sets Private DNS by hand if they want DoT; the app shows
 * the exact host to type and opens that system screen.
 */
class MainActivity : Activity() {

    private lateinit var status: TextView
    private lateinit var tokenField: EditText

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_HORIZONTAL
            setPadding(48, 64, 48, 64)
            setBackgroundColor(Color.WHITE)
        }

        val title = TextView(this).apply {
            text = "DNS اطلس"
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

        fmtNote(root, "۱) توکن حساب کاربر را بگذارید (از صفحه «حساب من» در پنل).")
        tokenField = EditText(this).apply {
            hint = "توکن"
            isSingleLine = true
        }
        root.addView(tokenField)
        // Restore the saved token so the user types it once.
        val prefs = getSharedPreferences("atlan", MODE_PRIVATE)
        tokenField.setText(prefs.getString("token", ""))

        fmtNote(root, "۲) IP فعلی خط را در پنل ثبت کنید تا سرور DNS به این خط پاسخ بدهد.")
        addButton(root, "ثبت IP فعلی") {
            val token = tokenField.text.toString().trim()
            if (token.length < 8) {
                say("توکن را اول بگذارید.")
                return@addButton
            }
            prefs.edit().putString("token", token).apply()
            Thread {
                val result = announceIp(token)
                runOnUiThread {
                    status.text = "وضعیت: $result"
                    Toast.makeText(this, result, Toast.LENGTH_LONG).show()
                }
            }.start()
        }

        fmtNote(root, "۳) DNS خصوصی (DoT) را در تنظیمات اندروید روشن کنید. نام سرور: $DOT_HOST")
        addButton(root, "باز کردن تنظیمات DNS خصوصی") {
            try {
                startActivity(Intent(Settings.ACTION_WIRELESS_SETTINGS))
            } catch (_: Exception) {
                say("منوی بی‌سیم باز نشد. خودتان در تنظیمات، بخش «DNS خصوصی» را پیدا کنید.")
            }
        }

        fmtNote(root, "۴) اگر نمی‌خواهید Private DNS را دستی تنظیم کنید، این دکمه DNS دستگاه را از راه تونل به سرور اطلس می‌دهد.")
        addButton(root, "روشن کردن DNS اطلس") {
            val intent = VpnService.prepare(this)
            if (intent != null) {
                startActivityForResult(intent, VPN_REQUEST)
            } else {
                startVpn()
            }
        }
        addButton(root, "خاموش کردن") {
            stopService(Intent(this, DnsVpnService::class.java))
            status.text = "وضعیت: خاموش"
        }

        fmtNote(root, "آدرس ساده DNS سرور: ${DnsVpnService.SERVER_IP}\nآدرس DoH: $DOH_URL")
        setContentView(root)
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
        startService(Intent(this, DnsVpnService::class.java))
        status.text = "وضعیت: روشن (DNS اطلس)"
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
        // First ask an outside service what public address it sees.
        val shown = fetchText("https://one.one.one.one/cdn-cgi/trace")
            ?: fetchText("https://api.ipify.org")
        val ip = shown?.lines()?.firstOrNull { it.startsWith("ip=") }?.removePrefix("ip=")
            ?: shown?.trim()
        if (ip.isNullOrBlank() || !ip.contains(".")) {
            return "آدرس عمومی فعلی پیدا نشد."
        }
        val body = fetchText("https://$PANEL_HOST/ddns/$token")
            ?: return "به پنل وصل نشد."
        return if (body.contains(ip)) "IP ثبت شد: $ip" else "پنل پاسخ داد ولی IP دیده نشد."
    }

    private fun fetchText(url: String): String? {
        return try {
            val conn = URL(url).openConnection() as HttpURLConnection
            conn.connectTimeout = 10_000
            conn.readTimeout = 10_000
            val stream = if (conn.responseCode in 200..299) conn.inputStream else conn.errorStream
            BufferedReader(InputStreamReader(stream)).use { it.readText() }
        } catch (_: Exception) {
            null
        }
    }

    companion object {
        private const val VPN_REQUEST = 41
        private const val PANEL_HOST = "my.atlanbr.ir"
        private const val DOT_HOST = "plus.atlanbr.ir"
        private const val DOH_URL = "https://plus.atlanbr.ir/dns-query"
    }
}
