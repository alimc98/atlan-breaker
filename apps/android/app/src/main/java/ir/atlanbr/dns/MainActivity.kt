package ir.atlanbr.dns

import android.app.Activity
import android.content.Intent
import android.content.SharedPreferences
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.VpnService
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import java.io.BufferedReader
import java.io.InputStreamReader
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.SocketTimeoutException
import java.net.URL

/**
 * Atlan Breaker (Android) — DNS helper for the Atlan panel.
 *
 * The activity is a four-tab shell (Dashboard, Connection, Settings, Log)
 * over one state object. It registers the phone's current public IP with
 * the panel (the panel only answers registered addresses) and controls
 * [DnsVpnService], a DNS-only VPN that forwards the device's DNS queries
 * to the panel server (UDP/53 first, DoH fallback).
 *
 * All UI is built programmatically on plain Android views: no extra
 * dependency, small APK, full control over the Vazirmatn/theme tokens.
 */
class MainActivity : Activity() {

    val prefs: SharedPreferences get() = getSharedPreferences(Theme.PREFS, MODE_PRIVATE)

    // ---- state shared with the pages (read in their refresh()) ----
    var token: String = ""
    @Volatile var publicIp: String? = null
    @Volatile var regResult: String = ""
    @Volatile var regOk: Boolean = false
    @Volatile var working: Boolean = false
    /** idle | working | on | onWarn */
    @Volatile var statusKind: String = "idle"
    @Volatile var statusDetail: String = ""
    var serviceInfo: ServiceInfo? = null
    var serviceError: String = ""
    var serviceLoading: Boolean = false
    var serviceFetchedAt: Long = 0L
    @Volatile var pingMs: Int = -1
    @Volatile var pingDone: Boolean = false
    var currentTab: Int = 0

    private lateinit var content: FrameLayout
    private val pages = mutableListOf<View>()
    private val navItems = mutableListOf<LinearLayout>()
    private var dashboard: DashboardPage? = null
    private var connection: ConnectionPage? = null
    private var settings: SettingsPage? = null
    private var logPage: LogPage? = null

    private val handler = Handler(Looper.getMainLooper())
    private var resumed = false
    private var ticks = 0
    private var pingBusy = false
    private var autoConnectTried = false

    private val ticker = object : Runnable {
        override fun run() {
            if (!resumed) return
            ticks++
            if (ticks % 6 == 0) measurePingAsync()
            refreshAll()
            handler.postDelayed(this, 1000)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Strings.isFa = prefs.getString("lang", "fa") != "en"
        token = prefs.getString("token", "") ?: ""
        currentTab = (savedInstanceState?.getInt(KEY_TAB, prefs.getInt(KEY_TAB, 0)) ?: prefs.getInt(KEY_TAB, 0)).coerceIn(0, 3)
        AppLog.log(this, "app opened")
        buildUi()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putInt(KEY_TAB, currentTab)
    }

    // ---- UI shell ----

    /** (Re)builds the whole shell. Called on create and after a language or theme change. */
    private fun buildUi() {
        Theme.apply(this)
        @Suppress("DEPRECATION")
        window.decorView.layoutDirection = if (Strings.isFa) View.LAYOUT_DIRECTION_RTL else View.LAYOUT_DIRECTION_LTR
        val p = Theme.p
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(p.bg)
        }
        content = FrameLayout(this)
        pages.clear()
        dashboard = DashboardPage(this)
        connection = ConnectionPage(this)
        settings = SettingsPage(this)
        logPage = LogPage(this)
        for (page in listOf(dashboard!!.view, connection!!.view, settings!!.view, logPage!!.view)) {
            content.addView(page, FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT))
            pages.add(page)
        }
        root.addView(content, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))

        val bottom = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        bottom.addView(View(this).apply { setBackgroundColor(p.stroke) }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 1))
        val bar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            setBackgroundColor(p.navBg)
            setPadding(Theme.dp(this@MainActivity, 6), Theme.dp(this@MainActivity, 6), Theme.dp(this@MainActivity, 6), Theme.dp(this@MainActivity, 6))
        }
        navItems.clear()
        val tabs = listOf(
            Triple(R.drawable.ic_dashboard, Strings.tabDashboard, 0),
            Triple(R.drawable.ic_connection, Strings.tabConnection, 1),
            Triple(R.drawable.ic_settings, Strings.tabSettings, 2),
            Triple(R.drawable.ic_log, Strings.tabLog, 3)
        )
        for ((iconRes, label, index) in tabs) {
            val item = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                gravity = Gravity.CENTER
                isClickable = true
                isFocusable = true
                setPadding(0, Theme.dp(this@MainActivity, 8), 0, Theme.dp(this@MainActivity, 8))
                setOnClickListener { setTab(index) }
            }
            val icon = ImageView(this).apply {
                setImageResource(iconRes)
                layoutParams = LinearLayout.LayoutParams(Theme.dp(this@MainActivity, 24), Theme.dp(this@MainActivity, 24))
            }
            item.addView(icon)
            val text = Ui.text(this, label, 11f, 500, p.text2, Gravity.CENTER)
            item.addView(text, Ui.wrapParams().withTop(this@MainActivity, 3))
            bar.addView(item, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
            navItems.add(item)
        }
        bottom.addView(bar, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        root.addView(bottom, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        setContentView(root)
        applyTab()
        refreshAll()
    }

    private fun applyTab() {
        val p = Theme.p
        for (i in pages.indices) pages[i].visibility = if (i == currentTab) View.VISIBLE else View.GONE
        for (i in navItems.indices) {
            val item = navItems[i]
            val selected = i == currentTab
            val color = if (selected) p.accentText else p.text2
            (item.getChildAt(0) as ImageView).setColorFilter(color)
            val label = item.getChildAt(1) as TextView
            label.setTextColor(color)
            label.typeface = Theme.typeface(this, if (selected) 700 else 500)
            item.background = if (selected) Theme.rounded(this, p.accentWeak, 12f) else null
        }
    }

    /** Switches the visible tab (bottom nav). Persisted as last_tab. */
    fun setTab(index: Int) {
        if (index !in pages.indices) return
        currentTab = index
        prefs.edit().putInt(KEY_TAB, index).apply()
        applyTab()
        refreshAll()
    }

    fun refreshAll() {
        dashboard?.refresh()
        connection?.refresh()
        settings?.refresh()
        logPage?.refresh()
    }

    // ---- lifecycle ----

    override fun onResume() {
        super.onResume()
        resumed = true
        // Tunnel might have been revoked/stopped while we were away.
        if (!VpnStatus.running && (statusKind == "on" || statusKind == "onWarn")) {
            statusKind = "idle"
            statusDetail = ""
        }
        if (VpnStatus.running && statusDetail.isEmpty()) {
            statusKind = if (statusKind == "idle") "on" else statusKind
            statusDetail = Strings.dnsOkDetail
        }
        if (!autoConnectTried) {
            autoConnectTried = true
            maybeAutoConnect()
        }
        if (token.length >= 8 && (serviceInfo == null || System.currentTimeMillis() - serviceFetchedAt > SERVICE_TTL_MS)) {
            fetchService(false)
        }
        measurePingAsync()
        refreshAll()
        handler.removeCallbacks(ticker)
        handler.post(ticker)
    }

    override fun onPause() {
        super.onPause()
        resumed = false
        handler.removeCallbacks(ticker)
    }

    override fun onDestroy() {
        handler.removeCallbacks(ticker)
        super.onDestroy()
    }

    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == VPN_REQUEST) {
            if (resultCode == RESULT_OK) {
                startVpn()
            } else {
                AppLog.log(this, "VPN permission denied")
                toast(Strings.vpnPermissionDenied)
            }
        }
    }

    // ---- power / VPN ----

    private fun maybeAutoConnect() {
        if (VpnStatus.running || working) return
        if (prefs.getString("auto_connect", "0") != "1") return
        val intent = VpnService.prepare(this)
        if (intent == null) {
            AppLog.log(this, "auto-connect")
            startVpn()
        } else {
            AppLog.log(this, "auto-connect skipped: VPN permission not granted yet")
        }
    }

    fun toggleVpn() {
        if (working) return
        if (VpnStatus.running) stopVpn() else requestVpnStart()
    }

    private fun requestVpnStart() {
        if (working) return
        val intent = VpnService.prepare(this)
        if (intent != null) startActivityForResult(intent, VPN_REQUEST) else startVpn()
    }

    private fun startVpn() {
        if (working) return
        working = true
        statusKind = "working"
        statusDetail = Strings.registerBusy
        refreshAll()
        AppLog.log(this, "turn on pressed")
        val tok = token
        Thread {
            // Announce BEFORE the tunnel is established (and before the
            // service binds this process to the underlying network): the
            // panel sits at the routed server IP, so a request issued
            // after the tunnel is up would loop into it.
            val ann = if (tok.length >= 8) announceIp(tok) else ""
            runOnUiThread {
                if (ann.isNotEmpty()) regResult = ann
                startService(Intent(this@MainActivity, DnsVpnService::class.java))
            }
            try { Thread.sleep(700) } catch (_: InterruptedException) {}
            val code = dnsSelfTestWithRetry()
            runOnUiThread {
                working = false
                statusKind = if (code == 0) "on" else "onWarn"
                statusDetail = selfTestDetail(code, ann)
                AppLog.log(this@MainActivity, "turn on: self-test rcode=$code" + if (ann.isNotEmpty()) " · $ann" else "")
                refreshAll()
                if (tok.length >= 8) fetchService(true)
            }
        }.start()
    }

    fun stopVpn() {
        // The system keeps a VpnService bound while its tunnel is up, so a
        // bare stopService would not destroy it: ask the service to close
        // the tunnel and stop itself first.
        startService(Intent(this, DnsVpnService::class.java).setAction(DnsVpnService.ACTION_STOP))
        stopService(Intent(this, DnsVpnService::class.java))
        statusKind = "idle"
        statusDetail = ""
        AppLog.log(this, "turn off pressed")
        refreshAll()
    }

    private fun selfTestDetail(code: Int, ann: String): String {
        val suffix = if (ann.isNotEmpty()) " · $ann" else ""
        return when (code) {
            0 -> Strings.dnsOkDetail + suffix
            5 -> Strings.dnsRefused + suffix
            2 -> Strings.dnsSuspended + suffix
            -1 -> Strings.dnsTimeout + suffix
            else -> Strings.dnsBadCode(code) + suffix
        }
    }

    // ---- IP registration ----

    fun registerIp() {
        if (working) return
        val tok = token
        if (tok.length < 8) {
            toast(Strings.tokenMissing)
            return
        }
        working = true
        regResult = Strings.registerBusy
        refreshAll()
        AppLog.log(this, "register IP pressed")
        Thread {
            val res = announceIp(tok)
            runOnUiThread {
                working = false
                regResult = res
                AppLog.log(this@MainActivity, "register IP: $res")
                refreshAll()
                if (VpnStatus.running) runDnsSelfTest() else if (statusKind == "working") {
                    statusKind = "idle"
                    statusDetail = ""
                }
            }
        }.start()
    }

    /** Registers the phone's current public IP with the panel. Returns a short localized result. */
    private fun announceIp(tok: String): String {
        // Ask several outside services in parallel what public address they
        // see (same sources as the Windows build); some networks block any
        // single one of them, so one dead source must not fail the step.
        val ip = PublicIpProbe.probe { url -> fetchText(url, 6000) }
        if (ip == null) {
            regOk = false
            return Strings.announcedNoIp
        }
        publicIp = ip
        val page = fetchPage("https://$PANEL_HOST/ddns/$tok", 15000)
        if (page == null) {
            regOk = false
            return Strings.announcedNoPanel
        }
        return when {
            page.first !in 200..299 -> {
                regOk = false
                Strings.announcedRejected(page.first)
            }
            page.second.contains(ip) -> {
                regOk = true
                Strings.announcedOk(ip)
            }
            else -> {
                regOk = false
                Strings.announcedNotSeen
            }
        }
    }

    // ---- DNS self-test ----

    /** Runs a DNS self-test on demand (Connection tab). Needs the tunnel up. */
    fun runDnsSelfTest() {
        if (working) return
        if (!VpnStatus.running) {
            toast(Strings.heroOffHint)
            return
        }
        working = true
        statusDetail = Strings.testDnsBusy
        refreshAll()
        Thread {
            val code = dnsSelfTestWithRetry()
            runOnUiThread {
                working = false
                statusKind = if (code == 0) "on" else "onWarn"
                statusDetail = selfTestDetail(code, "")
                AppLog.log(this@MainActivity, "self-test rcode=$code")
                refreshAll()
            }
        }.start()
    }

    /** Sends one real DNS question (routed like an app query, ideally into
     *  the tunnel) and returns the reply RCODE: 0 = answered, 5 = REFUSED
     *  (IP not accepted), -1 = timeout, -2 = other failure. */
    private fun dnsSelfTest(): Int {
        var socket: DatagramSocket? = null
        return try {
            val query = buildDnsQuery("google.com")
            val s = DatagramSocket()
            socket = s
            try {
                // With the tunnel up, send this query through the VPN network
                // so it exercises the tunnel forwarder, not the direct path.
                val cm = getSystemService(ConnectivityManager::class.java)
                val net = cm?.activeNetwork
                if (net != null && cm.getNetworkCapabilities(net)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true) {
                    net.bindSocket(s)
                }
            } catch (_: Exception) {
            }
            s.soTimeout = 9000
            s.connect(InetAddress.getByName(DnsVpnService.SERVER_IP), 53)
            s.send(DatagramPacket(query, query.size))
            val buf = ByteArray(4096)
            val resp = DatagramPacket(buf, buf.size)
            s.receive(resp)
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
        try { Thread.sleep(1200) } catch (_: InterruptedException) {}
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

    // ---- latency ----

    private fun measurePingAsync() {
        if (pingBusy || !resumed) return
        if (android.os.Build.FINGERPRINT == "robolectric") return // unit tests: no network
        pingBusy = true
        Thread {
            var ms = -1
            try {
                val addr = InetAddress.getByName(DnsVpnService.SERVER_IP)
                val t0 = System.nanoTime()
                if (addr.isReachable(1500)) {
                    ms = ((System.nanoTime() - t0) / 1_000_000L).toInt()
                }
            } catch (_: Exception) {
            }
            if (ms < 0) {
                // ICMP is often unavailable to apps; measure a TCP connect.
                try {
                    val t0 = System.nanoTime()
                    val s = Socket()
                    try {
                        s.connect(InetSocketAddress(InetAddress.getByName(DnsVpnService.SERVER_IP), 443), 2000)
                        ms = ((System.nanoTime() - t0) / 1_000_000L).toInt()
                    } finally {
                        try { s.close() } catch (_: Exception) {}
                    }
                } catch (_: Exception) {
                    ms = -1
                }
            }
            pingMs = ms
            pingDone = true
            pingBusy = false
        }.start()
    }

    // ---- subscription info ----

    /** Fetches the client portal page for the linked account and parses it.
     *  Throttled to SERVICE_TTL_MS unless [force]. */
    fun fetchService(force: Boolean) {
        if (token.length < 8) {
            serviceInfo = null
            serviceError = ""
            return
        }
        if (serviceLoading) return
        val now = System.currentTimeMillis()
        if (!force && serviceInfo != null && now - serviceFetchedAt < SERVICE_TTL_MS) return
        if (!force && serviceInfo == null && now - serviceFetchedAt < 15000) return // back off failed attempts
        serviceLoading = true
        val tok = token
        AppLog.log(this, if (force) "service info refresh" else "service info fetch")
        Thread {
            val page = fetchPage("https://$PANEL_HOST/my/$tok", 15000)
            val parsed: ServiceInfo?
            val err: String
            if (page == null) {
                parsed = null
                err = "network"
            } else if (page.first !in 200..299) {
                parsed = null
                err = "HTTP ${page.first}"
            } else {
                val si = ServiceInfoParser.parsePortal(page.second)
                if (si.hasData) {
                    parsed = si
                    err = ""
                } else {
                    parsed = null
                    err = "parse"
                }
            }
            runOnUiThread {
                serviceLoading = false
                serviceFetchedAt = System.currentTimeMillis()
                if (token != tok) return@runOnUiThread // account changed meanwhile
                serviceInfo = parsed
                serviceError = err
                AppLog.log(this@MainActivity, if (parsed != null) "service info ok" else "service info failed: $err")
                refreshAll()
            }
        }.start()
    }

    // ---- account / preferences ----

    fun saveToken(tok: String) {
        token = tok
        prefs.edit().putString(KEY_TOKEN, tok).apply()
        serviceInfo = null
        serviceError = ""
        serviceFetchedAt = 0L
        AppLog.log(this, "token saved")
        fetchService(true)
        refreshAll()
    }

    fun removeToken() {
        if (VpnStatus.running) stopVpn()
        token = ""
        prefs.edit().putString(KEY_TOKEN, "").apply()
        serviceInfo = null
        serviceError = ""
        serviceFetchedAt = 0L
        publicIp = null
        regResult = ""
        regOk = false
        AppLog.log(this, "token removed")
        refreshAll()
    }

    fun setAutoConnect(on: Boolean) {
        prefs.edit().putString("auto_connect", if (on) "1" else "0").apply()
        AppLog.log(this, "auto-connect -> " + if (on) "on" else "off")
    }

    /** Saves the language and rebuilds the shell in place (no restart). */
    fun setLanguage(fa: Boolean) {
        if (Strings.isFa == fa) return
        prefs.edit().putString("lang", if (fa) "fa" else "en").apply()
        Strings.isFa = fa
        AppLog.log(this, "language -> " + if (fa) "fa" else "en")
        buildUi()
    }

    /** Saves the theme ("dark"/"light") and rebuilds the shell in place. */
    fun setTheme(dark: Boolean) {
        if (Theme.isDark == dark) return
        prefs.edit().putString(Theme.KEY_THEME, if (dark) "dark" else "light").apply()
        AppLog.log(this, "theme -> " + if (dark) "dark" else "light")
        buildUi()
    }

    fun clearLog() {
        AppLog.clear(this)
        refreshAll()
    }

    // ---- network helpers ----

    /** GET returning (statusCode, body), or null on network failure. */
    private fun fetchPage(url: String, timeoutMs: Int): Pair<Int, String>? {
        return try {
            val conn = URL(url).openConnection() as HttpURLConnection
            conn.connectTimeout = timeoutMs
            conn.readTimeout = timeoutMs
            conn.instanceFollowRedirects = true
            conn.setRequestProperty("User-Agent", "AtlanBreaker/1.0")
            conn.setRequestProperty("Accept", "*/*")
            val code = conn.responseCode
            val stream = if (code in 200..299) conn.inputStream else conn.errorStream
            val body = if (stream != null) BufferedReader(InputStreamReader(stream)).use { it.readText() } else ""
            code to body
        } catch (_: Exception) {
            null
        }
    }

    private fun fetchText(url: String, timeoutMs: Int): String? {
        val page = fetchPage(url, timeoutMs) ?: return null
        return if (page.first in 200..299) page.second else null
    }

    private fun toast(message: String) {
        Toast.makeText(this, message, Toast.LENGTH_LONG).show()
    }

    companion object {
        private const val VPN_REQUEST = 41
        private const val PANEL_HOST = "my.atlanbr.ir"
        private const val KEY_TOKEN = "token"
        private const val KEY_TAB = "tab"
        private const val SERVICE_TTL_MS = 5 * 60_000L
    }
}
