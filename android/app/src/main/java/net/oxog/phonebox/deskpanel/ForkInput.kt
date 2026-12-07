package net.oxog.phonebox.deskpanel

import android.app.Activity
import android.app.admin.DeviceAdminReceiver
import android.app.admin.DevicePolicyManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import android.util.Log
import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import org.json.JSONObject

/*
 * Fork additions for a phone with a broken touch screen, used as a panel next to the computer:
 *  - ForkPrefs: the real touch screen is ignored (on by default; adb can turn it back on).
 *  - PointerOverlay: the computer's mouse and keyboard, sent by the agent (PointerShare.cs), drive the panel.
 *  - Kiosk / KioskAdmin: with the app as device owner, nothing of Android shows (no status bar, no notifications,
 *    no lock screen, Home stays on the panel).
 */

object ForkPrefs {
    private const val FILE = "fork"
    private const val IGNORE_TOUCH = "ignore_touch"

    fun ignoreTouch(context: Context): Boolean =
        context.getSharedPreferences(FILE, Context.MODE_PRIVATE).getBoolean(IGNORE_TOUCH, true)

    /** adb shell am start -n net.oxog.phonebox.deskpanel/.MainActivity --ez ignore_touch false */
    fun readIntent(context: Context, intent: Intent?) {
        if (intent?.hasExtra(IGNORE_TOUCH) != true) return
        context.getSharedPreferences(FILE, Context.MODE_PRIVATE).edit()
            .putBoolean(IGNORE_TOUCH, intent.getBooleanExtra(IGNORE_TOUCH, true)).apply()
    }

    /** A real finger or pen on the (broken) touch screen: dropped. Mice (OTG, scrcpy) and our own taps get through. */
    fun dropTouch(context: Context, event: MotionEvent): Boolean {
        if (!ignoreTouch(context)) return false
        if (event.source and InputDevice.SOURCE_TOUCHSCREEN != InputDevice.SOURCE_TOUCHSCREEN) return false
        if (Build.VERSION.SDK_INT >= 23 && event.getToolType(0) == MotionEvent.TOOL_TYPE_MOUSE) return false
        return event.deviceId != PointerOverlay.DEVICE_ID
    }
}

/**
 * The computer's cursor on the phone: a drawn arrow over the panel, and taps, drags, the wheel and typing turned into
 * the events the WebView expects. Events arrive from the agent's /api/stream/pointer on the UI thread.
 */
class PointerOverlay(
    private val activity: Activity,
    private val injectTouch: (MotionEvent) -> Boolean,
    private val injectGeneric: (MotionEvent) -> Boolean,
    private val keyTarget: () -> View?,
    private val insertText: (String) -> Unit,
) {
    companion object {
        /** Marks the taps this class makes, so [ForkPrefs.dropTouch] lets them through. */
        const val DEVICE_ID = 0x7F0C
    }

    private var x = 0f
    private var y = 0f
    private var downTime = 0L
    private var pressed = false

    private val cursor = object : View(activity) {
        private val fill = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFFFFFFFF.toInt(); style = Paint.Style.FILL }
        private val edge = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = 0xFF000000.toInt(); style = Paint.Style.STROKE; strokeJoin = Paint.Join.ROUND
        }
        private val arrow = Path()
        override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
            val u = w / 13f
            edge.strokeWidth = maxOf(1f, u * 0.9f)
            arrow.reset()
            arrow.moveTo(1 * u, 1 * u)
            arrow.lineTo(1 * u, 16 * u)
            arrow.lineTo(4.8f * u, 12.4f * u)
            arrow.lineTo(7.4f * u, 18.2f * u)
            arrow.lineTo(9.8f * u, 17.2f * u)
            arrow.lineTo(7.3f * u, 11.5f * u)
            arrow.lineTo(12.2f * u, 11.5f * u)
            arrow.close()
        }
        override fun onDraw(canvas: Canvas) {
            canvas.drawPath(arrow, fill)
            canvas.drawPath(arrow, edge)
        }
    }.apply {
        visibility = View.GONE
        isClickable = false
        isFocusable = false
        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
    }

    /** Puts the cursor on top of whatever the activity shows now; again after each setContentView. */
    fun attach() {
        (cursor.parent as? ViewGroup)?.removeView(cursor)
        val root = activity.findViewById<ViewGroup>(android.R.id.content) ?: return
        root.addView(cursor, FrameLayout.LayoutParams(1, 1))
        resize(cursorScale)
        cursor.bringToFront()
    }

    private var cursorScale = 1f

    /** Scale 1: the arrow about as tall as a desktop cursor looks on its screen (~13 dp on a phone). */
    private fun resize(scale: Float) {
        cursorScale = scale.coerceIn(0.3f, 4f)
        val d = activity.resources.displayMetrics.density
        val lp = cursor.layoutParams ?: return
        lp.width = maxOf(6, (9 * cursorScale * d).toInt())
        lp.height = maxOf(9, (13 * cursorScale * d).toInt())
        cursor.layoutParams = lp
    }

    fun hide() {
        if (pressed) touch(MotionEvent.ACTION_CANCEL)
        cursor.visibility = View.GONE
    }

    fun handle(event: String, data: String) {
        try {
            when (event) {
                "in" -> {
                    val j = JSONObject(data)
                    val s = j.optDouble("s", 1.0).toFloat()
                    if (s != cursorScale) resize(s)
                    moveTo(j.optInt("x"), j.optInt("y")); cursor.visibility = View.VISIBLE; cursor.bringToFront()
                }
                "out", "close" -> hide()
                "m" -> { val j = JSONObject(data); moveTo(j.optInt("x"), j.optInt("y")); if (pressed) touch(MotionEvent.ACTION_MOVE) }
                "b" -> button(JSONObject(data))
                "w" -> wheel(JSONObject(data))
                "k" -> key(JSONObject(data))
            }
        } catch (e: Exception) {
            Log.w("PhoneBox", "pointer event $event failed: $e")
        }
    }

    private fun moveTo(px: Int, py: Int) {
        // the agent counts in the panel's own pixels (it was told the size); the overlay is placed in the content view
        x = px.toFloat()
        y = py.toFloat()
        cursor.translationX = x
        cursor.translationY = y
        if (cursor.visibility != View.VISIBLE) cursor.visibility = View.VISIBLE
    }

    private fun button(j: JSONObject) {
        val down = j.optInt("d") == 1
        when (j.optInt("b")) {
            0 -> touch(if (down) MotionEvent.ACTION_DOWN else MotionEvent.ACTION_UP)
            1 -> if (!down) longPress() // right click: a long press (the panel's context actions)
        }
    }

    private fun longPress() {
        touch(MotionEvent.ACTION_DOWN)
        cursor.postDelayed({ if (pressed) touch(MotionEvent.ACTION_UP) }, 650)
    }

    private fun touch(action: Int) {
        val now = SystemClock.uptimeMillis()
        if (action == MotionEvent.ACTION_DOWN) {
            if (pressed) touch(MotionEvent.ACTION_CANCEL)
            downTime = now
            pressed = true
        } else if (!pressed) return
        if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) pressed = false
        val props = arrayOf(MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_FINGER })
        val coords = arrayOf(MotionEvent.PointerCoords().apply { this.x = this@PointerOverlay.x; this.y = this@PointerOverlay.y; pressure = 1f; size = 0.05f })
        val e = MotionEvent.obtain(downTime, now, action, 1, props, coords, 0, 0, 1f, 1f, DEVICE_ID, 0,
            InputDevice.SOURCE_TOUCHSCREEN, 0)
        try { injectTouch(e) } finally { e.recycle() }
    }

    private fun wheel(j: JSONObject) {
        val v = j.optInt("v", 0) / 120f
        val h = j.optInt("h", 0) / 120f
        val now = SystemClock.uptimeMillis()
        val props = arrayOf(MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_MOUSE })
        val coords = arrayOf(MotionEvent.PointerCoords().apply {
            this.x = this@PointerOverlay.x; this.y = this@PointerOverlay.y
            setAxisValue(MotionEvent.AXIS_VSCROLL, v)
            setAxisValue(MotionEvent.AXIS_HSCROLL, h)
        })
        val e = MotionEvent.obtain(now, now, MotionEvent.ACTION_SCROLL, 1, props, coords, 0, 0, 1f, 1f, DEVICE_ID, 0,
            InputDevice.SOURCE_MOUSE, 0)
        try { injectGeneric(e) } finally { e.recycle() }
    }

    private fun key(j: JSONObject) {
        val vk = j.optInt("vk")
        val ch = j.optString("ch", "")
        val ctrl = j.optBoolean("c")
        val shift = j.optBoolean("s")
        val code = when {
            ctrl && vk in 0x41..0x5A -> KeyEvent.KEYCODE_A + (vk - 0x41)
            else -> special(vk)
        }
        if (code != 0) {
            var meta = 0
            if (ctrl) meta = meta or KeyEvent.META_CTRL_ON or KeyEvent.META_CTRL_LEFT_ON
            if (shift) meta = meta or KeyEvent.META_SHIFT_ON or KeyEvent.META_SHIFT_LEFT_ON
            val target = keyTarget() ?: return
            val now = SystemClock.uptimeMillis()
            target.dispatchKeyEvent(KeyEvent(now, now, KeyEvent.ACTION_DOWN, code, 0, meta))
            target.dispatchKeyEvent(KeyEvent(now, now, KeyEvent.ACTION_UP, code, 0, meta))
            return
        }
        if (ch.isNotEmpty() && !ctrl) insertText(ch)
    }

    private fun special(vk: Int): Int = when (vk) {
        0x08 -> KeyEvent.KEYCODE_DEL
        0x09 -> KeyEvent.KEYCODE_TAB
        0x0D -> KeyEvent.KEYCODE_ENTER
        0x1B -> KeyEvent.KEYCODE_ESCAPE
        0x21 -> KeyEvent.KEYCODE_PAGE_UP
        0x22 -> KeyEvent.KEYCODE_PAGE_DOWN
        0x23 -> KeyEvent.KEYCODE_MOVE_END
        0x24 -> KeyEvent.KEYCODE_MOVE_HOME
        0x25 -> KeyEvent.KEYCODE_DPAD_LEFT
        0x26 -> KeyEvent.KEYCODE_DPAD_UP
        0x27 -> KeyEvent.KEYCODE_DPAD_RIGHT
        0x28 -> KeyEvent.KEYCODE_DPAD_DOWN
        0x2E -> KeyEvent.KEYCODE_FORWARD_DEL
        else -> 0
    }
}

/** Device admin of the kiosk. Made device owner once over USB: adb shell dpm set-device-owner net.oxog.phonebox.deskpanel/.KioskAdmin */
class KioskAdmin : DeviceAdminReceiver()

object Kiosk {
    private fun admin(context: Context) = ComponentName(context, KioskAdmin::class.java)

    fun isOwner(context: Context): Boolean {
        val dpm = context.getSystemService(Context.DEVICE_POLICY_SERVICE) as? DevicePolicyManager ?: return false
        return dpm.isDeviceOwnerApp(context.packageName)
    }

    /** As device owner: lock the phone to the panel. Does nothing otherwise. Called on every resume (cheap, idempotent). */
    fun apply(activity: Activity) {
        if (!isOwner(activity)) return
        val dpm = activity.getSystemService(Context.DEVICE_POLICY_SERVICE) as DevicePolicyManager
        val admin = admin(activity)
        try {
            dpm.setLockTaskPackages(admin, arrayOf(activity.packageName))
            if (Build.VERSION.SDK_INT >= 28) dpm.setLockTaskFeatures(admin, DevicePolicyManager.LOCK_TASK_FEATURE_NONE)
            if (Build.VERSION.SDK_INT >= 23) {
                dpm.setKeyguardDisabled(admin, true)
                dpm.setStatusBarDisabled(admin, true)
            }
            // the screen stays on while plugged in (AC, USB, wireless)
            dpm.setGlobalSetting(admin, Settings.Global.STAY_ON_WHILE_PLUGGED_IN, "7")
            // the panel is the home screen: it comes back after a reboot and Home never leaves it
            val pm = activity.packageManager
            val home = ComponentName(activity, "${activity.packageName}.HomeAlias")
            pm.setComponentEnabledSetting(home, PackageManager.COMPONENT_ENABLED_STATE_ENABLED, PackageManager.DONT_KILL_APP)
            val filter = IntentFilter(Intent.ACTION_MAIN).apply {
                addCategory(Intent.CATEGORY_HOME)
                addCategory(Intent.CATEGORY_DEFAULT)
            }
            dpm.addPersistentPreferredActivity(admin, filter, home)
            if (!inLockTask(activity)) activity.startLockTask()
        } catch (e: Exception) {
            Log.w("PhoneBox", "kiosk: $e")
        }
    }

    private fun inLockTask(activity: Activity): Boolean {
        val am = activity.getSystemService(Context.ACTIVITY_SERVICE) as android.app.ActivityManager
        return if (Build.VERSION.SDK_INT >= 23) am.lockTaskModeState != android.app.ActivityManager.LOCK_TASK_MODE_NONE
        else @Suppress("DEPRECATION") am.isInLockTaskMode
    }
}

/**
 * Panel files replaced on the computer (the agent's ForkPanel.cs): the list is read once per panel load (with
 * index.html), and only the listed files are fetched from the agent; everything else comes from the app as before.
 * Without the agent (or over Wi-Fi, where the route is closed) the app's own files are used.
 */
object ForkPanel {
    private const val PREFIX = "/assets/www/"
    @Volatile private var listed: Set<String> = emptySet()

    fun file(link: AgentLink, path: String, mainFrame: Boolean): android.webkit.WebResourceResponse? {
        if (!path.startsWith(PREFIX)) return null
        val file = path.removePrefix(PREFIX)
        if (file.isEmpty() || file.contains("..")) return null
        if (file == "index.html" && mainFrame) listed = list(link)
        if (file !in listed) return null
        // a panel document only as the app's own page, never in a frame (the same rule as the app's own files)
        if (file.endsWith(".html") && !mainFrame) return null
        return try {
            val r = link.request("GET", "/api/fork/panel/" + android.net.Uri.encode(file, "/"), 4000)
            if (r.code != 200) { r.body.close(); return null }
            val mime = when (file.substringAfterLast('.')) {
                "js" -> "text/javascript"; "css" -> "text/css"; "html" -> "text/html"
                "ttf" -> "font/ttf"; "woff2" -> "font/woff2"; else -> "application/octet-stream"
            }
            android.webkit.WebResourceResponse(mime, "utf-8", 200, "OK", mapOf("Cache-Control" to "no-store"), r.body)
        } catch (e: Exception) {
            Log.w("PhoneBox", "fork panel file $file: $e")
            null
        }
    }

    private fun list(link: AgentLink): Set<String> = try {
        val r = link.request("GET", "/api/fork/panel-list", 3000)
        if (r.code != 200) { r.body.close(); emptySet() } else {
            val files = JSONObject(r.body.bufferedReader().use { it.readText() }).optJSONArray("files")
            (0 until (files?.length() ?: 0)).map { files!!.getString(it) }.toSet()
        }
    } catch (e: Exception) {
        emptySet()
    }
}

/**
 * The phone's monitor on the computer (the agent's ScreenShare.cs): while a window is on it, its picture covers the
 * panel. JPEG frames from GET /api/stream/screen (4-byte length + bytes; 0 = still alive), decoded into three bitmaps
 * in turn so the one on screen is never the one being written.
 */
class ScreenView(private val activity: Activity, private val link: AgentLink) {
    private val image = android.widget.ImageView(activity).apply {
        setBackgroundColor(0xFF000000.toInt())
        scaleType = android.widget.ImageView.ScaleType.FIT_CENTER
        visibility = View.GONE
        isClickable = false
        isFocusable = false
        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
    }
    @Volatile private var running = false
    private var thread: Thread? = null

    /** Under the cursor, over the panel: call before [PointerOverlay.attach]. */
    fun attach() {
        (image.parent as? ViewGroup)?.removeView(image)
        val root = activity.findViewById<ViewGroup>(android.R.id.content) ?: return
        root.addView(image, FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT))
    }

    fun show(on: Boolean) = if (on) start() else stop()

    private fun start() {
        if (running) return
        running = true
        image.visibility = View.VISIBLE
        thread = Thread({ loop() }, "phone-monitor").apply { isDaemon = true; start() }
    }

    fun stop() {
        running = false
        thread?.interrupt()
        thread = null
        image.visibility = View.GONE
        image.setImageBitmap(null)
    }

    private fun loop() {
        val pool = arrayOfNulls<android.graphics.Bitmap>(3)
        var turn = 0
        while (running) {
            try {
                val r = link.request("GET", "/api/stream/screen", 12000)
                if (r.code != 200) { r.body.close(); Thread.sleep(1000); continue }
                java.io.DataInputStream(java.io.BufferedInputStream(r.body, 256 * 1024)).use { input ->
                    while (running) {
                        val n = input.readInt()
                        if (n <= 0) continue
                        if (n > 30_000_000) return@use
                        val buf = ByteArray(n)
                        input.readFully(buf)
                        val slot = turn++ % pool.size
                        val opts = android.graphics.BitmapFactory.Options().apply {
                            inMutable = true
                            inPreferredConfig = android.graphics.Bitmap.Config.RGB_565
                            pool[slot]?.let { inBitmap = it }
                        }
                        val bmp = try { android.graphics.BitmapFactory.decodeByteArray(buf, 0, n, opts) }
                            catch (_: IllegalArgumentException) { // the size changed: a new bitmap for this slot
                                opts.inBitmap = null
                                android.graphics.BitmapFactory.decodeByteArray(buf, 0, n, opts)
                            } ?: continue
                        pool[slot] = bmp
                        activity.runOnUiThread { if (running) image.setImageBitmap(bmp) }
                    }
                }
            } catch (_: InterruptedException) {
                return
            } catch (e: Exception) {
                if (!running) return
                Log.w("PhoneBox", "phone monitor stream: $e")
                try { Thread.sleep(800) } catch (_: InterruptedException) { return }
            }
        }
    }
}
