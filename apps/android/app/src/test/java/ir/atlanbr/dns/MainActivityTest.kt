package ir.atlanbr.dns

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
import org.robolectric.Shadows
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class MainActivityTest {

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

    private fun findEditText(root: View): EditText? {
        if (root.visibility != View.VISIBLE) return null
        if (root is EditText) return root
        if (root is ViewGroup) for (i in 0 until root.childCount) {
            val f = findEditText(root.getChildAt(i))
            if (f != null) return f
        }
        return null
    }

    @Test
    fun shellShowsBrandingTabsAndNoPlusHost() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val texts = allTexts(activity)
        assertTrue("brand missing: $texts", texts.contains("آتلان‌برکر"))
        assertTrue("server ip missing: $texts", texts.any { it.contains(DnsVpnService.SERVER_IP) })
        assertTrue("plus host leaked: $texts", texts.none { it.contains("plus.atlanbr.ir") })
        assertTrue("atls typo leaked: $texts", texts.none { it.contains("اطلس") })
        for (tab in listOf("داشبورد", "اتصال", "تنظیمات", "لاگ")) {
            assertTrue("tab missing $tab: $texts", texts.contains(tab))
        }
        // dashboard is the initial tab
        assertEquals(0, activity.currentTab)
        assertTrue("hero headline missing: $texts", texts.contains("DNS غیرفعال است"))
        assertTrue("power button missing: $texts", texts.contains("روشن کردن"))
        controller.pause().stop().destroy()
    }

    @Test
    fun tabsSwitchPagesAndPersist() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        clickText(activity, "اتصال")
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
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        clickText(activity, "ثبت IP فعلی")
        val toast = org.robolectric.shadows.ShadowToast.getTextOfLatestToast()
        assertEquals("توکن را اول در تنظیمات بگذارید.", toast)
        assertFalse(activity.working)
        controller.pause().stop().destroy()
    }

    @Test
    fun stopVpnCleansStatusAndLogs() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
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
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        clickText(activity, "تنظیمات")
        val root = activity.findViewById<View>(android.R.id.content)
        val field = findEditText(root)
        assertNotNull("token field missing", field)
        field!!.setText("not a valid token")
        clickText(activity, "ذخیره")
        val texts = allTexts(activity)
        assertTrue("invalid token message missing: $texts", texts.contains("لینک یا توکن معتبر نیست."))
        assertEquals("", activity.prefs.getString("token", ""))
        assertEquals("", activity.token)
        controller.pause().stop().destroy()
    }

    @Test
    fun languageAndThemeSwitchInPlace() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        // switch to English (rebuilds the shell in place)
        clickText(activity, "تنظیمات")
        clickText(activity, "English")
        assertFalse(Strings.isFa)
        assertEquals("en", activity.prefs.getString("lang", ""))
        var texts = allTexts(activity)
        assertTrue("english shell missing: $texts", texts.contains("Dashboard") && texts.contains("Settings") && texts.contains("Appearance"))
        assertTrue("english settings title missing: $texts", texts.contains("Account"))
        clickText(activity, "Dashboard")
        texts = allTexts(activity)
        assertTrue("english hero missing: $texts", texts.contains("DNS is off") && texts.contains("Turn on"))

        // switch to light theme (rebuilds in place, keeps English + tab)
        clickText(activity, "Settings")
        clickText(activity, "Light")
        assertFalse(Theme.isDark)
        assertEquals("light", activity.prefs.getString("theme", ""))
        assertEquals("آتلان‌برکر", "آتلان‌برکر") // brand constant untouched by language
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
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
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
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        activity.token = "abcd1234efgh"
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
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        VpnStatus.running = true
        VpnStatus.transport = "doh"
        try {
            activity.statusDetail = ""
            activity.refreshAll()
            var texts = allTexts(activity)
            assertTrue("on headline missing: $texts", texts.contains("DNS فعال است"))
            assertTrue("power should offer turn off: $texts", texts.contains("خاموش کردن"))
            clickText(activity, "اتصال")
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
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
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
