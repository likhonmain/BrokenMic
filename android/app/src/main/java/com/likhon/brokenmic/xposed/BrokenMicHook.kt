package com.likhon.brokenmic.xposed

import com.likhon.brokenmic.protocol.ProtocolConstants
import de.robv.android.xposed.IXposedHookLoadPackage
import de.robv.android.xposed.XC_MethodHook
import de.robv.android.xposed.XposedBridge
import de.robv.android.xposed.XposedHelpers
import de.robv.android.xposed.callbacks.XC_LoadPackage
import java.io.BufferedReader
import java.io.InputStreamReader
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.Executors

/**
 * Embedded Vector / LSPosed system_server hook (scope: android).
 *
 * 1) Pre-Emptive Mic Yield (AppOpsService):
 *    When ANY other Android app (Messenger, WhatsApp, Dialer, Voice Recorder, Chrome, Camera, etc.)
 *    starts OP_RECORD_AUDIO (code 27), synchronously tells BrokenMic over 127.0.0.1:48799 to stop
 *    and release AudioRecord (<15ms, strict 35ms timeout) BEFORE the calling app touches the HAL.
 *    When finishOperation fires, notifies BrokenMic asynchronously to auto-resume if PC still wants mic.
 *
 * 2) Android 14-16 Screen-Off Microphone FGS Exemption (ActiveServices):
 *    Allows ONLY com.likhon.brokenmic to start foregroundServiceType="microphone" while locked/background
 *    so Windows On-Demand mic activation works seamlessly when your phone sits locked on your desk.
 *
 * Safety invariant: every hook is isolated inside try/catch(Throwable) and never blocks > 40ms.
 */
class BrokenMicHook : IXposedHookLoadPackage {

    companion object {
        private const val TARGET_PKG = "com.likhon.brokenmic"
        private const val OP_RECORD_AUDIO = 27
        private const val OP_PHONE_CALL_MICROPHONE = 100
        private const val REASON_PROC_STATE_PERSISTENT = 10 // PowerExemptionManager.REASON_PROC_STATE_PERSISTENT
        private val asyncExecutor = Executors.newSingleThreadExecutor { r ->
            Thread(r, "BrokenMicHook-Async").apply { isDaemon = true }
        }
    }

    private fun isMicOp(code: Int): Boolean =
        code == OP_RECORD_AUDIO || code == OP_PHONE_CALL_MICROPHONE

    override fun handleLoadPackage(lpparam: XC_LoadPackage.LoadPackageParam) {
        if (lpparam.packageName != "android") return

        XposedBridge.log("BrokenMicHook: Initializing system_server hooks on Android SDK ${android.os.Build.VERSION.SDK_INT}")
        hookAppOpsService(lpparam.classLoader)
        hookActiveServices(lpparam.classLoader)
        hookFreezerExemption(lpparam.classLoader)
    }

    private fun hookAppOpsService(cl: ClassLoader) {
        try {
            val cls = XposedHelpers.findClass("com.android.server.appop.AppOpsService", cl)

            // startOperationImpl(IBinder token, int code, int uid, String packageName, ...)
            XposedBridge.hookAllMethods(cls, "startOperationImpl", object : XC_MethodHook() {
                override fun beforeHookedMethod(param: MethodHookParam) {
                    try {
                        val args = param.args
                        if (args.size < 4) return
                        val code = (args[1] as? Int) ?: return
                        if (!isMicOp(code)) return
                        val pkg = args[3] as? String ?: return
                        handleOpStart(pkg)
                    } catch (_: Throwable) {
                    }
                }
            })

            // startProxyOperationImpl(IBinder clientId, int code, AttributionSource attr, ...)
            XposedBridge.hookAllMethods(cls, "startProxyOperationImpl", object : XC_MethodHook() {
                override fun beforeHookedMethod(param: MethodHookParam) {
                    try {
                        val args = param.args
                        if (args.size < 3) return
                        val code = (args[1] as? Int) ?: return
                        if (!isMicOp(code)) return
                        val pkg = extractAttributionPackage(args[2]) ?: return
                        handleOpStart(pkg)
                    } catch (_: Throwable) {
                    }
                }
            })

            // finishOperationImpl(IBinder token, int code, int uid, String packageName, ...)
            XposedBridge.hookAllMethods(cls, "finishOperationImpl", object : XC_MethodHook() {
                override fun afterHookedMethod(param: MethodHookParam) {
                    try {
                        val args = param.args
                        if (args.size < 4) return
                        val code = (args[1] as? Int) ?: return
                        if (!isMicOp(code)) return
                        val pkg = args[3] as? String ?: return
                        if (pkg != TARGET_PKG && pkg.isNotBlank()) {
                            sendAsync("RESUME:$pkg")
                        }
                    } catch (_: Throwable) {
                    }
                }
            })

            // finishProxyOperationImpl(IBinder clientId, int code, AttributionSource attr, ...)
            XposedBridge.hookAllMethods(cls, "finishProxyOperationImpl", object : XC_MethodHook() {
                override fun afterHookedMethod(param: MethodHookParam) {
                    try {
                        val args = param.args
                        if (args.size < 3) return
                        val code = (args[1] as? Int) ?: return
                        if (!isMicOp(code)) return
                        val pkg = extractAttributionPackage(args[2]) ?: return
                        if (pkg != TARGET_PKG && pkg.isNotBlank()) {
                            sendAsync("RESUME:$pkg")
                        }
                    } catch (_: Throwable) {
                    }
                }
            })

            XposedBridge.log("BrokenMicHook: AppOpsService pre-emptive mic yield hooks active")
        } catch (t: Throwable) {
            XposedBridge.log("BrokenMicHook: Failed hooking AppOpsService: $t")
        }
    }

    private fun handleOpStart(pkg: String) {
        if (pkg.isBlank()) return
        if (pkg == TARGET_PKG) {
            // Confirm hook liveness asynchronously when BrokenMic itself touches OP_RECORD_AUDIO
            sendAsync("HOOK_ALIVE")
            return
        }
        // Synchronously wait up to 35ms for BrokenMic to release AudioRecord before other app grabs HAL
        sendSyncYield("YIELD:$pkg")
    }

    private fun extractAttributionPackage(attrObj: Any?): String? {
        if (attrObj == null) return null
        return try {
            var cur: Any = attrObj
            repeat(4) {
                val next = XposedHelpers.callMethod(cur, "getNext") ?: return@repeat
                cur = next
            }
            (XposedHelpers.callMethod(cur, "getPackageName") as? String)
                ?: (XposedHelpers.callMethod(attrObj, "getPackageName") as? String)
        } catch (_: Throwable) {
            null
        }
    }

    private fun hookActiveServices(cl: ClassLoader) {
        try {
            val cls = XposedHelpers.findClass("com.android.server.am.ActiveServices", cl)

            XposedBridge.hookAllMethods(cls, "canAllowWhileInUsePermissionInFgsLocked", object : XC_MethodHook() {
                override fun beforeHookedMethod(param: MethodHookParam) {
                    try {
                        if (param.args.any { it == TARGET_PKG }) {
                            param.result = true
                        }
                    } catch (_: Throwable) {
                    }
                }
            })

            XposedBridge.hookAllMethods(cls, "canStartForegroundServiceLocked", object : XC_MethodHook() {
                override fun beforeHookedMethod(param: MethodHookParam) {
                    try {
                        if (param.args.any { it == TARGET_PKG }) {
                            param.result = true
                        }
                    } catch (_: Throwable) {
                    }
                }
            })

            XposedBridge.hookAllMethods(cls, "shouldAllowFgsWhileInUsePermissionLocked", object : XC_MethodHook() {
                override fun beforeHookedMethod(param: MethodHookParam) {
                    try {
                        if (param.args.isNotEmpty() && param.args[0] == TARGET_PKG) {
                            param.result = REASON_PROC_STATE_PERSISTENT
                        }
                    } catch (_: Throwable) {
                    }
                }
            })

            for (methodName in listOf(
                "shouldAllowFgsStartForegroundNoBindingCheckLocked",
                "shouldAllowFgsStartForegroundWithBindingCheckLocked"
            )) {
                XposedBridge.hookAllMethods(cls, methodName, object : XC_MethodHook() {
                    override fun beforeHookedMethod(param: MethodHookParam) {
                        try {
                            if (param.args.any { it == TARGET_PKG }) {
                                param.result = REASON_PROC_STATE_PERSISTENT
                            }
                        } catch (_: Throwable) {
                        }
                    }
                })
            }

            XposedBridge.hookAllMethods(cls, "isBgFgsRestrictionEnabled", object : XC_MethodHook() {
                override fun beforeHookedMethod(param: MethodHookParam) {
                    try {
                        val sr = param.args.firstOrNull() ?: return
                        val pkg = XposedHelpers.getObjectField(sr, "packageName") as? String
                        if (pkg == TARGET_PKG) {
                            param.result = false
                        }
                    } catch (_: Throwable) {
                    }
                }
            })

            XposedBridge.log("BrokenMicHook: ActiveServices screen-off microphone FGS hooks active")
        } catch (t: Throwable) {
            XposedBridge.log("BrokenMicHook: Failed hooking ActiveServices: $t")
        }
    }

    /**
     * Prevents OxygenOS / ColorOS (OplusHansManager / OFreezer) AND AOSP CachedAppOptimizer
     * from cgroup-freezing com.likhon.brokenmic when the screen turns off in Standby.
     * Without this, OxygenOS freezes BrokenMic immediately on SM_EVENT_LCD_OFF_UNIFIED_FREEZE,
     * causing PC On-Demand CMD_CAPTURE wakeups to be dropped until the user manually toggles the app.
     */
    private fun hookFreezerExemption(cl: ClassLoader) {
        // 1) OxygenOS / ColorOS OplusHansManager + HansAppStateMachine + OplusHansRestriction
        try {
            val hansMgr = XposedHelpers.findClassIfExists("com.android.server.am.OplusHansManager", cl)
            if (hansMgr != null) {
                XposedBridge.hookAllMethods(hansMgr, "isImportant", object : XC_MethodHook() {
                    override fun beforeHookedMethod(param: MethodHookParam) {
                        try {
                            val hansPkg = param.args.firstOrNull() ?: return
                            val pkg = XposedHelpers.callMethod(hansPkg, "getPkgName") as? String
                            if (pkg == TARGET_PKG) {
                                param.result = true
                            }
                        } catch (_: Throwable) {}
                    }
                })

                XposedBridge.hookAllMethods(hansMgr, "inCachedFreezeWhiteList", object : XC_MethodHook() {
                    override fun beforeHookedMethod(param: MethodHookParam) {
                        try {
                            if (param.args.any { it == TARGET_PKG }) {
                                param.result = true
                            }
                        } catch (_: Throwable) {}
                    }
                })

                XposedBridge.log("BrokenMicHook: OplusHansManager anti-freeze hooks active")
            }

            val hansSm = XposedHelpers.findClassIfExists("com.android.server.hans.states.HansAppStateMachine", cl)
            if (hansSm != null) {
                XposedBridge.hookAllMethods(hansSm, "isImportantForSM", object : XC_MethodHook() {
                    override fun beforeHookedMethod(param: MethodHookParam) {
                        try {
                            val hansPkg = XposedHelpers.getObjectField(param.thisObject, "mHansPkg") ?: return
                            val pkg = XposedHelpers.callMethod(hansPkg, "getPkgName") as? String
                            if (pkg == TARGET_PKG) {
                                param.result = true
                            }
                        } catch (_: Throwable) {}
                    }
                })

                XposedBridge.hookAllMethods(hansSm, "forceEnterFrozen", object : XC_MethodHook() {
                    override fun beforeHookedMethod(param: MethodHookParam) {
                        try {
                            val hansPkg = XposedHelpers.getObjectField(param.thisObject, "mHansPkg") ?: return
                            val pkg = XposedHelpers.callMethod(hansPkg, "getPkgName") as? String
                            if (pkg == TARGET_PKG) {
                                param.result = null
                            }
                        } catch (_: Throwable) {}
                    }
                })

                XposedBridge.log("BrokenMicHook: HansAppStateMachine LcdOff anti-freeze hooks active")
            }

            val hansRes = XposedHelpers.findClassIfExists("com.android.server.hans.OplusHansRestriction", cl)
            if (hansRes != null) {
                XposedBridge.hookAllMethods(hansRes, "isInDozeAndWhiteApp", object : XC_MethodHook() {
                    override fun beforeHookedMethod(param: MethodHookParam) {
                        try {
                            if (param.args.any { it == TARGET_PKG }) {
                                param.result = true
                            }
                        } catch (_: Throwable) {}
                    }
                })
            }
        } catch (t: Throwable) {
            XposedBridge.log("BrokenMicHook: OplusHans anti-freeze hook skipped: $t")
        }

        // 2) AOSP / Custom ROM CachedAppOptimizer (e.g. POCO X3 Pro / Project Infinity X)
        try {
            val optCls = XposedHelpers.findClassIfExists("com.android.server.am.CachedAppOptimizer", cl)
            if (optCls != null) {
                XposedBridge.hookAllMethods(optCls, "freezeAppAsyncInternalL", object : XC_MethodHook() {
                    override fun beforeHookedMethod(param: MethodHookParam) {
                        try {
                            val proc = param.args.firstOrNull() ?: return
                            val info = XposedHelpers.getObjectField(proc, "info") ?: return
                            val pkg = XposedHelpers.getObjectField(info, "packageName") as? String
                            if (pkg == TARGET_PKG) {
                                param.result = null
                            }
                        } catch (_: Throwable) {}
                    }
                })
                XposedBridge.log("BrokenMicHook: AOSP CachedAppOptimizer anti-freeze hook active")
            }
        } catch (t: Throwable) {
            XposedBridge.log("BrokenMicHook: CachedAppOptimizer hook skipped: $t")
        }
    }

    private fun sendSyncYield(msg: String) {
        try {
            Socket().use { s ->
                s.tcpNoDelay = true
                s.connect(InetSocketAddress("127.0.0.1", ProtocolConstants.YIELD_IPC_PORT), 12)
                s.soTimeout = 35
                s.getOutputStream().write("$msg\n".toByteArray(Charsets.UTF_8))
                s.getOutputStream().flush()
                BufferedReader(InputStreamReader(s.getInputStream())).readLine()
            }
        } catch (_: Throwable) {
            // Connection refused (<0.2ms when BrokenMic is off/idle) or timeout — never block system_server
        }
    }

    private fun sendAsync(msg: String) {
        asyncExecutor.execute {
            try {
                Socket().use { s ->
                    s.tcpNoDelay = true
                    s.connect(InetSocketAddress("127.0.0.1", ProtocolConstants.YIELD_IPC_PORT), 15)
                    s.soTimeout = 20
                    s.getOutputStream().write("$msg\n".toByteArray(Charsets.UTF_8))
                    s.getOutputStream().flush()
                }
            } catch (_: Throwable) {
            }
        }
    }
}
