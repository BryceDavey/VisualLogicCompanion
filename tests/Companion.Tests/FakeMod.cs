using System;
using System.Collections.Generic;
using System.IO;
using VisualLogic.Companion;
using VisualLogicCompanion;

/// <summary>
/// Plays Visual Logic's side of the files in a temp storage folder, with the same protocol code the mod uses
/// (src/Protocol is a copy of the mod's), so Link is tested against what the mod really writes.
/// </summary>
public sealed class FakeMod : IDisposable
{
    public readonly string Root, Folder;
    public string Session = "s-0001", Protocol = "1.0", Remote = "full";
    public List<object> Majors = new List<object> { 1L };
    public readonly CommandLedger Ledger = new CommandLedger();
    long seq;

    public FakeMod(string scope = "3854313370.sbm_VisualLogic", string root = null)
    {
        Root = root ?? Path.Combine(Path.GetTempPath(), "vlc-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Folder = Path.Combine(Root, scope);
        Directory.CreateDirectory(Folder);
    }

    public void Dispose() { try { Directory.Delete(Root, true); } catch (Exception) { } }

    public string PathOf(string name) { return Path.Combine(Folder, name); }

    public void WriteDiscovery(bool active = true)
    {
        var o = Bodies.Discovery("0.26.0", Session, active, 1000);
        o.Set("majors", Majors);
        File.WriteAllText(PathOf(ModFiles.Discovery), Envelope.Wrap("mod", ++seq, MiniJson.Write(o)));
    }

    public void WriteHello(long nowMs, string appSeen = "", bool active = true)
    {
        var o = Bodies.ModHello("0.26.0", Session, "Test World", "Engineer", "single", Remote, nowMs, 5000, appSeen, active);
        o.Set("protocol", Protocol);
        File.WriteAllText(PathOf(ModFiles.ModHello), Envelope.Wrap("mod", ++seq, MiniJson.Write(o)));
    }

    public void WriteState(StateModel m)
    {
        m.Session = Session;
        File.WriteAllText(PathOf(ModFiles.State), Envelope.Wrap("state", ++seq, m.Write()));
    }

    /// <summary>Reads the app's commands as the mod does and answers each with code (or the runner's answer).</summary>
    public List<CompanionCommand> HandleCommands(long nowMs, Func<CompanionCommand, string> answer = null)
    {
        var run = new List<CompanionCommand>();
        long s; string body, error;
        var o = ModFiles.ReadBody(PathOf(ModFiles.Commands), "commands", out s, out body, out error);
        if (o == null || !Ledger.Take(o, nowMs, run)) return run;
        foreach (var c in run) Ledger.Result(c.Id, answer != null ? answer(c) : "ok", "");
        WriteResults();
        return run;
    }

    public void WriteResults()
    {
        File.WriteAllText(PathOf(ModFiles.Results), Envelope.Wrap("results", ++seq, MiniJson.Write(Ledger.Body())));
    }

    public static StateModel SampleState()
    {
        var m = new StateModel { AtMs = 5, GameTimeS = 3, SimSpeed = 1 };
        m.Dashboards.Add(new StateModel.Dashboard { Id = "1/Main/3", Block = "1", BlockName = "Logic", Project = "Main", Node = 3, Screen = "Block:LCD", Live = true });
        m.Buttons.Add(new StateModel.Button { Id = "1/Main/3/0", Dashboard = "1/Main/3", Name = "Go" });
        return m;
    }
}
