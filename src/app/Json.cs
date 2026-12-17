// Small JSON reader and writer (C# 5, no dependencies). Objects are Dictionary<string, object>, arrays are List<object>,
// numbers are double, plus string, bool and null. The writer also takes any number type, IEnumerable and IDictionary.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MeshDos
{
    public static class Json
    {
        const int MaxDepth = 48;

        // ------------------------------------------------------------------ building

        /// <summary>Object from alternating keys and values: O("a", 1, "b", true).</summary>
        public static Dictionary<string, object> O(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        // ------------------------------------------------------------------ writing

        public static string Write(object v)
        {
            var sb = new StringBuilder(256);
            Put(sb, v, 0);
            return sb.ToString();
        }

        static void Put(StringBuilder sb, object v, int depth)
        {
            if (depth > MaxDepth) { sb.Append("null"); return; }
            if (v == null) { sb.Append("null"); return; }
            string s = v as string;
            if (s != null) { Quote(sb, s); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is double) { Num(sb, (double)v); return; }
            if (v is float) { Num(sb, (double)(float)v); return; }
            if (v is int || v is long || v is short || v is sbyte || v is byte || v is uint || v is ulong || v is ushort)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            if (v is decimal) { sb.Append(((decimal)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is char) { Quote(sb, v.ToString()); return; }
            if (v is Enum) { Quote(sb, v.ToString()); return; }
            var dict = v as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Quote(sb, Convert.ToString(e.Key, CultureInfo.InvariantCulture));
                    sb.Append(':');
                    Put(sb, e.Value, depth + 1);
                }
                sb.Append('}');
                return;
            }
            var list = v as IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object o in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Put(sb, o, depth + 1);
                }
                sb.Append(']');
                return;
            }
            Quote(sb, v.ToString());
        }

        static void Num(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
            if (d == Math.Floor(d) && Math.Abs(d) < 1e15) { sb.Append(((long)d).ToString(CultureInfo.InvariantCulture)); return; }
            sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 32 || c == 127) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else if (c == (char)0x2028 || c == (char)0x2029) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else if (char.IsHighSurrogate(c))
                        {
                            if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[i + 1]); i++; }
                            else sb.Append('�');
                        }
                        else if (char.IsLowSurrogate(c)) sb.Append('�');
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ------------------------------------------------------------------ reading

        public static bool TryParse(string text, out object value)
        {
            value = null;
            if (text == null) return false;
            try { value = Parse(text); return true; }
            catch (FormatException) { return false; }
        }

        /// <summary>Throws FormatException for anything that is not one complete JSON value.</summary>
        public static object Parse(string text)
        {
            if (text == null) throw new FormatException("no text");
            int i = 0;
            Skip(text, ref i);
            object v = Value(text, ref i, 0);
            Skip(text, ref i);
            if (i != text.Length) throw new FormatException("trailing text");
            return v;
        }

        static void Skip(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r' || s[i] == '﻿')) i++;
        }

        static object Value(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("too deep");
            if (i >= s.Length) throw new FormatException("unexpected end");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>();
                Skip(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return d; }
                while (true)
                {
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException("key expected");
                    string k = Str(s, ref i);
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("colon expected");
                    i++;
                    Skip(s, ref i);
                    d[k] = Value(s, ref i, depth + 1);
                    Skip(s, ref i);
                    if (i >= s.Length) throw new FormatException("unexpected end");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw new FormatException("comma or brace expected");
                }
            }
            if (c == '[')
            {
                i++;
                var l = new List<object>();
                Skip(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return l; }
                while (true)
                {
                    Skip(s, ref i);
                    l.Add(Value(s, ref i, depth + 1));
                    Skip(s, ref i);
                    if (i >= s.Length) throw new FormatException("unexpected end");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw new FormatException("comma or bracket expected");
                }
            }
            if (c == '"') return Str(s, ref i);
            if (Word(s, ref i, "true")) return true;
            if (Word(s, ref i, "false")) return false;
            if (Word(s, ref i, "null")) return null;
            return Number(s, ref i);
        }

        static bool Word(string s, ref int i, string w)
        {
            if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) return false;
            i += w.Length;
            return true;
        }

        static object Number(string s, ref int i)
        {
            int st = i;
            if (i < s.Length && s[i] == '-') i++;
            int digits = 0;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') { i++; digits++; }
            if (digits == 0) throw new FormatException("number expected");
            if (i < s.Length && s[i] == '.')
            {
                i++;
                int f = 0;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') { i++; f++; }
                if (f == 0) throw new FormatException("digits expected");
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                int e = 0;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') { i++; e++; }
                if (e == 0) throw new FormatException("digits expected");
            }
            double d;
            if (!double.TryParse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) throw new FormatException("bad number");
            return d;
        }

        static string Str(string s, ref int i)
        {
            i++;                                    // opening quote
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("unterminated string");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c < 32) throw new FormatException("control character in string");
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("unterminated string");
                char n = s[i++];
                switch (n)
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
                        {
                            if (i + 4 > s.Length) throw new FormatException("bad escape");
                            int cp;
                            if (!int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out cp)) throw new FormatException("bad escape");
                            sb.Append((char)cp);
                            i += 4;
                            break;
                        }
                    default: throw new FormatException("bad escape");
                }
            }
        }
    }

    /// <summary>Typed, forgiving access to the arguments of a command. Missing or wrong-typed values give the default.</summary>
    public sealed class Args
    {
        readonly Dictionary<string, object> d;
        public Args(object o) { d = o as Dictionary<string, object> ?? new Dictionary<string, object>(); }
        public Dictionary<string, object> Raw { get { return d; } }
        public bool Has(string k) { return d.ContainsKey(k); }

        public string Str(string k, string def)
        {
            object o;
            return d.TryGetValue(k, out o) && o is string ? (string)o : def;
        }

        /// <summary>Whole number, or null. 3.0 is fine, 3.5 is not.</summary>
        public long? Int(string k)
        {
            object o;
            if (!d.TryGetValue(k, out o) || !(o is double)) return null;
            double v = (double)o;
            if (double.IsNaN(v) || v != Math.Floor(v) || Math.Abs(v) > 9e15) return null;
            return (long)v;
        }

        public double? Num(string k)
        {
            object o;
            if (!d.TryGetValue(k, out o) || !(o is double)) return null;
            double v = (double)o;
            return double.IsNaN(v) || double.IsInfinity(v) ? (double?)null : v;
        }

        public bool? Bool(string k)
        {
            object o;
            return d.TryGetValue(k, out o) && o is bool ? (bool?)(bool)o : null;
        }

        public Dictionary<string, object> Obj(string k)
        {
            object o;
            return d.TryGetValue(k, out o) ? o as Dictionary<string, object> : null;
        }
    }
}
