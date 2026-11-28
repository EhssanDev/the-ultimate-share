package dev.ehssan.ultimateshare

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.app.Dialog
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.OpenableColumns
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast

class MainActivity : Activity() {

    private val bg = Color.rgb(11, 13, 18)
    private val panel = Color.rgb(20, 24, 33)
    private val panel2 = Color.rgb(30, 35, 48)
    private val hair = Color.rgb(38, 44, 59)
    private val ink = Color.rgb(242, 244, 248)
    private val sub = Color.rgb(138, 147, 166)
    private val accent = Color.rgb(76, 141, 255)
    private val green = Color.rgb(61, 220, 151)
    private val red = Color.rgb(255, 92, 92)

    private val main = Handler(Looper.getMainLooper())
    private lateinit var devicesBox: LinearLayout
    private lateinit var actionsBox: LinearLayout
    private lateinit var activityBox: LinearLayout
    private var sheet: Dialog? = null
    private var sheetRefresh: (() -> Unit)? = null
    private var pending = false

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    private fun rounded(c: Int, r: Int, stroke: Int = 0, sc: Int = 0): GradientDrawable {
        val d = GradientDrawable()
        d.setColor(c)
        d.cornerRadius = dp(r).toFloat()
        if (stroke > 0) d.setStroke(dp(stroke), sc)
        return d
    }

    private fun label(t: String, sp: Float, c: Int = ink, weight: String = "sans-serif", spacing: Float = 0f): TextView {
        val v = TextView(this)
        v.text = t
        v.textSize = sp
        v.setTextColor(c)
        v.typeface = Typeface.create(weight, Typeface.NORMAL)
        if (spacing != 0f) v.letterSpacing = spacing
        return v
    }

    private fun button(t: String, primary: Boolean, click: () -> Unit): TextView {
        val b = label(t, 15f, if (primary) Color.WHITE else ink, "sans-serif-medium")
        b.gravity = Gravity.CENTER
        b.background = if (primary) rounded(accent, 16) else rounded(panel, 16, 1, hair)
        b.setPadding(dp(16), dp(15), dp(16), dp(15))
        b.setOnClickListener { click() }
        return b
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Hub.init(this)
        ShareService.start(this)
        if (Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        build()
        Hub.onChange = { schedule() }
        handleIntent(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
    }

    override fun onResume() {
        super.onResume()
        Hub.onChange = { schedule() }
        render()
    }

    override fun onDestroy() {
        if (Hub.onChange != null) Hub.onChange = null
        super.onDestroy()
    }

    private fun schedule() {
        if (pending) return
        pending = true
        main.postDelayed({
            pending = false
            render()
            sheetRefresh?.invoke()
        }, 250)
    }

    // ---------- layout ----------

    private fun build() {
        val root = FrameLayout(this)
        root.setBackgroundColor(bg)
        root.setOnApplyWindowInsetsListener { v, ins ->
            val b = ins.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.ime())
            v.setPadding(b.left, b.top, b.right, b.bottom)
            ins
        }
        val scroll = ScrollView(this)
        scroll.isVerticalScrollBarEnabled = false
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(20), dp(16), dp(20), dp(32))
        scroll.addView(col)
        root.addView(scroll, FrameLayout.LayoutParams(minOf(resources.displayMetrics.widthPixels, dp(600)), -1, Gravity.CENTER_HORIZONTAL))

        val head = LinearLayout(this)
        head.gravity = Gravity.CENTER_VERTICAL
        val logo = android.widget.ImageView(this)
        logo.setImageResource(R.drawable.ic_share)
        logo.setPadding(dp(10), dp(10), dp(10), dp(10))
        logo.background = rounded(accent, 14)
        head.addView(logo, LinearLayout.LayoutParams(dp(44), dp(44)))
        val ht = LinearLayout(this)
        ht.orientation = LinearLayout.VERTICAL
        ht.setPadding(dp(14), 0, 0, 0)
        ht.addView(label("Ultimate Share", 20f, ink, "sans-serif-medium"))
        ht.addView(label(Hub.selfName, 12f, sub))
        head.addView(ht)
        col.addView(head)

        col.addView(caption("YOUR DEVICES"))
        devicesBox = LinearLayout(this)
        devicesBox.orientation = LinearLayout.VERTICAL
        col.addView(devicesBox)
        col.addView(button("＋  Add device", false) { showAdd() }, LinearLayout.LayoutParams(-1, -2).also { it.topMargin = dp(10) })

        actionsBox = LinearLayout(this)
        actionsBox.orientation = LinearLayout.VERTICAL
        col.addView(actionsBox)

        col.addView(caption("ACTIVITY"))
        activityBox = LinearLayout(this)
        activityBox.orientation = LinearLayout.VERTICAL
        col.addView(activityBox)
        setContentView(root)
    }

    private fun caption(t: String) = label(t, 11f, sub, "sans-serif-medium", 0.18f).also { it.setPadding(dp(2), dp(28), 0, dp(10)) }

    private fun selectedPaired() = Hub.selected.mapNotNull { Hub.paired[it] }

    private fun render() {
        // devices
        devicesBox.removeAllViews()
        val list = Hub.paired.values.sortedBy { it.name.lowercase() }
        if (list.isEmpty()) {
            val e = LinearLayout(this)
            e.orientation = LinearLayout.VERTICAL
            e.background = rounded(panel, 18, 1, hair)
            e.setPadding(dp(20), dp(22), dp(20), dp(22))
            e.addView(label("No devices yet", 16f, ink, "sans-serif-medium"))
            e.addView(label("Install Ultimate Share on your other devices, then pair them once. After that, sending is one tap.", 13f, sub).also { it.setPadding(0, dp(6), 0, 0) })
            devicesBox.addView(e)
        }
        for (d in list) {
            val peer = Hub.peers[d.id]
            val online = peer?.online == true
            val row = LinearLayout(this)
            row.gravity = Gravity.CENTER_VERTICAL
            row.background = rounded(panel, 18, 1, if (d.id in Hub.selected) accent else hair)
            row.setPadding(dp(16), dp(14), dp(14), dp(14))
            val dot = View(this)
            dot.background = rounded(if (online) green else Color.rgb(80, 86, 100), 5)
            row.addView(dot, LinearLayout.LayoutParams(dp(10), dp(10)))
            val tx = LinearLayout(this)
            tx.orientation = LinearLayout.VERTICAL
            tx.setPadding(dp(14), 0, dp(8), 0)
            tx.addView(label(d.name, 16f, ink, "sans-serif-medium"))
            tx.addView(label((if (d.os.isNotEmpty()) d.os + " · " else "") + (if (online) "Online" else "Offline"), 12f, sub))
            row.addView(tx, LinearLayout.LayoutParams(0, -2, 1f))
            val sw = Switch(this)
            sw.isChecked = d.id in Hub.selected
            sw.thumbTintList = ColorStateList(arrayOf(intArrayOf(android.R.attr.state_checked), intArrayOf()), intArrayOf(Color.WHITE, Color.rgb(170, 175, 190)))
            sw.trackTintList = ColorStateList(arrayOf(intArrayOf(android.R.attr.state_checked), intArrayOf()), intArrayOf(accent, panel2))
            sw.setOnCheckedChangeListener { _, v -> Hub.setSelected(d.id, v) }
            row.addView(sw)
            row.setOnClickListener { sw.toggle() }
            row.setOnLongClickListener {
                AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
                    .setTitle("Remove ${d.name}?")
                    .setMessage("You will need to pair it again to send files.")
                    .setPositiveButton("Remove") { _, _ -> Hub.remove(d.id) }
                    .setNegativeButton("Cancel", null).show()
                true
            }
            devicesBox.addView(row, LinearLayout.LayoutParams(-1, -2).also { it.topMargin = dp(8) })
        }

        // actions
        actionsBox.removeAllViews()
        if (list.isNotEmpty()) {
            val n = selectedPaired().size
            actionsBox.addView(caption("SEND"))
            actionsBox.addView(
                button(if (n == 0) "Choose devices above" else "Send files to $n device" + (if (n > 1) "s" else ""), n > 0) { pickFiles() },
                LinearLayout.LayoutParams(-1, -2)
            )
            actionsBox.addView(button("Send clipboard text", false) { sendClipboard() }, LinearLayout.LayoutParams(-1, -2).also { it.topMargin = dp(10) })
        }

        // activity
        activityBox.removeAllViews()
        val ts = Hub.transfers.take(25)
        if (ts.isEmpty()) activityBox.addView(label("Nothing yet. Sent and received files will show up here.", 13f, sub))
        for (t in ts) {
            val c = LinearLayout(this)
            c.orientation = LinearLayout.VERTICAL
            c.background = rounded(panel, 16, 1, hair)
            c.setPadding(dp(16), dp(12), dp(16), dp(12))
            val top = LinearLayout(this)
            top.gravity = Gravity.CENTER_VERTICAL
            val name = label(t.title, 14f, ink, "sans-serif-medium")
            name.maxLines = 1
            name.ellipsize = android.text.TextUtils.TruncateAt.MIDDLE
            top.addView(name, LinearLayout.LayoutParams(0, -2, 1f))
            val st = when (t.state) {
                0 -> label(if (t.total > 0) "${(t.done * 100 / maxOf(1, t.total)).coerceAtMost(100)}%" else "…", 12f, accent, "sans-serif-medium")
                1 -> label("✓", 14f, green, "sans-serif-medium")
                else -> label("✕", 14f, red, "sans-serif-medium")
            }
            top.addView(st)
            c.addView(top)
            c.addView(label((if (t.incoming) "From " else "To ") + t.peer + " · " + size(t.total) + (if (t.state == 2) " · " + t.msg else ""), 12f, if (t.state == 2) red else sub).also { it.setPadding(0, dp(2), 0, 0) })
            if (t.state == 0 && t.total > 0) {
                val pb = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal)
                pb.max = 1000
                pb.progress = (t.done * 1000 / maxOf(1, t.total)).toInt()
                pb.progressTintList = ColorStateList.valueOf(accent)
                pb.progressBackgroundTintList = ColorStateList.valueOf(panel2)
                c.addView(pb, LinearLayout.LayoutParams(-1, dp(6)).also { it.topMargin = dp(10) })
            }
            val u = t.uri
            if (t.incoming && t.state == 1 && u != null) {
                c.setOnClickListener { open(u) }
                if (t.title.lowercase().endsWith(".apk")) top.addView(label("  INSTALL", 11f, accent, "sans-serif-medium", 0.1f))
            }
            activityBox.addView(c, LinearLayout.LayoutParams(-1, -2).also { it.bottomMargin = dp(8) })
        }
    }

    private fun size(b: Long): String = when {
        b <= 0 -> "—"
        b < 1024 -> "$b B"
        b < 1024 * 1024 -> "${b / 1024} KB"
        b < 1024L * 1024 * 1024 -> String.format("%.1f MB", b / 1048576.0)
        else -> String.format("%.2f GB", b / 1073741824.0)
    }

    private fun open(u: Uri) {
        val mime = contentResolver.getType(u) ?: "*/*"
        val apk = mime == "application/vnd.android.package-archive"
        if (apk && !packageManager.canRequestPackageInstalls()) {
            Toast.makeText(this, "Allow Ultimate Share to install apps, then tap the file again", Toast.LENGTH_LONG).show()
            startActivity(Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName")))
            return
        }
        try {
            startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(u, mime).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK))
        } catch (e: Exception) {
            Toast.makeText(this, "No app available to open it", Toast.LENGTH_SHORT).show()
        }
    }

    // ---------- sending ----------

    private fun pickFiles() {
        val i = Intent(Intent.ACTION_OPEN_DOCUMENT)
        i.addCategory(Intent.CATEGORY_OPENABLE)
        i.type = "*/*"
        i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
        @Suppress("DEPRECATION")
        startActivityForResult(i, 7)
    }

    @Suppress("DEPRECATION")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != 7 || resultCode != RESULT_OK || data == null) return
        val uris = ArrayList<Uri>()
        data.clipData?.let { for (k in 0 until it.itemCount) uris.add(it.getItemAt(k).uri) }
        if (uris.isEmpty()) data.data?.let { uris.add(it) }
        sendUris(uris)
    }

    private fun sendUris(uris: List<Uri>) {
        val targets = selectedPaired()
        if (uris.isEmpty()) return
        if (targets.isEmpty()) {
            Toast.makeText(this, "Select a device first", Toast.LENGTH_SHORT).show()
            return
        }
        val items = uris.map { u ->
            var name = "file"
            var size = 0L
            try {
                contentResolver.query(u, null, null, null, null)?.use {
                    if (it.moveToFirst()) {
                        val ni = it.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                        val si = it.getColumnIndex(OpenableColumns.SIZE)
                        if (ni >= 0) name = it.getString(ni) ?: name
                        if (si >= 0 && !it.isNull(si)) size = it.getLong(si)
                    }
                }
            } catch (e: Exception) {
            }
            Item(name, size, { try { contentResolver.openInputStream(u) } catch (e: Exception) { null } })
        }
        for (t in targets) Hub.send(t, items)
        render()
    }

    private fun sendClipboard() {
        val targets = selectedPaired()
        if (targets.isEmpty()) {
            Toast.makeText(this, "Select a device first", Toast.LENGTH_SHORT).show()
            return
        }
        val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        val txt = cm.primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this)?.toString()
        if (txt.isNullOrEmpty()) {
            Toast.makeText(this, "Clipboard is empty", Toast.LENGTH_SHORT).show()
            return
        }
        for (t in targets) Hub.send(t, listOf(Item("Text (${txt.length} chars)", txt.length.toLong(), { null }, txt)))
        render()
    }

    private fun handleIntent(i: Intent?) {
        if (i == null) return
        i.getStringExtra("install")?.let { i.removeExtra("install"); open(Uri.parse(it)) }
        val uris = ArrayList<Uri>()
        if (i.action == Intent.ACTION_SEND) {
            @Suppress("DEPRECATION")
            (i.getParcelableExtra<Uri>(Intent.EXTRA_STREAM))?.let { uris.add(it) }
            val txt = i.getStringExtra(Intent.EXTRA_TEXT)
            if (uris.isEmpty() && !txt.isNullOrEmpty()) {
                val targets = selectedPaired()
                if (targets.isEmpty()) Toast.makeText(this, "Select a device first", Toast.LENGTH_SHORT).show()
                else for (t in targets) Hub.send(t, listOf(Item("Text (${txt.length} chars)", txt.length.toLong(), { null }, txt)))
            }
        } else if (i.action == Intent.ACTION_SEND_MULTIPLE) {
            @Suppress("DEPRECATION")
            i.getParcelableArrayListExtra<Uri>(Intent.EXTRA_STREAM)?.let { uris.addAll(it) }
        }
        if (uris.isNotEmpty()) sendUris(uris)
        if (i.action == Intent.ACTION_SEND || i.action == Intent.ACTION_SEND_MULTIPLE) i.action = Intent.ACTION_MAIN
    }

    // ---------- pairing sheet ----------

    private fun showAdd() {
        val d = Dialog(this, android.R.style.Theme_DeviceDefault_Dialog_NoActionBar)
        val scroll = ScrollView(this)
        val sh = LinearLayout(this)
        sh.orientation = LinearLayout.VERTICAL
        sh.setPadding(dp(22), dp(12), dp(22), dp(28))
        val bgd = GradientDrawable()
        bgd.setColor(panel)
        val r = dp(28).toFloat()
        bgd.cornerRadii = floatArrayOf(r, r, r, r, 0f, 0f, 0f, 0f)
        scroll.background = bgd
        scroll.addView(sh)

        val handle = View(this)
        handle.background = rounded(hair, 3)
        sh.addView(handle, LinearLayout.LayoutParams(dp(40), dp(5)).also { it.gravity = Gravity.CENTER_HORIZONTAL; it.bottomMargin = dp(14) })
        sh.addView(label("Add a device", 22f, ink, "sans-serif-medium"))
        sh.addView(label("Open Ultimate Share on the other device and make sure it's on the same Wi-Fi. Pair once, then never again.", 13f, sub).also { it.setPadding(0, dp(6), 0, dp(6)) })

        val nearby = LinearLayout(this)
        nearby.orientation = LinearLayout.VERTICAL
        val codeBox = LinearLayout(this)
        codeBox.orientation = LinearLayout.VERTICAL

        sh.addView(label("OPTION 1 · ENTER A CODE", 11f, accent, "sans-serif-medium", 0.18f).also { it.setPadding(0, dp(22), 0, dp(8)) })
        sh.addView(label("Tap a nearby device that is showing a code:", 13f, sub))
        sh.addView(nearby)
        sh.addView(label("OPTION 2 · SHOW A CODE HERE", 11f, accent, "sans-serif-medium", 0.18f).also { it.setPadding(0, dp(26), 0, dp(8)) })
        sh.addView(codeBox)

        sheetRefresh = {
            nearby.removeAllViews()
            val cands = Hub.peers.values.filter { it.online && !Hub.paired.containsKey(it.id) && it.pairing }
            if (cands.isEmpty()) nearby.addView(label("Searching…", 13f, sub).also { it.setPadding(0, dp(10), 0, 0) })
            for (p in cands) {
                val b = button(p.name + "  ·  " + p.os, false) { askCode(p) }
                b.gravity = Gravity.START or Gravity.CENTER_VERTICAL
                nearby.addView(b, LinearLayout.LayoutParams(-1, -2).also { it.topMargin = dp(8) })
            }
            codeBox.removeAllViews()
            val code = Hub.currentCode()
            if (code == null) {
                codeBox.addView(label("Show a 6-digit code on this device and type it on the other one.", 13f, sub))
                codeBox.addView(button("Show code", false) { Hub.startPairing() }, LinearLayout.LayoutParams(-1, -2).also { it.topMargin = dp(10) })
            } else {
                val c = label(code.substring(0, 3) + " " + code.substring(3), 40f, ink, "sans-serif-medium", 0.12f)
                c.gravity = Gravity.CENTER
                c.background = rounded(panel2, 18)
                c.setPadding(0, dp(18), 0, dp(18))
                codeBox.addView(c, LinearLayout.LayoutParams(-1, -2).also { it.topMargin = dp(10) })
                codeBox.addView(label("Valid for 2 minutes. Enter it on the other device.", 12f, sub).also { it.gravity = Gravity.CENTER; it.setPadding(0, dp(8), 0, 0) })
            }
            if (Hub.paired.size != lastPairedCount) {
                lastPairedCount = Hub.paired.size
                if (sheetOpenedWith != lastPairedCount) d.dismiss()
            }
        }
        sheetOpenedWith = Hub.paired.size
        lastPairedCount = sheetOpenedWith
        sheetRefresh?.invoke()
        d.setContentView(scroll)
        d.setOnDismissListener { Hub.stopPairing(); sheetRefresh = null; sheet = null }
        d.window?.let { w ->
            w.setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
            w.setLayout(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            w.setGravity(Gravity.BOTTOM)
        }
        sheet = d
        d.show()
    }

    private var lastPairedCount = 0
    private var sheetOpenedWith = 0

    private fun askCode(p: Peer) {
        val et = EditText(this)
        et.inputType = InputType.TYPE_CLASS_NUMBER
        et.hint = "6-digit code"
        et.setTextColor(ink)
        et.setHintTextColor(sub)
        et.textSize = 24f
        et.gravity = Gravity.CENTER
        val dlg = AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle("Code shown on ${p.name}")
            .setView(et)
            .setPositiveButton("Pair") { _, _ ->
                val code = et.text.toString().filter { it.isDigit() }
                Hub.pair(p, code) { err ->
                    main.post {
                        if (err == null) Toast.makeText(this, "Paired with ${p.name}", Toast.LENGTH_SHORT).show()
                        else Toast.makeText(this, err, Toast.LENGTH_LONG).show()
                    }
                }
            }
            .setNegativeButton("Cancel", null)
            .create()
        dlg.show()
    }
}
