using System;
using System.IO;
using VisualLogic.Companion;
using VisualLogicCompanion;
using Xunit;

public class LinkTests
{
    long now = 1797176200000;

    Link NewLink(FakeMod mod) { return new Link(mod.Root, () => now); }

    static JObj AppHello(FakeMod mod)
    {
        long seq; string body, error;
        return ModFiles.ReadBody(mod.PathOf(ModFiles.AppHello), "app", out seq, out body, out error);
    }

    [Fact]
    public void Without_visual_logic_it_says_so()
    {
        using (var mod = new FakeMod())
        {
            Directory.Delete(mod.Folder);
            var link = NewLink(mod);
            link.Tick();
            Assert.Equal("searching", link.Status().Str("link"));
            Assert.Contains("hasn't run", link.Status().Str("banner"));
        }
    }

    [Fact]
    public void It_says_hello_where_visual_logic_lives_and_waits_for_its_answer()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            var link = NewLink(mod);
            link.Tick();
            Assert.Equal("waiting", link.Status().Str("link"));
            var hello = AppHello(mod);
            Assert.NotNull(hello);
            Assert.Equal(link.Instance, hello.Str("instance"));
            Assert.Equal("1.0", hello.Str("protocol"));
            Assert.True(Presence.Fresh(hello, now));
        }
    }

    [Fact]
    public void Connected_it_serves_the_state_as_written()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            mod.WriteHello(now);
            mod.WriteState(FakeMod.SampleState());
            var link = NewLink(mod);
            link.Tick();
            Assert.Equal("connected", link.Status().Str("link"));
            Assert.Equal("", link.Status().Str("banner"));
            string error;
            var state = StateModel.FromJson(MiniJson.ParseObject(link.StateJson(), out error));
            Assert.Equal("Go", state.Buttons[0].Name);
            Assert.Equal("3854313370.sbm_VisualLogic", link.Status().Str("folder"));
        }
    }

    [Fact]
    public void A_half_written_state_keeps_the_last_whole_one()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            mod.WriteHello(now);
            mod.WriteState(FakeMod.SampleState());
            var link = NewLink(mod);
            link.Tick();
            string whole = link.StateJson();
            string text = File.ReadAllText(mod.PathOf(ModFiles.State));
            File.WriteAllText(mod.PathOf(ModFiles.State), text.Substring(0, text.Length / 2));
            now += 250;
            link.Tick();
            Assert.Equal(whole, link.StateJson());
        }
    }

    [Fact]
    public void A_state_from_an_old_session_is_ignored()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            mod.WriteState(FakeMod.SampleState()); // session s-0001
            mod.Session = "s-0002";
            mod.WriteHello(now);
            var link = NewLink(mod);
            link.Tick();
            Assert.Equal("null", link.StateJson());
        }
    }

    [Fact]
    public void Commands_go_out_once_and_come_back_with_results()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            mod.WriteHello(now);
            var link = NewLink(mod);
            link.Tick();
            var c = link.Submit("dashboard.press", new JObj().Set("id", "1/Main/3/0"));
            Assert.False(c.Final);
            link.Tick();
            var run = mod.HandleCommands(now);
            Assert.Single(run);
            Assert.Equal("dashboard.press", run[0].Name);
            Assert.Equal("1/Main/3/0", run[0].Args.Str("id"));
            now += 250;
            link.Tick();
            Assert.True(c.Final);
            Assert.Equal("ok", c.Code);
            // the answered command leaves the file; reading it again runs nothing
            Assert.Empty(mod.HandleCommands(now));
        }
    }

    [Fact]
    public void A_client_command_waits_past_sent_for_the_servers_answer()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            mod.WriteHello(now);
            var link = NewLink(mod);
            link.Tick();
            var c = link.Submit("dashboard.press", new JObj().Set("id", "x"));
            link.Tick();
            mod.HandleCommands(now, cmd => "sent");
            link.Tick();
            Assert.False(c.Final);
            Assert.Equal("sent", c.Code);
            mod.Ledger.Result(c.Id, "denied", "No access.");
            mod.WriteResults();
            link.Tick();
            Assert.True(c.Final);
            Assert.Equal("denied", c.Code);
        }
    }

    [Fact]
    public void Without_the_capability_or_the_game_it_answers_at_once()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            var link = NewLink(mod);
            link.Tick();
            var offline = link.Submit("dashboard.press", new JObj());
            Assert.Equal("offline", offline.Code);
            mod.Remote = "view";
            mod.WriteHello(now);
            now += 250;
            link.Tick();
            var c = link.Submit("dashboard.press", new JObj());
            Assert.True(c.Final);
            Assert.Equal("unsupported", c.Code);
            Assert.Contains("look but not act", c.Message);
            link.Tick();
            long seq; string body, error;
            var commands = ModFiles.ReadBody(mod.PathOf(ModFiles.Commands), "commands", out seq, out body, out error);
            Assert.Empty(commands.List("commands")); // refused here, never written
        }
    }

    [Fact]
    public void Unanswered_commands_expire()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            var link = NewLink(mod);
            for (int i = 0; i < 3; i++)
            {
                mod.WriteHello(now);
                link.Tick();
            }
            var c = link.Submit("dashboard.press", new JObj());
            link.Tick();
            now += Link.CommandTtlMs + 2500;
            mod.WriteHello(now);
            link.Tick();
            Assert.True(c.Final);
            Assert.Equal("expired", c.Code);
        }
    }

    [Fact]
    public void A_stale_or_inactive_mod_hello_means_waiting()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            mod.WriteHello(now - 16000);
            var link = NewLink(mod);
            link.Tick();
            Assert.Equal("waiting", link.Status().Str("link"));
            mod.WriteHello(now, active: false);
            now += 2000;
            link.Tick();
            Assert.Equal("waiting", link.Status().Str("link"));
        }
    }

    [Fact]
    public void A_newer_minor_shows_a_banner_and_keeps_working()
    {
        using (var mod = new FakeMod())
        {
            mod.Protocol = "1.4";
            mod.WriteDiscovery();
            mod.WriteHello(now);
            var link = NewLink(mod);
            link.Tick();
            Assert.Equal("connected", link.Status().Str("link"));
            var compat = link.Status().Obj("compat");
            Assert.Equal("partial", compat.Str("level"));
            Assert.Contains("1.4", compat.Str("message"));
        }
    }

    [Fact]
    public void A_visual_logic_without_our_major_is_named_and_left_alone()
    {
        using (var mod = new FakeMod())
        {
            mod.Majors = new System.Collections.Generic.List<object> { 2L };
            mod.WriteDiscovery();
            var link = NewLink(mod);
            link.Tick();
            Assert.Equal("incompatible", link.Status().Str("link"));
            Assert.False(File.Exists(mod.PathOf(ModFiles.AppHello)));
        }
    }

    [Fact]
    public void Of_two_copies_the_one_with_the_fresh_heartbeat_wins()
    {
        using (var workshop = new FakeMod())
        using (var local = new FakeMod("VisualLogic_local.sbm_VisualLogic", workshop.Root))
        {
            workshop.WriteDiscovery();
            local.WriteDiscovery();
            workshop.WriteHello(now - 20000);
            local.WriteHello(now);
            var link = NewLink(workshop);
            link.Tick();
            Assert.Equal("VisualLogic_local.sbm_VisualLogic", link.Status().Str("folder"));
            Assert.NotNull(AppHello(workshop)); // both get the hello: either could be the one loading next
            Assert.NotNull(AppHello(local));
        }
    }

    [Fact]
    public void Stop_takes_the_hello_away()
    {
        using (var mod = new FakeMod())
        {
            mod.WriteDiscovery();
            var link = NewLink(mod);
            link.Tick();
            Assert.True(File.Exists(mod.PathOf(ModFiles.AppHello)));
            link.Stop();
            Assert.False(File.Exists(mod.PathOf(ModFiles.AppHello)));
        }
    }

    [Fact]
    public void The_app_writes_while_the_game_reads_with_its_own_sharing()
    {
        using (var mod = new FakeMod())
        {
            string path = mod.PathOf("x.txt");
            File.WriteAllText(path, "old");
            // the game opens for reading with FileShare.Read: our rename waits, then fails without breaking anything
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.False(ModFiles.WriteAtomic(path, "new"));
            Assert.True(ModFiles.WriteAtomic(path, "new"));
            Assert.Equal("new", File.ReadAllText(path));
            // the game writes with FileShare.Read: we can still read
            using (var w = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                w.Write(new byte[] { 65 }, 0, 1);
                w.Flush();
                Assert.Equal("A", ModFiles.ReadText(path));
            }
        }
    }
}
