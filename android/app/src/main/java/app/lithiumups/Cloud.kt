package app.lithiumups

import android.content.Context
import org.json.JSONObject
import org.json.JSONTokener
import java.net.HttpURLConnection
import java.net.URL

// Away from home only: reads the summary the PC uploads. Firebase first, Supabase as backup.
object Cloud {
    private const val STALE = 11 * 60L // seconds; the PC sends at least every 5 minutes
    private var cached: JSONObject? = null
    private var source = ""
    private var tried = 0L

    private fun prefs(c: Context) = c.getSharedPreferences("MainActivity", Context.MODE_PRIVATE)
    private fun age(j: JSONObject) = System.currentTimeMillis() / 1000 - j.optString("t").toLongOrNull().let { it ?: 0L }

    // Called on the home network: copies the cloud settings from the PC, so nothing is typed on the phone.
    fun learn(context: Context, ip: String, pin: String) {
        if (pin.isEmpty()) return
        try {
            val c = URL("http://$ip:8765/cloud?pin=$pin").openConnection() as HttpURLConnection
            c.connectTimeout = 2000; c.readTimeout = 2000
            val j = JSONObject(c.inputStream.bufferedReader().use { it.readText() })
            if (!j.has("key")) return
            prefs(context).edit().putString("fb", j.optString("firebase")).putString("sb", j.optString("supabase"))
                .putString("sbkey", j.optString("supabaseKey")).putString("cloudkey", j.optString("key")).apply()
        } catch (e: Exception) {}
    }

    // Returns null when there is no recent reading. Uses the network at most once per maxAge seconds.
    @Synchronized fun get(context: Context, maxAge: Long): JSONObject? {
        val now = System.currentTimeMillis()
        if (now - tried >= maxAge * 1000) {
            tried = now
            val p = prefs(context)
            val key = p.getString("cloudkey", "") ?: ""
            val fb = (p.getString("fb", "") ?: "").trimEnd('/')
            val sb = (p.getString("sb", "") ?: "").trimEnd('/')
            val sbKey = p.getString("sbkey", "") ?: ""
            var best = if (fb.isEmpty() || key.isEmpty()) null else read("$fb/ups/$key.json", null, "")
            var from = "Firebase"
            if ((best == null || age(best) > STALE) && sb.isNotEmpty() && sbKey.isNotEmpty() && key.isNotEmpty()) {
                val other = read("$sb/rest/v1/rpc/get_ups", JSONObject().put("p_k", key).toString(), sbKey)
                if (other != null && (best == null || age(other) < age(best))) { best = other; from = "Supabase" }
            }
            if (best != null) { cached = best; source = from }
        }
        return cached?.takeIf { age(it) <= STALE }
    }

    fun note(j: JSONObject) = "Cloud: $source, ${maxOf(0L, age(j) / 60)} min ago"

    private fun read(url: String, body: String?, apiKey: String): JSONObject? = try {
        val c = URL(url).openConnection() as HttpURLConnection
        c.connectTimeout = 5000; c.readTimeout = 5000
        if (body != null) {
            c.requestMethod = "POST"; c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json")
            c.setRequestProperty("apikey", apiKey)
            if (apiKey.startsWith("eyJ")) c.setRequestProperty("Authorization", "Bearer $apiKey")
            c.outputStream.use { it.write(body.toByteArray()) }
        }
        // Both services return the record as one JSON string. The stream is not disconnected, so it can be reused.
        val value = JSONTokener(c.inputStream.bufferedReader().use { it.readText() }).nextValue()
        if (value is String) JSONObject(value) else null
    } catch (e: Exception) { null }
}
