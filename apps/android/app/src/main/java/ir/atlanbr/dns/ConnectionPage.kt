package ir.atlanbr.dns

import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.Build
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** Tab 2: tunnel state / transport / DNS server rows, DNS self-test + registration actions,
 *  device Private DNS status and a short guide. */
class ConnectionPage(private val a: MainActivity) {

    val view: View

    private val rowTunnel: Ui.KvRow
    private val rowTransport: Ui.KvRow
    private val rowDoh: Ui.KvRow
    private val rowUnderlay: Ui.KvRow
    private val regBtn: TextView
    private val testBtn: TextView
    private val privDnsBody: TextView

    init {
        val p = Theme.p
        val col = Ui.column(a, 16, 16)
        col.addView(Ui.text(a, Strings.tabConnection, 22f, 700, p.text), Ui.matchParams().withBottom(a, 14))

        // tunnel card
        val tun = Ui.card(a, Strings.connTunnel)
        rowTunnel = Ui.kvRow(a, tun.inner, Strings.connTunnelRow, Strings.connOff)
        rowTransport = Ui.kvRow(a, tun.inner, Strings.transportLabel, Strings.transportNone)
        Ui.kvRow(a, tun.inner, Strings.serverDnsLabel, DnsVpnService.SERVER_IP)
        rowDoh = Ui.kvRow(a, tun.inner, Strings.connDohFallback, Strings.connDohIdle)
        rowUnderlay = Ui.kvRow(a, tun.inner, Strings.connUnderlay, Strings.none)

        val actions = Ui.row(a)
        regBtn = Ui.button(a, Strings.registerIp, Ui.SECONDARY) { a.registerIp() }
        testBtn = Ui.button(a, Strings.testDns, Ui.SECONDARY) { a.runDnsSelfTest() }
        actions.addView(regBtn, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        val testLp = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        testLp.marginStart = Theme.dp(a, 8)
        actions.addView(testBtn, testLp)
        tun.inner.addView(actions, Ui.matchParams().withTop(a, 14))
        col.addView(tun, Ui.matchParams().withTop(a, 12))

        // device Private DNS card
        val priv = Ui.card(a, Strings.privDnsTitle)
        privDnsBody = Ui.text(a, "", 13f, 400, p.text2)
        priv.inner.addView(privDnsBody)
        col.addView(priv, Ui.matchParams().withTop(a, 12))

        // guide card
        val guide = Ui.card(a, Strings.guideTitle)
        val steps = Ui.text(a, Strings.guideSteps, 13f, 400, p.text2)
        steps.setLineSpacing(Theme.dp(a, 4).toFloat(), 1f)
        guide.inner.addView(steps)
        col.addView(guide, Ui.matchParams().withTop(a, 12))

        view = ScrollView(a).apply {
            isFillViewport = true
            addView(col)
            layoutParams = ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        }
    }

    private fun privateDnsName(): String? {
        if (Build.VERSION.SDK_INT < 31) return null
        return try {
            val cm = a.getSystemService(ConnectivityManager::class.java) ?: return null
            for (network in cm.allNetworks) {
                val caps = cm.getNetworkCapabilities(network) ?: continue
                if (caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) continue
                val lp = cm.getLinkProperties(network) ?: continue
                if (lp.isPrivateDnsActive) return lp.privateDnsServerName
            }
            null
        } catch (_: Exception) {
            null
        }
    }

    fun refresh() {
        val p = Theme.p
        val running = VpnStatus.running
        val busy = a.working

        rowTunnel.value.text = if (running) Strings.connOn else Strings.connOff
        rowTunnel.value.setTextColor(if (running) p.ok else p.err)
        rowTransport.value.text = when {
            running && VpnStatus.transport == "doh" -> Strings.transportDoh
            running && VpnStatus.transport == "udp" -> Strings.transportUdp
            else -> Strings.transportNone
        }
        rowDoh.value.text = if (running) Strings.connDohActive else Strings.connDohIdle
        rowDoh.value.setTextColor(if (running) p.ok else p.text)
        rowUnderlay.value.text = if (running) Strings.connBound else Strings.none

        val regBusy = a.regResult == Strings.registerBusy
        regBtn.text = if (busy && regBusy) Strings.registerBusy else Strings.registerIp
        Ui.setEnabled(regBtn, !busy)
        testBtn.text = if (busy && a.statusDetail == Strings.testDnsBusy) Strings.testDnsBusy else Strings.testDns
        Ui.setEnabled(testBtn, !busy)

        val pdn = privateDnsName()
        if (pdn != null) {
            privDnsBody.text = Strings.privDnsWarn(pdn)
            privDnsBody.setTextColor(p.warn)
        } else {
            privDnsBody.text = Strings.privDnsOk
            privDnsBody.setTextColor(p.ok)
        }
    }
}
