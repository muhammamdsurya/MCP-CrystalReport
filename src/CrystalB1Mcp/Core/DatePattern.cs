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
    /// <summary>Hasil parse pola tanggal: setiap field berisi nama member enum RAS atau teks separator.</summary>
    public class DatePattern
    {
        // Nilai = nama member enum RAS (dipakai RasBuilder.ApplyDateFormat).
        public string Day = "crDayFormatNoDay", Month = "crMonthFormatNoMonth", Year = "crYearFormatNoYear";
        public string Order = "crDateOrderDayMonthYear";                     // urutan D/M/Y
        public string FirstSeparator = "", SecondSeparator = "", Prefix = "", Suffix = "";   // teks di antara/sekitar komponen tanggal
        public string TimeBase = "crTimeBase24Hour", Hour = "crHourFormatNoHour", Minute = "crMinuteFormatNoMinute", Second = "crSecondFormatNoSecond";
        public string HourMinuteSeparator = ":", MinuteSecondSeparator = ":";
        public bool AmPm, AmPmBefore, HasDate, HasTime, TimeFirst;           // AmPm = ada "tt"; TimeFirst = waktu ditulis sebelum tanggal
        public string DateTimeSeparator = " ";                                // teks antara bagian tanggal dan waktu

        /// <summary>Token pola: K = huruf pola (d, M, y, ...), N = jumlah huruf berulang, Lit = teks literal (bukan pola).</summary>
        class Tok { public char K; public int N; public string Lit; }

        /// <summary>Parse pola. Melempar ArgumentException dengan pesan jelas bila pola tidak didukung.</summary>
        public static DatePattern Parse(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) throw new ArgumentException("dateFormat kosong.");
            var toks = Tokenize(pattern);
            var p = new DatePattern();
            var dateKinds = "dMy";     // huruf komponen tanggal
            var timeKinds = "Hhmst";   // huruf komponen waktu

            // Langkah 1: tentukan format tiap komponen dari jumlah hurufnya (d vs dd, MMM vs MMMM, ...).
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

            // Langkah 2: posisi token tanggal & waktu, lalu tolak pola yang mencampur keduanya.
            var dateIdx = Indexes(toks, dateKinds);   // indeks token d/M/y
            var timeIdx = Indexes(toks, timeKinds);   // indeks token H/h/m/s/t
            p.HasDate = dateIdx.Count > 0;
            p.HasTime = timeIdx.Any(i => toks[i].K != 't');   // "tt" saja bukan pola waktu
            if (!p.HasDate && !p.HasTime) throw new ArgumentException("dateFormat '" + pattern + "' tidak berisi d, M, y, H, h, m, atau s.");
            if (p.HasDate && p.HasTime && timeIdx.Any(i => i > dateIdx.Min()) && timeIdx.Any(i => i < dateIdx.Max()))
                throw new ArgumentException("dateFormat '" + pattern + "': bagian tanggal dan waktu tidak boleh bercampur.");

            // Langkah 3: urutan dan separator tanggal.
            if (p.HasDate)
            {
                // Urutan tanggal dari kemunculan pertama d / M / y.
                var seq = dateIdx.Select(i => toks[i].K).ToList();
                int iy = seq.IndexOf('y'), iM = seq.IndexOf('M'), id = seq.IndexOf('d');   // posisi y, M, d (-1 = tidak ada)
                string order;   // "YMD", "MDY", atau "DMY"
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
                    else { p.FirstSeparator = between; p.SecondSeparator = between; }   // ada komponen yang dilewati (mis. "MMMM yyyy")
                }
                int firstDate = dateIdx.Min(), lastDate = dateIdx.Max();
                // Prefix/suffix tanggal tidak boleh ikut memakan teks milik bagian waktu.
                int dateStart = p.HasTime && timeIdx.Max() < firstDate ? timeIdx.Max() + 1 : 0;
                int dateEnd = p.HasTime && timeIdx.Min() > lastDate ? timeIdx.Min() : toks.Count;
                p.Prefix = Literal(toks, dateStart, firstDate);
                p.Suffix = p.HasTime && timeIdx.Min() > lastDate ? "" : Literal(toks, lastDate + 1, dateEnd);
            }

            // Langkah 4: separator waktu dan AM/PM.
            if (p.HasTime)
            {
                // at(kinds) = indeks token waktu pertama yang hurufnya ada di kinds, -1 bila tidak ada
                Func<string, int> at = kinds => { foreach (var i in timeIdx) if (kinds.IndexOf(toks[i].K) >= 0) return i; return -1; };
                int ih = at("Hh"), im = at("m"), isec = at("s"), it = at("t");   // indeks jam, menit, detik, AM/PM
                if (ih >= 0 && im > ih) p.HourMinuteSeparator = Literal(toks, ih + 1, im);
                if (im >= 0 && isec > im) p.MinuteSecondSeparator = Literal(toks, im + 1, isec);
                if (it >= 0) p.AmPmBefore = ih >= 0 && it < ih;
                if (p.AmPm && p.TimeBase == "crTimeBase24Hour") p.TimeBase = "crTimeBase12Hour";   // ada tt -> 12 jam
            }

            // Langkah 5: posisi dan separator antara tanggal dan waktu.
            if (p.HasDate && p.HasTime)
            {
                p.TimeFirst = timeIdx.Max() < dateIdx.Min();
                p.DateTimeSeparator = p.TimeFirst ? Literal(toks, timeIdx.Max() + 1, dateIdx.Min()) : Literal(toks, dateIdx.Max() + 1, timeIdx.Min());
            }
            return p;
        }

        /// <summary>Huruf pola tanggal -> huruf urutan ("d" -> 'D', "M" -> 'M', "y" -> 'Y').</summary>
        static char Comp(char k) { return k == 'd' ? 'D' : k == 'M' ? 'M' : 'Y'; }

        /// <summary>Indeks token pola yang hurufnya ada di kinds.</summary>
        static List<int> Indexes(List<Tok> toks, string kinds)
        {
            var l = new List<int>();
            for (int i = 0; i < toks.Count; i++) if (toks[i].Lit == null && kinds.IndexOf(toks[i].K) >= 0) l.Add(i);
            return l;
        }

        /// <summary>Gabungan teks literal pada token [from, to).</summary>
        static string Literal(List<Tok> toks, int from, int to)
        {
            var sb = new StringBuilder();
            for (int i = Math.Max(0, from); i < Math.Min(to, toks.Count); i++) if (toks[i].Lit != null) sb.Append(toks[i].Lit);
            return sb.ToString();
        }

        /// <summary>Pecah pola jadi token: deret huruf pola yang sama, 'teks dikutip', atau satu karakter literal.</summary>
        static List<Tok> Tokenize(string s)
        {
            var l = new List<Tok>();
            for (int i = 0; i < s.Length;)
            {
                char c = s[i];
                if (c == '\'')
                {
                    int j = s.IndexOf('\'', i + 1);   // kutip penutup; bila tidak ada, sampai akhir pola
                    if (j < 0) j = s.Length;
                    l.Add(new Tok { Lit = s.Substring(i + 1, j - i - 1) });
                    i = j + 1;
                }
                else if ("dMyHhmst".IndexOf(c) >= 0)
                {
                    int j = i;
                    while (j < s.Length && s[j] == c) j++;   // hitung huruf yang sama berturut-turut
                    l.Add(new Tok { K = c, N = j - i });
                    i = j;
                }
                else { l.Add(new Tok { Lit = c.ToString() }); i++; }
            }
            return l;
        }
    }
}
