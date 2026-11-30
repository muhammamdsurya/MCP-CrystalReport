// =====================================================================
// Json.cs - Parser & serializer JSON minimal tanpa dependency NuGet.
// Representasi: object -> Dictionary<string,object>, array -> List<object>,
// string, long, double, bool, null.
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CrystalB1Mcp.Core
{
    /// <summary>Parse teks JSON jadi objek .NET dan sebaliknya (serialize).</summary>
    public static class Json
    {
        // Batas kedalaman nesting. Tanpa batas, JSON bersarang ekstrem membuat StackOverflow (proses mati).
        const int MaxDepth = 256;

        // ------------------------------------------------------------ parse
        /// <summary>Parse satu dokumen JSON utuh. Sisa karakter setelah nilai dianggap error.</summary>
        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            int i = 0;                                   // i = posisi baca saat ini di teks
            object v = ParseValue(text, ref i, 0);
            SkipWs(text, ref i);
            if (i != text.Length) throw new FormatException("Karakter tidak terduga setelah JSON pada posisi " + i);
            return v;
        }

        /// <summary>Lewati spasi, tab, newline, dan BOM.</summary>
        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n' || s[i] == '﻿')) i++;
        }

        /// <summary>Baca satu nilai apa pun; jenisnya ditentukan dari karakter pertama.</summary>
        static object ParseValue(string s, ref int i, int depth)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON terpotong");
            if (depth > MaxDepth) throw new FormatException("JSON terlalu dalam (lebih dari " + MaxDepth + " tingkat)");
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i, depth + 1);
            if (c == '[') return ParseArray(s, ref i, depth + 1);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && Match(s, i, "true")) { i += 4; return true; }
            if (c == 'f' && Match(s, i, "false")) { i += 5; return false; }
            if (c == 'n' && Match(s, i, "null")) { i += 4; return null; }
            if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(s, ref i);
            throw new FormatException("Nilai JSON tidak valid pada posisi " + i);
        }

        /// <summary>True bila teks di posisi i sama persis dengan literal (true/false/null).</summary>
        static bool Match(string s, int i, string lit)
        {
            return string.CompareOrdinal(s, i, lit, 0, lit.Length) == 0;
        }

        /// <summary>Baca {"key": value, ...} menjadi Dictionary.</summary>
        static Dictionary<string, object> ParseObject(string s, ref int i, int depth)
        {
            var d = new Dictionary<string, object>();
            i++; // lewati '{'
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return d; }   // objek kosong
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("Nama properti diharapkan pada posisi " + i);
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("':' diharapkan pada posisi " + i);
                i++;
                d[key] = ParseValue(s, ref i, depth);            // key ganda: nilai terakhir yang dipakai
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return d; }
                throw new FormatException("',' atau '}' diharapkan pada posisi " + i);
            }
        }

        /// <summary>Baca [v1, v2, ...] menjadi List.</summary>
        static List<object> ParseArray(string s, ref int i, int depth)
        {
            var l = new List<object>();
            i++; // lewati '['
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return l; }   // array kosong
            while (true)
            {
                l.Add(ParseValue(s, ref i, depth));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return l; }
                throw new FormatException("',' atau ']' diharapkan pada posisi " + i);
            }
        }

        /// <summary>Baca string berkutip, termasuk escape (\n, \", \uXXXX, ...).</summary>
        static string ParseString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++; // lewati kutip pembuka
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();              // kutip penutup
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];                                 // e = karakter setelah backslash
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
                        if (i + 4 > s.Length) throw new FormatException("Escape \\u terpotong");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException("Escape tidak dikenal: \\" + e);
                }
            }
            throw new FormatException("String JSON tidak ditutup");
        }

        /// <summary>Angka bulat jadi long, angka pecahan/eksponen jadi double.</summary>
        static object ParseNumber(string s, ref int i)
        {
            int start = i;
            if (s[i] == '-') i++;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            bool isFloat = false;
            if (i < s.Length && s[i] == '.') { isFloat = true; i++; while (i < s.Length && char.IsDigit(s[i])) i++; }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                isFloat = true; i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                while (i < s.Length && char.IsDigit(s[i])) i++;
            }
            string num = s.Substring(start, i - start);
            long l;
            if (!isFloat && long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
            return double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);   // juga untuk bulat > long
        }

        // -------------------------------------------------------- serialize
        /// <summary>Ubah objek .NET jadi teks JSON. indent=true untuk output yang mudah dibaca.</summary>
        public static string Serialize(object value, bool indent = false)
        {
            var sb = new StringBuilder();
            Write(sb, value, indent, 0);
            return sb.ToString();
        }

        /// <summary>Baris baru + indentasi 2 spasi per level (hanya bila indent aktif).</summary>
        static void NewLine(StringBuilder sb, bool indent, int level)
        {
            if (!indent) return;
            sb.Append('\n');
            sb.Append(' ', level * 2);
        }

        /// <summary>Tulis satu nilai. Urutan cek penting: string dan dictionary dicek sebelum IEnumerable.</summary>
        static void Write(StringBuilder sb, object v, bool indent, int level)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is char) { WriteString(sb, v.ToString()); return; }
            if (v is DateTime) { WriteString(sb, ((DateTime)v).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)); return; }
            if (v is Enum) { WriteString(sb, v.ToString()); return; }
            if (v is double || v is float)
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");   // JSON tidak punya NaN/Infinity
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (v is decimal) { sb.Append(((decimal)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is int || v is long || v is short || v is byte || v is uint || v is ulong || v is ushort || v is sbyte)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            var dict = v as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    NewLine(sb, indent, level + 1);
                    WriteString(sb, Convert.ToString(e.Key, CultureInfo.InvariantCulture));
                    sb.Append(indent ? ": " : ":");
                    Write(sb, e.Value, indent, level + 1);
                }
                if (!first) NewLine(sb, indent, level);
                sb.Append('}');
                return;
            }
            var en = v as IEnumerable;
            if (en != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (var item in en)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    NewLine(sb, indent, level + 1);
                    Write(sb, item, indent, level + 1);
                }
                if (!first) NewLine(sb, indent, level);
                sb.Append(']');
                return;
            }
            WriteString(sb, v.ToString());   // tipe lain: pakai ToString()
        }

        /// <summary>Tulis string berkutip dengan escape karakter khusus dan kontrol.</summary>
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
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));   // karakter kontrol lain
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    /// <summary>
    /// J = singkatan "JSON helper". Extension method untuk membaca Dictionary hasil parse
    /// dengan aman: key tidak ada atau null mengembalikan nilai default, bukan exception.
    /// </summary>
    public static class J
    {
        /// <summary>Objek JSON kosong baru.</summary>
        public static Dictionary<string, object> Obj() { return new Dictionary<string, object>(); }

        /// <summary>Nilai mentah key, atau null bila dictionary/key tidak ada.</summary>
        public static object Get(this Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        /// <summary>True bila key ada dan nilainya bukan null.</summary>
        public static bool Has(this Dictionary<string, object> d, string key)
        {
            return d != null && d.ContainsKey(key) && d[key] != null;
        }

        /// <summary>Nilai sebagai string (angka dikonversi dengan InvariantCulture).</summary>
        public static string Str(this Dictionary<string, object> d, string key, string def = null)
        {
            var v = d.Get(key);
            return v == null ? def : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        /// <summary>Nilai sebagai int (dibulatkan). Teks yang bukan angka mengembalikan def.</summary>
        public static int Int(this Dictionary<string, object> d, string key, int def = 0)
        {
            return (int)Math.Round(d.Num(key, def));
        }

        /// <summary>Nilai sebagai double. Teks yang bukan angka mengembalikan def (sama dengan Int).</summary>
        public static double Num(this Dictionary<string, object> d, string key, double def = 0)
        {
            var v = d.Get(key);
            if (v == null) return def;
            if (v is string)
            {
                double p;
                return double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out p) ? p : def;
            }
            return Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }

        /// <summary>Nilai sebagai bool. Menerima true/false, 1, "yes", dan "ya".</summary>
        public static bool Bool(this Dictionary<string, object> d, string key, bool def = false)
        {
            var v = d.Get(key);
            if (v == null) return def;
            if (v is bool) return (bool)v;
            var s = Convert.ToString(v, CultureInfo.InvariantCulture).Trim().ToLowerInvariant();
            return s == "true" || s == "1" || s == "yes" || s == "ya";
        }

        /// <summary>Nilai sebagai objek JSON (Dictionary), atau null bila bukan objek.</summary>
        public static Dictionary<string, object> ObjOf(this Dictionary<string, object> d, string key)
        {
            return d.Get(key) as Dictionary<string, object>;
        }

        /// <summary>Nilai sebagai array JSON (List), atau null bila bukan array.</summary>
        public static List<object> Arr(this Dictionary<string, object> d, string key)
        {
            return d.Get(key) as List<object>;
        }
    }
}
