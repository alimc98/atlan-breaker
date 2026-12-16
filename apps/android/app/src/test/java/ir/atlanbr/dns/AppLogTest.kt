package ir.atlanbr.dns

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class AppLogTest {

    @Test
    fun logAppendsAndCaps() {
        val ctx = RuntimeEnvironment.getApplication()
        AppLog.clear(ctx)
        AppLog.log(ctx, "first")
        AppLog.log(ctx, "second")
        val lines = AppLog.lines(ctx)
        assertEquals(2, lines.size)
        assertTrue(lines[0].endsWith("first"))
        assertTrue(lines[1].endsWith("second"))
        for (i in 0 until 210) AppLog.log(ctx, "line $i")
        assertEquals(200, AppLog.lines(ctx).size)
        AppLog.clear(ctx)
        assertEquals(0, AppLog.lines(ctx).size)
    }
}
