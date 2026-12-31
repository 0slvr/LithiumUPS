package app.lithiumups

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

// Restarts monitoring after a reboot or app update, only if the user left it ON.
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_BOOT_COMPLETED && intent.action != Intent.ACTION_MY_PACKAGE_REPLACED) return
        if (!context.getSharedPreferences("MainActivity", Context.MODE_PRIVATE).getBoolean("monitor", false)) return
        try { context.startForegroundService(Intent(context, AlertService::class.java)) } catch (e: Exception) {}
    }
}
