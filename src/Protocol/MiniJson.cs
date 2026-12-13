using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VisualLogic.Companion
{
    /// <summary>A JSON object that keeps its keys in the order they were set (so written files are stable).</summary>
    public class JObj
    {
        readonly List<string> keys = new List<string>();
        readonly Dictionary<string, object> values = new Dictionary<string, object>();

        public IList<string> Keys { get { return keys; } }
        public int Count { get { return keys.Count; } }

        public object this[string key]
        {
            get { object v; return values.TryGetValue(key, out v) ? v : null; }
            set { if (!values.ContainsKey(key)) keys.Add(key); values[key] = value; }
        }

        public JObj Set(string key, object value) { this[key] = value; return this; }
        public bool Has(string key) { return values.ContainsKey(key); }

        public string Str(string key, string fallback = null) { var v = this[key] as string; return v ?? fallback; }
        public JObj Obj(string key) { return this[key] as JObj; }
        public List<object> List(string key) { return this[key] as List<object>; }
        public bool Bool(string key, bool fallback = false) { var v = this[key]; return v is bool ? (bool)v : fallback; }

        public long Long(string key, long fallback = 0)
        {
            var v = this[key];
            if (v is long) return (long)v;
            if (v is double) { double d = (double)v; if (d >= long.MinValue && d <= long.MaxValue && Math.Floor(d) == d) return (long)d; }
            return fallback;
        }

        public double Num(string key, double fallback = double.NaN)
        {
            var v = this[key];
            if (v is double) return (double)v;
            if (v is long) return (long)v;
            return fallback;
        }
    }

    /// <summary>
    /// The small JSON the companion files need (no BCL JSON in the mod whitelist). Values are string, long, double,
    /// bool, null, JObj and List&lt;object&gt;. Writes invariant numbers, never NaN or Infinity (written as null).
    /// </summary>
    public static class MiniJson
    {
        public const int MaxDepth = 32;

        // ------------------------------------------------------------------ writing

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        static void WriteValue(StringBuilder sb, object v, int depth)
        {
            if (depth > MaxDepth) throw new InvalidOperationException("JSON too deep");
            if (v == null) { sb.Append("null"); return; }
            var s = v as string;
            if (s != null) { WriteString(sb, s); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is long) { sb.Append(((long)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is int) { sb.Append(((int)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is double || v is float)
            {
                double d = v is double ? (double)v : (float)v;
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            var o = v as JObj;
            if (o != null)
            {
                sb.Append('{');
                for (int i = 0; i < o.Keys.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteString(sb, o.Keys[i]);
                    sb.Append(':');
                    WriteValue(sb, o[o.Keys[i]], depth + 1);
                }
                sb.Append('}');
                return;
            }
            var list = v as List<object>;
            if (list != null)
            {
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteValue(sb, list[i], depth + 1);
                }
                sb.Append(']');
                return;
            }
            throw new InvalidOperationException("Can't write a " + v.GetType().Name + " as JSON");
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        // control characters, and the two line separators JavaScript treats as line ends
                        if (c < 0x20 || c == (char)0x2028 || c == (char)0x2029) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ------------------------------------------------------------------ reading

        /// <summary>Parses text; null and a reason when it isn't valid JSON.</summary>
        public static object Parse(string text, out string error)
        {
            error = null;
            if (text == null) { error = "no text"; return null; }
            int i = 0;
            try
            {
                var v = ReadValue(text, ref i, 0);
                SkipSpace(text, ref i);
                if (i != text.Length) { error = "extra text at " + i; return null; }
                return v;
            }
            catch (FormatException ex)
            {
                error = ex.Message;
                return null;
            }
        }

        /// <summary>Parses text that must be one object; null when it isn't.</summary>
        public static JObj ParseObject(string text, out string error)
        {
            var v = Parse(text, out error);
            var o = v as JObj;
            if (o == null && error == null) error = "not an object";
            return o;
        }

        static void SkipSpace(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
        }

        static FormatException Bad(string what, int at) { return new FormatException(what + " at " + at); }

        static object ReadValue(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw Bad("too deep", i);
            SkipSpace(s, ref i);
            if (i >= s.Length) throw Bad("unexpected end", i);
            char c = s[i];
            if (c == '{') return ReadObject(s, ref i, depth);
            if (c == '[') return ReadArray(s, ref i, depth);
            if (c == '"') return ReadString(s, ref i);
            if (c == 't') { Expect(s, ref i, "true"); return true; }
            if (c == 'f') { Expect(s, ref i, "false"); return false; }
            if (c == 'n') { Expect(s, ref i, "null"); return null; }
            if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber(s, ref i);
            throw Bad("unexpected '" + c + "'", i);
        }

        static void Expect(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) throw Bad("expected " + word, i);
            i += word.Length;
        }

        static JObj ReadObject(string s, ref int i, int depth)
        {
            var o = new JObj();
            i++; // {
            SkipSpace(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return o; }
            while (true)
            {
                SkipSpace(s, ref i);
                if (i >= s.Length || s[i] != '"') throw Bad("expected a key", i);
                string key = ReadString(s, ref i);
                SkipSpace(s, ref i);
                if (i >= s.Length || s[i] != ':') throw Bad("expected ':'", i);
                i++;
                o[key] = ReadValue(s, ref i, depth + 1);
                SkipSpace(s, ref i);
                if (i >= s.Length) throw Bad("unexpected end", i);
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return o; }
                throw Bad("expected ',' or '}'", i);
            }
        }

        static List<object> ReadArray(string s, ref int i, int depth)
        {
            var list = new List<object>();
            i++; // [
            SkipSpace(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ReadValue(s, ref i, depth + 1));
                SkipSpace(s, ref i);
                if (i >= s.Length) throw Bad("unexpected end", i);
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return list; }
                throw Bad("expected ',' or ']'", i);
            }
        }

        static string ReadString(string s, ref int i)
        {
            int start = i;
            i++; // "
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw Bad("unterminated string", start);
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c < 0x20) throw Bad("control character in string", i - 1);
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw Bad("unterminated string", start);
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        int code;
                        if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                            throw Bad("bad \\u escape", i);
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default: throw Bad("bad escape", i - 1);
                }
            }
        }

        static object ReadNumber(string s, ref int i)
        {
            int start = i;
            bool whole = true;
            if (s[i] == '-') i++;
            while (i < s.Length)
            {
                char c = s[i];
                if (c >= '0' && c <= '9') { i++; continue; }
                if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { whole = false; i++; continue; }
                break;
            }
            string t = s.Substring(start, i - start);
            long l;
            if (whole && long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return l;
            double d;
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsInfinity(d)) return d;
            throw Bad("bad number '" + t + "'", start);
        }
    }
}
