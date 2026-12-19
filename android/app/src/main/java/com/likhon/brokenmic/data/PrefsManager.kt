package com.likhon.brokenmic.data

import android.content.Context
import android.os.Build
import com.likhon.brokenmic.protocol.ProtocolConstants
import org.json.JSONObject
import java.util.UUID

class PrefsManager(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("brokenmic_prefs", Context.MODE_PRIVATE)

    val deviceId: String
        get() {
            var id = prefs.getString("device_id", null)
            if (id.isNullOrBlank()) {
                id = UUID.randomUUID().toString().replace("-", "").take(16)
                prefs.edit().putString("device_id", id).apply()
            }
            return id
        }

    var deviceName: String
        get() = prefs.getString("device_name", null) ?: "${Build.MANUFACTURER} ${Build.MODEL}".trim()
        set(v) = prefs.edit().putString("device_name", v.trim()).apply()

    var masterEnabled: Boolean
        get() = prefs.getBoolean("master_enabled", false)
        set(v) = prefs.edit().putBoolean("master_enabled", v).apply()

    var remoteTailscaleMode: Boolean
        get() = prefs.getBoolean("remote_tailscale_mode", true)
        set(v) = prefs.edit().putBoolean("remote_tailscale_mode", v).apply()

    var pcLanIp: String
        get() = prefs.getString("pc_lan_ip", "") ?: ""
        set(v) = prefs.edit().putString("pc_lan_ip", v.trim()).apply()

    var pcTailscaleIp: String
        get() = prefs.getString("pc_tailscale_ip", "") ?: ""
        set(v) = prefs.edit().putString("pc_tailscale_ip", v.trim()).apply()

    var pcBtMac: String
        get() = prefs.getString("pc_bt_mac", "") ?: ""
        set(v) = prefs.edit().putString("pc_bt_mac", v.trim().uppercase()).apply()

    var pcName: String
        get() = prefs.getString("pc_name", "") ?: ""
        set(v) = prefs.edit().putString("pc_name", v.trim()).apply()

    var udpPort: Int
        get() = prefs.getInt("udp_port", ProtocolConstants.DEFAULT_UDP_PORT)
        set(v) = prefs.edit().putInt("udp_port", v).apply()

    var tcpPort: Int
        get() = prefs.getInt("tcp_port", ProtocolConstants.DEFAULT_TCP_PORT)
        set(v) = prefs.edit().putInt("tcp_port", v).apply()

    var codec: String
        get() = prefs.getString("codec", "OPUS") ?: "OPUS"
        set(v) = prefs.edit().putString("codec", v).apply()

    var hardwareNoiseSuppressor: Boolean
        get() = prefs.getBoolean("hw_ns", false)
        set(v) = prefs.edit().putBoolean("hw_ns", v).apply()

    var showOverlayPill: Boolean
        get() = prefs.getBoolean("show_overlay_pill", true)
        set(v) = prefs.edit().putBoolean("show_overlay_pill", v).apply()

    var hapticFeedback: Boolean
        get() = prefs.getBoolean("haptic_feedback", true)
        set(v) = prefs.edit().putBoolean("haptic_feedback", v).apply()

    /** Cached root detection flag so rooted devices strictly keep the original LSPosed standby path. */
    var rootDetectedCached: Boolean
        get() = prefs.getBoolean("root_detected_cached", false)
        set(v) = prefs.edit().putBoolean("root_detected_cached", v).apply()

    // Appearance Studio preferences (default: Adaptive Light/Dark + bundled Clean Sans)
    var themeId: String
        get() = prefs.getString("theme_id", "system") ?: "system"
        set(v) = prefs.edit().putString("theme_id", v.ifBlank { "system" }).apply()

    var fontId: String
        get() = prefs.getString("font_id", "clean_sans") ?: "clean_sans"
        set(v) = prefs.edit().putString("font_id", v.ifBlank { "clean_sans" }).apply()

    var accentHex: String
        get() = prefs.getString("accent_hex", "") ?: ""
        set(v) = prefs.edit().putString("accent_hex", v.trim()).apply()

    fun applyPairingJson(jsonStr: String): Boolean {
        return try {
            val obj = JSONObject(jsonStr.trim())
            val lan = obj.optString("lanIp", "")
            val ts = obj.optString("tailscaleIp", "")
            val bt = obj.optString("btMac", "")
            val name = obj.optString("pcName", "")
            val udp = obj.optInt("udpPort", ProtocolConstants.DEFAULT_UDP_PORT)
            val tcp = obj.optInt("tcpPort", ProtocolConstants.DEFAULT_TCP_PORT)
            prefs.edit().apply {
                if (lan.isNotBlank()) putString("pc_lan_ip", lan)
                if (ts.isNotBlank()) putString("pc_tailscale_ip", ts)
                if (bt.isNotBlank()) putString("pc_bt_mac", bt.uppercase())
                if (name.isNotBlank()) putString("pc_name", name)
                putInt("udp_port", udp)
                putInt("tcp_port", tcp)
                apply()
            }
            true
        } catch (_: Throwable) {
            false
        }
    }
}
