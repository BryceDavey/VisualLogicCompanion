using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using VisualLogic.Companion;

namespace VisualLogicCompanion
{
    /// <summary>
    /// The files in Visual Logic's storage folder (docs/companion-protocol.md, sections 2 and 3 in Visual Logic).
    /// The game writes its files in place, so a read can catch one half-written: the envelope tells, and the caller
    /// tries again on its next poll. Our own files are written to a .tmp and renamed over, so the game never sees half.
    /// </summary>
    public static class ModFiles
    {
        public const string Discovery = "vlc-mod.txt";
        public const string ModHello = "vlc1-mod.txt";
        public const string AppHello = "vlc1-app.txt";
        public const string State = "vlc1-state.txt";
        public const string Commands = "vlc1-commands.txt";
        public const string Results = "vlc1-results.txt";

        static readonly Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>%AppData%\SpaceEngineers\Storage: where the game keeps every mod's local storage.</summary>
        public static string DefaultStorageRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers", "Storage"); }
        }

        /// <summary>
        /// Storage folders of Visual Logic copies (the Workshop's "3854313370.sbm_VisualLogic", a local copy's
        /// "..._VisualLogic") that have written their discovery file.
        /// </summary>
        public static List<string> Candidates(string root)
        {
            var list = new List<string>();
            try
            {
                if (!Directory.Exists(root)) return list;
                foreach (var d in Directory.EnumerateDirectories(root))
                    if (Path.GetFileName(d).IndexOf("VisualLogic", StringComparison.OrdinalIgnoreCase) >= 0 && File.Exists(Path.Combine(d, Discovery)))
                        list.Add(d);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>The file's text, or null if it's missing or locked right now. Never holds the file open.</summary>
        public static string ReadText(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs, Utf8, true))
                    return r.ReadToEnd();
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>A whole, checked file's body as an object; null (and why) when missing, half-written or not this kind.</summary>
        public static JObj ReadBody(string path, string kind, out long seq, out string body, out string error)
        {
            seq = 0; body = null;
            string text = ReadText(path);
            if (text == null) { error = "missing"; return null; }
            if (!Envelope.TryOpen(text, kind, out seq, out body, out error)) return null;
            return MiniJson.ParseObject(body, out error);
        }

        /// <summary>Writes the whole file at once: a .tmp, then a rename over the old one. Retries while the game reads it.</summary>
        public static bool WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    File.WriteAllText(tmp, text, Utf8);
                    File.Move(tmp, path, true);
                    return true;
                }
                catch (IOException) { Thread.Sleep(15); }
                catch (UnauthorizedAccessException) { Thread.Sleep(15); }
            }
            try { File.Delete(tmp); } catch (Exception) { }
            return false;
        }

        public static void Delete(string path)
        {
            try { File.Delete(path); } catch (Exception) { }
        }
    }
}
