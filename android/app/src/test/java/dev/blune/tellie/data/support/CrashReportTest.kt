package dev.blune.tellie.data.support

import android.app.Activity
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import android.view.View
import android.view.ViewGroup
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import java.io.File

/** #69: a crash while starting is caught, shown on the next start, and Open anyway clears it. */
@RunWith(RobolectricTestRunner::class)
class CrashReportTest {
    @Test fun aStartupCrashIsShownOnceThenTheAppOpens() {
        val a = Robolectric.buildActivity(Activity::class.java).setup().get()
        assertFalse(CrashReport.showIfPending(a) {})
        CrashReport.install(a)
        runCatching { Thread.getDefaultUncaughtExceptionHandler()!!.uncaughtException(Thread.currentThread(), IllegalStateException("boom")) }
        val saved = File(a.filesDir, "startup-crash.txt")
        assertTrue(saved.readText().contains("boom"))
        var opened = false
        assertTrue(CrashReport.showIfPending(a) { opened = true })
        val buttons = (a.findViewById<android.view.ViewGroup>(android.R.id.content).getChildAt(0) as LinearLayout).getChildAt(1) as LinearLayout
        (buttons.getChildAt(1) as Button).performClick()
        assertTrue(opened)
        assertFalse(saved.exists())
    }

    /** A remote's focus that reaches the error text can't get back to the buttons: nothing but they may take it for itself. */
    @Test fun theErrorTextDoesNotHoldTheRemotesFocus() {
        val a = Robolectric.buildActivity(Activity::class.java).setup().get()
        File(a.filesDir, "startup-crash.txt").writeText("java.lang.RuntimeException\n\tat a.b(C.kt:1)")
        assertTrue(CrashReport.showIfPending(a) {})
        fun all(v: View): List<View> = listOf(v) + if (v is ViewGroup) (0 until v.childCount).flatMap { all(v.getChildAt(it)) } else emptyList()
        val views = all(a.findViewById(android.R.id.content))
        assertEquals(2, views.count { it is Button })
        assertFalse(views.any { it is TextView && it !is Button && it.isFocusable })
    }
}
