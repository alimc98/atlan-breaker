package ir.atlanbr.dns

import android.content.Context
import android.content.SharedPreferences
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * In-app event log shown on the Log tab. Kept as one newline-separated string
 * in prefs key "log" (capped at MAX lines). Every method is synchronized:
 * events arrive from the main thread and from the tunnel's worker threads.
 */
object AppLog {

    private const val PREFS = "atlan"
    private const val KEY = "log"
    private const val MAX = 200
    private val stamp = SimpleDateFormat("HH:mm:ss", Locale.US)

    @Synchronized
    fun log(context: Context, message: String) {
        try {
            val prefs = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            val list = (prefs.getString(KEY, "") ?: "").split('\n').filter { it.isNotEmpty() }.toMutableList()
            val line = stamp.format(Date()) + "  " + message.replace('\n', ' ')
            list.add(line)
            while (list.size > MAX) list.removeAt(0)
            prefs.edit().putString(KEY, list.joinToString("\n")).apply()
        } catch (_: Exception) {
        }
    }

    fun lines(context: Context): List<String> {
        try {
            val prefs = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            return linesOf(prefs)
        } catch (_: Exception) {
            return emptyList()
        }
    }

    @Synchronized
    fun clear(context: Context) {
        try {
            context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
                .edit().putString(KEY, "").apply()
        } catch (_: Exception) {
        }
    }

    private fun linesOf(prefs: SharedPreferences): List<String> {
        val raw = prefs.getString(KEY, "") ?: ""
        if (raw.isEmpty()) return emptyList()
        return raw.split('\n').filter { it.isNotEmpty() }
    }
}
