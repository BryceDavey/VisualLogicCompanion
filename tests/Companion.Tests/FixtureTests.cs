using System;
using System.IO;
using System.Runtime.CompilerServices;
using VisualLogic.Companion;
using VisualLogicCompanion;
using Xunit;

/// <summary>
/// Contract and compatibility tests: every fixture of every protocol minor in tests/fixtures. 1.0 is a copy of what
/// Visual Logic's own tests write (tools/sync-protocol.ps1 keeps it the same); 1.99-extra is a future Visual Logic
/// with fields, lists, capabilities and codes this app has never heard of.
/// </summary>
public class FixtureTests
{
    static string Fixtures([CallerFilePath] string here = "") { return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here), "..", "fixtures")); }

    static string KindOf(string file) { return file.Substring(file.IndexOf('-') + 1).Replace(".txt", ""); }

    public static TheoryData<string> AllFixtures()
    {
        var data = new TheoryData<string>();
        foreach (var dir in Directory.GetDirectories(Fixtures()))
            foreach (var f in Directory.GetFiles(dir, "*.txt"))
                data.Add(Path.GetFileName(dir) + "/" + Path.GetFileName(f));
        return data;
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Every_fixture_is_whole_and_parses(string rel)
    {
        string text = File.ReadAllText(Path.Combine(Fixtures(), rel));
        string file = Path.GetFileName(rel);
        long seq; string body, error;
        Assert.True(Envelope.TryOpen(text, KindOf(file), out seq, out body, out error), rel + ": " + error);
        Assert.NotNull(MiniJson.ParseObject(body, out error));
    }

    static JObj Body(string version, string file)
    {
        long seq; string body, error;
        return ModFiles.ReadBody(Path.Combine(Fixtures(), version, file), KindOf(file), out seq, out body, out error);
    }

    [Fact]
    public void The_1_0_state_reads_as_documented()
    {
        var s = StateModel.FromJson(Body("1.0", "vlc1-state.txt"));
        Assert.Single(s.Dashboards);
        Assert.Equal("77000000000000058/Main/3", s.Dashboards[0].Id);
        Assert.Equal(2, s.Readings.Count);
        Assert.Equal("Rate", s.Sliders[0].Name);
        Assert.Equal(10, s.Sliders[0].Max);
        Assert.Equal("Start", s.LogicBlocks[0].Buttons[0].Name);
        Assert.True(s.Dashboards[0].Use);
    }

    [Fact]
    public void A_newer_state_still_shows_everything_this_app_knows()
    {
        var s = StateModel.FromJson(Body("1.99-extra", "vlc1-state.txt"));
        Assert.Equal("Heat", s.Readings[0].Name);
        Assert.Equal("hot", s.Readings[0].Value);
        Assert.Equal("purple", s.Readings[0].Colour);      // an unknown colour: shown grey by the page
        Assert.Equal("knob", s.Sliders[0].Type);           // an unknown control type: still a number with a range
        Assert.Equal("laser", s.Blocks[0].Type);
        Assert.Single(s.Buttons);
        Assert.True(s.Dashboards[0].Use);                  // a state from before "use" counts as usable
    }

    [Fact]
    public void A_newer_mod_is_connected_with_a_banner_and_unknown_codes_count_as_failed()
    {
        string root = Path.Combine(Path.GetTempPath(), "vlc-fx-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string folder = Path.Combine(root, "3854313370.sbm_VisualLogic");
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var f in Directory.GetFiles(Path.Combine(Fixtures(), "1.99-extra"))) File.Copy(f, Path.Combine(folder, Path.GetFileName(f)));
            long now = 1797176206425 + 1000;
            var link = new Link(root, () => now);
            link.Tick();
            var status = link.Status();
            Assert.Equal("connected", status.Str("link"));
            Assert.Equal("partial", status.Obj("compat").Str("level"));
            Assert.Contains("1.99", status.Obj("compat").Str("message"));
            Assert.Contains("warp.drive", status.Obj("compat").List("unknownCapabilities"));
            Assert.Equal("dedicated-client", status.Obj("mod").Str("role"));
            Assert.NotEqual("null", link.StateJson());
            // a capability this app doesn't know is simply not used; one it knows but the mod lacks is refused here
            var c = link.Submit("block.enabled", new JObj().Set("id", "5").Set("enabled", false));
            Assert.Equal("unsupported", c.Code);
        }
        finally { try { Directory.Delete(root, true); } catch (Exception) { } }
    }

    [Fact]
    public void The_app_hello_this_app_writes_matches_the_1_0_fixture_shape()
    {
        var fixture = Body("1.0", "vlc1-app.txt");
        string root = Path.Combine(Path.GetTempPath(), "vlc-fx-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string folder = Path.Combine(root, "x.sbm_VisualLogic");
        Directory.CreateDirectory(folder);
        try
        {
            File.Copy(Path.Combine(Fixtures(), "1.0", "vlc-mod.txt"), Path.Combine(folder, "vlc-mod.txt"));
            var link = new Link(root, () => 1797176206000);
            link.Tick();
            long seq; string body, error;
            var mine = ModFiles.ReadBody(Path.Combine(folder, ModFiles.AppHello), "app", out seq, out body, out error);
            Assert.NotNull(mine);
            foreach (var key in fixture.Keys) Assert.True(mine.Has(key), "the app's hello lacks " + key);
        }
        finally { try { Directory.Delete(root, true); } catch (Exception) { } }
    }
}
