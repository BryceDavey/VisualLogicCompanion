using System;
using System.Collections.Generic;

namespace VisualLogic.Companion
{
    /// <summary>One command from the app's commands file (docs/companion-protocol.md, section 7.2).</summary>
    public class CompanionCommand
    {
        public long Id;
        public string Name;
        public JObj Args;
        public long ExpiresMs;
    }

    /// <summary>
    /// Which commands to run, each at most once, and their results (sections 7.2 and 7.3). Commands run in id order;
    /// handledUpTo only ever moves past a command that has a result, so a command that waits for the rate limit keeps
    /// its place. A new app instance starts over.
    /// </summary>
    public class CommandLedger
    {
        public const int KeepResults = 64;
        public const int MaxPerSecond = 10;

        public static readonly string[] FinalCodes = { "ok", "unsupported", "denied", "not_found", "invalid", "busy", "expired", "failed" };

        string instance;
        long handledUpTo;
        readonly List<JObj> results = new List<JObj>();
        readonly Queue<long> recentRuns = new Queue<long>();

        public string Instance { get { return instance; } }
        public long HandledUpTo { get { return handledUpTo; } }
        public int ResultCount { get { return results.Count; } }

        /// <summary>
        /// Reads a commands body and returns the commands to run now, in id order. Expired ones get their result here.
        /// False when the body isn't a commands file (nothing changes).
        /// </summary>
        public bool Take(JObj body, long nowMs, List<CompanionCommand> toRun)
        {
            toRun.Clear();
            if (body == null) return false;
            string inst = body.Str("instance");
            var list = body.List("commands");
            if (string.IsNullOrEmpty(inst) || list == null) return false;
            if (inst != instance) { instance = inst; handledUpTo = 0; results.Clear(); }

            var pending = new List<CompanionCommand>();
            foreach (var item in list)
            {
                var o = item as JObj;
                if (o == null) continue;
                long id = o.Long("id", -1);
                if (id <= handledUpTo) continue;
                pending.Add(new CompanionCommand { Id = id, Name = o.Str("name", ""), Args = o.Obj("args") ?? new JObj(), ExpiresMs = o.Long("expiresMs", 0) });
            }
            pending.Sort((a, b) => a.Id.CompareTo(b.Id));

            while (recentRuns.Count > 0 && nowMs - recentRuns.Peek() >= 1000) recentRuns.Dequeue();
            foreach (var c in pending)
            {
                if (c.ExpiresMs > 0 && c.ExpiresMs <= nowMs) { Result(c.Id, "expired", "Too late: it expired before Visual Logic read it."); continue; }
                if (recentRuns.Count >= MaxPerSecond) break; // the rest wait for the next read
                recentRuns.Enqueue(nowMs);
                toRun.Add(c);
                handledUpTo = Math.Max(handledUpTo, c.Id);
            }
            return true;
        }

        /// <summary>
        /// Records a command's result. "sent" is not final (a client passed it to the server); a later result for the
        /// same id replaces it. Unknown codes are kept as given: readers treat them as "failed".
        /// </summary>
        public void Result(long id, string code, string message)
        {
            if (id > handledUpTo) handledUpTo = id;
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Long("id", -1) != id) continue;
                results.RemoveAt(i);
                break;
            }
            results.Add(new JObj().Set("id", id).Set("ok", code == "ok").Set("code", code).Set("message", message ?? ""));
            while (results.Count > KeepResults) results.RemoveAt(0);
        }

        /// <summary>The results file's body.</summary>
        public JObj Body()
        {
            var list = new List<object>();
            foreach (var r in results) list.Add(r);
            return new JObj().Set("instance", instance ?? "").Set("handledUpTo", handledUpTo).Set("results", list);
        }
    }

    /// <summary>Whether a hello file's heartbeat is fresh (section 5.4).</summary>
    public static class Presence
    {
        /// <summary>The interval a hello states, kept to 0.5..60 s so a bad file can't keep a peer "present" forever.</summary>
        public static long Interval(JObj hello)
        {
            return Math.Max(500, Math.Min(60000, hello.Long("intervalMs", 2000)));
        }

        /// <summary>True while heartbeatMs is less than three intervals old (and not from the future beyond a minute).</summary>
        public static bool Fresh(JObj hello, long nowMs)
        {
            if (hello == null) return false;
            long beat = hello.Long("heartbeatMs", 0);
            if (beat <= 0 || beat > nowMs + 60000) return false;
            return nowMs - beat < 3 * Interval(hello);
        }

        /// <summary>The "1.0" style version as major and minor; false if it isn't one.</summary>
        public static bool ParseProtocol(string protocol, out int major, out int minor)
        {
            major = minor = 0;
            if (protocol == null) return false;
            var p = protocol.Split('.');
            return p.Length == 2 && int.TryParse(p[0], out major) && int.TryParse(p[1], out minor) && major >= 0 && minor >= 0;
        }
    }
}
