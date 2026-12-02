package com.likhon.brokenmic.service

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.likhon.brokenmic.ble.BleBeaconScanner
import com.likhon.brokenmic.data.PrefsManager

class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_BOOT_COMPLETED) return
        val prefs = PrefsManager(context)
        if (!prefs.masterEnabled) return

        // Re-arm hardware-offloaded BLE scan cleanly on boot
        BleBeaconScanner.startPassiveScan(context)
        try {
            context.startForegroundService(
                Intent(context, BrokenMicService::class.java).setAction(BrokenMicService.ACTION_START_MASTER)
            )
        } catch (_: Throwable) {}
    }
}
