package app.lithiumups

import android.content.Context
import org.json.JSONObject
import org.json.JSONTokener
import java.net.HttpURLConnection
import java.net.URL

// Away from home only: reads the summary the PC uploads to the signed-in account.
object Cloud {
    private const val STALE = 11 * 60L // seconds; the PC sends at least every 5 minutes
    private var cached: JSONObject? = null
    private var tried = 0L

    private fun prefs(c: Context) = c.getSharedPreferences("MainActivity", Context.MODE_PRIVATE)
    private fun age(j: JSONObject) = System.currentTimeMillis() / 1000 - j.optString("t").toLongOrNull().let { it ?: 0L }

    private const val KEY = "AIzaSyBPt97Sl7ypiNQCH5IQKKZRrNl6hOiWFrw" // the project's Web API key (public), same as CloudConfig.ApiKey
    private const val DB = "https://lithiumups-3f674-default-rtdb.europe-west1.firebasedatabase.app"
    const val WEB_CLIENT_ID = "712548168476-s9ee1tbi8bhhod6jg0lenke6454bkd5s.apps.googleusercontent.com"
    private var token = ""
    private var expires = 0L

    // Call off the UI thread. Returns "" on success, otherwise the error.
    fun signIn(context: Context, email: String, password: String): String = try {
        val body = JSONObject().put("email", email).put("password", password).put("returnSecureToken", true)
        val j = post("https://identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=$KEY", "application/json", body.toString())
        if (j.has("error")) j.getJSONObject("error").optString("message") else {
            forget()
            prefs(context).edit().putString("uid", j.getString("localId")).putString("refresh", j.getString("refreshToken")).apply()
            ""
        }
    } catch (e: Exception) { "Connection failed" }

    // Call off the UI thread with the ID token from the Google account picker.
    fun signInGoogle(context: Context, idToken: String): String = try {
        val body = JSONObject().put("postBody", "id_token=$idToken&providerId=google.com")
            .put("requestUri", "http://localhost").put("returnSecureToken", true)
        val j = post("https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key=$KEY", "application/json", body.toString())
        forget()
        prefs(context).edit().putString("uid", j.getString("localId")).putString("refresh", j.getString("refreshToken"))
            .putString("email", j.optString("email")).apply()
        ""
    } catch (e: Exception) { "Google sign-in failed" }

    fun signOut(context: Context) {
        forget()
        prefs(context).edit().remove("uid").remove("refresh").remove("pin").apply()
    }

    @Synchronized private fun forget() { token = ""; cached = null; tried = 0 }

    private fun post(url: String, type: String, body: String): JSONObject {
        val c = URL(url).openConnection() as HttpURLConnection
        c.connectTimeout = 5000; c.readTimeout = 5000
        c.requestMethod = "POST"; c.doOutput = true
        c.setRequestProperty("Content-Type", type)
        c.outputStream.use { it.write(body.toByteArray()) }
        val stream = if (c.responseCode < 400) c.inputStream else c.errorStream
        return JSONObject(stream.bufferedReader().use { it.readText() })
    }

    // Returns null when there is no recent reading. Uses the network at most once per maxAge seconds.
    @Synchronized fun get(context: Context, maxAge: Long): JSONObject? {
        val now = System.currentTimeMillis()
        val p = prefs(context)
        val uid = p.getString("uid", "") ?: ""
        if (uid.isNotEmpty() && now - tried >= maxAge * 1000) {
            tried = now
            try {
                if (token.isEmpty() || now >= expires) {
                    val refresh = java.net.URLEncoder.encode(p.getString("refresh", ""), "UTF-8")
                    token = post("https://securetoken.googleapis.com/v1/token?key=$KEY", "application/x-www-form-urlencoded",
                        "grant_type=refresh_token&refresh_token=$refresh").getString("id_token")
                    expires = now + 50 * 60_000
                }
                val c = URL("$DB/users/$uid.json?auth=$token").openConnection() as HttpURLConnection
                c.connectTimeout = 5000; c.readTimeout = 5000
                // The record is one JSON string.
                val value = JSONTokener(c.inputStream.bufferedReader().use { it.readText() }).nextValue()
                if (value is String) {
                    val record = JSONObject(value)
                    cached = record
                    // The PC's control key, readable only by the signed-in owner.
                    record.optString("pin").takeIf { it.isNotEmpty() }?.let { p.edit().putString("pin", it).apply() }
                }
            } catch (e: Exception) { }
        }
        return cached?.takeIf { age(it) <= STALE }
    }

    // Why there is nothing to show away from home.
    fun problem(c: Context) =
        if (prefs(c).getString("uid", "").isNullOrEmpty()) "Cloud: not signed in" else "Cloud: no recent reading"

    fun note(j: JSONObject) = "Cloud: Firebase, ${maxOf(0L, age(j) / 60)} min ago"
}
