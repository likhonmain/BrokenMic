package com.likhon.brokenmic.service

import android.content.Context
import android.graphics.Color
import android.graphics.PixelFormat
import android.graphics.drawable.GradientDrawable
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.util.TypedValue
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.LinearLayout
import android.widget.TextView

/**
 * Compact draggable floating indicator pill shown ONLY while the PC is actively capturing
 * audio from the phone microphone (toggleable in settings). Tap to mute/unmute quickly.
 */
class LiveOverlayPill(
    private val context: Context,
    private val onTapToggleMute: () -> Unit
) {
    private val wm = context.getSystemService(Context.WINDOW_SERVICE) as WindowManager
    private val handler = Handler(Looper.getMainLooper())
    private var rootView: LinearLayout? = null
    private var dotView: View? = null
    private var labelView: TextView? = null
    private var params: WindowManager.LayoutParams? = null
    private var shown = false

    fun update(visible: Boolean, text: String, muted: Boolean, rmsLevel: Float) {
        handler.post {
            if (!visible || !Settings.canDrawOverlays(context)) {
                hideInternal()
                return@post
            }
            if (!shown) showInternal()
            labelView?.text = text
            val dotColor = when {
                muted -> Color.parseColor("#F59E0B")
                rmsLevel > 0.04f -> Color.parseColor("#22C55E")
                else -> Color.parseColor("#38BDF8")
            }
            (dotView?.background as? GradientDrawable)?.setColor(dotColor)
        }
    }

    fun hide() {
        handler.post { hideInternal() }
    }

    private fun showInternal() {
        if (shown) return
        try {
            val dp = context.resources.displayMetrics.density
            val container = LinearLayout(context).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                setPadding((10 * dp).toInt(), (6 * dp).toInt(), (12 * dp).toInt(), (6 * dp).toInt())
                background = GradientDrawable().apply {
                    shape = GradientDrawable.RECTANGLE
                    cornerRadius = 20 * dp
                    setColor(Color.parseColor("#E6141822"))
                    setStroke((1.2f * dp).toInt(), Color.parseColor("#8822C55E"))
                }
            }

            val dot = View(context).apply {
                val sz = (9 * dp).toInt()
                layoutParams = LinearLayout.LayoutParams(sz, sz).apply {
                    marginEnd = (7 * dp).toInt()
                }
                background = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(Color.parseColor("#22C55E"))
                }
            }

            val tv = TextView(context).apply {
                text = "PC Mic LIVE"
                setTextColor(Color.parseColor("#F8FAFC"))
                setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f)
            }

            container.addView(dot)
            container.addView(tv)

            val lp = WindowManager.LayoutParams(
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
                PixelFormat.TRANSLUCENT
            ).apply {
                gravity = Gravity.TOP or Gravity.END
                x = (14 * dp).toInt()
                y = (76 * dp).toInt()
            }

            var startX = 0
            var startY = 0
            var touchX = 0f
            var touchY = 0f
            var moved = false
            container.setOnTouchListener { _, ev ->
                when (ev.action) {
                    MotionEvent.ACTION_DOWN -> {
                        startX = lp.x
                        startY = lp.y
                        touchX = ev.rawX
                        touchY = ev.rawY
                        moved = false
                        true
                    }
                    MotionEvent.ACTION_MOVE -> {
                        val dx = (ev.rawX - touchX).toInt()
                        val dy = (ev.rawY - touchY).toInt()
                        if (kotlin.math.abs(dx) > 8 || kotlin.math.abs(dy) > 8) moved = true
                        lp.x = startX - dx
                        lp.y = startY + dy
                        try { wm.updateViewLayout(container, lp) } catch (_: Throwable) {}
                        true
                    }
                    MotionEvent.ACTION_UP -> {
                        if (!moved) onTapToggleMute()
                        true
                    }
                    else -> false
                }
            }

            wm.addView(container, lp)
            rootView = container
            dotView = dot
            labelView = tv
            params = lp
            shown = true
        } catch (_: Throwable) {
            shown = false
        }
    }

    private fun hideInternal() {
        if (!shown) return
        try { rootView?.let { wm.removeView(it) } } catch (_: Throwable) {}
        rootView = null
        dotView = null
        labelView = null
        params = null
        shown = false
    }
}
