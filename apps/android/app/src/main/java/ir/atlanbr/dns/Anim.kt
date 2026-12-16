package ir.atlanbr.dns

import android.content.Context
import android.provider.Settings
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.animation.DecelerateInterpolator
import android.widget.ScrollView
import android.widget.TextView

/**
 * Small animation helpers for the shell. Every animation checks the system
 * animator-duration scale first, so users who turned animations off (or a
 * Robolectric run, where views should stay put) get plain state changes.
 */
object Anim {

    private const val TAG_PULSE = "atlan-pulse"

    fun enabled(ctx: Context): Boolean = try {
        Settings.Global.getFloat(ctx.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) > 0.01f
    } catch (_: Exception) {
        true
    }

    /** Tactile press feedback: quick scale down on touch, spring back. */
    fun press(view: View) {
        view.setOnTouchListener { v, e ->
            if (!enabled(v.context)) return@setOnTouchListener false
            when (e.actionMasked) {
                MotionEvent.ACTION_DOWN -> v.animate().scaleX(0.96f).scaleY(0.96f).setDuration(70).start()
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL ->
                    v.animate().scaleX(1f).scaleY(1f).setDuration(130).setInterpolator(DecelerateInterpolator()).start()
            }
            false // keep normal click handling
        }
    }

    /** Fade + rise for a page or a step container. */
    fun fadeUp(view: View, delayMs: Long = 0) {
        if (!enabled(view.context)) return
        view.alpha = 0f
        view.translationY = Theme.dp(view.context, 14).toFloat()
        view.animate().alpha(1f).translationY(0f).setStartDelay(delayMs).setDuration(230)
            .setInterpolator(DecelerateInterpolator()).start()
    }

    /** The content column of a page: a ScrollView's child, or the view itself. */
    private fun contentColumn(root: View): ViewGroup? {
        if (root is ScrollView) return root.getChildAt(0) as? ViewGroup
        return root as? ViewGroup
    }

    /** Staggered fade + rise for the children of a page's main column. */
    fun stagger(root: View) {
        if (!enabled(root.context)) return
        val col = contentColumn(root) ?: return
        var i = 0
        for (n in 0 until col.childCount) {
            val child = col.getChildAt(n)
            if (child.visibility != View.VISIBLE) continue
            fadeUp(child, i * 36L)
            i++
        }
    }

    /** Tab change: fade + small rise. */
    fun pageIn(page: View) {
        if (!enabled(page.context)) return
        page.animate().cancel()
        page.alpha = 0f
        page.translationY = Theme.dp(page.context, 10).toFloat()
        page.animate().alpha(1f).translationY(0f).setDuration(190)
            .setInterpolator(DecelerateInterpolator()).start()
    }

    /** Subtle text change: sets the text immediately, flashes the alpha when
     *  the value actually changed (dynamic status lines). */
    fun setAnimated(tv: TextView, text: String) {
        if (tv.text?.toString() == text) return
        tv.text = text
        if (!enabled(tv.context)) return
        tv.animate().cancel()
        tv.alpha = 0.4f
        tv.animate().alpha(1f).setDuration(190).start()
    }

    /** Soft breathing glow for the on-status dot. */
    fun pulse(dot: View, on: Boolean) {
        if (!on || !enabled(dot.context)) {
            if (dot.tag == TAG_PULSE) {
                dot.animate().cancel()
                dot.alpha = 1f
                dot.tag = null
            }
            return
        }
        if (dot.tag == TAG_PULSE) return
        dot.animate().cancel()
        dot.alpha = 1f
        dot.tag = TAG_PULSE
        dot.animate().alpha(0.3f).setDuration(850).setStartDelay(200)
            .withEndAction {
                if (dot.tag == TAG_PULSE) {
                    dot.animate().alpha(1f).setDuration(850).setStartDelay(100)
                        .withEndAction {
                            if (dot.tag == TAG_PULSE) {
                                dot.tag = null
                                pulse(dot, true)
                            }
                        }.start()
                }
            }.start()
    }

    /** Spin a view forever (onboarding "verifying" mark). */
    fun spin(view: View) {
        if (!enabled(view.context)) return
        view.animate().rotation(360f).setDuration(900)
            .setInterpolator(android.view.animation.LinearInterpolator())
            .withEndAction {
                view.rotation = 0f
                spin(view)
            }.start()
    }
}
