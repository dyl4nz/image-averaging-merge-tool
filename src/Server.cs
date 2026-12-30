// A small web server so the same screen works on the PC and on a phone.
// (TcpListener is used because HttpListener needs administrator rights to accept other devices.)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ImageMerge
{
    public class Server
    {
        const long MaxUpload = 2L * 1024 * 1024 * 1024;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public readonly int Port;
        public readonly string Code, Results;
        readonly string uploads;
        readonly TcpListener listener;
        readonly Dictionary<string, Item> items = new Dictionary<string, Item>();
        int failures;
        DateTime lockedUntil;

        public Server(int firstPort)
        {
            var data = Environment.GetEnvironmentVariable("IMAGEMERGE_DATA");
            string app = data ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ImageMerge");
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            Results = data != null || pictures == "" ? Path.Combine(app, "results") : Path.Combine(pictures, "ImageMerge");
            uploads = Path.Combine(app, "uploads");
            try { if (Directory.Exists(uploads)) Directory.Delete(uploads, true); } catch (IOException) { }
            Directory.CreateDirectory(uploads);
            Directory.CreateDirectory(Results);

            // The access code is kept so a bookmarked phone stays signed in.
            var codeFile = Path.Combine(app, "code.txt");
            if (File.Exists(codeFile)) Code = File.ReadAllText(codeFile).Trim();
            if (Code == null || Code.Length != 8)
            {
                var bytes = new byte[8];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                Code = new string(bytes.Select(b => (char)('0' + b % 10)).ToArray());
                File.WriteAllText(codeFile, Code);
            }

            for (int port = firstPort; ; port++)
            {
                try
                {
                    listener = new TcpListener(IPAddress.Any, port);
                    listener.Start();
                    Port = port;
                    break;
                }
                catch (SocketException) { if (port > firstPort + 20) throw; }
            }
            var thread = new Thread(Accept);
            thread.IsBackground = true;
            thread.Start();
        }

        // Addresses a phone on the same network can use; adapters with a gateway come first.
        public List<string> Addresses()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && !a.Address.ToString().StartsWith("169.254."))
                .Select(a => "http://" + a.Address + ":" + Port + "/")
                .ToList();
        }

        void Accept()
        {
            while (true)
            {
                var client = listener.AcceptTcpClient();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { using (client) Handle(client); }
                    catch (IOException) { }
                    catch (SocketException) { }
                    catch (Exception e) { Console.Error.WriteLine(e); }   // one bad request must not stop the app
                });
            }
        }

        class Http
        {
            public Stream Stream;
            public string Method, Path;
            public Dictionary<string, string> Query, Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public long Length;

            public string Header(string name) { string v; return Headers.TryGetValue(name, out v) ? v : ""; }
            public string Arg(string name) { string v; return Query.TryGetValue(name, out v) ? v : null; }

            public void Head(string status, string type, long length, string extra)
            {
                var text = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + length
                    + "\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nCache-Control: no-store\r\n" + extra + "\r\n";
                var bytes = Encoding.ASCII.GetBytes(text);
                Stream.Write(bytes, 0, bytes.Length);
            }

            public void Send(string status, string type, byte[] body, string extra = "")
            {
                Head(status, type, body.Length, extra);
                if (Method != "HEAD") Stream.Write(body, 0, body.Length);
            }

            public void Json(object value, string status = "200 OK", string extra = "")
            {
                var sb = new StringBuilder();
                Write(sb, value);
                Send(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(sb.ToString()), extra);
            }

            public void Fail(string status, string message) { Json(new Dictionary<string, object> { { "error", message } }, status); }
        }

        static void Write(StringBuilder sb, object v)
        {
            if (v == null) sb.Append("null");
            else if (v is string)
            {
                sb.Append('"');
                foreach (var c in (string)v)
                {
                    if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                    else if (c < 32 || c == '<') sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                }
                sb.Append('"');
            }
            else if (v is bool) sb.Append((bool)v ? "true" : "false");
            else if (v is IDictionary)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in (IDictionary)v)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, e.Key); sb.Append(':'); Write(sb, e.Value);
                }
                sb.Append('}');
            }
            else if (v is IEnumerable)
            {
                sb.Append('[');
                bool first = true;
                foreach (var e in (IEnumerable)v)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, e);
                }
                sb.Append(']');
            }
            else sb.Append(Convert.ToString(v, Inv));
        }

        static Dictionary<string, string> Form(string s)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in s.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(new[] { '=' }, 2);
                d[WebUtility.UrlDecode(kv[0])] = kv.Length > 1 ? WebUtility.UrlDecode(kv[1]) : "";
            }
            return d;
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            int c;
            while ((c = s.ReadByte()) >= 0 && c != '\n')
            {
                if (sb.Length > 16000) throw new IOException("header too long");
                if (c != '\r') sb.Append((char)c);
            }
            return sb.ToString();
        }

        void Handle(TcpClient client)
        {
            client.ReceiveTimeout = client.SendTimeout = 60000;
            var stream = new BufferedStream(client.GetStream(), 1 << 16);
            // reads and writes go to the socket through separate paths
            var h = new Http { Stream = client.GetStream() };
            var first = ReadLine(stream).Split(' ');
            if (first.Length < 2) return;
            h.Method = first[0];
            var target = first[1].Split(new[] { '?' }, 2);
            h.Path = WebUtility.UrlDecode(target[0]);
            h.Query = Form(target.Length > 1 ? target[1] : "");
            string line;
            while ((line = ReadLine(stream)) != "")
            {
                var colon = line.IndexOf(':');
                if (colon > 0) h.Headers[line.Substring(0, colon)] = line.Substring(colon + 1).Trim();
                if (h.Headers.Count > 60) return;
            }
            long.TryParse(h.Header("Content-Length"), out h.Length);
            try { Route(h, stream, IsThisPc(client, h)); }
            catch (IOException) { throw; }
            catch (Exception e)
            {
                while (e is AggregateException) e = e.InnerException;
                h.Fail("400 Bad Request", e is OutOfMemoryException ? "The PC ran out of memory." : e.Message);
            }
        }

        // Only a browser on this PC, addressing it as localhost, skips the access code.
        static bool IsThisPc(TcpClient client, Http h)
        {
            var host = h.Header("Host").Split(':')[0];
            return IPAddress.IsLoopback(((IPEndPoint)client.Client.RemoteEndPoint).Address) && (host == "localhost" || host == "127.0.0.1");
        }

        bool TryCode(string code)
        {
            lock (items)
            {
                if (DateTime.UtcNow < lockedUntil) return false;
                if (code == Code) { failures = 0; return true; }
                if (++failures >= 10) { failures = 0; lockedUntil = DateTime.UtcNow.AddMinutes(5); }
                return false;
            }
        }

        bool SignedIn(Http h)
        {
            var cookie = h.Header("Cookie").Split(';').Select(c => c.Trim()).FirstOrDefault(c => c.StartsWith("im="));
            return cookie != null && TryCode(cookie.Substring(3));
        }

        string Cookie() { return "Set-Cookie: im=" + Code + "; Path=/; Max-Age=31536000; HttpOnly; SameSite=Lax\r\n"; }

        static byte[] Embedded(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                var m = new MemoryStream();
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        void Route(Http h, Stream body, bool thisPc)
        {
            bool get = h.Method == "GET" || h.Method == "HEAD";
            if (get && h.Path == "/")
            {
                var key = h.Arg("key");
                h.Send("200 OK", "text/html; charset=utf-8", Embedded("index.html"), key != null && TryCode(key) ? Cookie() : "");
                return;
            }
            if (get && h.Path == "/qrcode.js") { h.Send("200 OK", "text/javascript", Embedded("qrcode.js")); return; }

            // Other websites cannot add this header to their requests without permission, which is never given.
            if (!get && h.Header("X-App") != "1") { h.Fail("403 Forbidden", "Not allowed."); return; }
            if (!get && h.Path == "/api/login")
            {
                if (TryCode(h.Arg("code"))) h.Json(true, "200 OK", Cookie());
                else h.Fail("401 Unauthorized", DateTime.UtcNow < lockedUntil ? "Too many wrong codes. Wait 5 minutes." : "That code is not right.");
                return;
            }
            if (!thisPc && !SignedIn(h)) { h.Fail("401 Unauthorized", "Enter the access code shown on the PC."); return; }

            if (get && h.Path == "/api/state")
            {
                List<object> known;
                lock (items) known = items.Values.Select(Describe).ToList();
                var files = new DirectoryInfo(Results).GetFiles("merge-*").OrderByDescending(f => f.LastWriteTimeUtc).Take(60)
                    .Select(f => new Dictionary<string, object> { { "name", f.Name }, { "bytes", f.Length } }).ToList();
                h.Json(new Dictionary<string, object> {
                    { "video", Media.Ffmpeg != null }, { "items", known }, { "results", files }, { "folder", thisPc ? Results : null },
                    { "phone", thisPc ? Addresses().Select(a => a + "?key=" + Code).ToList() : null }, { "code", thisPc ? Code : null } });
            }
            else if (!get && h.Path == "/api/upload") Upload(h, body);
            else if (get && h.Path == "/api/thumb")
            {
                var item = Lookup(h.Arg("id"));
                if (item == null) h.Fail("404 Not Found", "Gone.");
                else h.Send("200 OK", "image/jpeg", File.ReadAllBytes(item.Thumb));
            }
            else if (!get && (h.Path == "/api/preview" || h.Path == "/api/render"))
            {
                if (h.Length <= 0 || h.Length > 100000) { h.Fail("400 Bad Request", "Bad request."); return; }
                var bytes = new byte[h.Length];
                for (int got = 0; got < bytes.Length; )
                {
                    int n = body.Read(bytes, got, bytes.Length - got);
                    if (n <= 0) return;
                    got += n;
                }
                var form = Form(Encoding.UTF8.GetString(bytes));
                var request = Parse(form);
                if (h.Path == "/api/render") h.Json(new Dictionary<string, object> { { "job", Jobs.Start(request, Results).Id } });
                else
                {
                    var side = (int)Number(form, "side", 800, 120, 1200);
                    using (var bmp = Jobs.Preview(request, side))
                    {
                        var m = new MemoryStream();
                        bmp.Save(m, ImageFormat.Jpeg);
                        h.Send("200 OK", "image/jpeg", m.ToArray());
                    }
                }
            }
            else if (h.Path == "/api/job" || h.Path == "/api/cancel")
            {
                var job = Jobs.Find(h.Arg("id"));
                if (job == null) { h.Fail("404 Not Found", "That job is gone. Was Image Merge restarted?"); return; }
                if (!get && h.Path == "/api/cancel") job.Cancel = true;
                h.Json(new Dictionary<string, object> { { "state", job.State }, { "done", job.Done }, { "total", job.Total }, { "file", job.File }, { "error", job.Error } });
            }
            else if (!get && h.Path == "/api/delete")
            {
                var path = ResultPath(h.Arg("name"));
                if (path != null) File.Delete(path);
                h.Json(true);
            }
            else if (get && h.Path.StartsWith("/files/")) Download(h, ResultPath(h.Path.Substring(7)));
            else h.Fail("404 Not Found", "Not found.");
        }

        Item Lookup(string id) { lock (items) { Item i; return items.TryGetValue(id ?? "", out i) ? i : null; } }

        static object Describe(Item i)
        {
            return new Dictionary<string, object> { { "id", i.Id }, { "name", i.Name }, { "video", i.IsVideo },
                { "w", i.Width }, { "h", i.Height }, { "seconds", Math.Round(i.Duration, 2) }, { "audio", i.HasAudio } };
        }

        void Upload(Http h, Stream body)
        {
            if (h.Length <= 0 || h.Length > MaxUpload) { h.Fail("413 Payload Too Large", "Files up to 2 GB can be added."); return; }
            var name = h.Arg("name") ?? "file";
            var ext = new string(Path.GetExtension(name.Replace('"', '_')).Where(c => c == '.' || char.IsLetterOrDigit(c)).ToArray()).ToLowerInvariant();
            var id = Guid.NewGuid().ToString("N");
            var path = Path.Combine(uploads, id + ext);   // never the sender's own file name
            using (var file = File.Create(path))
            {
                var buffer = new byte[1 << 16];
                for (long left = h.Length; left > 0; )
                {
                    int n = body.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (n <= 0) return;
                    file.Write(buffer, 0, n);
                    left -= n;
                }
            }
            var item = Media.Open(id, name, path);
            lock (items) items[id] = item;
            h.Json(Describe(item));
        }

        static double Number(Dictionary<string, string> f, string key, double fallback, double min, double max)
        {
            string s; double v;
            if (!f.TryGetValue(key, out s) || !double.TryParse(s, NumberStyles.Float, Inv, out v) || double.IsNaN(v)) v = fallback;
            return Math.Max(min, Math.Min(max, v));
        }

        Request Parse(Dictionary<string, string> f)
        {
            var r = new Request();
            string layers;
            f.TryGetValue("layers", out layers);
            foreach (var part in (layers ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Take(40))
            {
                var kv = part.Split(':');
                var item = Lookup(kv[0]);
                if (item == null) throw new ArgumentException("A layer is no longer on the PC. Remove it and add it again.");
                double w = 1;
                if (kv.Length > 1) double.TryParse(kv[1], NumberStyles.Float, Inv, out w);
                r.Layers.Add(new Layer { Item = item, Weight = Math.Max(0, Math.Min(2, w)) });
            }
            if (r.Layers.Count < 2) throw new ArgumentException("Add at least two layers.");
            MergeMode mode;
            string m;
            if (f.TryGetValue("mode", out m) && Enum.TryParse(m, true, out mode) && Enum.IsDefined(typeof(MergeMode), mode)) r.Options.Mode = mode;
            r.Options.Boost = Number(f, "boost", 1, 0, 2);
            r.Options.Seed = (int)Number(f, "seed", 1, 1, 100000);
            r.Options.Fill = !f.ContainsKey("fit") || f["fit"] != "contain";
            r.MaxSide = (int)Number(f, "size", 2000, 320, 4000);
            r.Fps = Number(f, "fps", 30, 1, 60);
            r.Seconds = Number(f, "seconds", 15, 0.5, 600);
            r.Time = Number(f, "time", 0, 0, 36000);
            r.Motion = Number(f, "motion", 0.35, 0, 2);
            r.Audio = !f.ContainsKey("audio") || f["audio"] == "1";
            r.Jpeg = !f.ContainsKey("format") || f["format"] != "png";
            return r;
        }

        string ResultPath(string name)
        {
            if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || !name.StartsWith("merge-")) return null;
            var path = Path.Combine(Results, name);
            return File.Exists(path) ? path : null;
        }

        // Range requests are needed for video playback on iPhone.
        static void Download(Http h, string path)
        {
            if (path == null) { h.Fail("404 Not Found", "That file is gone."); return; }
            var type = path.EndsWith(".mp4") ? "video/mp4" : path.EndsWith(".png") ? "image/png" : "image/jpeg";
            using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                long size = file.Length, from = 0, to = size - 1;
                var extra = "Accept-Ranges: bytes\r\n";
                if (h.Arg("dl") != null) extra += "Content-Disposition: attachment; filename=\"" + Path.GetFileName(path) + "\"\r\n";
                var range = h.Header("Range");
                var status = "200 OK";
                if (range.StartsWith("bytes="))
                {
                    var p = range.Substring(6).Split('-');
                    long a, b;
                    bool hasA = long.TryParse(p[0], out a), hasB = p.Length > 1 && long.TryParse(p[1], out b);
                    if (!long.TryParse(p.Length > 1 ? p[1] : "", out b)) b = size - 1;
                    if (hasA) { from = a; to = Math.Min(b, size - 1); }
                    else if (hasB) from = Math.Max(0, size - b);
                    if (from < 0 || from > to) { h.Head("416 Range Not Satisfiable", type, 0, "Content-Range: bytes */" + size + "\r\n"); return; }
                    status = "206 Partial Content";
                    extra += "Content-Range: bytes " + from + "-" + to + "/" + size + "\r\n";
                }
                h.Head(status, type, to - from + 1, extra);
                if (h.Method == "HEAD") return;
                file.Position = from;
                var buffer = new byte[1 << 16];
                for (long left = to - from + 1; left > 0; )
                {
                    int n = file.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (n <= 0) break;
                    h.Stream.Write(buffer, 0, n);
                    left -= n;
                }
            }
        }
    }
}
