using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using VisualLogic.Companion;

namespace VisualLogicCompanion
{
    /// <summary>The app's own settings: %AppData%\VisualLogicCompanion\settings.json (port and the page's token).</summary>
    public sealed class Settings
    {
        public int Port = 8791;
        public string Token;
        /// <summary>"owner/name" of the GitHub repository releases come from; empty: no update check.</summary>
        public const string DefaultUpdateRepo = "BryceDavey/VisualLogicCompanion";
        public string UpdateRepo = DefaultUpdateRepo;
        public bool UpdateCheck = true;

        public static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VisualLogicCompanion"); }
        }

        /// <summary>Reads the settings, making a token (and the file) the first time.</summary>
        public static Settings Load(string dir)
        {
            var s = new Settings();
            string path = Path.Combine(dir, "settings.json");
            string error;
            var o = File.Exists(path) ? MiniJson.ParseObject(File.ReadAllText(path), out error) : null;
            if (o != null)
            {
                long port = o.Long("port", 8791);
                if (port > 0 && port < 65536) s.Port = (int)port;
                s.Token = o.Str("token");
                s.UpdateRepo = o.Str("updateRepo", DefaultUpdateRepo);
                s.UpdateCheck = o.Bool("updateCheck", true);
            }
            if (string.IsNullOrEmpty(s.Token) || s.Token.Length < 32 || o == null || !o.Has("updateRepo"))
            {
                if (string.IsNullOrEmpty(s.Token) || s.Token.Length < 32) s.Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
                Directory.CreateDirectory(dir);
                File.WriteAllText(path, MiniJson.Write(new JObj().Set("port", (long)s.Port).Set("token", s.Token)
                    .Set("updateRepo", s.UpdateRepo).Set("updateCheck", s.UpdateCheck)));
            }
            return s;
        }
    }

    public static class Program
    {
        public static int Main(string[] args)
        {
            string storage = ModFiles.DefaultStorageRoot, settingsDir = Settings.DefaultDir;
            int port = -1;
            bool browser = true, updated = false;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--port": port = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                    case "--storage": storage = args[++i]; break;
                    case "--settings": settingsDir = args[++i]; break;
                    case "--no-browser": browser = false; break;
                    case "--updated-from": updated = true; browser = false; i++; break;
                    case "--rollback": return Rollback();
                    case "--version": Console.WriteLine(Link.AppName + " " + Link.AppVersion + " (protocol " + Envelope.Protocol + ")"); return 0;
                    default:
                        Console.WriteLine("Usage: VisualLogicCompanion [--port N] [--no-browser] [--storage DIR] [--settings DIR] [--version]");
                        return 2;
                }
            }

            var settings = Settings.Load(settingsDir);
            var updates = new UpdateService(settings.UpdateRepo, settings.UpdateCheck);
            var link = new Link(storage) { LatestRelease = () => updates.Latest };
            var web = new WebHost(link, settings.Token, port >= 0 ? port : settings.Port, updates);
            try { web.Start(); }
            catch (Exception ex)
            {
                Console.WriteLine("Couldn't listen on 127.0.0.1:" + (port >= 0 ? port : settings.Port) + " or the nine ports after it: " + ex.Message);
                return 1;
            }

            string url = "http://127.0.0.1:" + web.Port + "/#token=" + settings.Token;
            Console.WriteLine(Link.AppName + " " + Link.AppVersion + " (companion protocol " + Envelope.Protocol + ")");
            Console.WriteLine("Page: " + url);
            Console.WriteLine("Only this PC can open it. Keep the link to yourself: it carries the page's key.");
            Console.WriteLine("Looking for Visual Logic in " + storage);
            Console.WriteLine("Close this window or press Ctrl+C to stop.");
            if (updated && UpdateService.SelfPath != null)
            {
                UpdateService.ReportStarted(UpdateService.SelfPath);
                Console.WriteLine("Updated to " + Link.AppVersion + ". The previous version is kept: run with --rollback to go back.");
            }
            if (browser)
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception) { Console.WriteLine("Open the page link above in your browser."); }
            }

            var stop = new ManualResetEventSlim(false);
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; stop.Set(); };
            AppDomain.CurrentDomain.ProcessExit += (s, e) => { stop.Set(); link.Stop(); };
            string lastStatus = null;
            while (!stop.Wait(250))
            {
                try { link.Tick(); }
                catch (Exception ex) { Console.WriteLine("Error: " + ex.Message); }
                updates.MaybeCheck();
                if (updates.SwapRequested)
                {
                    updates.SwapRequested = false;
                    string self = UpdateService.SelfPath, error;
                    link.Stop();
                    web.Dispose();
                    Console.WriteLine("Installing " + updates.Latest.Version + "…");
                    if (UpdateService.SwapAndHandOver(self, out error)) return 0; // the new version runs the page now
                    Console.WriteLine(error);
                    updates.Failed(error);
                    web = new WebHost(link, settings.Token, port >= 0 ? port : settings.Port, updates);
                    web.Start();
                }
                string now = link.Status().Str("link");
                if (now != lastStatus)
                {
                    Console.WriteLine(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + Describe(link, now));
                    lastStatus = now;
                }
            }
            link.Stop();
            web.Dispose();
            return 0;
        }

        /// <summary>--rollback: put the previous version back and start it.</summary>
        static int Rollback()
        {
            string self = UpdateService.SelfPath;
            if (self == null || !File.Exists(Updater.OldPath(self))) { Console.WriteLine("No previous version to go back to."); return 1; }
            Updater.Restore(self);
            Console.WriteLine("Went back to the previous version: start the app again.");
            return 0;
        }

        static string Describe(Link link, string status)
        {
            var s = link.Status();
            var mod = s.Obj("mod");
            if (status == "connected" && mod != null)
                return "Connected to Visual Logic " + mod.Str("modVersion") + " (" + mod.Str("role") + ", " + mod.Str("world") + ")";
            return s.Str("banner", status);
        }
    }
}
