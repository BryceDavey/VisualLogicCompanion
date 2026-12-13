using System;
using System.Collections.Generic;
using System.Globalization;
using VisualLogic.Companion;

namespace VisualLogicCompanion
{
    /// <summary>A release version: major.minor.patch, an optional leading "v", and a pre-release after '-'.</summary>
    public struct SemVer : IComparable<SemVer>
    {
        public int Major, Minor, Patch;
        public bool PreRelease;

        public static bool TryParse(string text, out SemVer v)
        {
            v = new SemVer();
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = t.Substring(1);
            int plus = t.IndexOf('+');
            if (plus >= 0) t = t.Substring(0, plus);
            int dash = t.IndexOf('-');
            if (dash >= 0) { v.PreRelease = true; t = t.Substring(0, dash); }
            var p = t.Split('.');
            if (p.Length < 2 || p.Length > 3) return false;
            return int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out v.Major)
                && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out v.Minor)
                && (p.Length == 2 || int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out v.Patch));
        }

        public int CompareTo(SemVer o)
        {
            int c = Major.CompareTo(o.Major);
            if (c == 0) c = Minor.CompareTo(o.Minor);
            if (c == 0) c = Patch.CompareTo(o.Patch);
            if (c == 0 && PreRelease != o.PreRelease) c = PreRelease ? -1 : 1;
            return c;
        }

        public override string ToString() { return Major + "." + Minor + "." + Patch + (PreRelease ? "-pre" : ""); }
    }

    /// <summary>What the page shows about this app and the Visual Logic it talks to (spec section 12).</summary>
    public sealed class CompatStatus
    {
        /// <summary>"full", "partial" (working, not the best it could be), "incompatible", or "unknown" (no Visual Logic yet).</summary>
        public string Level = "unknown";
        public string Message = "";
        /// <summary>The latest release would do better: offer the update.</summary>
        public bool UpdateHelps;
        public readonly List<string> UnknownCapabilities = new List<string>();

        public JObj ToJson()
        {
            var caps = new List<object>();
            foreach (var c in UnknownCapabilities) caps.Add(c);
            return new JObj().Set("level", Level).Set("message", Message).Set("updateHelps", UpdateHelps).Set("unknownCapabilities", caps);
        }
    }

    public static class Compatibility
    {
        /// <summary>The mod capabilities this app knows how to use (protocol 1.0, section 7.4).</summary>
        public static readonly string[] KnownModCapabilities =
            { "dashboards", "dashboard.press", "dashboard.switch", "dashboard.slider", "blocks", "blocks.enabled", "drills", "block.press" };

        /// <summary>
        /// Compares this app (its version and Envelope's protocol) with the mod: its hello when connected, or its discovery
        /// file when it speaks no major of ours. 'latest' is the newest release (null when unknown).
        /// </summary>
        public static CompatStatus Evaluate(string appVersion, JObj discovery, JObj modHello, ReleaseInfo latest)
        {
            var s = new CompatStatus();
            SemVer app, newest;
            bool newer = latest != null && SemVer.TryParse(appVersion, out app) && SemVer.TryParse(latest.Version, out newest) && newest.CompareTo(app) > 0;

            if (modHello != null)
            {
                string modName = "Visual Logic " + modHello.Str("modVersion", "?");
                int major, minor;
                Presence.ParseProtocol(modHello.Str("protocol"), out major, out minor);
                var caps = modHello.List("capabilities");
                if (caps != null)
                    foreach (var c in caps)
                    {
                        var name = c as string;
                        if (name != null && Array.IndexOf(KnownModCapabilities, name) < 0) s.UnknownCapabilities.Add(name);
                    }
                if (minor <= Envelope.Minor && s.UnknownCapabilities.Count == 0)
                {
                    s.Level = "full";
                    s.Message = "Fully compatible with " + modName + ".";
                    return s;
                }
                s.Level = "partial";
                s.Message = "Working, but " + modName + " can do more than this app knows"
                    + (minor > Envelope.Minor ? " (it speaks companion protocol " + major + "." + minor + ", this app " + Envelope.Protocol + ")" : "") + ".";
                if (newer && latest.Covers(major, minor, s.UnknownCapabilities))
                {
                    s.UpdateHelps = true;
                    s.Message += " Companion " + latest.Version + " knows it all.";
                }
                else s.Message += " No companion release knows these yet.";
                return s;
            }

            if (discovery != null && discovery.Bool("active") && !SpeaksOurMajor(discovery))
            {
                s.Level = "incompatible";
                long top = 0;
                var majors = discovery.List("majors");
                if (majors != null) foreach (var m in majors) if (m is long && (long)m > top) top = (long)m;
                string modName = "Visual Logic " + discovery.Str("modVersion", "?");
                s.Message = top > Envelope.Major
                    ? "This app is too old for " + modName + ": it speaks companion protocol " + Envelope.Major + ", Visual Logic speaks " + top + "."
                    : "This app is newer than " + modName + " can talk to: update Visual Logic, or use an older companion.";
                if (newer && majors != null)
                    foreach (var m in majors)
                        if (m is long && latest.Majors.Contains((long)m)) { s.UpdateHelps = true; break; }
                if (s.UpdateHelps) s.Message += " Companion " + latest.Version + " speaks it.";
                return s;
            }

            s.Message = "Not connected to Visual Logic yet.";
            return s;
        }

        static bool SpeaksOurMajor(JObj discovery)
        {
            var majors = discovery.List("majors");
            if (majors == null) return false;
            foreach (var m in majors) if (m is long && (long)m == Envelope.Major) return true;
            return false;
        }
    }
}
