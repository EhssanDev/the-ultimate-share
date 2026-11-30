using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UltimateShare;

public class Peer
{
    public string Id = "", Name = "", Os = "", Ip;
    public int Port = 48765;
    public bool Pairing;
    public long Seen;
    public bool Online => Ip != null && Environment.TickCount64 - Seen < 9000;
}

public class Paired
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Os { get; set; } = "";
    public string Key { get; set; } = "";
}

public class Transfer
{
    public string Title = "", Peer = "", Msg = "", Path;
    public bool Incoming;
    public long Done, Total;
    public int State; // 0 running 1 ok 2 failed
}

public class Item
{
    public string Name = "";
    public long Size;
    public Func<Stream> Open;
    public string Text;
}

public class Config
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string RecvDir { get; set; } = "";
    public bool FirstRun { get; set; } = true;
    public List<Paired> Paired { get; set; } = new();
    public List<string> Selected { get; set; } = new();
}

static class W
{
    public static void WriteInt(Stream s, int v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, v);
        s.Write(b);
    }

    public static void ReadExact(Stream s, byte[] b, int n)
    {
        int o = 0;
        while (o < n)
        {
            int r = s.Read(b, o, n - o);
            if (r <= 0) throw new EndOfStreamException();
            o += r;
        }
    }

    public static int ReadInt(Stream s)
    {
        var b = new byte[4];
        ReadExact(s, b, 4);
        return BinaryPrimitives.ReadInt32BigEndian(b);
    }

    public static void WriteMsg(Stream s, JsonObject j)
    {
        var b = Encoding.UTF8.GetBytes(j.ToJsonString());
        WriteInt(s, b.Length);
        s.Write(b);
        s.Flush();
    }

    public static JsonObject ReadMsg(Stream s)
    {
        int n = ReadInt(s);
        if (n <= 0 || n > 65536) throw new IOException("bad message");
        var b = new byte[n];
        ReadExact(s, b, n);
        return JsonNode.Parse(b).AsObject();
    }
}

static class Cr
{
    public static byte[] Hm(byte[] key, params object[] parts)
    {
        using var ms = new MemoryStream();
        foreach (var p in parts)
        {
            var b = p is string s ? Encoding.UTF8.GetBytes(s) : (byte[])p;
            ms.Write(b);
        }
        using var h = new HMACSHA256(key);
        return h.ComputeHash(ms.ToArray());
    }

    public static bool Eq(byte[] a, byte[] b) => CryptographicOperations.FixedTimeEquals(a, b);
    public static string B64(byte[] b) => Convert.ToBase64String(b);
    public static byte[] UnB64(string s) => Convert.FromBase64String(s);
    public static byte[] Rnd(int n) => RandomNumberGenerator.GetBytes(n);
    public static string Code6() => RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
    public static string S(JsonObject j, string k) => j[k]?.GetValue<string>() ?? "";
}

sealed class Ecdh : IDisposable
{
    readonly ECDiffieHellman e = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    public byte[] Pub;

    public Ecdh()
    {
        var p = e.ExportParameters(false);
        Pub = p.Q.X.Concat(p.Q.Y).ToArray();
    }

    public byte[] Secret(byte[] other)
    {
        if (other.Length != 64) throw new IOException("bad key");
        var q = new ECPoint { X = other[..32], Y = other[32..] };
        using var o = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = q });
        return e.DeriveRawSecretAgreement(o.PublicKey);
    }

    public void Dispose() => e.Dispose();
}

sealed class Chan
{
    public const int FILE = 1, DATA = 2, END = 3, TEXT = 4, DONE = 5, ACK = 16;
    readonly Stream inp, outp;
    readonly AesGcm es, dr;
    ulong cs, cr;

    public Chan(Stream i, Stream o, byte[] ks, byte[] kr)
    {
        inp = i;
        outp = o;
        es = new AesGcm(ks, 16);
        dr = new AesGcm(kr, 16);
    }

    static byte[] Nonce(ulong c)
    {
        var n = new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(n.AsSpan(4), c);
        return n;
    }

    public void Send(int type, byte[] data = null, int len = -1)
    {
        data ??= Array.Empty<byte>();
        if (len < 0) len = data.Length;
        var pt = new byte[len + 1];
        pt[0] = (byte)type;
        Buffer.BlockCopy(data, 0, pt, 1, len);
        var ct = new byte[pt.Length];
        var tag = new byte[16];
        es.Encrypt(Nonce(cs++), pt, ct, tag);
        W.WriteInt(outp, ct.Length + 16);
        outp.Write(ct);
        outp.Write(tag);
    }

    public void Flush() => outp.Flush();

    public (int, byte[]) Recv()
    {
        int n = W.ReadInt(inp);
        if (n < 17 || n > Hub.CHUNK + 64) throw new IOException("bad frame");
        var buf = new byte[n];
        W.ReadExact(inp, buf, n);
        var pt = new byte[n - 16];
        dr.Decrypt(Nonce(cr++), buf.AsSpan(0, n - 16), buf.AsSpan(n - 16), pt);
        return (pt[0], pt[1..]);
    }
}

public static class Hub
{
    public const int TCP = 48765, UDP = 48766, CHUNK = 256 * 1024;
    public static string SelfId, SelfName;
    public static Config Cfg;
    public static readonly Dictionary<string, Peer> Peers = new();
    public static readonly List<Transfer> Transfers = new();
    public static readonly object Lock = new();
    public static event Action Changed;
    public static event Action<string, string> Notice;
    public static event Action<string> TextReceived;

    static string pairCode;
    static long pairExpiry;
    static int attempts;
    static bool started;
    static string CfgPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UltimateShare", "config.json");

    public static string RecvDir => Cfg.RecvDir;

    public static void Init()
    {
        try
        {
            Cfg = JsonSerializer.Deserialize<Config>(File.ReadAllText(CfgPath));
        }
        catch { }
        Cfg ??= new Config();
        if (string.IsNullOrEmpty(Cfg.Id)) Cfg.Id = Guid.NewGuid().ToString();
        if (string.IsNullOrEmpty(Cfg.Name)) Cfg.Name = Environment.MachineName;
        if (string.IsNullOrEmpty(Cfg.RecvDir))
            Cfg.RecvDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "UltimateShare");
        SelfId = Cfg.Id;
        SelfName = Cfg.Name;
        Save();
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CfgPath));
            lock (Lock) File.WriteAllText(CfgPath, JsonSerializer.Serialize(Cfg));
        }
        catch { }
    }

    public static void Fire() => Changed?.Invoke();
    public static void Say(string t, string m) => Notice?.Invoke(t, m);

    public static bool Pairing => pairCode != null && Environment.TickCount64 < pairExpiry;
    public static string CurrentCode => Pairing ? pairCode : null;

    public static string StartPairing()
    {
        pairCode = Cr.Code6();
        pairExpiry = Environment.TickCount64 + 120_000;
        attempts = 0;
        Fire();
        return pairCode;
    }

    public static void StopPairing()
    {
        pairCode = null;
        Fire();
    }

    public static List<Paired> PairedList() { lock (Lock) return Cfg.Paired.ToList(); }

    public static List<Paired> SelectedPaired()
    {
        lock (Lock) return Cfg.Paired.Where(p => Cfg.Selected.Contains(p.Id)).ToList();
    }

    public static void SetSelected(string id, bool on)
    {
        lock (Lock)
        {
            Cfg.Selected.Remove(id);
            if (on) Cfg.Selected.Add(id);
        }
        Save();
        Fire();
    }

    public static void Remove(string id)
    {
        lock (Lock)
        {
            Cfg.Paired.RemoveAll(p => p.Id == id);
            Cfg.Selected.Remove(id);
        }
        Save();
        Fire();
    }

    public static Peer GetPeer(string id) { lock (Lock) return Peers.TryGetValue(id, out var p) ? p : null; }

    static void AddPaired(string id, string name, string os, byte[] key)
    {
        lock (Lock)
        {
            // Re-pairing the same phone/PC after a reinstall or a cleared app gives it a new id,
            // which used to leave the old entry behind as a permanently-offline duplicate. Drop any
            // other entry with the same name+os so the device list only ever shows it once.
            Cfg.Paired.RemoveAll(p => p.Id == id || (p.Name == name && p.Os == os));
            Cfg.Paired.Add(new Paired { Id = id, Name = name, Os = os, Key = Cr.B64(key) });
            if (!Cfg.Selected.Contains(id)) Cfg.Selected.Add(id);
        }
        Save();
        Fire();
    }

    // ---------- start ----------

    public static void Start()
    {
        if (started) return;
        started = true;
        Task.Run(ServerLoop);
        Task.Run(BeaconRx);
        Task.Run(BeaconTx);
        Task.Run(async () => { while (true) { await Task.Delay(2000); Fire(); } });
    }

    static async Task BeaconTx()
    {
        while (true)
        {
            try
            {
                var j = new JsonObject { ["u"] = "us1", ["id"] = SelfId, ["name"] = SelfName, ["os"] = "Windows", ["port"] = TCP, ["pair"] = Pairing };
                var b = Encoding.UTF8.GetBytes(j.ToJsonString());
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        try
                        {
                            var ip = ua.Address.GetAddressBytes();
                            var m = ua.IPv4Mask.GetAddressBytes();
                            var bc = new byte[4];
                            for (int i = 0; i < 4; i++) bc[i] = (byte)(ip[i] | ~m[i]);
                            using var u = new UdpClient(new IPEndPoint(ua.Address, 0)) { EnableBroadcast = true };
                            await u.SendAsync(b, b.Length, new IPEndPoint(new IPAddress(bc), UDP));
                            await u.SendAsync(b, b.Length, new IPEndPoint(IPAddress.Broadcast, UDP));
                        }
                        catch { }
                    }
                }
            }
            catch { }
            await Task.Delay(2000);
        }
    }

    static async Task BeaconRx()
    {
        while (true)
        {
            try
            {
                using var u = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = false };
                u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.Client.Bind(new IPEndPoint(IPAddress.Any, UDP));
                while (true)
                {
                    var r = await u.ReceiveAsync();
                    try
                    {
                        var j = JsonNode.Parse(r.Buffer).AsObject();
                        if (Cr.S(j, "u") != "us1") continue;
                        var id = Cr.S(j, "id");
                        if (id == SelfId || id == "") continue;
                        lock (Lock)
                        {
                            if (!Peers.TryGetValue(id, out var p)) Peers[id] = p = new Peer { Id = id };
                            p.Name = Cr.S(j, "name");
                            p.Os = Cr.S(j, "os");
                            p.Port = j["port"]?.GetValue<int>() ?? TCP;
                            p.Pairing = j["pair"]?.GetValue<bool>() ?? false;
                            p.Ip = r.RemoteEndPoint.Address.ToString();
                            p.Seen = Environment.TickCount64;
                            var pd = Cfg.Paired.FirstOrDefault(x => x.Id == id);
                            if (pd != null) { pd.Name = p.Name; pd.Os = p.Os; }
                        }
                    }
                    catch { }
                }
            }
            catch { await Task.Delay(3000); }
        }
    }

    static async Task ServerLoop()
    {
        while (true)
        {
            try
            {
                var l = new TcpListener(IPAddress.Any, TCP);
                l.Start();
                while (true)
                {
                    var c = await l.AcceptTcpClientAsync();
                    _ = Task.Run(() => Handle(c));
                }
            }
            catch { await Task.Delay(3000); }
        }
    }

    static void Handle(TcpClient c)
    {
        try
        {
            using (c)
            {
                c.NoDelay = true;
                c.ReceiveTimeout = 30000;
                c.SendTimeout = 30000;
                c.ReceiveBufferSize = 1 << 20;
                var ns = c.GetStream();
                var inp = new BufferedStream(ns, 1 << 17);
                var outp = new BufferedStream(ns, 1 << 17);
                var m = W.ReadMsg(inp);
                switch (Cr.S(m, "t"))
                {
                    case "hello": ReceiveSession(inp, outp, m); break;
                    case "pair": PairServer(inp, outp, m); break;
                }
            }
        }
        catch { }
    }

    static void Err(Stream o, string m)
    {
        try { W.WriteMsg(o, new JsonObject { ["t"] = "err", ["m"] = m }); } catch { }
    }

    static void PairServer(Stream inp, Stream outp, JsonObject m)
    {
        string code;
        lock (Lock)
        {
            if (pairCode == null || Environment.TickCount64 > pairExpiry)
            {
                Err(outp, "The other device is not showing a pairing code");
                return;
            }
            code = pairCode;
        }
        var pubB = Cr.UnB64(Cr.S(m, "pub"));
        using var e = new Ecdh();
        W.WriteMsg(outp, new JsonObject { ["t"] = "pair2", ["id"] = SelfId, ["name"] = SelfName, ["os"] = "Windows", ["pub"] = Cr.B64(e.Pub) });
        var z = e.Secret(pubB);
        var m3 = W.ReadMsg(inp);
        var expect = Cr.Hm(z, "B", code, pubB, e.Pub);
        if (!Cr.Eq(expect, Cr.UnB64(Cr.S(m3, "mac"))))
        {
            lock (Lock) { attempts++; if (attempts >= 5) pairCode = null; }
            Err(outp, "Wrong code");
            return;
        }
        W.WriteMsg(outp, new JsonObject { ["t"] = "pair4", ["mac"] = Cr.B64(Cr.Hm(z, "A", code, e.Pub, pubB)) });
        var name = Cr.S(m, "name");
        AddPaired(Cr.S(m, "id"), name == "" ? "Device" : name, Cr.S(m, "os"), Cr.Hm(z, "key"));
        pairCode = null;
        Say("Device paired", name + " is now connected");
    }

    static void ReceiveSession(Stream inp, Stream outp, JsonObject m)
    {
        var id = Cr.S(m, "id");
        Paired p;
        lock (Lock) p = Cfg.Paired.FirstOrDefault(x => x.Id == id);
        if (p == null) { Err(outp, "Not paired"); return; }
        var key = Cr.UnB64(p.Key);
        var nc = Cr.UnB64(Cr.S(m, "nc"));
        var ns = Cr.Rnd(16);
        W.WriteMsg(outp, new JsonObject { ["t"] = "hello2", ["ns"] = Cr.B64(ns), ["mac"] = Cr.B64(Cr.Hm(key, "S", nc, ns)) });
        var m3 = W.ReadMsg(inp);
        if (!Cr.Eq(Cr.Hm(key, "C", nc, ns), Cr.UnB64(Cr.S(m3, "mac")))) return;
        var ch = new Chan(inp, outp, Cr.Hm(key, "s2c", nc, ns), Cr.Hm(key, "c2s", nc, ns));
        Transfer cur = null;
        FileStream fs = null;
        string path = null;
        int count = 0;
        try
        {
            Directory.CreateDirectory(Cfg.RecvDir);
            while (true)
            {
                var (type, data) = ch.Recv();
                switch (type)
                {
                    case Chan.FILE:
                    {
                        var j = JsonNode.Parse(data).AsObject();
                        var name = Cr.S(j, "name");
                        foreach (var bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
                        if (string.IsNullOrWhiteSpace(name)) name = "file";
                        path = Unique(Cfg.RecvDir, name);
                        cur = new Transfer { Title = Path.GetFileName(path), Peer = p.Name, Incoming = true, Total = j["size"]?.GetValue<long>() ?? 0 };
                        lock (Lock) Transfers.Insert(0, cur);
                        fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
                        Fire();
                        break;
                    }
                    case Chan.DATA:
                        fs?.Write(data, 0, data.Length);
                        if (cur != null) cur.Done += data.Length;
                        break;
                    case Chan.END:
                        fs?.Dispose();
                        fs = null;
                        if (cur != null) { cur.State = 1; cur.Path = path; }
                        count++;
                        cur = null;
                        Fire();
                        break;
                    case Chan.TEXT:
                    {
                        var txt = Encoding.UTF8.GetString(data);
                        var t = new Transfer { Title = $"Text ({txt.Length} chars)", Peer = p.Name, Incoming = true, State = 1, Done = data.Length, Total = data.Length };
                        lock (Lock) Transfers.Insert(0, t);
                        TextReceived?.Invoke(txt);
                        Say("Text from " + p.Name, txt.Length > 120 ? txt[..120] : txt);
                        Fire();
                        break;
                    }
                    case Chan.DONE:
                        ch.Send(Chan.ACK);
                        ch.Flush();
                        if (count > 0) Say("Received from " + p.Name, count == 1 ? "1 file saved" : count + " files saved");
                        return;
                }
            }
        }
        catch (Exception ex)
        {
            try { fs?.Dispose(); if (path != null && cur != null) File.Delete(path); } catch { }
            if (cur != null) { cur.State = 2; cur.Msg = ex.Message; }
        }
        finally { Fire(); }
    }

    static string Unique(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        if (!File.Exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int i = 1; ; i++)
        {
            path = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(path)) return path;
        }
    }

    // ---------- client ----------

    public static Task<string> PairWith(Peer peer, string code) => Task.Run(() =>
    {
        try
        {
            if (peer.Ip == null) return "Device not reachable";
            using var c = new TcpClient();
            if (!c.ConnectAsync(peer.Ip, peer.Port).Wait(4000)) return "Can't connect (check the firewall)";
            c.ReceiveTimeout = 15000;
            var ns = c.GetStream();
            var inp = new BufferedStream(ns);
            var outp = new BufferedStream(ns);
            using var e = new Ecdh();
            W.WriteMsg(outp, new JsonObject { ["t"] = "pair", ["id"] = SelfId, ["name"] = SelfName, ["os"] = "Windows", ["pub"] = Cr.B64(e.Pub) });
            var r = W.ReadMsg(inp);
            if (Cr.S(r, "t") != "pair2") return Cr.S(r, "m") is { Length: > 0 } mm ? mm : "Rejected";
            var pubA = Cr.UnB64(Cr.S(r, "pub"));
            var z = e.Secret(pubA);
            W.WriteMsg(outp, new JsonObject { ["t"] = "pair3", ["mac"] = Cr.B64(Cr.Hm(z, "B", code, e.Pub, pubA)) });
            var r4 = W.ReadMsg(inp);
            if (Cr.S(r4, "t") != "pair4") return Cr.S(r4, "m") is { Length: > 0 } m4 ? m4 : "Wrong code";
            if (!Cr.Eq(Cr.Hm(z, "A", code, pubA, e.Pub), Cr.UnB64(Cr.S(r4, "mac")))) return "Verification failed";
            AddPaired(Cr.S(r, "id"), Cr.S(r, "name"), Cr.S(r, "os"), Cr.Hm(z, "key"));
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    });

    public static void Send(Paired p, List<Item> items)
    {
        var ts = items.Select(i => new Transfer { Title = i.Name, Peer = p.Name, Total = i.Size }).ToList();
        lock (Lock) for (int k = ts.Count - 1; k >= 0; k--) Transfers.Insert(0, ts[k]);
        Fire();
        Task.Run(() =>
        {
            try
            {
                var peer = GetPeer(p.Id);
                if (peer == null || !peer.Online) throw new IOException("Device is offline");
                var key = Cr.UnB64(p.Key);
                using var c = new TcpClient();
                if (!c.ConnectAsync(peer.Ip, peer.Port).Wait(4000)) throw new IOException("Can't connect");
                c.NoDelay = true;
                c.SendBufferSize = 1 << 20;
                c.ReceiveTimeout = 30000;
                c.SendTimeout = 30000;
                var ns = c.GetStream();
                var inp = new BufferedStream(ns, 1 << 16);
                var outp = new BufferedStream(ns, 1 << 17);
                var nc = Cr.Rnd(16);
                W.WriteMsg(outp, new JsonObject { ["t"] = "hello", ["id"] = SelfId, ["nc"] = Cr.B64(nc) });
                var r = W.ReadMsg(inp);
                if (Cr.S(r, "t") != "hello2") throw new IOException(Cr.S(r, "m") is { Length: > 0 } mm ? mm : "Rejected");
                var nsv = Cr.UnB64(Cr.S(r, "ns"));
                if (!Cr.Eq(Cr.Hm(key, "S", nc, nsv), Cr.UnB64(Cr.S(r, "mac")))) throw new IOException("Authentication failed");
                W.WriteMsg(outp, new JsonObject { ["t"] = "hello3", ["mac"] = Cr.B64(Cr.Hm(key, "C", nc, nsv)) });
                var ch = new Chan(inp, outp, Cr.Hm(key, "c2s", nc, nsv), Cr.Hm(key, "s2c", nc, nsv));
                var buf = new byte[CHUNK];
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    var t = ts[i];
                    if (it.Text != null)
                    {
                        ch.Send(Chan.TEXT, Encoding.UTF8.GetBytes(it.Text));
                        t.Done = t.Total;
                        t.State = 1;
                        continue;
                    }
                    using var src = it.Open() ?? throw new IOException("Can't read " + it.Name);
                    ch.Send(Chan.FILE, Encoding.UTF8.GetBytes(new JsonObject { ["name"] = it.Name, ["size"] = it.Size }.ToJsonString()));
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ch.Send(Chan.DATA, buf, n);
                        t.Done += n;
                    }
                    ch.Send(Chan.END);
                    Fire();
                }
                ch.Send(Chan.DONE);
                ch.Flush();
                c.ReceiveTimeout = 60000;
                var (ty, _) = ch.Recv();
                if (ty != Chan.ACK) throw new IOException("No confirmation");
                foreach (var t in ts) t.State = 1;
            }
            catch (Exception ex)
            {
                var msg = FriendlyError(ex);
                foreach (var t in ts) if (t.State == 0) { t.State = 2; t.Msg = msg; }
            }
            finally { Fire(); }
        });
    }

    /// The connection dropping mid-transfer (EndOfStreamException / SocketException) almost always
    /// means the receiving device's OS cut its Wi-Fi in the background (battery/power saving),
    /// not a bug in the transfer itself — surface that instead of the raw .NET exception text.
    static string FriendlyError(Exception ex) => ex switch
    {
        EndOfStreamException => "Connection dropped mid-transfer — keep the other device's screen on, or exclude this app from its battery/Wi-Fi power-saving.",
        SocketException => "Connection dropped mid-transfer — keep the other device's screen on, or exclude this app from its battery/Wi-Fi power-saving.",
        _ => ex.Message
    };

    public static void SendFiles(IEnumerable<string> paths)
    {
        var targets = SelectedPaired();
        var items = new List<Item>();
        foreach (var f in paths)
        {
            if (!File.Exists(f)) continue;
            var fi = new FileInfo(f);
            var path = f;
            items.Add(new Item { Name = fi.Name, Size = fi.Length, Open = () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16) });
        }
        if (items.Count == 0 || targets.Count == 0) return;
        foreach (var t in targets) Send(t, items);
    }

    public static void SendText(string txt)
    {
        foreach (var t in SelectedPaired())
            Send(t, new List<Item> { new Item { Name = $"Text ({txt.Length} chars)", Size = txt.Length, Text = txt } });
    }
}
