package com.likhon.brokenmic.root

import java.io.BufferedReader
import java.io.InputStreamReader

object RootHelper {
    data class RootResult(val ok: Boolean, val output: String)

    fun isRootAvailable(): Boolean {
        val r = runSu("id")
        return r.ok && r.output.contains("uid=0")
    }

    /**
     * Applies KernelSU root optimizations for Android 16 / OxygenOS 16:
     * - Whitelists BrokenMic from Doze & aggressive OEM background freezer (OPlus Athena/Hans)
     * - Grants runtime permissions (RECORD_AUDIO, BLUETOOTH_*, POST_NOTIFICATIONS, READ_PHONE_STATE)
     * - Allows SYSTEM_ALERT_WINDOW so the floating live pill works with zero manual hunting
     */
    fun applyRootOptimizations(packageName: String): RootResult {
        val cmds = listOf(
            "dumpsys deviceidle whitelist +$packageName",
            "cmd appops set $packageName RUN_IN_BACKGROUND allow",
            "cmd appops set $packageName RUN_ANY_IN_BACKGROUND allow",
            "cmd appops set $packageName SYSTEM_ALERT_WINDOW allow",
            "cmd appops set $packageName RECORD_AUDIO allow",
            "cmd appops set --uid $packageName RECORD_AUDIO allow",
            "cmd appops set $packageName WAKE_LOCK allow",
            "cmd appops set --uid $packageName WAKE_LOCK allow",
            "am set-standby-bucket $packageName active",
            "if [ -f /data/oplus/os/battery/allow_prohibit_app.xml ] && ! grep -q '$packageName' /data/oplus/os/battery/allow_prohibit_app.xml; then sed -i 's|</gs>|<allow>$packageName</allow></gs>|' /data/oplus/os/battery/allow_prohibit_app.xml; fi",
            "for f in /data/oplus/os/battery/not_restrict.xml /data/oplus/os/battery/notify_whitelist.xml /data/oplus/os/battery/startinfo_white.xml; do if [ -f \"\$f\" ] && ! grep -q '$packageName' \"\$f\"; then sed -i 's|</gs>|<p att=\"$packageName\" /></gs>|' \"\$f\"; fi; done",
            "UID=\$(stat -c %u /data/data/$packageName 2>/dev/null); if [ -n \"\$UID\" ] && [ -f \"/sys/fs/cgroup/apps/uid_\$UID/cgroup.freeze\" ]; then echo 0 > \"/sys/fs/cgroup/apps/uid_\$UID/cgroup.freeze\"; fi",
            "pm grant $packageName android.permission.RECORD_AUDIO 2>/dev/null || true",
            "pm grant $packageName android.permission.POST_NOTIFICATIONS 2>/dev/null || true",
            "pm grant $packageName android.permission.BLUETOOTH_CONNECT 2>/dev/null || true",
            "pm grant $packageName android.permission.BLUETOOTH_SCAN 2>/dev/null || true",
            "pm grant $packageName android.permission.READ_PHONE_STATE 2>/dev/null || true"
        ).joinToString(" ; ")
        return runSu(cmds)
    }

    fun isDozeWhitelisted(packageName: String): Boolean {
        val r = runSu("dumpsys deviceidle whitelist")
        return r.ok && r.output.contains(packageName)
    }

    fun runSu(command: String): RootResult {
        return try {
            val proc = ProcessBuilder("su", "-c", command)
                .redirectErrorStream(true)
                .start()
            val sb = StringBuilder()
            BufferedReader(InputStreamReader(proc.inputStream)).use { br ->
                var line: String?
                while (br.readLine().also { line = it } != null) {
                    sb.appendLine(line)
                }
            }
            val code = proc.waitFor()
            RootResult(code == 0, sb.toString().trim())
        } catch (t: Throwable) {
            RootResult(false, t.message ?: "su failed")
        }
    }
}
