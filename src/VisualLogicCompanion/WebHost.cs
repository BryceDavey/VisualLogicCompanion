using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using VisualLogic.Companion;

namespace VisualLogicCompanion
{
    /// <summary>
    /// A small HTTP server on 127.0.0.1 only (a plain TcpListener: no admin rights, no URL reservation).
    ///   GET  /               the page (holds no data, so no token)
    ///   GET  /api/status     link state, versions, the mod's hello
    ///   GET  /api/state      the player's state as Visual Logic wrote it
    ///   POST /api/commands   {"name":..., "args":{...}}: waits for Visual Logic's final result (up to 12 s)
    ///   GET  /api/update     the update check's result; POST /api/update/check checks now; POST /api/update/apply installs
    /// Every /api call needs "Authorization: Bearer &lt;token&gt;". Requests must name this server in Host (and Origin, when
    /// sent), so a web page elsewhere can't reach it by DNS rebinding or a cross-site form.
    /// </summary>
    public sealed class WebHost : IDisposable
    {
        const int MaxHeader = 16 * 1024, MaxBody = 64 * 1024, MaxClients = 16;
        static readonly TimeSpan CommandWait = TimeSpan.FromSeconds(12);

        readonly Link link;
        readonly UpdateService updates;
        readonly byte[] token;
        readonly int wantedPort;
        TcpListener listener;
        Thread acceptThread;
        volatile bool stopping;
        int clients;
        byte[] page;

        public WebHost(Link link, string token, int port, UpdateService updates = null)
        {
            this.link = link;
            this.updates = updates;
            this.token = Encoding.UTF8.GetBytes(token);
            wantedPort = port;
        }

        public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

        /// <summary>Listens on the port, or the next free one of the nine after it. Port 0 takes any free port.</summary>
        public void Start()
        {
            page = LoadPage();
            SocketException last = null;
            for (int p = wantedPort; p <= (wantedPort == 0 ? 0 : wantedPort + 9); p++)
            {
                try
                {
                    listener = new TcpListener(IPAddress.Loopback, p);
                    listener.Start();
                    last = null;
                    break;
                }
                catch (SocketException ex) { last = ex; listener = null; }
            }
            if (last != null) throw last;
            acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "Companion web" };
            acceptThread.Start();
        }

        static byte[] LoadPage()
        {
            using (var s = typeof(WebHost).Assembly.GetManifestResourceStream("VisualLogicCompanion.index.html"))
            {
                if (s == null) return Encoding.UTF8.GetBytes("<!doctype html><title>Visual Logic Companion</title><p>Page missing from this build.");
                var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        public void Dispose()
        {
            stopping = true;
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
        }

        void AcceptLoop()
        {
            while (!stopping)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { if (stopping) return; continue; }
                if (Interlocked.Increment(ref clients) > MaxClients) { Interlocked.Decrement(ref clients); c.Close(); continue; }
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { using (c) Handle(c); }
                    catch (Exception) { }
                    finally { Interlocked.Decrement(ref clients); }
                });
            }
        }

        // ---------------------------------------------------------------- one request

        void Handle(TcpClient c)
        {
            c.ReceiveTimeout = 5000;
            c.SendTimeout = 5000;
            var stream = c.GetStream();
            string method, path;
            Dictionary<string, string> headers;
            byte[] body;
            if (!ReadRequest(stream, out method, out path, out headers, out body)) { Send(stream, 400, "text/plain", "Bad request"); return; }

            string host;
            headers.TryGetValue("host", out host);
            if (!IsUs(host, false)) { Send(stream, 421, "text/plain", "This server only answers to 127.0.0.1:" + Port); return; }
            string origin;
            if (headers.TryGetValue("origin", out origin) && !IsUs(origin, true)) { Send(stream, 403, "text/plain", "Not from this page"); return; }

            int q = path.IndexOf('?');
            if (q >= 0) path = path.Substring(0, q);
            if (method == "GET" && (path == "/" || path == "/index.html")) { Send(stream, 200, "text/html; charset=utf-8", page); return; }
            if (!path.StartsWith("/api/")) { Send(stream, 404, "text/plain", "Not found"); return; }

            string auth;
            headers.TryGetValue("authorization", out auth);
            if (auth == null || !auth.StartsWith("Bearer ") || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(auth.Substring(7).Trim()), token))
            { SendJson(stream, 401, new JObj().Set("error", "Open the page from the companion's own link (it carries the token).")); return; }

            if (method == "GET" && path == "/api/status") { SendJson(stream, 200, link.Status()); return; }
            if (method == "GET" && path == "/api/state") { Send(stream, 200, "application/json; charset=utf-8", link.StateJson()); return; }
            if (updates != null && method == "GET" && path == "/api/update") { SendJson(stream, 200, updates.ToJson()); return; }
            if (updates != null && method == "POST" && path == "/api/update/check") { updates.MaybeCheck(true); SendJson(stream, 200, updates.ToJson()); return; }
            if (updates != null && method == "POST" && path == "/api/update/apply")
            {
                string error = updates.Apply();
                SendJson(stream, 200, new JObj().Set("ok", error.Length == 0).Set("message", error.Length == 0 ? "Installing: the page reconnects in a few seconds." : error));
                return;
            }
            if (method == "POST" && path == "/api/commands")
            {
                string error;
                var o = MiniJson.ParseObject(Encoding.UTF8.GetString(body), out error);
                if (o == null || string.IsNullOrEmpty(o.Str("name"))) { SendJson(stream, 400, new JObj().Set("error", "Send {\"name\":..., \"args\":{...}}.")); return; }
                var cmd = link.Submit(o.Str("name"), o.Obj("args"));
                cmd.Done.Wait(CommandWait);
                SendJson(stream, 200, new JObj().Set("id", cmd.Id).Set("final", cmd.Final).Set("ok", cmd.Code == "ok").Set("code", cmd.Code).Set("message", cmd.Message));
                return;
            }
            SendJson(stream, 404, new JObj().Set("error", "No " + method + " " + path));
        }

        /// <summary>Host "127.0.0.1:port" or "localhost:port" (or an Origin "http://" plus one of those).</summary>
        bool IsUs(string value, bool origin)
        {
            if (value == null) return false;
            value = value.Trim().ToLowerInvariant();
            if (origin)
            {
                if (!value.StartsWith("http://")) return false;
                value = value.Substring(7);
            }
            string port = ":" + Port.ToString(CultureInfo.InvariantCulture);
            return value == "127.0.0.1" + port || value == "localhost" + port;
        }

        static bool ReadRequest(Stream s, out string method, out string path, out Dictionary<string, string> headers, out byte[] body)
        {
            method = path = null; body = new byte[0];
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var head = new MemoryStream();
            int matched = 0;
            while (matched < 4)
            {
                int b = s.ReadByte();
                if (b < 0 || head.Length >= MaxHeader) return false;
                head.WriteByte((byte)b);
                matched = (b == '\r' && (matched == 0 || matched == 2)) || (b == '\n' && (matched == 1 || matched == 3)) ? matched + 1 : (b == '\r' ? 1 : 0);
            }
            var lines = Encoding.ASCII.GetString(head.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length != 3) return false;
            method = first[0];
            path = first[1];
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0) headers[lines[i].Substring(0, colon).Trim()] = lines[i].Substring(colon + 1).Trim();
            }
            string lengthText;
            if (headers.TryGetValue("content-length", out lengthText))
            {
                int length;
                if (!int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out length) || length > MaxBody) return false;
                body = new byte[length];
                int read = 0;
                while (read < length)
                {
                    int n = s.Read(body, read, length - read);
                    if (n <= 0) return false;
                    read += n;
                }
            }
            return true;
        }

        static void SendJson(Stream s, int code, JObj o) { Send(s, code, "application/json; charset=utf-8", MiniJson.Write(o)); }

        static void Send(Stream s, int code, string type, string text) { Send(s, code, type, Encoding.UTF8.GetBytes(text)); }

        static void Send(Stream s, int code, string type, byte[] data)
        {
            string reason = code == 200 ? "OK" : code == 400 ? "Bad Request" : code == 401 ? "Unauthorized" : code == 403 ? "Forbidden"
                : code == 404 ? "Not Found" : code == 421 ? "Misdirected Request" : "Error";
            var head = "HTTP/1.1 " + code + " " + reason + "\r\n"
                + "Content-Type: " + type + "\r\n"
                + "Content-Length: " + data.Length + "\r\n"
                + "Cache-Control: no-store\r\n"
                + "X-Content-Type-Options: nosniff\r\n"
                + "X-Frame-Options: DENY\r\n"
                + "Referrer-Policy: no-referrer\r\n"
                + "Content-Security-Policy: default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'\r\n"
                + "Connection: close\r\n\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            s.Write(data, 0, data.Length);
            s.Flush();
        }
    }
}
