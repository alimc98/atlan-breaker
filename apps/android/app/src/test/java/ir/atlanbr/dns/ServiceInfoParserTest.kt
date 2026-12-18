package ir.atlanbr.dns

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDate

class ServiceInfoParserTest {

    private val today = LocalDate.of(2026, 12, 15)

    private val portalLimited =
        "<html><body><div class=\"stat\"><span>مصرف این دوره</span><b>42%</b><i>از 50.0 GB</i></div>" +
            "<div class=\"stat\"><span>ترافیک باقی‌مانده</span><b class=\"ok-t\">29.1 GB</b><i>دانلود 15.5 GB · آپلود 5.5 GB</i></div>" +
            "<div class=\"stat\"><span>درخواست DNS امروز</span><b>33%</b><i>5000 درخواست در روز</i></div>" +
            "<div class=\"badge on\">اشتراک فعال</div>" +
            "<table><tr><td>تاریخ انقضا</td><td class=\"mono\">2027-03-01</td></tr>" +
            "<tr><td>سهمیه کل</td><td class=\"mono\">50.0 GB</td></tr></table>" +
            "<p class=\"muted\">5000 درخواست در روز</p><p class=\"muted\">1650 درخواست امروز، 3350 باقی‌مانده</p>" +
            "</body></html>"

    private val portalUnlimited =
        "<div class=\"stat\"><span>ترافیک باقی‌مانده</span><b class=\"ok-t\">بدون محدودیت</b><i>دانلود 1.2 GB · آپلود 300.0 MB</i></div>" +
            "<table><tr><td>تاریخ انقضا</td><td class=\"mono\">بدون پایان</td></tr></table>" +
            "<p class=\"muted\">بدون محدودیت</p><p class=\"muted\">امروز هنوز درخواستی ثبت نشده (5000 مجاز)</p>"

    private val portalRequestsOnly =
        "<div class=\"stat\"><span>ترافیک باقی‌مانده</span><b>بدون محدودیت</b></div>" +
            "<div class=\"stat\"><span>درخواست DNS امروز</span><b>10%</b><i>2000 درخواست در روز</i></div>" +
            "<p class=\"muted\">200 درخواست امروز، 1800 باقی‌مانده</p>" +
            "<div class=\"badge off\">غیرفعال یا تمام‌شده</div>" +
            "<table><tr><td>تاریخ انقضا</td><td>بدون پایان</td></tr></table>"

    @Test
    fun limitedPlanParsesEveryField() {
        val si = ServiceInfoParser.parsePortal(portalLimited, today)
        assertTrue(si.hasData)
        assertFalse(si.blocked)
        assertTrue(si.volumeLimited)
        assertEquals((29.1 * 1073741824.0).toLong(), si.remainingBytes)
        assertEquals((50.0 * 1073741824.0).toLong(), si.limitBytes)
        assertEquals(42, si.volumeUsedPct)
        assertTrue(si.hasDownUp)
        assertEquals((15.5 * 1073741824.0).toLong(), si.downBytes)
        assertEquals((5.5 * 1073741824.0).toLong(), si.upBytes)
        assertTrue(si.requestsLimited)
        assertEquals(5000L, si.dailyReqLimit)
        assertTrue(si.hasReqToday)
        assertEquals(1650L, si.usedReqToday)
        assertEquals(3350L, si.remainingReqToday)
        assertEquals(33, si.reqUsedPct)
        assertEquals("2027-03-01", si.expiresText)
        assertEquals(LocalDate.of(2027, 3, 1), si.expiresDay)
        assertEquals(76, si.daysLeft)
    }

    @Test
    fun unlimitedPlan() {
        val si = ServiceInfoParser.parsePortal(portalUnlimited, today)
        assertTrue(si.hasData)
        assertFalse(si.volumeLimited)
        assertNull(si.expiresDay)
        assertNull(si.daysLeft)
        assertTrue(si.hasDownUp)
        assertEquals((300.0 * 1048576.0).toLong(), si.upBytes)
        assertTrue(si.hasReqToday)
        assertEquals(5000L, si.remainingReqToday)
    }

    @Test
    fun requestsOnlyBlockedPlan() {
        val si = ServiceInfoParser.parsePortal(portalRequestsOnly, today)
        assertTrue(si.hasData)
        assertTrue(si.blocked)
        assertFalse(si.volumeLimited)
        assertTrue(si.requestsLimited)
        assertEquals(2000L, si.dailyReqLimit)
        assertTrue(si.hasReqToday)
        assertEquals(1800L, si.remainingReqToday)
        assertEquals(200L, si.usedReqToday)
    }

    @Test
    fun nonPortalPagesHaveNoData() {
        assertFalse(ServiceInfoParser.parsePortal("<html><body>پیدا نشد این لینک معتبر نیست</body></html>", today).hasData)
        assertFalse(ServiceInfoParser.parsePortal(null, today).hasData)
        assertFalse(ServiceInfoParser.parsePortal("", today).hasData)
    }
}
