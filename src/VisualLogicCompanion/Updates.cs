using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using VisualLogic.Companion;

namespace VisualLogicCompanion
{
    /// <summary>The latest release as GitHub's API names it, and what it can do (its companion-release.json).</summary>
    public sealed class ReleaseInfo
    {
        public const string ExeAsset = "VisualLogicCompanion.exe";
        public const string SumsAsset = "SHA256SUMS.txt";
        public const string MetaAsset = "companion-release.json";

        public string Version = "", Tag = "", Notes = "", PageUrl = "", ExeUrl, SumsUrl, MetaUrl;
        public string Protocol = "";
        public readonly List<long> Majors = new List<long>();
        public readonly List<string> Capabilities = new List<string>();

        /// <summary>Does this release speak the mod's protocol (same major, minor at least) and know these capabilities?</summary>
        public bool Covers(int major, int minor, List<string> capabilities)
        {
            int maj, min;
            if (!Presence.ParseProtocol(Protocol, out maj, out min) || maj != major || min < minor) return false;
            foreach (var c in capabilities) if (!Capabilities.Contains(c)) return false;
            return true;
        }

        public JObj ToJson()
        {
            return new JObj().Set("version", Version).Set("notes", Notes).Set("page", PageUrl).Set("protocol", Protocol);
        }
    }

    /// <summary>
    /// Asks GitHub's public API for the latest release of one repository (no login), and downloads its assets, only
    /// from that repository's release download URLs, over HTTPS.
    /// </summary>
    public sealed class UpdateChecker
    {
        static readonly Regex RepoName = new Regex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9._-]{1,100}$");
        const long MaxDownload = 300L * 1024 * 1024;

        readonly HttpClient http;
        public readonly string Repo;

        public UpdateChecker(string repo, HttpMessageHandler handler = null)
        {
            Repo = repo;
            http = handler != null ? new HttpClient(handler) : new HttpClient();
            http.Timeout = TimeSpan.FromSeconds(60);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("VisualLogicCompanion/" + Link.AppVersion);
        }

        public static bool ValidRepo(string repo) { return repo != null && RepoName.IsMatch(repo) && !repo.Contains(".."); }

        /// <summary>Where this repository's release assets live: nothing is downloaded from anywhere else.</summary>
        public string DownloadPrefix { get { return "https://github.com/" + Repo + "/releases/download/"; } }

        /// <summary>The latest release, or null and why. Drafts, pre-releases and assets from elsewhere are refused.</summary>
        public ReleaseInfo Latest(out string error)
        {
            error = null;
            if (!ValidRepo(Repo)) { error = "No update repository set."; return null; }
            string text;
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + Repo + "/releases/latest");
                req.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var resp = http.SendAsync(req).Result)
                {
                    if ((int)resp.StatusCode == 404) { error = "No releases yet."; return null; }
                    if (!resp.IsSuccessStatusCode) { error = "GitHub answered " + (int)resp.StatusCode + "."; return null; }
                    text = resp.Content.ReadAsStringAsync().Result;
                }
            }
            catch (Exception ex) { error = "Couldn't reach GitHub: " + Inner(ex).Message; return null; }
            var r = Parse(text, out error);
            if (r == null) return null;
            if (r.MetaUrl != null)
            {
                string meta;
                if (TryGetText(r.MetaUrl, out meta, out error)) ReadMeta(r, meta);
                else return null;
            }
            return r;
        }

        /// <summary>Reads GitHub's release JSON. Public for tests.</summary>
        public ReleaseInfo Parse(string json, out string error)
        {
            error = null;
            var o = MiniJson.ParseObject(json, out error);
            if (o == null) { error = "GitHub's answer wasn't readable: " + error; return null; }
            if (o.Bool("draft") || o.Bool("prerelease")) { error = "The latest release is a draft or pre-release."; return null; }
            var r = new ReleaseInfo { Tag = o.Str("tag_name", ""), Notes = o.Str("body", ""), PageUrl = o.Str("html_url", "") };
            SemVer v;
            if (!SemVer.TryParse(r.Tag, out v) || v.PreRelease) { error = "The latest release has no version in its tag."; return null; }
            r.Version = v.Major + "." + v.Minor + "." + v.Patch;
            if (!r.PageUrl.StartsWith("https://github.com/" + Repo + "/", StringComparison.Ordinal)) r.PageUrl = "https://github.com/" + Repo + "/releases";
            var assets = o.List("assets");
            if (assets != null)
                foreach (var item in assets)
                {
                    var a = item as JObj;
                    if (a == null) continue;
                    string name = a.Str("name", ""), url = a.Str("browser_download_url", "");
                    if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue; // only this repository's own downloads
                    if (name == ReleaseInfo.ExeAsset) r.ExeUrl = url;
                    else if (name == ReleaseInfo.SumsAsset) r.SumsUrl = url;
                    else if (name == ReleaseInfo.MetaAsset) r.MetaUrl = url;
                }
            return r;
        }

        /// <summary>Fills a release's protocol, majors and capabilities from its companion-release.json. Public for tests.</summary>
        public static void ReadMeta(ReleaseInfo r, string json)
        {
            string error;
            var o = MiniJson.ParseObject(json, out error);
            if (o == null) return;
            r.Protocol = o.Str("protocol", "");
            var majors = o.List("majors");
            if (majors != null) foreach (var m in majors) if (m is long) r.Majors.Add((long)m);
            var caps = o.List("capabilities");
            if (caps != null) foreach (var c in caps) if (c is string) r.Capabilities.Add((string)c);
        }

        bool TryGetText(string url, out string text, out string error)
        {
            text = null;
            var bytes = Download(url, 1024 * 1024, out error);
            if (bytes == null) return false;
            text = Encoding.UTF8.GetString(bytes);
            return true;
        }

        /// <summary>Downloads one of this repository's release assets (HTTPS, size-capped). Null and why on failure.</summary>
        public byte[] Download(string url, long maxBytes, out string error)
        {
            error = null;
            if (url == null || !url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) { error = "Refused a download from outside the release."; return null; }
            try
            {
                using (var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).Result)
                {
                    if (!resp.IsSuccessStatusCode) { error = "The download failed (" + (int)resp.StatusCode + ")."; return null; }
                    if (resp.RequestMessage != null && resp.RequestMessage.RequestUri != null && resp.RequestMessage.RequestUri.Scheme != "https")
                    { error = "Refused a download that left HTTPS."; return null; }
                    using (var s = resp.Content.ReadAsStreamAsync().Result)
                    {
                        var ms = new MemoryStream();
                        var buf = new byte[81920];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            ms.Write(buf, 0, n);
                            if (ms.Length > Math.Min(maxBytes, MaxDownload)) { error = "The download is larger than expected."; return null; }
                        }
                        return ms.ToArray();
                    }
                }
            }
            catch (Exception ex) { error = "The download failed: " + Inner(ex).Message; return null; }
        }

        static Exception Inner(Exception ex) { while (ex.InnerException != null) ex = ex.InnerException; return ex; }
    }

    /// <summary>Verifying and swapping the app's own exe (spec section 12). File work only, so it's testable.</summary>
    public static class Updater
    {
        public static string NewPath(string appPath) { return Path.Combine(Path.GetDirectoryName(appPath), "VisualLogicCompanion.new.exe"); }
        public static string OldPath(string appPath) { return Path.Combine(Path.GetDirectoryName(appPath), "VisualLogicCompanion.old.exe"); }
        public static string OkPath(string appPath) { return Path.Combine(Path.GetDirectoryName(appPath), "update-ok.txt"); }

        public static string Sha256(byte[] data) { return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(); }

        /// <summary>The hash SHA256SUMS.txt gives for this file ("hash  name" or "hash *name"), or null.</summary>
        public static string ExpectedHash(string sums, string file)
        {
            if (sums == null) return null;
            foreach (var raw in sums.Split('\n'))
            {
                var line = raw.Trim();
                int space = line.IndexOf(' ');
                if (space != 64) continue;
                string name = line.Substring(space).Trim().TrimStart('*');
                if (name == file) return line.Substring(0, 64).ToLowerInvariant();
            }
            return null;
        }

        /// <summary>
        /// Downloads the release's exe and checksums, and writes the exe beside the app only if its SHA-256 matches.
        /// </summary>
        public static bool Fetch(UpdateChecker checker, ReleaseInfo r, string appPath, out string error)
        {
            if (r.ExeUrl == null || r.SumsUrl == null) { error = "The release lacks " + ReleaseInfo.ExeAsset + " or " + ReleaseInfo.SumsAsset + "."; return false; }
            var sums = checker.Download(r.SumsUrl, 64 * 1024, out error);
            if (sums == null) return false;
            string expected = ExpectedHash(Encoding.UTF8.GetString(sums), ReleaseInfo.ExeAsset);
            if (expected == null) { error = "The release's checksums don't list " + ReleaseInfo.ExeAsset + "."; return false; }
            var exe = checker.Download(r.ExeUrl, 300L * 1024 * 1024, out error);
            if (exe == null) return false;
            return Verified(exe, expected, NewPath(appPath), out error);
        }

        /// <summary>Writes the file only if its SHA-256 is the expected one. Public for tests.</summary>
        public static bool Verified(byte[] data, string expected, string path, out string error)
        {
            error = null;
            if (Sha256(data) != (expected ?? "").ToLowerInvariant())
            {
                try { File.Delete(path); } catch (Exception) { }
                error = "The download's checksum doesn't match the release's: not installed.";
                return false;
            }
            File.WriteAllBytes(path, data);
            return true;
        }

        /// <summary>The verified new exe takes the app's place; the running one becomes the .old one (kept for rollback).</summary>
        public static void Swap(string appPath)
        {
            string old = OldPath(appPath), fresh = NewPath(appPath);
            if (!File.Exists(fresh)) throw new FileNotFoundException("No verified update to install.", fresh);
            if (File.Exists(old)) File.Delete(old);
            File.Move(appPath, old);  // Windows lets a running exe be renamed
            try { File.Move(fresh, appPath); }
            catch { File.Move(old, appPath); throw; }
            try { File.Delete(OkPath(appPath)); } catch (Exception) { }
        }

        /// <summary>Puts the .old exe back in the app's place (a failed update, or --rollback). The replaced one is kept as .new.</summary>
        public static void Restore(string appPath)
        {
            string old = OldPath(appPath), fresh = NewPath(appPath);
            if (!File.Exists(old)) throw new FileNotFoundException("No previous version to go back to.", old);
            if (File.Exists(fresh)) File.Delete(fresh);
            if (File.Exists(appPath)) File.Move(appPath, fresh);
            File.Move(old, appPath);
        }
    }
}
