// =====================================================================
// DatePattern.cs - Menerjemahkan pola tanggal/waktu gaya .NET ("dd-MMM-yyyy HH:mm")
// menjadi setelan format Crystal (nama member enum RAS + separator).
// Logika murni, bisa diuji tanpa runtime Crystal.
// Dibuat: 2026-11-30
// =====================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CrystalB1Mcp.Core
{
    public class DatePattern
    {
        // Nilai = nama member enum RAS.
        public string Day = "crDayFormatNoDay", Month = "crMonthFormatNoMonth", Year = "crYearFormatNoYear";
        public string Order = "crDateOrderDayMonthYear";
        public string FirstSeparator = "", SecondSeparator = "", Prefix = "", Suffix = "";
        public string TimeBase = "crTimeBase24Hour", Hour = "crHourFormatNoHour", Minute = "crMinuteFormatNoMinute", Second = "crSecondFormatNoSecond";
        public string HourMinuteSeparator = ":", MinuteSecondSeparator = ":";
        public bool AmPm, AmPmBefore, HasDate, HasTime, TimeFirst;
        public string DateTimeSeparator = " ";

        class Tok { public char K; public int N; public string Lit; }

        public static DatePattern Parse(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) throw new ArgumentException("dateFormat kosong.");
            var toks = Tokenize(pattern);
            var p = new DatePattern();
            var dateKinds = "dMy";
            var timeKinds = "Hhmst";

            foreach (var t in toks.Where(x => x.Lit == null))
            {
                switch (t.K)
                {
                    case 'd':
                        if (t.N > 2) throw new ArgumentException("Nama hari (ddd/dddd) belum didukung di dateFormat. Pakai formula, mis. ToText({X}, \"dddd, dd MMM yyyy\").");
                        p.Day = t.N == 1 ? "crDayFormatNumericDay" : "crDayFormatLeadingZeroNumericDay"; break;
                    case 'M':
                        p.Month = t.N == 1 ? "crMonthFormatNumericMonth" : t.N == 2 ? "crMonthFormatLeadingZeroNumericMonth"
                                : t.N == 3 ? "crMonthFormatShortMonth" : "crMonthFormatLongMonth"; break;
                    case 'y': p.Year = t.N <= 2 ? "crYearFormatShortYear" : "crYearFormatLongYear"; break;
                    case 'H': p.TimeBase = "crTimeBase24Hour"; p.Hour = t.N == 1 ? "crHourFormatNoLeadingZeroNumericHour" : "crHourFormatNumericHour"; break;
                    case 'h': p.TimeBase = "crTimeBase12Hour"; p.Hour = t.N == 1 ? "crHourFormatNoLeadingZeroNumericHour" : "crHourFormatNumericHour"; break;
                    case 'm': p.Minute = t.N == 1 ? "crMinuteFormatNoLeadingZeroNumericMinute" : "crMinuteFormatNumericMinute"; break;
                    case 's': p.Second = t.N == 1 ? "crSecondFormatNoLeadingZeroNumericSecond" : "crSecondFormatNumericSecond"; break;
                    case 't': p.AmPm = true; break;
                }
            }

            var dateIdx = Indexes(toks, dateKinds);
            var timeIdx = Indexes(toks, timeKinds);
            p.HasDate = dateIdx.Count > 0;
            p.HasTime = timeIdx.Any(i => toks[i].K != 't');   // "tt" saja bukan pola waktu
            if (!p.HasDate && !p.HasTime) throw new ArgumentException("dateFormat '" + pattern + "' tidak berisi d, M, y, H, h, m, atau s.");
            if (p.HasDate && p.HasTime && timeIdx.Any(i => i > dateIdx.Min()) && timeIdx.Any(i => i < dateIdx.Max()))
                throw new ArgumentException("dateFormat '" + pattern + "': bagian tanggal dan waktu tidak boleh bercampur.");

            if (p.HasDate)
            {
                // Urutan tanggal dari kemunculan pertama d / M / y.
                var seq = dateIdx.Select(i => toks[i].K).ToList();
                int iy = seq.IndexOf('y'), iM = seq.IndexOf('M'), id = seq.IndexOf('d');
                string order;
                if (iy >= 0 && (iM < 0 || iy < iM) && (id < 0 || iy < id)) order = "YMD";
                else if (iM >= 0 && id >= 0 && iM < id) order = "MDY";
                else order = "DMY";
                p.Order = order == "YMD" ? "crDateOrderYearMonthDay" : order == "MDY" ? "crDateOrderMonthDayYear" : "crDateOrderDayMonthYear";

                // Separator: teks di antara dua komponen berurutan, dipetakan ke posisinya dalam urutan lengkap.
                for (int k = 0; k + 1 < dateIdx.Count; k++)
                {
                    string between = Literal(toks, dateIdx[k] + 1, dateIdx[k + 1]);
                    int posA = order.IndexOf(Comp(toks[dateIdx[k]].K)), posB = order.IndexOf(Comp(toks[dateIdx[k + 1]].K));
                    if (posA == 0 && posB == 1) p.FirstSeparator = between;
                    else if (posA == 1 && posB == 2) p.SecondSeparator = between;
                    else { p.FirstSeparator = between; p.SecondSeparator = between; }
                }
                int firstDate = dateIdx.Min(), lastDate = dateIdx.Max();
                int dateStart = p.HasTime && timeIdx.Max() < firstDate ? timeIdx.Max() + 1 : 0;
                int dateEnd = p.HasTime && timeIdx.Min() > lastDate ? timeIdx.Min() : toks.Count;
                p.Prefix = Literal(toks, dateStart, firstDate);
                p.Suffix = p.HasTime && timeIdx.Min() > lastDate ? "" : Literal(toks, lastDate + 1, dateEnd);
            }

            if (p.HasTime)
            {
                Func<string, int> at = kinds => { foreach (var i in timeIdx) if (kinds.IndexOf(toks[i].K) >= 0) return i; return -1; };
                int ih = at("Hh"), im = at("m"), isec = at("s"), it = at("t");
                if (ih >= 0 && im > ih) p.HourMinuteSeparator = Literal(toks, ih + 1, im);
                if (im >= 0 && isec > im) p.MinuteSecondSeparator = Literal(toks, im + 1, isec);
                if (it >= 0) p.AmPmBefore = ih >= 0 && it < ih;
                if (p.AmPm && p.TimeBase == "crTimeBase24Hour") p.TimeBase = "crTimeBase12Hour";
            }

            if (p.HasDate && p.HasTime)
            {
                p.TimeFirst = timeIdx.Max() < dateIdx.Min();
                p.DateTimeSeparator = p.TimeFirst ? Literal(toks, timeIdx.Max() + 1, dateIdx.Min()) : Literal(toks, dateIdx.Max() + 1, timeIdx.Min());
            }
            return p;
        }

        static char Comp(char k) { return k == 'd' ? 'D' : k == 'M' ? 'M' : 'Y'; }

        static List<int> Indexes(List<Tok> toks, string kinds)
        {
            var l = new List<int>();
            for (int i = 0; i < toks.Count; i++) if (toks[i].Lit == null && kinds.IndexOf(toks[i].K) >= 0) l.Add(i);
            return l;
        }

        static string Literal(List<Tok> toks, int from, int to)
        {
            var sb = new StringBuilder();
            for (int i = Math.Max(0, from); i < Math.Min(to, toks.Count); i++) if (toks[i].Lit != null) sb.Append(toks[i].Lit);
            return sb.ToString();
        }

        static List<Tok> Tokenize(string s)
        {
            var l = new List<Tok>();
            for (int i = 0; i < s.Length;)
            {
                char c = s[i];
                if (c == '\'')
                {
                    int j = s.IndexOf('\'', i + 1);
                    if (j < 0) j = s.Length;
                    l.Add(new Tok { Lit = s.Substring(i + 1, j - i - 1) });
                    i = j + 1;
                }
                else if ("dMyHhmst".IndexOf(c) >= 0)
                {
                    int j = i;
                    while (j < s.Length && s[j] == c) j++;
                    l.Add(new Tok { K = c, N = j - i });
                    i = j;
                }
                else { l.Add(new Tok { Lit = c.ToString() }); i++; }
            }
            return l;
        }
    }
}
