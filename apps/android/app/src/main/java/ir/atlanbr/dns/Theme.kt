package ir.atlanbr.dns

import android.app.Activity
import android.content.Context
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.view.View
import android.view.WindowInsetsController

/** Colour tokens for one theme, mirroring the Windows Atlan Breaker palette. */
data class Palette(
    val bg: Int, val navBg: Int, val card: Int, val cardAlt: Int, val field: Int,
    val stroke: Int, val text: Int, val text2: Int,
    val accent: Int, val accentHover: Int, val accentText: Int, val accentWeak: Int, val onAccent: Int,
    val ok: Int, val okWeak: Int, val warn: Int, val warnWeak: Int,
    val err: Int, val errWeak: Int, val info: Int, val violet: Int
)

object Theme {
    const val PREFS = "atlan"
    const val KEY_THEME = "theme"

    val DARK = Palette(
        bg = 0xFF0E1319.toInt(), navBg = 0xFF121820.toInt(), card = 0xFF1A2027.toInt(),
        cardAlt = 0xFF232B34.toInt(), field = 0xFF12181E.toInt(), stroke = 0x33FFFFFF,
        text = 0xFFFFFFFF.toInt(), text2 = 0xFFC2C8D2.toInt(),
        accent = 0xFF0E7490.toInt(), accentHover = 0xFF155E75.toInt(), accentText = 0xFF22D3EE.toInt(),
        accentWeak = 0xFF12384A.toInt(), onAccent = 0xFFFFFFFF.toInt(),
        ok = 0xFF6CCB5F.toInt(), okWeak = 0xFF17331F.toInt(),
        warn = 0xFFF7B500.toInt(), warnWeak = 0xFF3A2E0E.toInt(),
        err = 0xFFFF99A4.toInt(), errWeak = 0xFF3A1D22.toInt(),
        info = 0xFF38BDF8.toInt(), violet = 0xFFB394FF.toInt()
    )

    val LIGHT = Palette(
        bg = 0xFFE9EEF4.toInt(), navBg = 0xFFFFFFFF.toInt(), card = 0xFFFFFFFF.toInt(),
        cardAlt = 0xFFF3F6FA.toInt(), field = 0xFFF3F6FA.toInt(), stroke = 0x26000000,
        text = 0xFF1B1B1B.toInt(), text2 = 0xFF4A4F57.toInt(),
        accent = 0xFF0E7490.toInt(), accentHover = 0xFF155E75.toInt(), accentText = 0xFF0E7490.toInt(),
        accentWeak = 0xFFD9F0F7.toInt(), onAccent = 0xFFFFFFFF.toInt(),
        ok = 0xFF107C10.toInt(), okWeak = 0xFFE6F4EA.toInt(),
        warn = 0xFF9D5D00.toInt(), warnWeak = 0xFFFFF4CE.toInt(),
        err = 0xFFC50F1F.toInt(), errWeak = 0xFFFDE7E9.toInt(),
        info = 0xFF0284C7.toInt(), violet = 0xFF7C4DDB.toInt()
    )

    var p: Palette = DARK
    var isDark = true

    private var baseFont: Typeface? = null

    /** Reads the saved theme ("dark" default) and applies window chrome. */
    fun apply(activity: Activity) {
        val pref = activity.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(KEY_THEME, "dark")
        isDark = pref != "light"
        p = if (isDark) DARK else LIGHT
        try {
            activity.window.statusBarColor = p.bg
            activity.window.navigationBarColor = p.navBg
            if (Build.VERSION.SDK_INT >= 30) {
                val c = activity.window.insetsController
                if (c != null) {
                    val mask = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS or
                        WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS
                    c.setSystemBarsAppearance(if (isDark) 0 else mask, mask)
                }
            } else {
                @Suppress("DEPRECATION")
                var flags = activity.window.decorView.systemUiVisibility
                flags = if (isDark) flags and View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR.inv()
                else flags or View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
                @Suppress("DEPRECATION")
                activity.window.decorView.systemUiVisibility = flags
            }
        } catch (_: Exception) {
        }
    }

    fun dp(ctx: Context, v: Int): Int = (v * ctx.resources.displayMetrics.density + 0.5f).toInt()

    /** Rounded surface: fill + optional 1dp stroke. */
    fun rounded(ctx: Context, fill: Int, radiusDp: Float, stroke: Int? = null, strokeDp: Float = 1f): GradientDrawable {
        val d = GradientDrawable()
        d.shape = GradientDrawable.RECTANGLE
        d.cornerRadius = dp(ctx, 0) + radiusDp * ctx.resources.displayMetrics.density
        d.setColor(fill)
        if (stroke != null) d.setStroke(dp(ctx, 0) + (strokeDp * ctx.resources.displayMetrics.density + 0.5f).toInt(), stroke)
        return d
    }

    /** Vazirmatn at the requested weight (variable font wght axis). */
    fun typeface(ctx: Context, weight: Int): Typeface {
        val base = baseFont ?: try {
            ctx.resources.getFont(R.font.vazirmatn)
        } catch (_: Exception) {
            Typeface.DEFAULT
        }.also { baseFont = it }
        if (weight == 400) return base
        return if (Build.VERSION.SDK_INT >= 28) {
            try {
                Typeface.create(base, weight, false)
            } catch (_: Exception) {
                base
            }
        } else base
    }
}
