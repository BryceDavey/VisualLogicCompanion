using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using VisualLogic.Companion;

namespace VisualLogicCompanion
{
    /// <summary>A command from the page, until Visual Logic gives its final result or it expires.</summary>
    public sealed class PendingCommand
    {
        public long Id;
        public string Name;
        public JObj Args;
        public long ExpiresMs;
        public string Code = "queued";
        public string Message = "";
        public long DoneMs;
        public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        public bool Final { get { return Done.IsSet; } }
    }

    /// <summary>
    /// The app's side of protocol 1 (docs/companion-protocol.md in Visual Logic). Tick() runs every 250 ms on one thread:
    /// heartbeat every 2 s into each Visual Logic storage folder, find the one whose mod hello is fresh, read its state and
    /// results, write pending commands. Everything the page sees comes from Status() and StateJson().
    /// </summary>
    public sealed class Link
    {
        public const string AppName = "Visual Logic Companion";
        /// <summary>From the project's Version (the one place to change it).</summary>
        public static readonly string AppVersion = VersionOf(typeof(Link).Assembly);

        static string VersionOf(System.Reflection.Assembly a)
        {
            var v = a.GetName().Version;
            return v == null ? "0.0.0" : v.Major + "." + v.Minor + "." + v.Build;
        }
        public const long HelloIntervalMs = 2000;
        public const long CommandTtlMs = 10000;
        public static readonly string[] AppCapabilities = { "state", "commands" };

        /// <summary>Which mod capability a command needs (section 7.4).</summary>
        public static string CapabilityFor(string command)
        {
            switch (command)
            {
                case "dashboard.press": return "dashboard.press";
                case "dashboard.switch": return "dashboard.switch";
                case "dashboard.slider": return "dashboard.slider";
                case "block.enabled": return "blocks.enabled";
                case "drills.enabled": return "drills";
                case "block.press": return "block.press";
            }
            return null;
        }

        public static long SystemClock() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }

        readonly string root;
        readonly Func<long> clock;
        readonly object gate = new object();
        public readonly string Instance = Guid.NewGuid().ToString("N").Substring(0, 12);

        List<string> candidates = new List<string>();
        readonly Dictionary<string, JObj> discoveries = new Dictionary<string, JObj>(StringComparer.OrdinalIgnoreCase);
        long lastScan = long.MinValue / 2, lastHello = long.MinValue / 2, appSeq, commandsSeq, nextId;
        string current, session, status = "searching", banner = "", stateBody;
        JObj modHello;
        long stateSeq = -1, stateReadMs, resultsSeq = -1;
        bool commandsDirty;
        readonly List<PendingCommand> pending = new List<PendingCommand>();

        public Link(string storageRoot, Func<long> clock = null)
        {
            root = storageRoot;
            this.clock = clock ?? SystemClock;
        }

        public string Folder { get { lock (gate) return current; } }

        /// <summary>The newest release the update check found (for the compatibility status), or null.</summary>
        public Func<ReleaseInfo> LatestRelease;

        /// <summary>The compatibility status (spec section 12) for the Visual Logic this app talks to, or would.</summary>
        CompatStatus Compat()
        {
            JObj discovery = null;
            if (current != null) discoveries.TryGetValue(current, out discovery);
            else foreach (var kv in discoveries) if (kv.Value.Bool("active") && !SpeaksMajor(kv.Value)) { discovery = kv.Value; break; }
            return Compatibility.Evaluate(AppVersion, discovery, modHello, LatestRelease != null ? LatestRelease() : null);
        }

        // ---------------------------------------------------------------- the page's side

        /// <summary>Queues a command. Answered at once (without writing it) when Visual Logic isn't there or can't do it.</summary>
        public PendingCommand Submit(string name, JObj args)
        {
            lock (gate)
            {
                long now = clock();
                var c = new PendingCommand { Id = ++nextId, Name = name ?? "", Args = args ?? new JObj(), ExpiresMs = now + CommandTtlMs };
                pending.Add(c);
                string need = CapabilityFor(c.Name);
                if (current == null) Finish(c, "offline", "Visual Logic isn't answering. Is the game running with a world loaded?", now);
                else if (need == null || !HasCapability(need)) Finish(c, "unsupported", "This Visual Logic can't do '" + c.Name + "'" + (need == null ? "." : ": " + Why(need)));
                else commandsDirty = true;
                return c;
            }
        }

        string Why(string capability)
        {
            string remote = modHello != null ? modHello.Str("remote", "full") : "full";
            if (remote == "view") return "this server lets companions look but not act.";
            if (remote == "off") return "this server has companions turned off.";
            return "update Visual Logic.";
        }

        bool HasCapability(string capability)
        {
            var caps = modHello != null ? modHello.List("capabilities") : null;
            if (caps == null) return false;
            foreach (var c in caps) if (c as string == capability) return true;
            return false;
        }

        void Finish(PendingCommand c, string code, string message, long now = 0)
        {
            c.Code = code;
            c.Message = message ?? "";
            c.DoneMs = now != 0 ? now : clock();
            c.Done.Set();
        }

        /// <summary>The status object for the page: link state, versions, banner, the mod's hello.</summary>
        public JObj Status()
        {
            lock (gate)
            {
                long now = clock();
                return new JObj()
                    .Set("app", new JObj().Set("name", AppName).Set("version", AppVersion).Set("protocol", Envelope.Protocol).Set("instance", Instance))
                    .Set("link", status)
                    .Set("banner", banner)
                    .Set("folder", current != null ? Path.GetFileName(current) : null)
                    .Set("mod", modHello)
                    .Set("compat", Compat().ToJson())
                    .Set("stateAgeMs", stateBody != null ? now - stateReadMs : -1L);
            }
        }

        /// <summary>The newest state body as Visual Logic wrote it (JSON text), or "null".</summary>
        public string StateJson() { lock (gate) return stateBody ?? "null"; }

        // ---------------------------------------------------------------- the loop

        public void Tick()
        {
            lock (gate)
            {
                long now = clock();
                if (now - lastScan >= (candidates.Count == 0 ? 2000 : 10000)) Scan(now);
                if (now - lastHello >= HelloIntervalMs) { lastHello = now; WriteHello(now); }
                FindCurrent(now);
                if (current != null)
                {
                    ReadState(now);
                    ReadResults(now);
                }
                Expire(now);
                if (commandsDirty && current != null) WriteCommands();
            }
        }

        /// <summary>On exit: take the hello and commands away so Visual Logic goes idle at its next look.</summary>
        public void Stop()
        {
            lock (gate)
            {
                foreach (var d in candidates)
                {
                    ModFiles.Delete(Path.Combine(d, ModFiles.AppHello));
                    ModFiles.Delete(Path.Combine(d, ModFiles.Commands));
                }
            }
        }

        void Scan(long now)
        {
            lastScan = now;
            candidates = ModFiles.Candidates(root);
            discoveries.Clear();
            foreach (var d in candidates)
            {
                long seq; string body, error;
                var o = ModFiles.ReadBody(Path.Combine(d, ModFiles.Discovery), "mod", out seq, out body, out error);
                if (o != null) discoveries[d] = o;
            }
        }

        static bool SpeaksMajor(JObj discovery)
        {
            var majors = discovery.List("majors");
            if (majors == null) return false;
            foreach (var m in majors) if (m is long && (long)m == Envelope.Major) return true;
            return false;
        }

        void WriteHello(long now)
        {
            string text = Envelope.Wrap("app", ++appSeq, MiniJson.Write(new JObj()
                .Set("app", AppName).Set("appVersion", AppVersion).Set("protocol", Envelope.Protocol).Set("instance", Instance)
                .Set("capabilities", new List<object>(AppCapabilities)).Set("heartbeatMs", now).Set("intervalMs", HelloIntervalMs)));
            foreach (var d in candidates)
            {
                JObj disc;
                // a Visual Logic that doesn't speak our major never reads this file: leave its folder alone
                if (discoveries.TryGetValue(d, out disc) && !SpeaksMajor(disc)) continue;
                ModFiles.WriteAtomic(Path.Combine(d, ModFiles.AppHello), text);
            }
        }

        void FindCurrent(long now)
        {
            string best = null;
            JObj bestHello = null;
            long bestBeat = long.MinValue;
            foreach (var d in candidates)
            {
                long seq; string body, error;
                var hello = ModFiles.ReadBody(Path.Combine(d, ModFiles.ModHello), "mod", out seq, out body, out error);
                if (hello == null)
                {
                    // caught mid-write: keep the folder we had for this poll
                    if (d == current && error != "missing" && modHello != null && Presence.Fresh(modHello, now)) { best = d; bestHello = modHello; bestBeat = long.MaxValue; }
                    continue;
                }
                if (!hello.Bool("active", true) || !Presence.Fresh(hello, now)) continue;
                long beat = hello.Long("heartbeatMs");
                if (beat > bestBeat) { best = d; bestHello = hello; bestBeat = beat; }
            }

            if (best == null)
            {
                if (current != null) commandsDirty = true; // resend whatever is still pending when it's back
                current = null;
                modHello = null;
                stateBody = null;
                Describe(null);
                return;
            }
            string newSession = bestHello.Str("session", "");
            if (best != current || newSession != session)
            {
                current = best;
                session = newSession;
                stateBody = null;
                stateSeq = -1;
                resultsSeq = -1;
                commandsDirty = true; // a new world or a reconnect: send what hasn't expired again
            }
            modHello = bestHello;
            Describe(bestHello);
        }

        /// <summary>The link state and the version banner (section 4's mismatch table).</summary>
        void Describe(JObj hello)
        {
            if (hello != null)
            {
                status = "connected";
                banner = ""; // how well this app fits that Visual Logic is the compat status's job
                return;
            }
            if (candidates.Count == 0) { status = "searching"; banner = "Visual Logic hasn't run on this PC yet. Start Space Engineers with Visual Logic in your world."; return; }
            foreach (var kv in discoveries)
                if (kv.Value.Bool("active") && !SpeaksMajor(kv.Value))
                {
                    status = "incompatible";
                    banner = "Visual Logic " + kv.Value.Str("modVersion", "?") + " doesn't speak companion protocol " + Envelope.Major
                        + ". Get the companion version made for it.";
                    return;
                }
            status = "waiting";
            banner = "Waiting for Visual Logic: load a world in Space Engineers.";
        }

        void ReadState(long now)
        {
            long seq; string body, error;
            var o = ModFiles.ReadBody(Path.Combine(current, ModFiles.State), "state", out seq, out body, out error);
            if (o == null || o.Str("session", "") != session) return; // half-written, or from before: next poll
            if (seq == stateSeq && stateBody != null) return;
            stateSeq = seq;
            stateBody = body;
            stateReadMs = now;
        }

        void ReadResults(long now)
        {
            long seq; string body, error;
            var o = ModFiles.ReadBody(Path.Combine(current, ModFiles.Results), "results", out seq, out body, out error);
            if (o == null || o.Str("instance") != Instance || seq == resultsSeq) return;
            resultsSeq = seq;
            var list = o.List("results");
            if (list == null) return;
            foreach (var item in list)
            {
                var r = item as JObj;
                if (r == null) continue;
                long id = r.Long("id", -1);
                foreach (var c in pending)
                {
                    if (c.Id != id || c.Final) continue;
                    string code = r.Str("code", "failed");
                    if (code == "sent") { c.Code = "sent"; continue; } // a multiplayer client passed it on: the server answers later
                    Finish(c, code, r.Str("message", ""), now);
                    commandsDirty = true;
                }
            }
        }

        void Expire(long now)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var c = pending[i];
                if (!c.Final && now > c.ExpiresMs + 2000)
                {
                    Finish(c, "expired", "Visual Logic didn't answer in time.", now);
                    commandsDirty = true;
                }
                if (c.Final && now - c.DoneMs > 60000) pending.RemoveAt(i);
            }
        }

        void WriteCommands()
        {
            var list = new List<object>();
            foreach (var c in pending)
                if (!c.Final)
                    list.Add(new JObj().Set("id", c.Id).Set("name", c.Name).Set("args", c.Args).Set("expiresMs", c.ExpiresMs));
            string text = Envelope.Wrap("commands", ++commandsSeq, MiniJson.Write(new JObj().Set("instance", Instance).Set("commands", list)));
            if (ModFiles.WriteAtomic(Path.Combine(current, ModFiles.Commands), text)) commandsDirty = false;
        }
    }
}
