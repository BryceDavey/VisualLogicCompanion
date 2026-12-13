using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using VisualLogic.Companion;

namespace VisualLogicCompanion
{
    /// <summary>
    /// The update check (at start, then every 6 hours) and the user's click to update (spec section 12). The click only
    /// downloads and verifies here; the main loop does the swap, because the page and link must stop first.
    /// </summary>
    public sealed class UpdateService
    {
        public static readonly TimeSpan Every = TimeSpan.FromHours(6);

        readonly object gate = new object();
        readonly UpdateChecker checker;
        readonly bool enabled;
        ReleaseInfo latest;
        string checkError = "", applyMessage = "";
        DateTime lastCheck = DateTime.MinValue;
        bool checking, applying;
        public volatile bool SwapRequested;

        public UpdateService(string repo, bool enabled, System.Net.Http.HttpMessageHandler handler = null)
        {
            this.enabled = enabled && UpdateChecker.ValidRepo(repo);
            checker = new UpdateChecker(repo ?? "", handler);
        }

        public ReleaseInfo Latest { get { lock (gate) return latest; } }

        /// <summary>The running exe, when this is the published single-file app (a copy run from source can't replace itself).</summary>
        public static string SelfPath
        {
            get
            {
#pragma warning disable IL3000 // empty in the single-file app: that's the test
                if (!string.IsNullOrEmpty(typeof(UpdateService).Assembly.Location)) return null; // not single-file: run from source
#pragma warning restore IL3000
                var p = Environment.ProcessPath;
                return p != null && Path.GetFileName(p).Equals(ReleaseInfo.ExeAsset, StringComparison.OrdinalIgnoreCase) ? p : null;
            }
        }

        public bool Available
        {
            get
            {
                SemVer app, newest;
                var r = Latest;
                return r != null && SemVer.TryParse(Link.AppVersion, out app) && SemVer.TryParse(r.Version, out newest) && newest.CompareTo(app) > 0;
            }
        }

        /// <summary>Checks now if it's time (or forced). Runs on a worker thread; never blocks the caller.</summary>
        public void MaybeCheck(bool force = false)
        {
            if (!enabled) return;
            lock (gate)
            {
                if (checking || (!force && DateTime.UtcNow - lastCheck < Every)) return;
                checking = true;
                lastCheck = DateTime.UtcNow;
            }
            ThreadPool.QueueUserWorkItem(_ => CheckNow());
        }

        /// <summary>One check, on this thread. Public for tests.</summary>
        public void CheckNow()
        {
            string error;
            var r = checker.Latest(out error);
            lock (gate)
            {
                if (r != null) latest = r;
                checkError = error ?? "";
                checking = false;
            }
        }

        /// <summary>The user clicked Update: download and verify beside the app, then ask the main loop to swap.</summary>
        public string Apply()
        {
            var r = Latest;
            string self = SelfPath;
            if (r == null || !Available) return "No newer release to install.";
            if (self == null) return "This copy runs from source: download " + r.Version + " from " + r.PageUrl;
            lock (gate)
            {
                if (applying) return "Already updating.";
                applying = true;
                applyMessage = "Downloading " + r.Version + "…";
            }
            string error;
            bool ok = Updater.Fetch(checker, r, self, out error);
            lock (gate)
            {
                applying = ok;
                applyMessage = ok ? "Installing " + r.Version + ": the page reconnects in a few seconds." : error;
            }
            if (ok) SwapRequested = true;
            return ok ? "" : error;
        }

        public void Failed(string message) { lock (gate) { applying = false; applyMessage = message; } }

        public JObj ToJson()
        {
            lock (gate)
            {
                return new JObj().Set("enabled", enabled).Set("repo", enabled ? checker.Repo : "")
                    .Set("current", Link.AppVersion).Set("latest", latest != null ? latest.ToJson() : null)
                    .Set("available", latest != null && Available).Set("canApply", SelfPath != null)
                    .Set("checking", checking).Set("error", checkError).Set("applying", applying).Set("message", applyMessage);
            }
        }

        // ---------------------------------------------------------------- the swap (main thread, page and link stopped)

        /// <summary>
        /// Swaps in the verified new exe and starts it. True when it reported in (this process should exit); false when it
        /// didn't within 20 s, after putting this version back.
        /// </summary>
        public static bool SwapAndHandOver(string self, out string error)
        {
            error = null;
            Process child = null;
            try
            {
                Updater.Swap(self);
                child = Process.Start(new ProcessStartInfo(self, "--updated-from " + Link.AppVersion) { UseShellExecute = false });
                string ok = Updater.OkPath(self);
                var until = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < until)
                {
                    if (File.Exists(ok)) return true;
                    if (child.HasExited) break;
                    Thread.Sleep(200);
                }
                error = "The new version didn't start: kept " + Link.AppVersion + ".";
            }
            catch (Exception ex) { error = "The update couldn't be installed: " + ex.Message; }
            try { if (child != null && !child.HasExited) child.Kill(); } catch (Exception) { }
            try { if (File.Exists(Updater.OldPath(self))) Updater.Restore(self); } catch (Exception ex) { error += " Putting it back failed: " + ex.Message; }
            return false;
        }

        /// <summary>The new version is up and listening: tell the old one.</summary>
        public static void ReportStarted(string self)
        {
            try { File.WriteAllText(Updater.OkPath(self), Environment.ProcessId + " " + Link.AppVersion); } catch (Exception) { }
        }
    }
}
