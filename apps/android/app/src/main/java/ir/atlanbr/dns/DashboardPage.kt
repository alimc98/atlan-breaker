package ir.atlanbr.dns

import android.graphics.drawable.GradientDrawable
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** Tab 1: power/status hero, public IP + registration result, subscription info, server card. */
class DashboardPage(private val a: MainActivity) {

    val view: View

    private val dot: View
    private val headline: TextView
    private val detail: TextView
    private val powerBtn: TextView
    private val regBtn: TextView
    private val ipValue: TextView
    private val regCaption: TextView
    private val subRefreshBtn: TextView
    private val subBadge: TextView
    private val subMessage: TextView
    private val subAddBtn: TextView
    private val subRemain: Ui.KvRow
    private val subUsage: Ui.KvRow
    private val subReq: Ui.KvRow
    private val subExpiry: Ui.KvRow
    private val subDownUp: Ui.KvRow
    private val serverPing: Ui.KvRow
    private val serverTransport: Ui.KvRow
    private val serverState: TextView

    init {
        val p = Theme.p
        val col = Ui.column(a, 16, 16)

        // brand header
        val brand = Ui.column(a, 0, 0)
        brand.addView(Ui.text(a, Strings.appName, 22f, 700, p.text))
        brand.addView(
            Ui.text(a, Strings.tagline, 10f, 600, p.accentText).also {
                it.letterSpacing = 0.12f
                it.layoutParams = Ui.matchParams().withTop(a, 3)
            }
        )
        col.addView(brand, Ui.matchParams().withBottom(a, 14))

        // hero card
        val hero = Ui.card(a)
        headline = Ui.text(a, Strings.heroOff, 21f, 700, p.text)
        detail = Ui.text(a, Strings.heroOffHint, 13f, 400, p.text2)
        dot = View(a).apply {
            background = GradientDrawable().apply { shape = GradientDrawable.OVAL }
            visibility = View.GONE
        }
        val headRow = Ui.row(a)
        val dotLp = LinearLayout.LayoutParams(Theme.dp(a, 10), Theme.dp(a, 10))
        dotLp.marginEnd = Theme.dp(a, 9)
        headRow.addView(dot, dotLp)
        headRow.addView(headline, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        hero.inner.addView(headRow)
        hero.inner.addView(detail, Ui.matchParams().withTop(a, 6))

        val ipRow = Ui.row(a)
        ipRow.addView(Ui.text(a, Strings.publicIpLabel, 12.5f, 500, p.text2))
        ipValue = Ui.text(a, Strings.none, 14f, 600, p.text, Gravity.END)
        val ipLp = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        ipLp.marginStart = Theme.dp(a, 10)
        ipRow.addView(ipValue, ipLp)
        hero.inner.addView(ipRow, Ui.matchParams().withTop(a, 14))

        regCaption = Ui.text(a, "", 12f, 400, p.text2)
        regCaption.visibility = View.GONE
        hero.inner.addView(regCaption, Ui.matchParams().withTop(a, 4))

        powerBtn = Ui.button(a, Strings.powerOn, Ui.PRIMARY) { a.toggleVpn() }
        hero.inner.addView(powerBtn, Ui.matchParams().withTop(a, 14))
        regBtn = Ui.button(a, Strings.registerIp, Ui.SECONDARY) { a.registerIp() }
        hero.inner.addView(regBtn, Ui.matchParams().withTop(a, 8))
        col.addView(hero, Ui.matchParams().withTop(a, 12))

        // subscription card
        subRefreshBtn = Ui.button(a, Strings.subRefresh, Ui.GHOST, small = true) { a.fetchService(true) }
        val sub = Ui.card(a, Strings.subTitle, subRefreshBtn)
        subBadge = Ui.pill(a)
        subBadge.visibility = View.GONE
        sub.inner.addView(subBadge)
        subMessage = Ui.text(a, Strings.subNoToken, 13f, 400, p.text2)
        sub.inner.addView(subMessage, Ui.matchParams().withTop(a, 8))
        subAddBtn = Ui.button(a, Strings.addAccount, Ui.PRIMARY, small = true) { a.showAddAccount() }
        subAddBtn.visibility = View.GONE
        val lpAdd = Ui.wrapParams().withTop(a, 10)
        lpAdd.gravity = Gravity.START
        sub.inner.addView(subAddBtn, lpAdd)
        subRemain = Ui.kvRow(a, sub.inner, Strings.remainingTraffic)
        subUsage = Ui.kvRow(a, sub.inner, Strings.usage)
        subReq = Ui.kvRow(a, sub.inner, Strings.dailyRequests)
        subExpiry = Ui.kvRow(a, sub.inner, Strings.expiry)
        subDownUp = Ui.kvRow(a, sub.inner, Strings.downUpLabel)
        col.addView(sub, Ui.matchParams().withTop(a, 12))

        // server card
        val srv = Ui.card(a, Strings.serverTitle)
        Ui.kvRow(a, srv.inner, Strings.serverDnsLabel, DnsVpnService.SERVER_IP)
        serverPing = Ui.kvRow(a, srv.inner, Strings.latency, Strings.none)
        serverTransport = Ui.kvRow(a, srv.inner, Strings.transportLabel, Strings.transportNone)
        serverState = Ui.text(a, "", 12.5f, 500, p.text2)
        serverState.visibility = View.GONE
        srv.inner.addView(serverState, Ui.matchParams().withTop(a, 10))
        col.addView(srv, Ui.matchParams().withTop(a, 12))

        view = ScrollView(a).apply {
            isFillViewport = true
            addView(col)
            layoutParams = ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        }
    }

    private fun setRow(kv: Ui.KvRow, text: String, color: Int = Theme.p.text) {
        if (text.isEmpty()) {
            kv.row.visibility = View.GONE
        } else {
            kv.row.visibility = View.VISIBLE
            kv.value.text = Strings.num(text)
            kv.value.setTextColor(color)
        }
    }

    fun refresh() {
        val p = Theme.p
        val running = VpnStatus.running
        val busy = a.working
        val detailColor: Int
        val headlineText: String
        val detailText: String
        val powerText: String
        when {
            busy && a.statusKind == "working" -> {
                headlineText = Strings.heroBusy
                detailText = a.statusDetail.ifEmpty { Strings.powerBusy }
                powerText = Strings.powerBusy
                detailColor = p.accentText
            }
            busy -> {
                headlineText = if (running) Strings.heroOn else Strings.heroOff
                detailText = if (running) a.statusDetail.ifEmpty { Strings.dnsOkDetail } else Strings.heroOffHint
                powerText = if (running) Strings.powerOff else Strings.powerOn
                detailColor = p.text2
            }
            running -> {
                headlineText = Strings.heroOn
                detailText = a.statusDetail.ifEmpty { Strings.dnsOkDetail }
                powerText = Strings.powerOff
                detailColor = if (a.statusKind == "onWarn") p.warn else p.text2
            }
            else -> {
                headlineText = Strings.heroOff
                detailText = Strings.heroOffHint
                powerText = Strings.powerOn
                detailColor = p.text2
            }
        }
        Anim.setAnimated(headline, headlineText)
        Anim.setAnimated(detail, detailText)
        powerBtn.text = powerText
        detail.setTextColor(detailColor)
        Ui.setEnabled(powerBtn, !busy)

        // breathing dot while the tunnel is up / being started
        val workingBusy = busy && a.statusKind == "working"
        val showDot = running || workingBusy
        dot.visibility = if (showDot) View.VISIBLE else View.GONE
        if (showDot) {
            val dotColor = when {
                workingBusy -> p.accentText
                a.statusKind == "onWarn" -> p.warn
                else -> p.ok
            }
            (dot.background as? GradientDrawable)?.setColor(dotColor)
            Anim.pulse(dot, true)
        } else {
            Anim.pulse(dot, false)
        }

        regBtn.text = if (a.regResult == Strings.registerBusy) Strings.registerBusy else Strings.registerIp
        Ui.setEnabled(regBtn, !busy)

        ipValue.text = a.publicIp?.let { Strings.num(it) } ?: Strings.none

        val res = a.regResult
        if (res.isNotEmpty() && res != Strings.registerBusy) {
            regCaption.visibility = View.VISIBLE
            regCaption.text = res
            regCaption.setTextColor(if (a.regOk) p.ok else p.err)
        } else if (res == Strings.registerBusy) {
            regCaption.visibility = View.VISIBLE
            regCaption.text = res
            regCaption.setTextColor(p.accentText)
        } else {
            regCaption.visibility = View.GONE
        }

        refreshSubscription()
        refreshServer()
    }

    private fun refreshSubscription() {
        val p = Theme.p
        val si = a.serviceInfo
        val hasToken = a.token.length >= 8
        subRefreshBtn.visibility = if (hasToken) View.VISIBLE else View.GONE
        subRefreshBtn.text = if (a.serviceLoading) Strings.subRefreshing else Strings.subRefresh
        Ui.setEnabled(subRefreshBtn, !a.serviceLoading)
        subAddBtn.visibility = if (hasToken) View.GONE else View.VISIBLE

        val rows = listOf(subRemain, subUsage, subReq, subExpiry, subDownUp)
        if (si != null && hasToken && si.hasData) {
            subMessage.visibility = View.GONE
            subBadge.visibility = View.VISIBLE
            subBadge.text = if (si.blocked) Strings.subBlocked else Strings.subActive
            subBadge.setTextColor(if (si.blocked) p.err else p.ok)
            subBadge.background = Theme.rounded(a, if (si.blocked) p.errWeak else p.okWeak, 999f)

            subRemain.row.visibility = View.VISIBLE
            subRemain.value.text = if (si.volumeLimited) Strings.num(Fmt.formatBytes(si.remainingBytes)) else Strings.unlimited
            subRemain.value.setTextColor(if (si.volumeLimited) p.text else p.ok)

            val usageText = when {
                si.volumeUsedPct >= 0 && si.limitBytes > 0 -> Strings.usedOfLimit(si.volumeUsedPct, Fmt.formatBytes(si.limitBytes))
                si.volumeUsedPct >= 0 -> Strings.usedPct(si.volumeUsedPct)
                else -> ""
            }
            setRow(subUsage, usageText)

            val reqText = when {
                si.requestsLimited && si.hasReqToday ->
                    Strings.reqToday(si.usedReqToday, si.remainingReqToday) + " · " + Strings.reqDaily(si.dailyReqLimit)
                si.requestsLimited -> Strings.reqDaily(si.dailyReqLimit)
                si.hasReqToday -> Strings.reqUnlimitedToday(si.usedReqToday)
                else -> ""
            }
            setRow(subReq, reqText)

            val left = si.daysLeft
            val expText = when {
                si.expiresDay == null -> Strings.noExpiry
                left != null && left < 0 -> si.expiresText + " · " + Strings.expired
                left != null -> si.expiresText + " · " + Strings.daysLeft(left)
                else -> si.expiresText
            }
            setRow(subExpiry, expText, if (left != null && left < 0) p.err else p.text)

            setRow(subDownUp, if (si.hasDownUp) Strings.downUp(Fmt.formatBytes(si.downBytes), Fmt.formatBytes(si.upBytes)) else "")
        } else {
            for (r in rows) r.row.visibility = View.GONE
            subBadge.visibility = View.GONE
            subMessage.visibility = View.VISIBLE
            subMessage.text = when {
                !hasToken -> Strings.subNoToken
                a.serviceLoading -> Strings.subRefreshing
                a.serviceError.isNotEmpty() -> Strings.subUnavailable + " (" + a.serviceError + ")"
                else -> Strings.subUnavailable
            }
        }
    }

    private fun refreshServer() {
        val p = Theme.p
        val running = VpnStatus.running
        val ping = a.pingMs
        serverPing.value.text = when {
            !a.pingDone -> Strings.none
            ping >= 0 -> Strings.num(Strings.ms(ping))
            else -> Strings.noReply
        }
        serverPing.value.setTextColor(if (a.pingDone && ping < 0) p.err else p.text)
        serverTransport.value.text = when {
            running && VpnStatus.transport == "doh" -> Strings.transportDoh
            running && VpnStatus.transport == "udp" -> Strings.transportUdp
            else -> Strings.transportNone
        }
        val replying = a.pingDone && ping >= 0
        serverState.visibility = if (a.pingDone) View.VISIBLE else View.GONE
        serverState.text = if (replying) Strings.serverReplying else Strings.serverNoReply
        serverState.setTextColor(if (replying) p.ok else p.err)
    }
}
