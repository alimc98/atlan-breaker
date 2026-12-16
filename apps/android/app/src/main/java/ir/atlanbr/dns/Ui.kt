package ir.atlanbr.dns

import android.content.Context
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.TextView

/** Small programmatic view builders shared by the four pages. */
object Ui {

    const val PRIMARY = 0
    const val SECONDARY = 1
    const val DANGER = 2
    const val GHOST = 3

    fun text(
        ctx: Context,
        s: String,
        sizeSp: Float,
        weight: Int = 400,
        color: Int = Theme.p.text,
        gravity: Int = Gravity.START
    ): TextView = TextView(ctx).apply {
        text = s
        setTextSize(TypedValue.COMPLEX_UNIT_SP, sizeSp)
        setTextColor(color)
        typeface = Theme.typeface(ctx, weight)
        this.gravity = gravity
        includeFontPadding = false
        layoutParams = wrapParams()
    }

    fun wrapParams(): LinearLayout.LayoutParams =
        LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT)

    fun matchParams(): LinearLayout.LayoutParams =
        LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)

    fun column(ctx: Context, padH: Int = 0, padV: Int = 0): LinearLayout = LinearLayout(ctx).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(Theme.dp(ctx, padH), Theme.dp(ctx, padV), Theme.dp(ctx, padH), Theme.dp(ctx, padV))
        layoutParams = matchParams()
    }

    fun row(ctx: Context, gravity: Int = Gravity.CENTER_VERTICAL): LinearLayout = LinearLayout(ctx).apply {
        orientation = LinearLayout.HORIZONTAL
        this.gravity = gravity
        layoutParams = matchParams()
    }

    /** Card container: rounded surface, 1dp stroke, inner 16dp padding. */
    fun card(ctx: Context, title: String? = null, trailing: View? = null): Card {
        val card = Card(ctx)
        val inner = column(ctx, 0, 0)
        inner.setPadding(Theme.dp(ctx, 16), Theme.dp(ctx, 16), Theme.dp(ctx, 16), Theme.dp(ctx, 16))
        card.inner = inner
        if (title != null) {
            val head = row(ctx)
            val t = text(ctx, title, 14f, 600, Theme.p.text)
            head.addView(t, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
            if (trailing != null) head.addView(trailing)
            inner.addView(head, matchParams().withBottom(ctx, 10))
        }
        card.addView(inner, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        return card
    }

    /** A key/value row: dim label leading, value trailing. */
    class KvRow(val row: LinearLayout, val value: TextView)

    fun kvRow(ctx: Context, container: LinearLayout, key: String, value: String = "", valueColor: Int = Theme.p.text, valueWeight: Int = 500): KvRow {
        val r = row(ctx)
        r.addView(text(ctx, key, 13f, 400, Theme.p.text2))
        val v = text(ctx, value, 13.5f, valueWeight, valueColor, Gravity.END)
        val lp = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        lp.marginStart = Theme.dp(ctx, 12)
        r.addView(v, lp)
        container.addView(r, matchParams().withTop(ctx, 9))
        return KvRow(r, v)
    }

    /** Small status pill (badge). */
    fun pill(ctx: Context, label: String = "", fill: Int = Theme.p.accentWeak, fg: Int = Theme.p.accentText): TextView =
        text(ctx, label, 12f, 600, fg, Gravity.CENTER).apply {
            background = Theme.rounded(ctx, fill, 999f)
            setPadding(Theme.dp(ctx, 12), Theme.dp(ctx, 5), Theme.dp(ctx, 12), Theme.dp(ctx, 5))
            layoutParams = wrapParams()
        }

    /** Pill-shaped button/label. */
    fun button(ctx: Context, label: String, style: Int = PRIMARY, small: Boolean = false, onClick: (() -> Unit)? = null): TextView {
        val p = Theme.p
        val bg = when (style) {
            PRIMARY -> p.accent
            DANGER -> p.errWeak
            GHOST -> 0x00000000
            else -> p.cardAlt
        }
        val fg = when (style) {
            PRIMARY -> p.onAccent
            DANGER -> p.err
            GHOST -> p.accentText
            else -> p.text
        }
        val stroke = if (style == SECONDARY) p.stroke else null
        val paddingH = if (small) 14 else 18
        val paddingV = if (small) 8 else 12
        return text(ctx, label, if (small) 12.5f else 14f, if (style == PRIMARY) 600 else 500, fg, Gravity.CENTER).apply {
            background = Theme.rounded(ctx, bg, if (small) 10f else 12f, stroke)
            setPadding(Theme.dp(ctx, paddingH), Theme.dp(ctx, paddingV), Theme.dp(ctx, paddingH), Theme.dp(ctx, paddingV))
            isClickable = true
            isFocusable = true
            onClick?.let { setOnClickListener { it() } }
            Anim.press(this)
        }
    }

    fun setEnabled(v: TextView, enabled: Boolean) {
        v.isEnabled = enabled
        v.isClickable = enabled
        v.alpha = if (enabled) 1f else 0.45f
    }

    /** Vertical gap before a child inside a column. */
    fun gap(ctx: Context, v: View, dp: Int = 12): View {
        val lp = (v.layoutParams as? LinearLayout.LayoutParams) ?: matchParams()
        lp.topMargin = Theme.dp(ctx, dp)
        v.layoutParams = lp
        return v
    }
}

fun LinearLayout.LayoutParams.withBottom(ctx: Context, dp: Int): LinearLayout.LayoutParams {
    bottomMargin = Theme.dp(ctx, dp)
    return this
}

fun LinearLayout.LayoutParams.withTop(ctx: Context, dp: Int): LinearLayout.LayoutParams {
    topMargin = Theme.dp(ctx, dp)
    return this
}

/** Card surface with a column body; pages add rows to [inner]. */
class Card(ctx: Context) : LinearLayout(ctx) {
    lateinit var inner: LinearLayout
    init {
        orientation = VERTICAL
        background = Theme.rounded(ctx, Theme.p.card, 16f, Theme.p.stroke)
        layoutParams = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT
        )
    }
}
