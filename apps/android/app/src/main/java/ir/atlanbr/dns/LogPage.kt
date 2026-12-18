package ir.atlanbr.dns

import android.view.View
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** Tab 4: in-app event log (capped, persisted in prefs by [AppLog]). */
class LogPage(private val a: MainActivity) {

    val view: View

    private val list: LinearLayout
    private val scroll: ScrollView
    private var shown: String? = null

    init {
        val p = Theme.p
        val root = Ui.column(a, 16, 16)

        val head = Ui.row(a)
        head.addView(Ui.text(a, Strings.logTitle, 22f, 700, p.text), LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        val refreshBtn = Ui.button(a, Strings.refresh, Ui.SECONDARY, small = true) { refresh(force = true) }
        val clearBtn = Ui.button(a, Strings.clear, Ui.GHOST, small = true) { a.clearLog() }
        head.addView(refreshBtn)
        val lp = LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT)
        lp.marginStart = Theme.dp(a, 6)
        head.addView(clearBtn, lp)
        root.addView(head, Ui.matchParams().withBottom(a, 12))

        val card = Ui.card(a)
        list = Ui.column(a, 0, 0)
        card.inner.addView(list)
        scroll = ScrollView(a).apply {
            isFillViewport = true
            addView(card)
        }
        root.addView(scroll, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
        view = root
    }

    fun refresh(force: Boolean = false) {
        val lines = AppLog.lines(a)
        val sig = lines.joinToString("\n")
        if (!force && sig == shown) return
        shown = sig
        list.removeAllViews()
        if (lines.isEmpty()) {
            list.addView(Ui.text(a, Strings.logEmpty, 13f, 400, Theme.p.text2))
            return
        }
        var i = 0
        for (line in lines) {
            val tv = Ui.text(a, line, 12f, 400, Theme.p.text2)
            val lp = Ui.matchParams()
            if (i > 0) lp.topMargin = Theme.dp(a, 6)
            list.addView(tv, lp)
            i++
        }
        scroll.post { scroll.fullScroll(View.FOCUS_DOWN) }
    }
}
