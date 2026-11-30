package dev.ehssan.ultimateshare

import android.app.Notification
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ClipData
import android.content.ClipboardManager
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.MediaStore
import android.provider.Settings
import android.util.Base64
import android.webkit.MimeTypeMap
import org.json.JSONArray
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.math.BigInteger
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.ServerSocket
import java.net.Socket
import java.nio.ByteBuffer
import java.security.KeyFactory
import java.security.KeyPair
import java.security.KeyPairGenerator
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.interfaces.ECPublicKey
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec
import java.util.Collections
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.Executors
import javax.crypto.Cipher
import javax.crypto.KeyAgreement
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec
import kotlin.concurrent.thread

class Peer(val id: String) {
    @Volatile var name = ""
    @Volatile var os = ""
    @Volatile var ip: String? = null
    @Volatile var port = Hub.TCP
    @Volatile var pairing = false
    @Volatile var seen = 0L
    val online get() = ip != null && SystemClock.elapsedRealtime() - seen < 9000
}

class Paired(val id: String, @Volatile var name: String, @Volatile var os: String, val key: ByteArray)

class Transfer(val title: String, val peer: String, val incoming: Boolean) {
    @Volatile var done = 0L
    @Volatile var total = 0L
    @Volatile var state = 0 // 0 running, 1 ok, 2 failed
    @Volatile var msg = ""
    @Volatile var uri: Uri? = null
    val time = System.currentTimeMillis()
}

class Item(val name: String, val size: Long, val open: () -> InputStream?, val text: String? = null)

object Cr {
    private val rng = SecureRandom()
    fun rnd(n: Int) = ByteArray(n).also { rng.nextBytes(it) }
    fun hm(key: ByteArray, vararg parts: Any): ByteArray {
        val m = Mac.getInstance("HmacSHA256")
        m.init(SecretKeySpec(key, "HmacSHA256"))
        for (p in parts) m.update(if (p is String) p.toByteArray() else p as ByteArray)
        return m.doFinal()
    }

    fun eq(a: ByteArray, b: ByteArray) = MessageDigest.isEqual(a, b)
    fun b64(b: ByteArray): String = Base64.encodeToString(b, Base64.NO_WRAP)
    fun unb64(s: String): ByteArray = Base64.decode(s, Base64.NO_WRAP)
    fun code6() = (100000 + rng.nextInt(900000)).toString()
}

/** P-256 ECDH with raw X||Y (64 byte) public keys so it interoperates with .NET. */
class Ecdh {
    private val kp: KeyPair
    val pub: ByteArray

    init {
        val g = KeyPairGenerator.getInstance("EC")
        g.initialize(ECGenParameterSpec("secp256r1"))
        kp = g.generateKeyPair()
        val w = (kp.public as ECPublicKey).w
        pub = fix(w.affineX) + fix(w.affineY)
    }

    private fun fix(b: BigInteger): ByteArray {
        val a = b.toByteArray()
        val o = ByteArray(32)
        if (a.size >= 32) System.arraycopy(a, a.size - 32, o, 0, 32) else System.arraycopy(a, 0, o, 32 - a.size, a.size)
        return o
    }

    fun secret(other: ByteArray): ByteArray {
        if (other.size != 64) throw IOException("bad key")
        val params = (kp.public as ECPublicKey).params
        val pt = ECPoint(BigInteger(1, other.copyOfRange(0, 32)), BigInteger(1, other.copyOfRange(32, 64)))
        val pk = KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(pt, params))
        val ka = KeyAgreement.getInstance("ECDH")
        ka.init(kp.private)
        ka.doPhase(pk, true)
        return ka.generateSecret()
    }
}

fun writeMsg(o: DataOutputStream, j: JSONObject) {
    val b = j.toString().toByteArray()
    o.writeInt(b.size)
    o.write(b)
    o.flush()
}

fun readMsg(i: DataInputStream): JSONObject {
    val n = i.readInt()
    if (n <= 0 || n > 65536) throw IOException("bad message")
    val b = ByteArray(n)
    i.readFully(b)
    return JSONObject(String(b))
}

/** Encrypted frame channel (AES-256-GCM, counter nonces, one key per direction). */
class Chan(private val inp: DataInputStream, private val out: DataOutputStream, private val ks: ByteArray, private val kr: ByteArray) {
    companion object {
        const val FILE = 1
        const val DATA = 2
        const val END = 3
        const val TEXT = 4
        const val DONE = 5
        const val ACK = 16
    }

    private var cs = 0L
    private var cr = 0L
    private fun nonce(c: Long) = ByteArray(12).also { ByteBuffer.wrap(it).putLong(4, c) }

    fun send(type: Int, data: ByteArray = ByteArray(0), len: Int = data.size) {
        val pt = ByteArray(len + 1)
        pt[0] = type.toByte()
        System.arraycopy(data, 0, pt, 1, len)
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.ENCRYPT_MODE, SecretKeySpec(ks, "AES"), GCMParameterSpec(128, nonce(cs++)))
        val ct = c.doFinal(pt)
        out.writeInt(ct.size)
        out.write(ct)
    }

    fun flush() = out.flush()

    fun recv(): Pair<Int, ByteArray> {
        val n = inp.readInt()
        if (n < 17 || n > Hub.CHUNK + 64) throw IOException("bad frame")
        val ct = ByteArray(n)
        inp.readFully(ct)
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.DECRYPT_MODE, SecretKeySpec(kr, "AES"), GCMParameterSpec(128, nonce(cr++)))
        val pt = c.doFinal(ct)
        return pt[0].toInt() to pt.copyOfRange(1, pt.size)
    }
}

object Hub {
    const val TCP = 48765
    const val UDP = 48766
    const val CHUNK = 256 * 1024

    lateinit var ctx: Context
    lateinit var selfId: String
    lateinit var selfName: String
    val peers = ConcurrentHashMap<String, Peer>()
    val paired = ConcurrentHashMap<String, Paired>()
    val selected: MutableSet<String> = Collections.synchronizedSet(HashSet())
    val transfers = CopyOnWriteArrayList<Transfer>()

    @Volatile var onChange: (() -> Unit)? = null
    @Volatile private var pairCode: String? = null
    @Volatile private var pairExpiry = 0L
    private var attempts = 0
    private var started = false
    private var active = 0
    private var wifiLock: WifiManager.WifiLock? = null
    private val pool = Executors.newCachedThreadPool()
    private val main = Handler(Looper.getMainLooper())
    private var notifId = 100

    private fun prefs() = ctx.getSharedPreferences("us", Context.MODE_PRIVATE)

    @Synchronized
    fun init(c: Context) {
        if (::ctx.isInitialized) return
        ctx = c.applicationContext
        val p = prefs()
        selfId = p.getString("id", null) ?: UUID.randomUUID().toString().also { p.edit().putString("id", it).apply() }
        selfName = p.getString("name", null)
            ?: (Settings.Global.getString(ctx.contentResolver, "device_name") ?: Build.MODEL ?: "Android")
        try {
            val a = JSONArray(p.getString("paired", "[]"))
            for (i in 0 until a.length()) {
                val o = a.getJSONObject(i)
                paired[o.getString("id")] = Paired(o.getString("id"), o.getString("name"), o.optString("os"), Cr.unb64(o.getString("key")))
            }
        } catch (e: Exception) {
        }
        p.getStringSet("sel", emptySet())?.let { selected.addAll(it) }
    }

    private fun save() {
        val a = JSONArray()
        for (d in paired.values) a.put(JSONObject().put("id", d.id).put("name", d.name).put("os", d.os).put("key", Cr.b64(d.key)))
        prefs().edit().putString("paired", a.toString()).putStringSet("sel", HashSet(selected)).apply()
    }

    fun setSelected(id: String, on: Boolean) {
        if (on) selected.add(id) else selected.remove(id)
        save()
        changed()
    }

    fun remove(id: String) {
        paired.remove(id)
        selected.remove(id)
        save()
        changed()
    }

    fun changed() {
        onChange?.invoke()
    }

    fun pairing() = pairCode != null && SystemClock.elapsedRealtime() < pairExpiry
    fun currentCode(): String? = if (pairing()) pairCode else null

    fun startPairing(): String {
        val c = Cr.code6()
        pairCode = c
        pairExpiry = SystemClock.elapsedRealtime() + 120_000
        attempts = 0
        changed()
        return c
    }

    fun stopPairing() {
        pairCode = null
        changed()
    }

    // ---------- lifecycle ----------

    fun start() {
        synchronized(this) {
            if (started) return
            started = true
        }
        thread(isDaemon = true) { serverLoop() }
        thread(isDaemon = true) { beaconRx() }
        thread(isDaemon = true) { beaconTx() }
        thread(isDaemon = true) {
            while (true) {
                Thread.sleep(2000)
                changed()
            }
        }
    }

    private fun busy(d: Int) {
        synchronized(this) {
            active += d
            try {
                if (active > 0 && wifiLock == null) {
                    val wm = ctx.getSystemService(Context.WIFI_SERVICE) as WifiManager
                    wifiLock = wm.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "us").also { it.acquire() }
                } else if (active <= 0) {
                    wifiLock?.release()
                    wifiLock = null
                    active = 0
                }
            } catch (e: Exception) {
            }
        }
    }

    // ---------- discovery ----------

    private fun beaconTx() {
        val s = DatagramSocket(null)
        s.broadcast = true
        while (true) {
            try {
                val j = JSONObject().put("u", "us1").put("id", selfId).put("name", selfName).put("os", "Android")
                    .put("port", TCP).put("pair", pairing())
                val b = j.toString().toByteArray()
                val targets = HashSet<InetAddress>()
                targets.add(InetAddress.getByName("255.255.255.255"))
                for (ni in NetworkInterface.getNetworkInterfaces()) {
                    if (!ni.isUp || ni.isLoopback) continue
                    for (ia in ni.interfaceAddresses) ia.broadcast?.let { targets.add(it) }
                }
                for (t in targets) {
                    try {
                        s.send(DatagramPacket(b, b.size, t, UDP))
                    } catch (e: Exception) {
                    }
                }
            } catch (e: Exception) {
            }
            Thread.sleep(2000)
        }
    }

    private fun beaconRx() {
        while (true) {
            try {
                val s = DatagramSocket(null)
                s.reuseAddress = true
                s.bind(InetSocketAddress(UDP))
                s.broadcast = true
                val buf = ByteArray(2048)
                while (true) {
                    val p = DatagramPacket(buf, buf.size)
                    s.receive(p)
                    try {
                        val j = JSONObject(String(p.data, 0, p.length))
                        if (j.optString("u") != "us1") continue
                        val id = j.getString("id")
                        if (id == selfId) continue
                        val peer = peers.getOrPut(id) { Peer(id) }
                        peer.name = j.optString("name", "Device")
                        peer.os = j.optString("os")
                        peer.port = j.optInt("port", TCP)
                        peer.pairing = j.optBoolean("pair")
                        peer.ip = p.address.hostAddress
                        peer.seen = SystemClock.elapsedRealtime()
                        paired[id]?.let { it.name = peer.name; it.os = peer.os }
                    } catch (e: Exception) {
                    }
                }
            } catch (e: Exception) {
                Thread.sleep(3000)
            }
        }
    }

    // ---------- server ----------

    private fun serverLoop() {
        while (true) {
            try {
                val ss = ServerSocket()
                ss.reuseAddress = true
                ss.bind(InetSocketAddress(TCP))
                while (true) {
                    val s = ss.accept()
                    pool.execute { handle(s) }
                }
            } catch (e: Exception) {
                Thread.sleep(3000)
            }
        }
    }

    private fun handle(s: Socket) {
        try {
            s.use {
                s.soTimeout = 30000
                s.tcpNoDelay = true
                s.receiveBufferSize = 1 shl 20
                val inp = DataInputStream(BufferedInputStream(s.getInputStream(), 1 shl 17))
                val out = DataOutputStream(BufferedOutputStream(s.getOutputStream(), 1 shl 17))
                val m = readMsg(inp)
                when (m.optString("t")) {
                    "hello" -> receiveSession(inp, out, m)
                    "pair" -> pairServer(inp, out, m)
                }
            }
        } catch (e: Exception) {
        }
    }

    private fun err(out: DataOutputStream, m: String) {
        try {
            writeMsg(out, JSONObject().put("t", "err").put("m", m))
        } catch (e: Exception) {
        }
    }

    private fun pairServer(inp: DataInputStream, out: DataOutputStream, m: JSONObject) {
        val code: String
        synchronized(this) {
            val c = pairCode
            if (c == null || SystemClock.elapsedRealtime() > pairExpiry) {
                err(out, "The other device is not showing a pairing code")
                return
            }
            code = c
        }
        val pubB = Cr.unb64(m.getString("pub"))
        val e = Ecdh()
        writeMsg(out, JSONObject().put("t", "pair2").put("id", selfId).put("name", selfName).put("os", "Android").put("pub", Cr.b64(e.pub)))
        val z = e.secret(pubB)
        val m3 = readMsg(inp)
        val expect = Cr.hm(z, "B", code, pubB, e.pub)
        if (!Cr.eq(expect, Cr.unb64(m3.getString("mac")))) {
            synchronized(this) {
                attempts++
                if (attempts >= 5) pairCode = null
            }
            err(out, "Wrong code")
            return
        }
        writeMsg(out, JSONObject().put("t", "pair4").put("mac", Cr.b64(Cr.hm(z, "A", code, e.pub, pubB))))
        val id = m.getString("id")
        val key = Cr.hm(z, "key")
        val name = m.optString("name", "Device")
        val os = m.optString("os")
        // Re-pairing the same device after a reinstall gives it a new id; drop any other entry
        // with the same name+os so it doesn't linger as a permanently-offline duplicate.
        paired.entries.removeAll { it.key != id && it.value.name == name && it.value.os == os }
        paired[id] = Paired(id, name, os, key)
        pairCode = null
        save()
        changed()
        notify("Device paired", m.optString("name", "Device") + " is now connected")
    }

    private fun receiveSession(inp: DataInputStream, out: DataOutputStream, m: JSONObject) {
        val id = m.getString("id")
        val p = paired[id]
        if (p == null) {
            err(out, "Not paired")
            return
        }
        val nc = Cr.unb64(m.getString("nc"))
        val ns = Cr.rnd(16)
        writeMsg(out, JSONObject().put("t", "hello2").put("ns", Cr.b64(ns)).put("mac", Cr.b64(Cr.hm(p.key, "S", nc, ns))))
        val m3 = readMsg(inp)
        if (!Cr.eq(Cr.hm(p.key, "C", nc, ns), Cr.unb64(m3.getString("mac")))) return
        val ch = Chan(inp, out, Cr.hm(p.key, "s2c", nc, ns), Cr.hm(p.key, "c2s", nc, ns))
        busy(1)
        var cur: Transfer? = null
        var os: OutputStream? = null
        var uri: Uri? = null
        var count = 0
        var lastUri: Uri? = null
        var lastName = ""
        try {
            while (true) {
                val (type, data) = ch.recv()
                when (type) {
                    Chan.FILE -> {
                        val j = JSONObject(String(data))
                        val name = j.getString("name").substringAfterLast('/').substringAfterLast('\\').ifBlank { "file" }
                        val t = Transfer(name, p.name, true)
                        t.total = j.optLong("size")
                        transfers.add(0, t)
                        cur = t
                        val ext = name.substringAfterLast('.', "").lowercase()
                        val mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext) ?: "application/octet-stream"
                        val cv = ContentValues()
                        cv.put(MediaStore.Downloads.DISPLAY_NAME, name)
                        cv.put(MediaStore.Downloads.MIME_TYPE, mime)
                        cv.put(MediaStore.Downloads.RELATIVE_PATH, "Download/UltimateShare")
                        cv.put(MediaStore.Downloads.IS_PENDING, 1)
                        uri = ctx.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, cv) ?: throw IOException("Can't create file")
                        os = ctx.contentResolver.openOutputStream(uri!!) ?: throw IOException("Can't open file")
                        changed()
                    }
                    Chan.DATA -> {
                        os?.write(data)
                        cur?.let { it.done += data.size }
                    }
                    Chan.END -> {
                        os?.close()
                        os = null
                        val cv = ContentValues()
                        cv.put(MediaStore.Downloads.IS_PENDING, 0)
                        ctx.contentResolver.update(uri!!, cv, null, null)
                        cur?.let { it.state = 1; it.uri = uri; lastName = it.title }
                        lastUri = uri
                        count++
                        cur = null
                        changed()
                    }
                    Chan.TEXT -> {
                        val txt = String(data)
                        val t = Transfer("Text (${txt.length} chars)", p.name, true)
                        t.state = 1
                        t.done = data.size.toLong()
                        t.total = t.done
                        transfers.add(0, t)
                        main.post {
                            try {
                                val cm = ctx.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                                cm.setPrimaryClip(ClipData.newPlainText("Ultimate Share", txt))
                            } catch (e: Exception) {
                            }
                        }
                        notify("Text from ${p.name}", txt.take(120))
                        changed()
                    }
                    Chan.DONE -> {
                        ch.send(Chan.ACK)
                        ch.flush()
                        if (count == 1 && lastName.lowercase().endsWith(".apk")) notify("Received ${lastName}", "Tap to install", lastUri)
                        else if (count > 0) notify("Received from ${p.name}", if (count == 1) "1 file saved to Downloads/UltimateShare" else "$count files saved to Downloads/UltimateShare")
                        return
                    }
                }
            }
        } catch (e: Exception) {
            try {
                os?.close()
                uri?.let { ctx.contentResolver.delete(it, null, null) }
            } catch (x: Exception) {
            }
            cur?.let { it.state = 2; it.msg = e.message ?: "Failed" }
        } finally {
            busy(-1)
            changed()
        }
    }

    // ---------- client ----------

    fun pair(peer: Peer, code: String, cb: (String?) -> Unit) {
        pool.execute {
            try {
                val ip = peer.ip ?: throw IOException("Device not reachable")
                Socket().use { s ->
                    s.connect(InetSocketAddress(ip, peer.port), 4000)
                    s.soTimeout = 15000
                    val inp = DataInputStream(BufferedInputStream(s.getInputStream()))
                    val out = DataOutputStream(BufferedOutputStream(s.getOutputStream()))
                    val e = Ecdh()
                    writeMsg(out, JSONObject().put("t", "pair").put("id", selfId).put("name", selfName).put("os", "Android").put("pub", Cr.b64(e.pub)))
                    val r = readMsg(inp)
                    if (r.optString("t") != "pair2") throw IOException(r.optString("m", "Rejected"))
                    val pubA = Cr.unb64(r.getString("pub"))
                    val z = e.secret(pubA)
                    writeMsg(out, JSONObject().put("t", "pair3").put("mac", Cr.b64(Cr.hm(z, "B", code, e.pub, pubA))))
                    val r4 = readMsg(inp)
                    if (r4.optString("t") != "pair4") throw IOException(r4.optString("m", "Wrong code"))
                    if (!Cr.eq(Cr.hm(z, "A", code, pubA, e.pub), Cr.unb64(r4.getString("mac")))) throw IOException("Verification failed")
                    val id = r.getString("id")
                    val name = r.optString("name", "Device")
                    val os = r.optString("os")
                    paired.entries.removeAll { it.key != id && it.value.name == name && it.value.os == os }
                    paired[id] = Paired(id, name, os, Cr.hm(z, "key"))
                    selected.add(id)
                    save()
                }
                changed()
                cb(null)
            } catch (e: Exception) {
                cb(e.message ?: "Pairing failed")
            }
        }
    }

    fun send(p: Paired, items: List<Item>) {
        val ts = items.map { Transfer(it.name, p.name, false).also { t -> t.total = it.size } }
        for (t in ts.reversed()) transfers.add(0, t)
        changed()
        pool.execute {
            busy(1)
            try {
                val peer = peers[p.id]
                val ip = peer?.takeIf { it.online }?.ip ?: throw IOException("Device is offline")
                Socket().use { s ->
                    s.connect(InetSocketAddress(ip, peer.port), 4000)
                    s.soTimeout = 30000
                    s.tcpNoDelay = true
                    s.sendBufferSize = 1 shl 20
                    val inp = DataInputStream(BufferedInputStream(s.getInputStream(), 1 shl 16))
                    val out = DataOutputStream(BufferedOutputStream(s.getOutputStream(), 1 shl 17))
                    val nc = Cr.rnd(16)
                    writeMsg(out, JSONObject().put("t", "hello").put("id", selfId).put("nc", Cr.b64(nc)))
                    val r = readMsg(inp)
                    if (r.optString("t") != "hello2") throw IOException(r.optString("m", "Rejected"))
                    val ns = Cr.unb64(r.getString("ns"))
                    if (!Cr.eq(Cr.hm(p.key, "S", nc, ns), Cr.unb64(r.getString("mac")))) throw IOException("Authentication failed")
                    writeMsg(out, JSONObject().put("t", "hello3").put("mac", Cr.b64(Cr.hm(p.key, "C", nc, ns))))
                    val ch = Chan(inp, out, Cr.hm(p.key, "c2s", nc, ns), Cr.hm(p.key, "s2c", nc, ns))
                    val buf = ByteArray(CHUNK)
                    for ((i, it) in items.withIndex()) {
                        val t = ts[i]
                        if (it.text != null) {
                            ch.send(Chan.TEXT, it.text.toByteArray())
                            t.done = t.total
                            t.state = 1
                            continue
                        }
                        val ins = it.open() ?: throw IOException("Can't read ${it.name}")
                        ins.use { src ->
                            ch.send(Chan.FILE, JSONObject().put("name", it.name).put("size", it.size).toString().toByteArray())
                            while (true) {
                                val n = src.read(buf)
                                if (n < 0) break
                                ch.send(Chan.DATA, buf, n)
                                t.done += n
                            }
                            ch.send(Chan.END)
                        }
                        changed()
                    }
                    ch.send(Chan.DONE)
                    ch.flush()
                    s.soTimeout = 60000
                    val (ty, _) = ch.recv()
                    if (ty != Chan.ACK) throw IOException("No confirmation")
                    for (t in ts) t.state = 1
                }
            } catch (e: Exception) {
                for (t in ts) if (t.state == 0) {
                    t.state = 2
                    t.msg = e.message ?: "Failed"
                }
            } finally {
                busy(-1)
                changed()
            }
        }
    }

    // ---------- notifications ----------

    fun notify(title: String, text: String, install: Uri? = null) {
        try {
            val nm = ctx.getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
            val it = Intent(ctx, MainActivity::class.java)
            if (install != null) it.putExtra("install", install.toString())
            val pi = PendingIntent.getActivity(ctx, notifId, it, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
            val n = Notification.Builder(ctx, ShareService.CH_RECV)
                .setSmallIcon(R.drawable.ic_share)
                .setContentTitle(title)
                .setContentText(text)
                .setContentIntent(pi)
                .setAutoCancel(true)
                .build()
            nm.notify(notifId++, n)
        } catch (e: Exception) {
        }
    }
}
