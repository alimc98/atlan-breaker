package ir.atlanbr.dns

import android.content.Context
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.TextView
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class MainActivityTest {

    private val seededToken = "abcd1234efgh"

    private fun seedToken(token: String = seededToken) {
        RuntimeEnvironment.getApplication().getSharedPreferences("atlan", Context.MODE_PRIVATE)
            .edit().putString("token", token).commit()
    }

    /** Builds the activity as an existing user (token saved -> shell). */
    private fun buildShell(): org.robolectric.android.controller.ActivityController<MainActivity> {
        seedToken()
        return Robolectric.buildActivity(MainActivity::class.java).setup()
    }

    private fun collectTexts(root: View, out: MutableList<String>) {
        if (root.visibility != View.VISIBLE) return
        if (root is TextView) {
            val t = root.text?.toString() ?: ""
            if (t.isNotEmpty()) out.add(t)
        }
        if (root is ViewGroup) for (i in 0 until root.childCount) collectTexts(root.getChildAt(i), out)
    }

    private fun allTexts(activity: MainActivity): List<String> {
        val root = activity.findViewById<View>(android.R.id.content)
        val out = mutableListOf<String>()
        collectTexts(root, out)
        return out
    }

    /** Finds the click target for a text label: the TextView itself when it is
     *  clickable, or its nearest clickable ancestor (bottom-nav items are
     *  clickable rows containing an icon and a non-clickable label). */
    private fun findClickTarget(node: View, label: String, clickableAncestor: View? = null): View? {
        if (node.visibility != View.VISIBLE) return null
        val target = if (node.isClickable) node else clickableAncestor
        if (node is TextView && node.text?.toString() == label && target != null) return target
        if (node is ViewGroup) for (i in 0 until node.childCount) {
            val f = findClickTarget(node.getChildAt(i), label, target)
            if (f != null) return f
        }
        return null
    }

    private fun clickText(activity: MainActivity, label: String) {
        val root = activity.findViewById<View>(android.R.id.content)
        val v = findClickTarget(root, label)
        if (v == null) {
            fail("clickable text not found: $label")
            return
        }
        v.performClick()
    }

    /** Finds a clickable view by contentDescription (icon-only nav item). */
    private fun findClickTargetDesc(node: View, desc: String): View? {
        if (node.visibility != View.VISIBLE) return null
        if (node.contentDescription?.toString() == desc && node.isClickable) return node
        if (node is ViewGroup) for (i in 0 until node.childCount) {
            val f = findClickTargetDesc(node.getChildAt(i), desc)
            if (f != null) return f
        }
        return null
    }

    private fun clickDesc(activity: MainActivity, desc: String) {
        val root = activity.findViewById<View>(android.R.id.content)
        val v = findClickTargetDesc(root, desc)
        if (v == null) {
            fail("clickable contentDescription not found: $desc")
            return
        }
        v.performClick()
    }

    private fun findEditText(root: View): EditText? {
        if (root.visibility != View.VISIBLE) return null
        if (root is EditText) return root
        if (root is ViewGroup) for (i in 0 until root.childCount) {
            val f = findEditText(root.getChildAt(i))
            if (f != null) return f
        }
        return null
    }

    // ---- onboarding gate ----

    @Test
    fun freshInstallShowsOnboardingBeforeShell() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        var texts = allTexts(activity)
        assertTrue("welcome title missing: $texts", texts.contains("به Atlan Breaker خوش آمدید"))
        assertTrue("add-account CTA missing: $texts", texts.contains("افزودن حساب کاربری"))
        assertTrue("quit missing: $texts", texts.contains("خروج"))
        assertTrue("shell leaked before onboarding: $texts", texts.none { it == "داشبورد" || it == "روشن کردن" })

        // welcome -> link step
        clickText(activity, "افزودن حساب کاربری")
        texts = allTexts(activity)
        assertTrue("link step title missing: $texts", texts.contains("حساب خود را وصل کنید"))
        assertTrue("verify button missing: $texts", texts.contains("بررسی و ورود"))
        val field = findEditText(activity.findViewById(android.R.id.content))
        assertNotNull("link field missing", field)

        // empty submit -> inline invalid error, still on link step (no network)
        clickText(activity, "بررسی و ورود")
        texts = allTexts(activity)
        assertTrue("invalid link error missing: $texts", texts.contains("این لینک معتبر نیست. لینک پنل یا توکن را وارد کنید."))
        assertEquals(0, activity.currentTab)

        // back -> welcome again
        clickText(activity, "بازگشت")
        texts = allTexts(activity)
        assertTrue("back to welcome failed: $texts", texts.contains("به Atlan Breaker خوش آمدید"))
        assertFalse(activity.working)
        controller.pause().stop().destroy()
    }

    @Test
    fun addingAccountFromShellOpensGateAndBackReturns() {
        val controller = buildShell()
        val activity = controller.get()
        assertTrue(allTexts(activity).contains("DNS غیرفعال است"))

        activity.removeToken()
        var texts = allTexts(activity)
        assertTrue("empty account message missing: $texts", texts.any { it.contains("حسابی ثبت نشده") })
        assertTrue("add account button missing: $texts", texts.contains("افزودن حساب"))

        clickText(activity, "افزودن حساب")
        texts = allTexts(activity)
        assertTrue("gate link step missing: $texts", texts.contains("حساب خود را وصل کنید"))

        clickText(activity, "بازگشت")
        texts = allTexts(activity)
        assertTrue("should return to shell dashboard: $texts", texts.contains("DNS غیرفعال است"))
        assertTrue("tabs back: $texts", texts.contains("داشبورد"))
        controller.pause().stop().destroy()
    }

    // ---- shell ----

    @Test
    fun shellShowsBrandingTabsAndNoPlusHost() {
        val controller = buildShell()
        val activity = controller.get()
        val texts = allTexts(activity)
        assertTrue("brand missing: $texts", texts.contains("Atlan Breaker"))
        assertTrue("server ip missing: $texts", texts.any { it.contains(DnsVpnService.SERVER_IP) })
        assertTrue("plus host leaked: $texts", texts.none { it.contains("plus.atlanbr.ir") })
        assertTrue("atls typo leaked: $texts", texts.none { it.contains("اطلس") })
        for (tab in listOf("داشبورد", "تنظیمات", "لاگ")) {
            assertTrue("tab label missing $tab: $texts", texts.contains(tab))
        }
        // every nav tab, including connection, has an icon and a visible label
        val root = activity.findViewById<View>(android.R.id.content)
        assertNotNull("connection nav item missing", findClickTargetDesc(root, "اتصال"))
        assertTrue("connection label missing from nav: $texts", texts.contains("اتصال"))

        assertEquals(0, activity.currentTab)
        assertTrue("hero headline missing: $texts", texts.contains("DNS غیرفعال است"))
        assertTrue("power button missing: $texts", texts.contains("روشن کردن"))
        controller.pause().stop().destroy()
    }

    @Test
    fun tabsSwitchPagesAndPersist() {
        val controller = buildShell()
        val activity = controller.get()
        clickDesc(activity, "اتصال")
        assertEquals(1, activity.currentTab)
        val connTexts = allTexts(activity)
        assertTrue("connection rows missing: $connTexts", connTexts.contains("وضعیت تونل"))
        assertTrue("doH row missing: $connTexts", connTexts.contains("پشتیبان DoH"))
        assertTrue("private dns block missing: $connTexts", connTexts.contains("DNS خصوصی دستگاه"))
        assertTrue("dashboard hidden when on connection tab: $connTexts", connTexts.none { it == "DNS غیرفعال است" })
        assertEquals(1, activity.prefs.getInt("tab", 0))

        clickText(activity, "تنظیمات")
        assertEquals(2, activity.currentTab)
        val setTexts = allTexts(activity)
        assertTrue("settings rows missing: $setTexts", setTexts.contains("زبان") && setTexts.contains("پوسته"))

        clickText(activity, "لاگ")
        assertEquals(3, activity.currentTab)
        val logTexts = allTexts(activity)
        assertTrue("log empty/entries missing: $logTexts", logTexts.contains("پاک کردن"))

        clickText(activity, "داشبورد")
        assertEquals(0, activity.currentTab)
        assertEquals(0, activity.prefs.getInt("tab", 0))
        controller.pause().stop().destroy()
    }

    @Test
    fun emptyTokenShowsToastAndDoesNotRegister() {
        val controller = buildShell()
        val activity = controller.get()
        activity.removeToken()
        clickText(activity, "ثبت IP فعلی")
        val toast = org.robolectric.shadows.ShadowToast.getTextOfLatestToast()
        assertEquals("اول حسابتان را اضافه کنید.", toast)
        assertFalse(activity.working)
        controller.pause().stop().destroy()
    }

    @Test
    fun stopVpnCleansStatusAndLogs() {
        val controller = buildShell()
        val activity = controller.get()
        activity.statusKind = "on"
        activity.statusDetail = "something"
        activity.stopVpn()
        assertEquals("idle", activity.statusKind)
        assertEquals("", activity.statusDetail)
        val found = AppLog.lines(activity).any { it.endsWith("turn off pressed") }
        assertTrue("turn off not logged: ${AppLog.lines(activity)}", found)
        controller.pause().stop().destroy()
    }

    @Test
    fun invalidTokenInSettingsShowsErrorAndIsNotSaved() {
        val controller = buildShell()
        val activity = controller.get()
        clickText(activity, "تنظیمات")
        val root = activity.findViewById<View>(android.R.id.content)
        val field = findEditText(root)
        assertNotNull("token field missing", field)
        field!!.setText("not a valid token")
        clickText(activity, "ذخیره")
        val texts = allTexts(activity)
        assertTrue("invalid token message missing: $texts", texts.contains("لینک یا توکن معتبر نیست."))
        assertEquals(seededToken, activity.prefs.getString("token", ""))
        assertEquals(seededToken, activity.token)
        controller.pause().stop().destroy()
    }

    @Test
    fun languageAndThemeSwitchInPlace() {
        val controller = buildShell()
        val activity = controller.get()
        // switch to English (rebuilds the shell in place)
        clickText(activity, "تنظیمات")
        clickText(activity, "English")
        assertFalse(Strings.isFa)
        assertEquals("en", activity.prefs.getString("lang", ""))
        var texts = allTexts(activity)
        assertTrue("english shell missing: $texts", texts.contains("Dashboard") && texts.contains("Settings") && texts.contains("Appearance"))
        assertTrue("english settings title missing: $texts", texts.contains("Account"))
        // connection tab stays icon-only in English too: no "Connection" text in the nav
        assertTrue("connection label missing in English nav: $texts", texts.contains("Connection"))
        clickText(activity, "Dashboard")
        texts = allTexts(activity)
        assertTrue("english hero missing: $texts", texts.contains("DNS is off") && texts.contains("Turn on"))

        // switch to light theme (rebuilds in place, keeps English + tab)
        clickText(activity, "Settings")
        clickText(activity, "Light")
        assertFalse(Theme.isDark)
        assertEquals("light", activity.prefs.getString("theme", ""))
        texts = allTexts(activity)
        assertTrue("english persisted after theme switch: $texts", texts.contains("Account"))

        // back to FA + dark
        clickText(activity, "فارسی")
        clickText(activity, "تیره")
        assertTrue(Strings.isFa)
        assertTrue(Theme.isDark)
        assertEquals("fa", activity.prefs.getString("lang", ""))
        assertEquals("dark", activity.prefs.getString("theme", ""))
        texts = allTexts(activity)
        assertTrue("farsi shell missing: $texts", texts.contains("داشبورد") && texts.contains("تنظیمات"))
        assertTrue("farsi settings rows missing: $texts", texts.contains("حساب") && texts.contains("پوسته"))
        controller.pause().stop().destroy()
    }

    @Test
    fun logTabShowsEntriesAndClear() {
        val controller = buildShell()
        val activity = controller.get()
        AppLog.log(activity, "hello-log-line")
        activity.refreshAll()
        clickText(activity, "لاگ")
        var texts = allTexts(activity)
        assertTrue("log line missing: $texts", texts.any { it.endsWith("hello-log-line") })
        clickText(activity, "پاک کردن")
        texts = allTexts(activity)
        assertTrue("log empty text missing: $texts", texts.contains("لاگی ثبت نشده است"))
        controller.pause().stop().destroy()
    }

    @Test
    fun subscriptionParsedInfoShowsOnDashboard() {
        val controller = buildShell()
        val activity = controller.get()
        val info = ServiceInfoParser.parsePortal(
            "<div class=\"stat\"><span>مصرف این دوره</span><b>42%</b><i>از 50.0 GB</i></div>" +
                "<div class=\"stat\"><span>ترافیک باقی‌مانده</span><b>29.1 GB</b><i>دانلود 15.5 GB · آپلود 5.5 GB</i></div>" +
                "<div class=\"stat\"><span>درخواست DNS امروز</span><b>33%</b><i>5000 درخواست در روز</i></div>" +
                "<div class=\"badge on\">اشتراک فعال</div>" +
                "<table><tr><td>تاریخ انقضا</td><td>2027-03-01</td></tr></table>" +
                "<p>5000 درخواست در روز</p><p>1650 درخواست امروز، 3350 باقی‌مانده</p>",
            java.time.LocalDate.of(2026, 12, 15)
        )
        activity.serviceInfo = info
        activity.refreshAll()
        val texts = allTexts(activity)
        assertTrue("badge missing: $texts", texts.contains("اشتراک فعال"))
        assertTrue("remaining missing: $texts", texts.any { it.contains("GB") })
        assertTrue("expiry missing: $texts", texts.any { it.contains("۲۰۲۷-۰۳-۰۱") })
        assertTrue("no plus host: $texts", texts.none { it.contains("plus.atlanbr.ir") })
        controller.pause().stop().destroy()
    }

    @Test
    fun runningTunnelStateShowsOnDashboardAndConnection() {
        val controller = buildShell()
        val activity = controller.get()
        VpnStatus.running = true
        VpnStatus.transport = "doh"
        try {
            activity.statusDetail = ""
            activity.refreshAll()
            var texts = allTexts(activity)
            assertTrue("on headline missing: $texts", texts.contains("DNS فعال است"))
            assertTrue("power should offer turn off: $texts", texts.contains("خاموش کردن"))
            clickDesc(activity, "اتصال")
            texts = allTexts(activity)
            assertTrue("connection on state missing: $texts", texts.contains("DoH (HTTPS)"))
            assertTrue("tunnel on missing: $texts", texts.contains("روشن"))
        } finally {
            VpnStatus.running = false
            VpnStatus.transport = ""
            controller.pause().stop().destroy()
        }
    }

    @Test
    fun serverInfoTextSurvivesEnglishAndHasNoPlusHost() {
        val controller = buildShell()
        val activity = controller.get()
        activity.setLanguage(false)
        activity.setTab(1)
        val texts = allTexts(activity)
        assertTrue("plus host leaked in EN: $texts", texts.none { it.contains("plus.atlanbr.ir") })
        assertTrue("server ip missing in EN: $texts", texts.any { it.contains(DnsVpnService.SERVER_IP) })
        activity.setLanguage(true)
        controller.pause().stop().destroy()
    }
}
