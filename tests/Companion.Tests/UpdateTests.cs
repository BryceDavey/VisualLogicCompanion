using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VisualLogic.Companion;
using VisualLogicCompanion;
using Xunit;

/// <summary>Update check, compatibility status, checksum check and the exe swap (spec section 12). No real network.</summary>
public class UpdateTests
{
    const string Repo = "example-owner/VisualLogicCompanion";
    const string Prefix = "https://github.com/" + Repo + "/releases/download/v9.0.0/";

    /// <summary>Answers fixed URLs; anything else is a 404. Records what was asked.</summary>
    sealed class FakeGitHub : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
        public readonly List<string> Asked = new List<string>();
        public void Text(string url, string text) { Files[url] = Encoding.UTF8.GetBytes(text); }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri.ToString();
            Asked.Add(url);
            byte[] body;
            var resp = Files.TryGetValue(url, out body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") };
            resp.RequestMessage = request;
            return Task.FromResult(resp);
        }
    }

    static string ReleaseJson(string tag = "v9.0.0", bool prerelease = false, string assetRepo = Repo)
    {
        string p = "https://github.com/" + assetRepo + "/releases/download/" + tag + "/";
        return "{\"tag_name\":\"" + tag + "\",\"draft\":false,\"prerelease\":" + (prerelease ? "true" : "false")
            + ",\"body\":\"Faster pages.\",\"html_url\":\"https://github.com/" + Repo + "/releases/tag/" + tag + "\",\"assets\":["
            + "{\"name\":\"VisualLogicCompanion.exe\",\"browser_download_url\":\"" + p + "VisualLogicCompanion.exe\"},"
            + "{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"" + p + "SHA256SUMS.txt\"},"
            + "{\"name\":\"companion-release.json\",\"browser_download_url\":\"" + p + "companion-release.json\"}]}";
    }

    static FakeGitHub WithRelease(byte[] exe, string sumsFor = null)
    {
        var gh = new FakeGitHub();
        gh.Text("https://api.github.com/repos/" + Repo + "/releases/latest", ReleaseJson());
        gh.Text(Prefix + "companion-release.json", "{\"version\":\"9.0.0\",\"protocol\":\"1.3\",\"majors\":[1,2],\"capabilities\":[\"dashboards\",\"warp.drive\"]}");
        gh.Files[Prefix + "VisualLogicCompanion.exe"] = exe;
        gh.Text(Prefix + "SHA256SUMS.txt", Updater.Sha256(sumsFor != null ? Encoding.UTF8.GetBytes(sumsFor) : exe) + "  VisualLogicCompanion.exe\n");
        return gh;
    }

    // ---------------------------------------------------------------- versions

    [Fact]
    public void Versions_compare_by_number_and_a_pre_release_comes_first()
    {
        SemVer a, b, c, d;
        Assert.True(SemVer.TryParse("v0.10.0", out a));
        Assert.True(SemVer.TryParse("0.9.3", out b));
        Assert.True(SemVer.TryParse("0.10.0-beta.1", out c));
        Assert.True(SemVer.TryParse("1.2", out d));
        Assert.True(a.CompareTo(b) > 0);
        Assert.True(c.CompareTo(a) < 0);
        Assert.Equal(2, d.Minor);
        Assert.False(SemVer.TryParse("latest", out a));
        Assert.False(SemVer.TryParse("1.2.3.4", out a));
    }

    // ---------------------------------------------------------------- compatibility status

    static JObj Hello(string protocol, params string[] caps)
    {
        var list = new List<object>(Compatibility.KnownModCapabilities);
        foreach (var c in caps) list.Add(c);
        return new JObj().Set("modVersion", "0.30.0").Set("protocol", protocol).Set("capabilities", list).Set("gameVersion", "1.206.32");
    }

    static ReleaseInfo Release(string version, string protocol, long[] majors, params string[] caps)
    {
        var r = new ReleaseInfo { Version = version, Protocol = protocol };
        r.Majors.AddRange(majors);
        r.Capabilities.AddRange(Compatibility.KnownModCapabilities);
        r.Capabilities.AddRange(caps);
        return r;
    }

    [Fact]
    public void Same_protocol_and_known_capabilities_is_fully_compatible()
    {
        var s = Compatibility.Evaluate("0.1.0", null, Hello("1.0"), null);
        Assert.Equal("full", s.Level);
        Assert.False(s.UpdateHelps);
    }

    [Fact]
    public void A_newer_mod_is_working_but_not_the_best_and_the_update_helps_only_if_it_knows_more()
    {
        var hello = Hello("1.2", "turrets");
        var none = Compatibility.Evaluate("0.1.0", null, hello, null);
        Assert.Equal("partial", none.Level);
        Assert.False(none.UpdateHelps);
        Assert.Contains("No companion release knows these yet", none.Message);
        Assert.Equal(new[] { "turrets" }, none.UnknownCapabilities.ToArray());

        var tooLittle = Compatibility.Evaluate("0.1.0", null, hello, Release("0.2.0", "1.2", new long[] { 1 }));
        Assert.False(tooLittle.UpdateHelps); // knows the minor but not "turrets"
        var good = Compatibility.Evaluate("0.1.0", null, hello, Release("0.2.0", "1.2", new long[] { 1 }, "turrets"));
        Assert.True(good.UpdateHelps);
        Assert.Contains("0.2.0", good.Message);
        var notNewer = Compatibility.Evaluate("0.2.0", null, hello, Release("0.2.0", "1.2", new long[] { 1 }, "turrets"));
        Assert.False(notNewer.UpdateHelps);
    }

    [Fact]
    public void Without_a_common_major_it_is_not_compatible_and_says_why()
    {
        var discovery = new JObj().Set("modVersion", "3.0.0").Set("majors", new List<object> { 2L }).Set("active", true);
        var s = Compatibility.Evaluate("0.1.0", discovery, null, null);
        Assert.Equal("incompatible", s.Level);
        Assert.Contains("too old", s.Message);
        Assert.False(s.UpdateHelps);
        var fixedBy = Compatibility.Evaluate("0.1.0", discovery, null, Release("1.0.0", "2.0", new long[] { 2 }));
        Assert.True(fixedBy.UpdateHelps);
        Assert.Equal("unknown", Compatibility.Evaluate("0.1.0", null, null, null).Level);
    }

    // ---------------------------------------------------------------- update check

    [Fact]
    public void The_check_reads_the_latest_release_and_what_it_can_do()
    {
        var gh = WithRelease(new byte[] { 1, 2, 3 });
        string error;
        var r = new UpdateChecker(Repo, gh).Latest(out error);
        Assert.Null(error);
        Assert.Equal("9.0.0", r.Version);
        Assert.Equal("Faster pages.", r.Notes);
        Assert.Equal("1.3", r.Protocol);
        Assert.Contains(2L, r.Majors);
        Assert.Contains("warp.drive", r.Capabilities);
        Assert.Equal(Prefix + "VisualLogicCompanion.exe", r.ExeUrl);
    }

    [Fact]
    public void Pre_releases_drafts_and_assets_from_elsewhere_are_refused()
    {
        var checker = new UpdateChecker(Repo, new FakeGitHub());
        string error;
        Assert.Null(checker.Parse(ReleaseJson(prerelease: true), out error));
        Assert.Null(checker.Parse(ReleaseJson(tag: "nightly"), out error));
        var r = checker.Parse(ReleaseJson(assetRepo: "someone-else/VisualLogicCompanion"), out error);
        Assert.NotNull(r);
        Assert.Null(r.ExeUrl);
        Assert.Null(r.SumsUrl);
        Assert.Null(checker.Download("https://example.com/VisualLogicCompanion.exe", 100, out error));
        Assert.Contains("outside the release", error);
    }

    [Fact]
    public void No_repository_set_means_no_check_and_no_request()
    {
        var gh = new FakeGitHub();
        var svc = new UpdateService("", true, gh);
        svc.MaybeCheck(true);
        Assert.Empty(gh.Asked);
        Assert.False(svc.ToJson().Bool("enabled"));
        string error;
        Assert.Null(new UpdateChecker("../evil", gh).Latest(out error));
        Assert.Empty(gh.Asked);
    }

    [Fact]
    public void A_missing_release_says_so()
    {
        string error;
        Assert.Null(new UpdateChecker(Repo, new FakeGitHub()).Latest(out error));
        Assert.Equal("No releases yet.", error);
    }

    [Fact]
    public void The_service_reports_an_available_update()
    {
        var svc = new UpdateService(Repo, true, WithRelease(new byte[] { 9 }));
        svc.CheckNow();
        Assert.True(svc.Available);
        var j = svc.ToJson();
        Assert.Equal("9.0.0", j.Obj("latest").Str("version"));
        Assert.False(j.Bool("canApply")); // the tests run from source, not the single-file exe
        Assert.Contains("runs from source", svc.Apply());
    }

    // ---------------------------------------------------------------- checksum and swap

    static string TempDir()
    {
        string d = Path.Combine(Path.GetTempPath(), "vlc-up-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void Checksums_are_read_from_the_sums_file()
    {
        string h = new string('a', 64);
        Assert.Equal(h, Updater.ExpectedHash("bad line\n" + h + "  VisualLogicCompanion.exe\r\n", "VisualLogicCompanion.exe"));
        Assert.Equal(h, Updater.ExpectedHash(h.ToUpperInvariant() + " *VisualLogicCompanion.exe", "VisualLogicCompanion.exe"));
        Assert.Null(Updater.ExpectedHash(h + "  Other.exe", "VisualLogicCompanion.exe"));
    }

    [Fact]
    public void A_download_that_does_not_match_its_checksum_is_never_installed()
    {
        string dir = TempDir();
        try
        {
            string app = Path.Combine(dir, "VisualLogicCompanion.exe");
            File.WriteAllText(app, "old");
            var gh = WithRelease(Encoding.UTF8.GetBytes("tampered"), sumsFor: "the real one");
            var checker = new UpdateChecker(Repo, gh);
            string error;
            var r = checker.Latest(out error);
            Assert.False(Updater.Fetch(checker, r, app, out error));
            Assert.Contains("checksum", error);
            Assert.False(File.Exists(Updater.NewPath(app)));
            Assert.Equal("old", File.ReadAllText(app));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_verified_update_swaps_in_and_can_be_rolled_back()
    {
        string dir = TempDir();
        try
        {
            string app = Path.Combine(dir, "VisualLogicCompanion.exe");
            File.WriteAllText(app, "old");
            var gh = WithRelease(Encoding.UTF8.GetBytes("new"));
            var checker = new UpdateChecker(Repo, gh);
            string error;
            var r = checker.Latest(out error);
            Assert.True(Updater.Fetch(checker, r, app, out error), error);
            Assert.Equal("new", File.ReadAllText(Updater.NewPath(app)));
            Updater.Swap(app);
            Assert.Equal("new", File.ReadAllText(app));
            Assert.Equal("old", File.ReadAllText(Updater.OldPath(app)));
            Updater.Restore(app);
            Assert.Equal("old", File.ReadAllText(app));
            Assert.Equal("new", File.ReadAllText(Updater.NewPath(app)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Swap_needs_a_verified_file_and_restore_needs_an_old_one()
    {
        string dir = TempDir();
        try
        {
            string app = Path.Combine(dir, "VisualLogicCompanion.exe");
            File.WriteAllText(app, "old");
            Assert.Throws<FileNotFoundException>(() => Updater.Swap(app));
            Assert.Throws<FileNotFoundException>(() => Updater.Restore(app));
            Assert.Equal("old", File.ReadAllText(app));
        }
        finally { Directory.Delete(dir, true); }
    }
}
