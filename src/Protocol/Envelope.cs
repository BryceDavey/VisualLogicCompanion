using System.Globalization;

namespace VisualLogic.Companion
{
    /// <summary>
    /// The header every companion file carries (docs/companion-protocol.md, section 3):
    /// "VLC1 kind seq length checksum\n" then the body. The game writes files in place, so a reader can catch one
    /// half-written: length and checksum tell, and the reader simply tries again later.
    /// </summary>
    public static class Envelope
    {
        public const int Major = 1;
        public const int Minor = 0;
        public const string Magic = "VLC1";
        public static string Protocol { get { return Major + "." + Minor; } }

        /// <summary>The file's whole text: header line and body.</summary>
        public static string Wrap(string kind, long seq, string body)
        {
            return Magic + " " + kind + " " + seq.ToString(CultureInfo.InvariantCulture) + " "
                + body.Length.ToString(CultureInfo.InvariantCulture) + " " + Checksum(body) + "\n" + body;
        }

        /// <summary>
        /// Checks a file's text. True and its body and seq when whole and of this kind; false and a reason otherwise
        /// (a reason a person can read; the reader only needs to know it should try again).
        /// </summary>
        public static bool TryOpen(string text, string kind, out long seq, out string body, out string error)
        {
            seq = 0; body = null; error = null;
            if (string.IsNullOrEmpty(text)) { error = "empty"; return false; }
            int nl = text.IndexOf('\n');
            if (nl < 0) { error = "no header"; return false; }
            var head = text.Substring(0, nl).TrimEnd('\r').Split(' ');
            if (head.Length != 5) { error = "bad header"; return false; }
            if (head[0] != Magic) { error = "not " + Magic; return false; }
            if (head[1] != kind) { error = "kind " + head[1] + ", expected " + kind; return false; }
            int length;
            if (!long.TryParse(head[2], NumberStyles.None, CultureInfo.InvariantCulture, out seq)
                || !int.TryParse(head[3], NumberStyles.None, CultureInfo.InvariantCulture, out length)) { error = "bad numbers"; return false; }
            string rest = text.Substring(nl + 1);
            if (rest.Length != length) { error = "length " + rest.Length + " of " + length; return false; }
            if (Checksum(rest) != head[4]) { error = "checksum"; return false; }
            body = rest;
            return true;
        }

        /// <summary>FNV-1a 32 over the UTF-16 code units, low byte then high byte, as 8 lowercase hex digits.</summary>
        public static string Checksum(string s)
        {
            uint h = 2166136261;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                h = (h ^ (uint)(c & 0xFF)) * 16777619;
                h = (h ^ (uint)(c >> 8)) * 16777619;
            }
            return h.ToString("x8", CultureInfo.InvariantCulture);
        }
    }
}
