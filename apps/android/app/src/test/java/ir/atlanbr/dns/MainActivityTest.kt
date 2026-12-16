package ir.atlanbr.dns

import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.TextView
import org.junit.Assert.assertEquals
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
        if (root is TextView) out.add(root.text?.toString() ?: "")
        if (root is ViewGroup) for (i in 0 until root.childCount) collectTexts(root.getChildAt(i), out)
    }

    private fun findButton(root: View, label: String): Button {
        if (root is Button && root.text?.toString() == label) return root
        if (root is ViewGroup) for (i in 0 until root.childCount) {
            val found = findButtonQuiet(root.getChildAt(i), label)
            if (found != null) return found
        }
        fail("button not found: $label")
        throw AssertionError()
    }

    private fun findButtonQuiet(root: View, label: String): Button? {
        if (root is Button && root.text?.toString() == label) return root
        if (root is ViewGroup) for (i in 0 until root.childCount) {
            val found = findButtonQuiet(root.getChildAt(i), label)
            if (found != null) return found
        }
        return null
    }

    private fun findEditText(root: View): EditText {
        if (root is EditText) return root
        if (root is ViewGroup) for (i in 0 until root.childCount) {
            val found = findEditTextQuiet(root.getChildAt(i))
            if (found != null) return found
        }
        fail("EditText not found")
        throw AssertionError()
    }

    private fun findEditTextQuiet(root: View): EditText? {
        if (root is EditText) return root
        if (root is ViewGroup) for (i in 0 until root.childCount) {
            val found = findEditTextQuiet(root.getChildAt(i))
            if (found != null) return found
        }
        return null
    }

    @Test
    fun activityShowsAtlanBrandingAndServerIpWithoutPlusHost() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val root = activity.findViewById<View>(android.R.id.content)
        val texts = mutableListOf<String>()
        collectTexts(root, texts)
        assertTrue("title missing: $texts", texts.contains("DNS آتلان"))
        assertTrue("server ip missing: $texts", texts.any { it.contains(DnsVpnService.SERVER_IP) })
        assertTrue("plus host leaked: $texts", texts.none { it.contains("plus.atlanbr.ir") })
        assertTrue("atls typo leaked: $texts", texts.none { it.contains("اطلس") })
        controller.pause().stop().destroy()
    }

    @Test
    fun emptyTokenShowsToastAndDoesNotRegister() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val root = activity.findViewById<View>(android.R.id.content)
        findEditText(root).setText("")
        findButton(root, "ثبت IP فعلی").performClick()
        val toast = org.robolectric.shadows.ShadowToast.getTextOfLatestToast()
        assertEquals("توکن را اول بگذارید.", toast)
        controller.pause().stop().destroy()
    }

    @Test
    fun vpnButtonEitherStartsServiceOrAsksPermission() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val root = activity.findViewById<View>(android.R.id.content)
        findButton(root, "روشن کردن DNS آتلان").performClick()
        val shadowApp = Shadows.shadowOf(activity.application)
        val startedService = shadowApp.nextStartedService
        val startedActivity = shadowApp.peekNextStartedActivity()
        val startedForResult = try {
            activity.javaClass.getDeclaredMethod("getStartedActivityForResult")
            true
        } catch (_: Exception) { false }
        // Robolectric: VpnService.prepare may return an intent (permission
        // flow via startActivityForResult) or null (direct service start).
        // Either path must be taken without crashing the activity.
        val servicePath = startedService != null &&
            startedService.component?.className == DnsVpnService::class.java.name
        val activityPath = startedActivity != null || startedForResult
        assertTrue(
            "expected service or permission intent, service=$startedService activity=$startedActivity",
            servicePath || activityPath
        )
        assertNotNull("root view", root)
        controller.pause().stop().destroy()
    }

    @Test
    fun turnOffButtonDoesNotCrash() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val root = activity.findViewById<View>(android.R.id.content)
        findButton(root, "خاموش کردن").performClick()
        val texts = mutableListOf<String>()
        collectTexts(root, texts)
        assertTrue(texts.any { it.contains("خاموش") })
        controller.pause().stop().destroy()
    }
}
