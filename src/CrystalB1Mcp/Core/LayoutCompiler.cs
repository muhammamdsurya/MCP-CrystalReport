// =====================================================================
// LayoutCompiler.cs - Menerjemahkan spec.layout (kolom, group, total) menjadi
// group, formula total, dan objek per section dengan posisi twips otomatis.
// Hasilnya digabung SpecTranslator ke daftar operasi biasa, jadi RasBuilder
// tidak perlu tahu soal layout.
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CrystalB1Mcp.Core
{
    /// <summary>Info dari template: tipe field ({WF.X} -> NumberField), lebar konten halaman (twips),
    /// dan batas bawah objek yang sudah ada per section (logo/judul template perusahaan).</summary>
    public class LayoutContext
    {
        public Dictionary<string, string> FieldTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // "{T.X}" / "{@F}" -> tipe
        public Dictionary<string, int> SectionBottoms = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);     // section -> bawah objek terbawah
        public int? ContentWidth;   // lebar area cetak template (twips), null bila tidak terbaca

        /// <summary>Bangun dari hasil IReportEngine.Inspect(template, false, true).</summary>
        public static LayoutContext FromInspect(Dictionary<string, object> r)
        {
            var c = new LayoutContext();
            if (r == null) return c;
            foreach (var t in Objs(r.Arr("tables")))
                foreach (var f in Objs(t.Arr("fields")))
                    if (f.Has("ref")) c.FieldTypes[f.Str("ref")] = f.Str("type");
            foreach (var f in Objs(r.Arr("formulas")))
                if (f.Has("formulaName")) c.FieldTypes[f.Str("formulaName")] = f.Str("valueType");
            var page = r.ObjOf("page");
            var w = page.Get("pageContentWidthTwips");
            // Bila gagal dibaca, Inspect mengisi teks "<n/a: ...>", jadi hanya angka yang dipakai.
            if (w is IConvertible && !(w is string)) c.ContentWidth = Convert.ToInt32(w, CultureInfo.InvariantCulture);
            foreach (var s in Objs(r.Arr("sections")))
            {
                int bottom = 0;
                foreach (var o in Objs(s.Arr("objects"))) bottom = Math.Max(bottom, o.Int("top") + o.Int("height"));
                if (bottom > 0) c.SectionBottoms[s.Str("section")] = bottom;
            }
            return c;
        }

        /// <summary>Elemen list yang berupa objek JSON (null aman).</summary>
        internal static IEnumerable<Dictionary<string, object>> Objs(List<object> l)
        {
            return (l ?? new List<object>()).OfType<Dictionary<string, object>>();
        }
    }

    /// <summary>Hasil compile layout: judul, group, formula total, dan isi section.</summary>
    public class LayoutResult
    {
        public string Title;
        public List<Dictionary<string, object>> Groups = new List<Dictionary<string, object>>();     // {field} untuk add_group
        public List<Dictionary<string, object>> Formulas = new List<Dictionary<string, object>>();   // {name, text} untuk add_formula
        public Dictionary<string, object> Sections = new Dictionary<string, object>();                // format sama dengan spec.sections
    }

    /// <summary>Menghitung posisi semua objek layout. Semua ukuran dalam twips (567 = 1 cm).</summary>
    public static class LayoutCompiler
    {
        const int Gap = 60;   // jarak antar kolom (twips)
        // total kolom -> fungsi agregat Crystal
        static readonly Dictionary<string, string> Aggregates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "sum", "Sum" }, { "count", "Count" }, { "avg", "Average" }, { "min", "Minimum" }, { "max", "Maximum" }
        };

        /// <summary>Satu kolom layout yang sudah dihitung.</summary>
        class Col
        {
            public Dictionary<string, object> Src;   // definisi kolom asli dari spec (sumber format angka/tanggal)
            public string Ref, Short, Label, Align, Total;   // Ref "{T.X}", Short "X" (aman untuk nama objek), Total = agregat
            public bool Numeric;                     // true -> rata kanan
            public int Left, Width;                  // posisi dan lebar (twips)
        }

        /// <summary>Compile spec.layout. ctx = info template (tipe field, lebar halaman, objek yang sudah ada).</summary>
        public static LayoutResult Compile(Dictionary<string, object> spec, LayoutContext ctx)
        {
            var lay = spec.ObjOf("layout");   // lay = spec.layout
            if (lay == null) throw new ArgumentException("spec.layout harus berupa objek.");
            var res = new LayoutResult { Title = lay.Str("title") };
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // nama objek/formula yang sudah dipakai
            // unique(b) = b, atau b_2, b_3, ... bila b sudah dipakai
            Func<string, string> unique = b =>
            {
                string n = b; int i = 1;
                while (!names.Add(n)) n = b + "_" + (++i);
                return n;
            };

            // Tipe formula dari spec (formulas[].type) ikut dipakai untuk menentukan alignment.
            var types = new Dictionary<string, string>(ctx.FieldTypes, StringComparer.OrdinalIgnoreCase);
            foreach (var f in LayoutContext.Objs(spec.Arr("formulas")))
                if (f.Has("name") && f.Has("type")) types[Ref("@" + f.Str("name").TrimStart('@'))] = f.Str("type");

            var baseFont = lay.ObjOf("font") ?? spec.ObjOf("defaultFont") ?? J.Obj();
            string fontName = baseFont.Str("name", "Arial");
            double size = baseFont.Num("size", 8);   // ukuran font dasar (pt)
            // font(ukuran, bold, italic) -> objek font spec
            Func<double, bool, bool, Dictionary<string, object>> font = (s, bold, italic) =>
            {
                var d = J.Obj(); d["name"] = fontName; d["size"] = s; d["bold"] = bold; d["italic"] = italic; return d;
            };
            var normal = font(size, false, false);
            var bolded = font(size, true, false);
            int h = (int)Math.Round(size * 28); // h = tinggi baris: 8 pt ≈ 224, 10 pt = 280
            int W = ContentWidth(spec, lay, ctx);   // W = lebar konten halaman (twips)

            // ---------------------------------------------------------- kolom
            var rawCols = lay.Arr("columns");
            if (rawCols == null || rawCols.Count == 0)
                throw new ArgumentException("layout.columns wajib berisi minimal 1 kolom {field, label?, width?, align?, decimals?, thousands?, total?}.");
            var cols = new List<Col>();
            var weights = new List<double>();   // bobot lebar relatif per kolom
            for (int i = 0; i < rawCols.Count; i++)
            {
                var c = rawCols[i] as Dictionary<string, object>;
                if (c == null || !c.Has("field")) throw new ArgumentException("layout.columns[" + i + "].field wajib.");
                double wgt = c.Num("width", 1);
                if (wgt <= 0) throw new ArgumentException("layout.columns[" + i + "].width harus > 0 (bobot relatif).");
                string total = c.Str("total");
                if (total != null && !Aggregates.ContainsKey(total))
                    throw new ArgumentException("layout.columns[" + i + "].total harus salah satu dari " + string.Join("/", Aggregates.Keys));
                var col = new Col { Src = c, Ref = Ref(c.Str("field")), Total = total };
                string t;
                col.Numeric = types.TryGetValue(col.Ref, out t) && IsNumeric(t);
                col.Short = ShortName(col.Ref);
                col.Label = c.Str("label", col.Short);
                col.Align = c.Str("align");
                cols.Add(col);
                weights.Add(wgt);
            }
            int avail = W - Gap * (cols.Count - 1);   // lebar setelah dikurangi jarak antar kolom
            if (avail < cols.Count * 300) throw new ArgumentException("Terlalu banyak kolom (" + cols.Count + ") untuk lebar konten " + W + " twips.");
            double weightSum = weights.Sum();
            int x = 0;   // x = posisi kiri kolom berikutnya
            for (int i = 0; i < cols.Count; i++)
            {
                cols[i].Left = x;
                // Kolom terakhir mengambil sisa agar tepi kanannya pas di W (tanpa sisa pembulatan).
                cols[i].Width = i == cols.Count - 1 ? W - x : (int)(avail * weights[i] / weightSum);
                x += cols[i].Width + Gap;
            }
            var totCols = cols.Where(c => c.Total != null).ToList();   // kolom yang punya total

            // ---------------------------------------------------- page header
            var ph = new List<object>();   // ph = objek PageHeader
            int y = 0;                     // y = posisi atas objek berikutnya
            string sub = lay.Str("subtitle");
            if (!string.IsNullOrEmpty(res.Title))
            {
                int th = (int)Math.Round((size + 4) * 28);   // tinggi judul (font + 4 pt)
                ph.Add(Text(unique("title"), res.Title, 0, y, W, th, font(size + 4, true, false), "center"));
                y += th + 20;
            }
            if (!string.IsNullOrEmpty(sub))
            {
                ph.Add(Text(unique("subtitle"), sub, 0, y, W, h, font(size, false, true), "center"));
                y += h + 20;
            }
            if (y > 0) { ph.Add(Line(0, y + 20, W, 20)); y += 80; }   // garis di bawah judul
            foreach (var c in cols)
                ph.Add(Text(unique("hdr_" + c.Short), c.Label, c.Left, y, c.Width, h, bolded, c.Align ?? (c.Numeric ? "right" : "left")));
            y += h + 40;
            ph.Add(Line(0, y, W, 10));   // garis di bawah judul kolom
            res.Sections["ReportHeader"] = Section(null, null, true);
            res.Sections["PageHeader"] = Section(y + 40, ph, null);

            // --------------------------------------------------------- groups
            // RAS membuat group pada field database lebih dulu daripada group pada formula
            // (lihat SpecTranslator), jadi nomor section mengikuti urutan itu.
            var groups = LayoutContext.Objs(lay.Arr("groups")).ToList();
            if (groups.Count != (lay.Arr("groups") ?? new List<object>()).Count || groups.Any(g => !g.Has("field")))
                throw new ArgumentException("layout.groups[] harus berupa objek {field, label?, show?}.");
            groups = groups.OrderBy(g => SpecTranslator.IsFormulaRef(g.Str("field")) ? 1 : 0).ToList();

            for (int n = 1; n <= groups.Count; n++)   // n = level group (1 = terluar)
            {
                var g = groups[n - 1];
                var gd = J.Obj(); gd["field"] = g.Str("field");
                res.Groups.Add(gd);
                string gref = Ref(g.Str("field"));   // referensi field group, mis. "{T.CardName}"
                string label = g.Str("label", ShortName(gref));
                int indent = (n - 1) * 200;          // group dalam menjorok 200 twips per level
                const int top = 40;

                var gh = new List<object>();   // gh = objek GroupHeader level n
                int lw = Math.Max(600, (int)(label.Length * size * 11) + 100);   // lebar label, perkiraan dari jumlah huruf
                gh.Add(Text(unique("g" + n + "_label"), label, indent, top, lw, h, bolded, "left"));
                var show = (g.Arr("show") ?? new List<object>()).Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)).ToList();
                int vx = indent + lw + Gap;   // vx/vw = posisi & lebar nilai group
                int vw = show.Count == 0 ? W - vx : Math.Min(2500, (W - vx) / (show.Count + 1));
                if (vw < 300) throw new ArgumentException("layout.groups[" + (n - 1) + "]: label terlalu panjang untuk lebar halaman.");
                gh.Add(Field(unique("g" + n + "_value"), gref, vx, top, vw, h, bolded, "left", g));
                if (show.Count > 0)
                {
                    int sx = vx + vw + Gap;   // sx/sw = posisi & lebar field tambahan (show)
                    int sw = (W - sx - Gap * (show.Count - 1)) / show.Count;
                    if (sw < 300) throw new ArgumentException("layout.groups[" + (n - 1) + "].show terlalu banyak field untuk lebar halaman.");
                    foreach (var s in show)
                    {
                        gh.Add(Field(unique("g" + n + "_" + ShortName(Ref(s))), Ref(s), sx, top, sw, h, normal, null, null));
                        sx += sw + Gap;
                    }
                }
                res.Sections["GroupHeader" + n] = Section(top + h + 40, gh, null);
                res.Sections["GroupFooter" + n] = totCols.Count == 0
                    ? Section(null, null, true)   // tanpa kolom total: footer disembunyikan
                    : Totals(res, unique, totCols, "Total " + label, gref, "lyTotG" + n, "g" + n + "tot_", indent, h, bolded);
            }

            // ----------------------------------------------------- details
            var det = cols.Select(c => (object)Field(unique("col_" + c.Short), c.Ref, c.Left, 0, c.Width, h, normal,
                c.Align ?? (c.Numeric ? "right" : null), c.Src)).ToList();
            res.Sections["Details"] = Section(h + 16, det, null);

            // ------------------------------------------------ report footer
            res.Sections["ReportFooter"] = totCols.Count > 0 && lay.Bool("grandTotal", true)
                ? Totals(res, unique, totCols, lay.Str("grandTotalLabel", "Grand Total"), null, "lyTotAll", "grandtot_", 0, h, bolded)
                : Section(null, null, true);

            // -------------------------------------------------- page footer
            bool printDate = lay.Bool("printDate", true), pageNo = lay.Bool("pageNumber", true);
            if (!printDate && !pageNo) res.Sections["PageFooter"] = Section(null, null, true);
            else
            {
                var pf = new List<object> { Line(0, 20, W, 10) };   // pf = objek PageFooter
                if (printDate)
                {
                    string f = unique("lyPrintDate");
                    res.Formulas.Add(Formula(f, "\"Dicetak: \" & ToText(PrintDate, \"dd-MMM-yyyy\")"));
                    pf.Add(Field(unique("printDate"), "{@" + f + "}", 0, 60, W / 2, h, normal, "left", null));
                }
                if (pageNo)
                {
                    string f = unique("lyPageNo");
                    res.Formulas.Add(Formula(f, "\"Halaman \" & ToText(PageNumber, 0) & \" dari \" & ToText(TotalPageCount, 0)"));
                    pf.Add(Field(unique("pageNo"), "{@" + f + "}", W / 2, 60, W - W / 2, h, normal, "right", null));
                }
                res.Sections["PageFooter"] = Section(60 + h + 40, pf, null);
            }

            // Template perusahaan: objek layout diletakkan di bawah objek yang sudah ada,
            // dan section yang berisi logo/teks tidak di-suppress.
            foreach (var kv in ctx.SectionBottoms)   // kv.Key = section, kv.Value = bawah objek template
            {
                var sec = res.Sections.ObjOf(kv.Key);
                if (sec == null) continue;
                sec.Remove("suppress");
                var objs = sec.Arr("objects");
                if (objs == null) continue;
                int b = kv.Value + 40;   // geser turun: bawah objek template + jarak 40
                foreach (var o in LayoutContext.Objs(objs)) o["top"] = o.Int("top") + b;
                sec["height"] = sec.Int("height") + b;
            }
            return res;
        }

        /// <summary>
        /// Baris total (group footer / report footer): garis, label, dan formula agregat per kolom.
        /// groupRef null = grand total; formulaPrefix/objPrefix = awalan nama formula/objek.
        /// </summary>
        static Dictionary<string, object> Totals(LayoutResult res, Func<string, string> unique, List<Col> totCols, string label,
            string groupRef, string formulaPrefix, string objPrefix, int indent, int h, Dictionary<string, object> bold)
        {
            var objs = new List<object>();
            int first = totCols.Min(c => c.Left), last = totCols.Max(c => c.Left + c.Width);   // rentang kolom total
            objs.Add(Line(first, 20, last - first, 10));
            // Label hanya dipasang bila ada ruang minimal 600 twips di kiri kolom total pertama.
            if (first - Gap - indent >= 600) objs.Add(Text(unique(objPrefix + "label"), label, indent, 60, first - Gap - indent, h, bold, "right"));
            foreach (var c in totCols)
            {
                string fname = unique(formulaPrefix + "_" + c.Short);
                // Mis. Sum({T.LineTotal}, {T.CardName}) untuk group, Sum({T.LineTotal}) untuk grand total.
                res.Formulas.Add(Formula(fname, Aggregates[c.Total] + "(" + c.Ref + (groupRef == null ? "" : ", " + groupRef) + ")"));
                Dictionary<string, object> fmt = c.Src;   // format angka ikut kolom
                if (string.Equals(c.Total, "count", StringComparison.OrdinalIgnoreCase)) { fmt = J.Obj(); fmt["decimals"] = 0; }   // count selalu bulat
                objs.Add(Field(unique(objPrefix + c.Short), "{@" + fname + "}", c.Left, 60, c.Width, h, bold, "right", fmt));
            }
            return Section(60 + h + 60, objs, null);
        }

        /// <summary>Lebar konten (twips): layout.width > page spec (orientation/paper) > template > A4 landscape margin 1 cm.</summary>
        static int ContentWidth(Dictionary<string, object> spec, Dictionary<string, object> lay, LayoutContext ctx)
        {
            if (lay.Has("width")) return lay.Int("width");
            var page = spec.ObjOf("page");
            bool sized = page != null && (page.Has("orientation") || page.Has("paper"));
            if (!sized && ctx.ContentWidth.HasValue && ctx.ContentWidth.Value > 0) return ctx.ContentWidth.Value;
            page = page ?? J.Obj();
            string paper = page.Str("paper", "A4");
            int[] dims;   // dims = {sisi pendek, sisi panjang} kertas (twips)
            if (!SpecTranslator.PaperSizes.TryGetValue(paper, out dims))
                throw new ArgumentException("page.paper harus salah satu dari " + string.Join("/", SpecTranslator.PaperSizes.Keys) + ".");
            bool portrait = string.Equals(page.Str("orientation"), "portrait", StringComparison.OrdinalIgnoreCase);
            var m = page.ObjOf("margins") ?? J.Obj();
            return (portrait ? dims[0] : dims[1]) - m.Int("left", 567) - m.Int("right", 567);
        }

        // ---------------------------------------------------------------- helpers
        /// <summary>True untuk tipe angka: Int32sField, NumberField, CurrencyField, "number", "currency".</summary>
        static bool IsNumeric(string type)
        {
            var t = (type ?? "").ToLowerInvariant();
            return t.StartsWith("int") || t.Contains("number") || t.Contains("currency");
        }

        /// <summary>"WF.X" / "@F" / "{WF.X}" -> "{WF.X}" / "{@F}".</summary>
        static string Ref(string r)
        {
            r = (r ?? "").Trim();
            return r.StartsWith("{") ? r : "{" + r + "}";
        }

        /// <summary>"{WF.CostPerUnit}" -> "CostPerUnit", "{@Rute}" -> "Rute" (aman untuk nama objek/formula).</summary>
        static string ShortName(string r)
        {
            r = r.Trim('{', '}', ' ');
            int dot = r.LastIndexOf('.');
            if (dot >= 0) r = r.Substring(dot + 1);
            var sb = new StringBuilder();
            foreach (var ch in r) if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            return sb.Length == 0 ? "x" : sb.ToString();
        }

        /// <summary>Isi satu section dalam format spec.sections; nilai null tidak ditulis.</summary>
        static Dictionary<string, object> Section(int? height, List<object> objects, bool? suppress)
        {
            var s = J.Obj();
            if (height.HasValue) s["height"] = height.Value;
            if (suppress.HasValue) s["suppress"] = suppress.Value;
            if (objects != null) s["objects"] = objects;
            return s;
        }

        /// <summary>Definisi formula {name, text}.</summary>
        static Dictionary<string, object> Formula(string name, string text)
        {
            var f = J.Obj(); f["name"] = name; f["text"] = text; return f;
        }

        /// <summary>Objek dasar dengan tipe, nama opsional, posisi, dan ukuran.</summary>
        static Dictionary<string, object> Rect(string type, string name, int left, int top, int width, int height)
        {
            var o = J.Obj();
            o["type"] = type;
            if (name != null) o["name"] = name;
            o["left"] = left; o["top"] = top; o["width"] = width; o["height"] = height;
            return o;
        }

        /// <summary>Objek teks statis.</summary>
        static Dictionary<string, object> Text(string name, string text, int left, int top, int width, int height,
            Dictionary<string, object> font, string align)
        {
            var o = Rect("text", name, left, top, width, height);
            o["text"] = text; o["font"] = font;
            if (align != null) o["align"] = align;
            return o;
        }

        // Key format yang disalin dari kolom/group ke objek field.
        static readonly string[] FormatKeys = SpecTranslator.NumericKeys.Concat(new[] { "dateFormat", "conditional" }).ToArray();

        /// <summary>Objek field; key format (decimals, dateFormat, conditional, ...) disalin dari fmt (kolom/group) bila ada.</summary>
        static Dictionary<string, object> Field(string name, string field, int left, int top, int width, int height,
            Dictionary<string, object> font, string align, Dictionary<string, object> fmt)
        {
            var o = Rect("field", name, left, top, width, height);
            o["field"] = field; o["font"] = font;
            if (align != null) o["align"] = align;
            if (fmt != null)
                foreach (var k in FormatKeys)
                    if (fmt.Has(k)) o[k] = fmt.Get(k);
            return o;
        }

        /// <summary>Garis horizontal; thickness dalam twips.</summary>
        static Dictionary<string, object> Line(int left, int top, int width, int thickness)
        {
            var o = Rect("line", null, left, top, width, 0);
            o["thickness"] = thickness;
            return o;
        }
    }
}
