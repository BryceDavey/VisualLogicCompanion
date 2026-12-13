using System.Collections.Generic;

namespace VisualLogic.Companion
{
    /// <summary>
    /// What one player may see (docs/companion-protocol.md, section 7.1), as plain data: the game fills it, the
    /// companion files and the server-to-client message carry it as JSON.
    /// </summary>
    public class StateModel
    {
        public const int MaxBodyChars = 256 * 1024;

        public class Construct { public string Id, Name, Signal = "ok", Access = "tablet"; public int Grids, Drills, DrillsOn; public double CargoFill; }
        public class Dashboard { public string Id, Block, Construct, BlockName, Project, Screen, Warning; public int Node; public bool Live, Use; }
        public class Reading { public string Id, Dashboard, Name, Unit, Colour; public object Value; }
        public class Button { public string Id, Dashboard, Name; }
        public class Switch { public string Id, Dashboard, Name; public bool On, Auto; }
        public class Slider { public string Id, Dashboard, Name, Type, Unit; public double Value, Min, Max; public bool Auto; }
        public class Block { public string Id, Name, Type, Construct; public bool Enabled, Working; }
        public class LogicButton { public int Number; public string Name; }
        public class LogicBlock { public string Id, Name, Construct; public List<LogicButton> Buttons = new List<LogicButton>(); }

        public string Session = "";
        public long AtMs;
        public double GameTimeS, SimSpeed = 1;
        public bool Truncated;
        public readonly List<Construct> Constructs = new List<Construct>();
        public readonly List<Dashboard> Dashboards = new List<Dashboard>();
        public readonly List<Reading> Readings = new List<Reading>();
        public readonly List<Button> Buttons = new List<Button>();
        public readonly List<Switch> Switches = new List<Switch>();
        public readonly List<Slider> Sliders = new List<Slider>();
        public readonly List<Block> Blocks = new List<Block>();
        public readonly List<LogicBlock> LogicBlocks = new List<LogicBlock>();

        public void Clear()
        {
            Constructs.Clear(); Dashboards.Clear(); Readings.Clear(); Buttons.Clear(); Switches.Clear(); Sliders.Clear();
            Blocks.Clear(); LogicBlocks.Clear(); Truncated = false;
        }

        /// <summary>The state body; lists are cut (machine blocks first) until it fits maxChars, and "truncated" says so.</summary>
        public string Write(int maxChars = MaxBodyChars)
        {
            string s = MiniJson.Write(ToJson());
            while (s.Length > maxChars)
            {
                if (!CutOne()) break;
                Truncated = true;
                s = MiniJson.Write(ToJson());
            }
            return s;
        }

        bool CutOne()
        {
            // the least useful first; each step halves one list
            if (Halve(Blocks)) return true;
            if (Halve(Readings)) return true;
            if (Halve(Sliders) | Halve(Switches) | Halve(Buttons)) return true;
            if (Halve(LogicBlocks)) return true;
            if (Halve(Dashboards)) return true;
            return Halve(Constructs);
        }

        static bool Halve<T>(List<T> list)
        {
            if (list.Count == 0) return false;
            list.RemoveRange(list.Count / 2, list.Count - list.Count / 2);
            return true;
        }

        public JObj ToJson()
        {
            var o = new JObj().Set("session", Session).Set("atMs", AtMs).Set("gameTimeS", GameTimeS).Set("simSpeed", SimSpeed)
                .Set("truncated", Truncated);
            var l = new List<object>();
            foreach (var c in Constructs)
                l.Add(new JObj().Set("id", c.Id).Set("name", c.Name).Set("signal", c.Signal).Set("access", c.Access).Set("grids", (long)c.Grids).Set("drills", (long)c.Drills)
                    .Set("drillsOn", (long)c.DrillsOn).Set("cargoFill", c.CargoFill));
            o.Set("constructs", l);
            l = new List<object>();
            foreach (var d in Dashboards)
                l.Add(new JObj().Set("id", d.Id).Set("block", d.Block).Set("construct", d.Construct).Set("blockName", d.BlockName).Set("project", d.Project)
                    .Set("node", (long)d.Node).Set("screen", d.Screen).Set("live", d.Live).Set("use", d.Use).Set("warning", d.Warning));
            o.Set("dashboards", l);
            l = new List<object>();
            foreach (var r in Readings)
                l.Add(new JObj().Set("id", r.Id).Set("dashboard", r.Dashboard).Set("name", r.Name).Set("value", r.Value).Set("unit", r.Unit ?? "").Set("colour", r.Colour));
            o.Set("readings", l);
            l = new List<object>();
            foreach (var b in Buttons) l.Add(new JObj().Set("id", b.Id).Set("dashboard", b.Dashboard).Set("name", b.Name));
            o.Set("buttons", l);
            l = new List<object>();
            foreach (var w in Switches)
                l.Add(new JObj().Set("id", w.Id).Set("dashboard", w.Dashboard).Set("name", w.Name).Set("on", w.On).Set("auto", w.Auto));
            o.Set("switches", l);
            l = new List<object>();
            foreach (var s in Sliders)
                l.Add(new JObj().Set("id", s.Id).Set("dashboard", s.Dashboard).Set("name", s.Name).Set("type", s.Type)
                    .Set("value", s.Value).Set("min", s.Min).Set("max", s.Max).Set("unit", s.Unit ?? "").Set("auto", s.Auto));
            o.Set("sliders", l);
            l = new List<object>();
            foreach (var b in Blocks)
                l.Add(new JObj().Set("id", b.Id).Set("name", b.Name).Set("type", b.Type).Set("construct", b.Construct)
                    .Set("enabled", b.Enabled).Set("working", b.Working));
            o.Set("blocks", l);
            l = new List<object>();
            foreach (var lb in LogicBlocks)
            {
                var buttons = new List<object>();
                foreach (var b in lb.Buttons) buttons.Add(new JObj().Set("number", (long)b.Number).Set("name", b.Name));
                l.Add(new JObj().Set("id", lb.Id).Set("name", lb.Name).Set("construct", lb.Construct).Set("buttons", buttons));
            }
            o.Set("logicBlocks", l);
            return o;
        }

        /// <summary>Reads a state body back (the client side of the server snapshot). Unknown fields are ignored.</summary>
        public static StateModel FromJson(JObj o)
        {
            var m = new StateModel();
            if (o == null) return m;
            m.Session = o.Str("session", "");
            m.AtMs = o.Long("atMs");
            m.GameTimeS = o.Num("gameTimeS", 0);
            m.SimSpeed = o.Num("simSpeed", 1);
            m.Truncated = o.Bool("truncated");
            foreach (var x in Items(o, "constructs"))
                m.Constructs.Add(new Construct { Id = x.Str("id", ""), Name = x.Str("name", ""), Signal = x.Str("signal", "ok"), Access = x.Str("access", "tablet"), Grids = (int)x.Long("grids"), Drills = (int)x.Long("drills"),
                    DrillsOn = (int)x.Long("drillsOn"), CargoFill = x.Num("cargoFill", 0) });
            foreach (var x in Items(o, "dashboards"))
                m.Dashboards.Add(new Dashboard { Id = x.Str("id", ""), Block = x.Str("block", ""), Construct = x.Str("construct"), BlockName = x.Str("blockName", ""), Project = x.Str("project", ""),
                    Node = (int)x.Long("node"), Screen = x.Str("screen", ""), Live = x.Bool("live"), Use = x.Bool("use", true), Warning = x.Str("warning") });
            foreach (var x in Items(o, "readings"))
                m.Readings.Add(new Reading { Id = x.Str("id", ""), Dashboard = x.Str("dashboard", ""), Name = x.Str("name", ""), Value = x["value"], Unit = x.Str("unit", ""), Colour = x.Str("colour") });
            foreach (var x in Items(o, "buttons"))
                m.Buttons.Add(new Button { Id = x.Str("id", ""), Dashboard = x.Str("dashboard", ""), Name = x.Str("name", "") });
            foreach (var x in Items(o, "switches"))
                m.Switches.Add(new Switch { Id = x.Str("id", ""), Dashboard = x.Str("dashboard", ""), Name = x.Str("name", ""), On = x.Bool("on"), Auto = x.Bool("auto") });
            foreach (var x in Items(o, "sliders"))
                m.Sliders.Add(new Slider { Id = x.Str("id", ""), Dashboard = x.Str("dashboard", ""), Name = x.Str("name", ""), Type = x.Str("type", "slider"),
                    Value = x.Num("value", 0), Min = x.Num("min", 0), Max = x.Num("max", 0), Unit = x.Str("unit", ""), Auto = x.Bool("auto") });
            foreach (var x in Items(o, "blocks"))
                m.Blocks.Add(new Block { Id = x.Str("id", ""), Name = x.Str("name", ""), Type = x.Str("type", ""), Construct = x.Str("construct", ""),
                    Enabled = x.Bool("enabled"), Working = x.Bool("working") });
            foreach (var x in Items(o, "logicBlocks"))
            {
                var lb = new LogicBlock { Id = x.Str("id", ""), Name = x.Str("name", ""), Construct = x.Str("construct") };
                foreach (var b in Items(x, "buttons")) lb.Buttons.Add(new LogicButton { Number = (int)b.Long("number"), Name = b.Str("name", "") });
                m.LogicBlocks.Add(lb);
            }
            return m;
        }

        static IEnumerable<JObj> Items(JObj o, string key)
        {
            var list = o.List(key);
            if (list == null) yield break;
            foreach (var item in list)
            {
                var x = item as JObj;
                if (x != null) yield return x;
            }
        }
    }

    /// <summary>The mod's hello and discovery bodies (sections 5.1 and 5.3).</summary>
    public static class Bodies
    {
        public static readonly string[] Capabilities =
            { "dashboards", "dashboard.press", "dashboard.switch", "dashboard.slider", "blocks", "blocks.enabled", "drills", "block.press" };

        public static JObj Discovery(string modVersion, string session, bool active, long atMs)
        {
            return new JObj().Set("mod", "Visual Logic").Set("modVersion", modVersion).Set("majors", new List<object> { (long)Envelope.Major })
                .Set("session", session).Set("active", active).Set("atMs", atMs);
        }

        public static JObj ModHello(string modVersion, string session, string world, string player, string role, string remote,
            long heartbeatMs, long intervalMs, string appSeen, bool active = true, string gameVersion = "", string range = "on")
        {
            var caps = new List<object>();
            if (remote != "off") foreach (var c in Capabilities) if (remote == "full" || c == "dashboards" || c == "blocks") caps.Add(c);
            return new JObj().Set("mod", "Visual Logic").Set("modVersion", modVersion).Set("protocol", Envelope.Protocol).Set("session", session)
                .Set("gameVersion", gameVersion ?? "").Set("world", world).Set("player", player).Set("role", role).Set("range", range).Set("capabilities", caps).Set("remote", remote)
                .Set("heartbeatMs", heartbeatMs).Set("intervalMs", intervalMs).Set("appSeen", appSeen ?? "").Set("active", active);
        }
    }
}
