package com.likhon.brokenmic.service

import android.content.Intent
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import com.likhon.brokenmic.data.PrefsManager

/** Quick Settings Tile #2: 1-Tap Remote Tailscale Mode (allows connecting from outside room). */
class RemoteModeTileService : TileService() {
    override fun onStartListening() {
        super.onStartListening()
        syncTile()
    }

    override fun onClick() {
        super.onClick()
        val prefs = PrefsManager(this)
        prefs.remoteTailscaleMode = !prefs.remoteTailscaleMode
        if (prefs.masterEnabled) {
            try {
                startService(Intent(this, BrokenMicService::class.java).setAction(BrokenMicService.ACTION_REFRESH_SETTINGS))
            } catch (_: Throwable) {}
        }
        syncTile()
    }

    private fun syncTile() {
        val tile = qsTile ?: return
        val enabled = PrefsManager(this).remoteTailscaleMode
        tile.state = if (enabled) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        tile.label = "Remote Mic"
        tile.subtitle = if (enabled) "Tailscale ON" else "Room Only"
        tile.updateTile()
    }
}
