package ir.atlanbr.dns

import android.content.ClipboardManager
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView

/** Tab 3: account token/link, language, theme, auto-connect, about. */
class SettingsPage(private val a: MainActivity) {

    val view: View

    private val tokenField: EditText
    private val feedback: TextView
    private val accountCaption: TextView
    private val removeBtn: TextView
    private val langFaBtn: TextView
    private val langEnBtn: TextView
    private val themeDarkBtn: TextView
    private val themeLightBtn: TextView
    private val autoSwitch: Switch

    init {
        val p = Theme.p
        val col = Ui.column(a, 16, 16)
        col.addView(Ui.text(a, Strings.tabSettings, 22f, 700, p.text), Ui.matchParams().withBottom(a, 14))

        // --- account card ---
        val acc = Ui.card(a, Strings.setAccountTitle)
        tokenField = EditText(a).apply {
            typeface = Theme.typeface(a, 400)
            setTextSize(android.util.TypedValue.COMPLEX_UNIT_SP, 14f)
            setTextColor(p.text)
            setHintTextColor(p.text2)
            hint = Strings.tokenHint
            setSingleLine(true)
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
            background = Theme.rounded(a, p.field, 12f, p.stroke)
            setPadding(Theme.dp(a, 12), Theme.dp(a, 12), Theme.dp(a, 12), Theme.dp(a, 12))
            includeFontPadding = false
            setText(a.token)
        }
        acc.inner.addView(tokenField, Ui.matchParams())

        val row = Ui.row(a)
        val pasteBtn = Ui.button(a, Strings.paste, Ui.SECONDARY, small = true) { paste() }
        val saveBtn = Ui.button(a, Strings.save, Ui.PRIMARY, small = true) { save() }
        row.addView(pasteBtn)
        val saveLp = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        saveLp.marginStart = Theme.dp(a, 8)
        row.addView(saveBtn, saveLp)
        acc.inner.addView(row, Ui.matchParams().withTop(a, 10))

        feedback = Ui.text(a, "", 12.5f, 500, p.accentText)
        feedback.visibility = View.GONE
        acc.inner.addView(feedback, Ui.matchParams().withTop(a, 8))

        accountCaption = Ui.text(a, "", 13f, 500, p.text, Gravity.START)
        acc.inner.addView(accountCaption, Ui.matchParams().withTop(a, 10))

        removeBtn = Ui.button(a, Strings.removeAccount, Ui.DANGER, small = true) { a.removeToken() }
        acc.inner.addView(removeBtn, Ui.wrapParams().withTop(a, 8))
        col.addView(acc, Ui.matchParams().withTop(a, 12))

        // --- appearance card ---
        val look = Ui.card(a, Strings.setAppearanceTitle)
        val langRow = Ui.row(a)
        langRow.addView(Ui.text(a, Strings.langLabel, 13f, 500, p.text2), LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        langFaBtn = Ui.button(a, Strings.langFa, Ui.SECONDARY, small = true) { a.setLanguage(true) }
        langEnBtn = Ui.button(a, Strings.langEn, Ui.SECONDARY, small = true) { a.setLanguage(false) }
        langRow.addView(langFaBtn)
        val lp2 = LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT)
        lp2.marginStart = Theme.dp(a, 8)
        langRow.addView(langEnBtn, lp2)
        look.inner.addView(langRow)

        val themeRow = Ui.row(a)
        themeRow.addView(Ui.text(a, Strings.themeLabel, 13f, 500, p.text2), LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        themeDarkBtn = Ui.button(a, Strings.themeDark, Ui.SECONDARY, small = true) { a.setTheme(true) }
        themeLightBtn = Ui.button(a, Strings.themeLight, Ui.SECONDARY, small = true) { a.setTheme(false) }
        themeRow.addView(themeDarkBtn)
        val lp3 = LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT)
        lp3.marginStart = Theme.dp(a, 8)
        themeRow.addView(themeLightBtn, lp3)
        look.inner.addView(themeRow, Ui.matchParams().withTop(a, 12))
        col.addView(look, Ui.matchParams().withTop(a, 12))

        // --- behavior card ---
        val beh = Ui.card(a, Strings.setBehaviorTitle)
        val autoRow = Ui.row(a)
        autoRow.addView(Ui.text(a, Strings.autoConnect, 13f, 500, p.text), LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        autoSwitch = Switch(a).apply {
            isChecked = a.prefs.getString("auto_connect", "0") == "1"
            setOnCheckedChangeListener { _, checked -> a.setAutoConnect(checked) }
        }
        autoRow.addView(autoSwitch)
        beh.inner.addView(autoRow)
        col.addView(beh, Ui.matchParams().withTop(a, 12))

        // --- about card ---
        val about = Ui.card(a, Strings.aboutTitle)
        about.inner.addView(Ui.text(a, Strings.appName, 16f, 700, p.text))
        about.inner.addView(Ui.text(a, Strings.version, 12.5f, 400, p.text2).also { it.layoutParams = Ui.matchParams().withTop(a, 4) })
        about.inner.addView(Ui.text(a, Strings.aboutBody, 13f, 400, p.text2).also { it.layoutParams = Ui.matchParams().withTop(a, 6) })
        about.inner.addView(Ui.text(a, Strings.tagline, 10f, 600, p.accentText).also {
            it.letterSpacing = 0.12f
            it.layoutParams = Ui.matchParams().withTop(a, 8)
        })
        col.addView(about, Ui.matchParams().withTop(a, 12))

        view = ScrollView(a).apply {
            isFillViewport = true
            addView(col)
            layoutParams = ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        }
    }

    private fun setFeedback(text: String, error: Boolean) {
        if (text.isEmpty()) {
            feedback.visibility = View.GONE
            return
        }
        feedback.visibility = View.VISIBLE
        feedback.text = text
        feedback.setTextColor(if (error) Theme.p.err else Theme.p.ok)
    }

    private fun paste() {
        val text = try {
            val cm = a.getSystemService(ClipboardManager::class.java)
            val clip = cm?.primaryClip
            if (clip != null && clip.itemCount > 0) clip.getItemAt(0).coerceToText(a)?.toString() else null
        } catch (_: Exception) {
            null
        }
        if (text.isNullOrBlank()) {
            setFeedback(Strings.clipboardEmpty, true)
            return
        }
        tokenField.setText(text.trim())
        tokenField.setSelection(tokenField.text.length)
        setFeedback("", false)
    }

    private fun save() {
        val tok = TokenParser.parseToken(tokenField.text?.toString() ?: "")
        if (tok == null || tok.length < 8) {
            setFeedback(Strings.invalidToken, true)
            return
        }
        // Show the stored token instead of the raw pasted link.
        tokenField.setText(tok)
        tokenField.setSelection(tokenField.text.length)
        a.saveToken(tok)
        setFeedback(Strings.savedOk, false)
    }

    private fun styleSegment(btn: TextView, selected: Boolean) {
        val p = Theme.p
        btn.background = Theme.rounded(a, if (selected) p.accentWeak else p.cardAlt, 10f, if (selected) p.accent else p.stroke)
        btn.setTextColor(if (selected) p.accentText else p.text2)
        btn.typeface = Theme.typeface(a, if (selected) 700 else 500)
    }

    fun refresh() {
        val has = a.token.length >= 8
        accountCaption.text = if (has) Strings.accountLinked + ": " + Fmt.maskToken(a.token) else Strings.noAccount
        removeBtn.visibility = if (has) View.VISIBLE else View.GONE

        styleSegment(langFaBtn, Strings.isFa)
        styleSegment(langEnBtn, !Strings.isFa)
        styleSegment(themeDarkBtn, Theme.isDark)
        styleSegment(themeLightBtn, !Theme.isDark)

        val auto = a.prefs.getString("auto_connect", "0") == "1"
        if (autoSwitch.isChecked != auto) autoSwitch.isChecked = auto
    }
}
