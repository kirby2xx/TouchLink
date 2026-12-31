using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TouchLink
{
    /// <summary>JSON object with forgiving typed accessors.</summary>
    public sealed class JObj : Dictionary<string, object>
    {
        public string Str(string k, string d = "") => TryGetValue(k, out var v) && v is string s ? s : d;
        public double Num(string k, double d = 0) => TryGetValue(k, out var v) && v != null && !(v is string) && !(v is bool) && v is IConvertible c ? c.ToDouble(CultureInfo.InvariantCulture) : d;
        public int Int(string k, int d = 0) { var n = Num(k, d); return n > int.MaxValue ? int.MaxValue : n < int.MinValue ? int.MinValue : (int)n; }
        public bool Bool(string k, bool d = false) => TryGetValue(k, out var v) && v is bool b ? b : d;
        public JObj Obj(string k) => TryGetValue(k, out var v) ? v as JObj : null;
        public List<object> Arr(string k) => TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>();
        public bool Has(string k) => TryGetValue(k, out var v) && v != null;
    }

    public static class Json
    {
        const int MaxDepth = 32;

        public static JObj ParseObj(string s) => Parse(s) as JObj ?? throw new FormatException("Expected a JSON object");

        public static object Parse(string s)
        {
            int i = 0;
            var v = Val(s, ref i, 0);
            Ws(s, ref i);
            if (i != s.Length) throw new FormatException("Trailing JSON data");
            return v;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\n' || s[i] == '\r' || s[i] == '\t')) i++; }

        static object Val(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("JSON too deep");
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
            char c = s[i];
            if (c == '{')
            {
                var o = new JObj(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException("Expected key");
                    var k = StrVal(s, ref i); Ws(s, ref i);
                    if (i >= s.Length || s[i++] != ':') throw new FormatException("Expected ':'");
                    o[k] = Val(s, ref i, depth + 1); Ws(s, ref i);
                    if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return o; }
                    throw new FormatException("Expected ',' or '}'");
                }
            }
            if (c == '[')
            {
                var a = new List<object>(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(Val(s, ref i, depth + 1)); Ws(s, ref i);
                    if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return a; }
                    throw new FormatException("Expected ',' or ']'");
                }
            }
            if (c == '"') return StrVal(s, ref i);
            if (Lit(s, ref i, "true")) return true;
            if (Lit(s, ref i, "false")) return false;
            if (Lit(s, ref i, "null")) return null;
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (st != i && double.TryParse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && !double.IsInfinity(d) && !double.IsNaN(d)) return d;
            throw new FormatException("Bad JSON value");
        }

        static bool Lit(string s, ref int i, string l)
        {
            if (string.CompareOrdinal(s, i, l, 0, l.Length) != 0) return false;
            i += l.Length; return true;
        }

        static string StrVal(string s, ref int i)
        {
            var sb = new StringBuilder(); i++;
            while (true)
            {
                if (i >= s.Length) throw new FormatException("Unterminated string");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("Bad escape");
                c = s[i++];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("Bad escape");
                        sb.Append((char)ushort.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    case '"': case '\\': case '/': sb.Append(c); break;
                    default: throw new FormatException("Bad escape");
                }
            }
        }

        public static string Write(object v) { var sb = new StringBuilder(); W(sb, v); return sb.ToString(); }

        static void W(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case string s: Q(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case double d: sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture)); return;
                case float f: W(sb, Math.Round((double)f, 4)); return;
                case IDictionary m:
                    sb.Append('{'); bool first = true;
                    foreach (DictionaryEntry e in m) { if (!first) sb.Append(','); first = false; Q(sb, (string)e.Key); sb.Append(':'); W(sb, e.Value); }
                    sb.Append('}'); return;
                case IEnumerable en:
                    sb.Append('['); first = true;
                    foreach (var e in en) { if (!first) sb.Append(','); first = false; W(sb, e); }
                    sb.Append(']'); return;
                default: sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); return;
            }
        }

        static void Q(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c < 32 || c == '\u2028' || c == '\u2029' || c == '<') sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
        }
    }
}
