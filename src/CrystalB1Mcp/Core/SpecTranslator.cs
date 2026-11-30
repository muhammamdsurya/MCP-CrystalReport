// =====================================================================
// SpecTranslator.cs - Mengubah spec create_report (JSON deklaratif) menjadi
// daftar operasi (ReportOp) yang sama dengan yang dipakai modify_report,
// sekaligus memvalidasi argumen wajib setiap operasi.
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace CrystalB1Mcp.Core
{
    /// <summary>Satu operasi modify/create, mis. {op:"add_group", field:"T.CardName"}.</summary>
    public class ReportOp
    {
        public int Index;                          // urutan operasi (diisi Validate), dipakai di pesan error/log
        public string Op;                          // nama operasi, mis. "add_object"
        public Dictionary<string, object> Args;    // argumen operasi (semua key selain "op")

        public ReportOp(string op, Dictionary<string, object> args)
        {
            Op = op;
            Args = args ?? J.Obj();
        }

        /// <summary>Salinan Args untuk log/hasil tool: nilai key yang mengandung "password" disamarkan.</summary>
        public Dictionary<string, object> SafeArgs()
        {
            var d = new Dictionary<string, object>(Args);
            foreach (var k in d.Keys.ToList())
                if (k.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0 && d[k] != null) d[k] = "***";
            return d;
        }

        public override string ToString() { return "#" + Index + " " + Op; }
    }

    /// <summary>Penerjemah spec ke operasi + validator. Logika murni, bisa diuji tanpa Crystal.</summary>
    public static class SpecTranslator
    {
        /// <summary>Operasi yang dikenal + argumen wajibnya.</summary>
        public static readonly Dictionary<string, string[]> Ops = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "set_datasource_dsn",   new[] { "dsn" } },
            { "add_table",            new[] { "name" } },
            { "add_command",          new[] { "alias", "sql" } },
            { "add_link",             new[] { "from", "to" } },
            { "add_parameter",        new[] { "name", "type" } },
            { "add_formula",          new[] { "name", "text" } },
            { "set_formula",          new[] { "name", "text" } },
            { "remove_formula",       new[] { "name" } },
            { "set_record_selection", new[] { "text" } },
            { "add_group",            new[] { "field" } },
            { "add_sort",             new[] { "field" } },
            { "set_page",             new string[0] },
            { "set_title",            new[] { "title" } },
            { "set_section",          new[] { "section" } },
            { "add_section",          new[] { "area" } },
            { "add_object",           new[] { "section", "object" } },
            { "format_object",        new[] { "name" } },
            { "remove_object",        new[] { "name" } },
            { "move_object",          new[] { "name" } },
            { "set_text",             new[] { "name", "text" } },
            { "add_chart",            new[] { "section", "by", "value" } },
            { "add_subreport",        new[] { "section", "name", "path" } },
        };

        // ---------------------------------------------------------------- kosakata spec
        // Peta "nilai di spec -> nama member enum RAS". Satu sumber untuk validasi (di sini)
        // dan eksekusi (RasBuilder), jadi nilai yang lolos validasi pasti bisa dijalankan.
        static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;   // Ci = case-insensitive

        /// <summary>Tipe parameter/formula -> CrFieldValueTypeEnum.</summary>
        public static readonly Dictionary<string, string> ValueTypes = new Dictionary<string, string>(Ci)
        {
            { "string", "crFieldValueTypeStringField" }, { "number", "crFieldValueTypeNumberField" },
            { "currency", "crFieldValueTypeCurrencyField" }, { "date", "crFieldValueTypeDateField" },
            { "datetime", "crFieldValueTypeDateTimeField" }, { "boolean", "crFieldValueTypeBooleanField" },
        };

        /// <summary>Jenis chart -> CrChartStyleTypeEnum.</summary>
        public static readonly Dictionary<string, string> ChartTypes = new Dictionary<string, string>(Ci)
        {
            { "bar", "crChartStyleTypeBar" }, { "line", "crChartStyleTypeLine" }, { "area", "crChartStyleTypeArea" },
            { "pie", "crChartStyleTypePie" }, { "doughnut", "crChartStyleTypeDoughnut" },
        };

        /// <summary>Operasi summary chart -> CrSummaryOperationEnum.</summary>
        public static readonly Dictionary<string, string> SummaryOps = new Dictionary<string, string>(Ci)
        {
            { "sum", "crSummaryOperationSum" }, { "count", "crSummaryOperationCount" }, { "avg", "crSummaryOperationAverage" },
            { "max", "crSummaryOperationMaximum" }, { "min", "crSummaryOperationMinimum" }, { "distinctcount", "crSummaryOperationDistinctCount" },
        };

        /// <summary>Tampilan angka negatif -> CrNegativeTypeEnum.</summary>
        public static readonly Dictionary<string, string> NegativeFormats = new Dictionary<string, string>(Ci)
        {
            { "minus", "crNegativeTypeLeadingMinus" }, { "trailing", "crNegativeTypeTrailingMinus" },
            { "bracket", "crNegativeTypeBracketed" }, { "none", "crNegativeTypeNotNegative" },
        };

        /// <summary>Kondisi objek yang dipasang di ObjectFormat -> CrObjectFormatConditionFormulaTypeEnum.</summary>
        public static readonly Dictionary<string, string> ObjectConditions = new Dictionary<string, string>(Ci)
        {
            { "suppress", "crObjectFormatConditionFormulaTypeEnableSuppress" },
            { "align", "crObjectFormatConditionFormulaTypeHorizontalAlignment" },
            { "displayString", "crObjectFormatConditionFormulaTypeDisplayString" },
        };

        /// <summary>Semua key 'conditional' objek: ObjectConditions + font (color/bold/italic) + border (background).</summary>
        public static readonly string[] ConditionKeys = ObjectConditions.Keys.Concat(new[] { "color", "bold", "italic", "background" }).ToArray();

        /// <summary>Kondisi section -> CrSectionAreaFormatConditionFormulaTypeEnum.</summary>
        public static readonly Dictionary<string, string> SectionConditions = new Dictionary<string, string>(Ci)
        {
            { "suppress", "crSectionAreaConditionFormulaTypeEnableSuppress" },
            { "newPageBefore", "crSectionAreaConditionFormulaTypeEnableNewPageBefore" },
            { "newPageAfter", "crSectionAreaConditionFormulaTypeEnableNewPageAfter" },
            { "keepTogether", "crSectionAreaConditionFormulaTypeEnableKeepTogether" },
            { "background", "crSectionAreaConditionFormulaTypeBackgroundColor" },
        };

        /// <summary>Key format angka pada objek field (add_object / format_object / kolom layout).</summary>
        public static readonly string[] NumericKeys =
        {
            "decimals", "thousands", "decimalSymbol", "thousandSymbol", "suppressIfZero", "zeroAs", "negative", "currencySymbol", "currencyPosition"
        };

        /// <summary>Ukuran kertas dalam twips {sisi pendek, sisi panjang}.</summary>
        public static readonly Dictionary<string, int[]> PaperSizes = new Dictionary<string, int[]>(Ci)
        {
            { "A4", new[] { 11906, 16838 } }, { "LETTER", new[] { 12240, 15840 } },
            { "LEGAL", new[] { 12240, 20160 } }, { "FOLIO", new[] { 12240, 18720 } },
        };

        static readonly string[] Orientations = { "portrait", "landscape" };
        static readonly string[] ObjectTypes = { "field", "text", "line", "box" };

        /// <summary>
        /// Cek nama operasi, argumen wajib, dan nilai enum. Juga mengisi op.Index.
        /// Mengembalikan daftar pesan error (kosong = valid).
        /// </summary>
        public static List<string> Validate(List<ReportOp> ops)
        {
            var errors = new List<string>();
            for (int i = 0; i < ops.Count; i++)
            {
                var op = ops[i];
                op.Index = i;
                string[] req;   // req = argumen wajib operasi ini
                if (!Ops.TryGetValue(op.Op ?? "", out req))
                {
                    errors.Add(op + ": operasi tidak dikenal. Pilihan: " + string.Join(", ", Ops.Keys));
                    continue;
                }
                foreach (var k in req)
                    if (!op.Args.Has(k)) errors.Add(op + ": argumen '" + k + "' wajib diisi.");

                if (Eq(op.Op, "add_parameter")) CheckValue(op, op.Args, "type", ValueTypes.Keys, errors);

                if (Eq(op.Op, "add_sort") && op.Args.Has("direction"))
                {
                    var dir = op.Args.Str("direction").ToLowerInvariant();
                    if (dir != "asc" && dir != "desc") errors.Add(op + ": direction harus 'asc' atau 'desc'.");
                }

                if (Eq(op.Op, "add_object"))
                {
                    var o = op.Args.ObjOf("object");
                    if (o == null) { errors.Add(op + ": 'object' harus berupa objek JSON."); continue; }
                    var t = (o.Str("type") ?? "").ToLowerInvariant();
                    if (!ObjectTypes.Contains(t)) errors.Add(op + ": object.type harus salah satu dari " + string.Join("/", ObjectTypes));
                    if (t == "field" && !o.Has("field")) errors.Add(op + ": object.field wajib untuk type=field.");
                    if (t == "text" && !o.Has("text")) errors.Add(op + ": object.text wajib untuk type=text.");
                    if (!o.Has("width") && t != "line") errors.Add(op + ": object.width wajib (twips).");
                    ValidateFormat(op, o, errors);
                }
                if (Eq(op.Op, "format_object")) ValidateFormat(op, op.Args, errors);
                if (Eq(op.Op, "add_chart"))
                {
                    CheckValue(op, op.Args, "type", ChartTypes.Keys, errors);
                    CheckValue(op, op.Args, "summary", SummaryOps.Keys, errors);
                }
                if (Eq(op.Op, "set_section")) CheckKeys(op, op.Args.ObjOf("conditional"), SectionConditions.Keys, "conditional", errors);
                if (Eq(op.Op, "set_page"))
                {
                    // Tanpa cek ini, kertas tak dikenal diam-diam menjadi A4 dan lebar layout salah hitung.
                    CheckValue(op, op.Args, "paper", PaperSizes.Keys, errors);
                    CheckValue(op, op.Args, "orientation", Orientations, errors);
                }
            }
            return errors;
        }

        /// <summary>Validasi key format objek: negative, dateFormat, conditional.</summary>
        static void ValidateFormat(ReportOp op, Dictionary<string, object> o, List<string> errors)
        {
            CheckValue(op, o, "negative", NegativeFormats.Keys, errors);
            if (o.Has("dateFormat"))
            {
                try { DatePattern.Parse(o.Str("dateFormat")); }
                catch (ArgumentException ex) { errors.Add(op + ": " + ex.Message); }
            }
            CheckKeys(op, o.ObjOf("conditional"), ConditionKeys, "conditional", errors);
        }

        /// <summary>Bila d[key] diisi, nilainya harus salah satu dari allowed (tanpa beda huruf besar/kecil).</summary>
        static void CheckValue(ReportOp op, Dictionary<string, object> d, string key, IEnumerable<string> allowed, List<string> errors)
        {
            if (!d.Has(key)) return;
            if (!allowed.Contains(d.Str(key), Ci))
                errors.Add(op + ": " + key + " harus salah satu dari " + string.Join("/", allowed));
        }

        /// <summary>
        /// Semua key di objek d harus ada di allowed (mis. key 'conditional').
        /// Peka huruf besar/kecil karena RasBuilder membaca key JSON apa adanya ("Color" tidak sama dengan "color").
        /// </summary>
        static void CheckKeys(ReportOp op, Dictionary<string, object> d, IEnumerable<string> allowed, string what, List<string> errors)
        {
            if (d == null) return;
            foreach (var k in d.Keys)
                if (!allowed.Contains(k)) errors.Add(op + ": " + what + "." + k + " tidak dikenal. Pilihan: " + string.Join(", ", allowed));
        }

        /// <summary>Bandingkan dua string tanpa beda huruf besar/kecil.</summary>
        static bool Eq(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// <summary>Parse argumen 'operations' dari modify_report.</summary>
        public static List<ReportOp> FromOperationList(List<object> list)
        {
            var ops = new List<ReportOp>();
            if (list == null) return ops;
            foreach (var item in list)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) { ops.Add(new ReportOp("<invalid>", null)); continue; }   // ditolak oleh Validate
                var args = new Dictionary<string, object>(d);
                var name = args.Str("op");
                args.Remove("op");
                ops.Add(new ReportOp(name, args));
            }
            return ops;
        }

        /// <summary>
        /// Terjemahkan spec create_report ke daftar operasi dengan urutan aman:
        /// datasource -> tabel/command -> link -> parameter -> group (field DB) ->
        /// formula -> group (field formula) -> sort -> record selection -> page/title -> section -> objek.
        /// defaultDsn = CRMCP_DEFAULT_DSN; layoutCtx = info template untuk spec.layout.
        /// </summary>
        public static List<ReportOp> FromCreateSpec(Dictionary<string, object> spec, string defaultDsn, LayoutContext layoutCtx = null)
        {
            var ops = new List<ReportOp>();
            // Tanpa datasource/tables/commands: template dianggap sudah berisi database (Database Expert).
            bool newDatasource = spec.Has("datasource") || Items(spec, "tables").Any() || Items(spec, "commands").Any();
            if (newDatasource)
            {
                var ds = spec.ObjOf("datasource") ?? J.Obj();   // ds = spec.datasource
                var dsn = ds.Str("dsn", defaultDsn);
                var type = (ds.Str("type", "odbc_dsn") ?? "odbc_dsn").ToLowerInvariant();
                if (type != "odbc_dsn") throw new ArgumentException("datasource.type yang didukung hanya 'odbc_dsn'. Untuk SQL Server/HANA/B1: buat koneksi lewat Database Expert di template, lalu hapus 'datasource' dari spec.");
                var dsArgs = J.Obj();
                dsArgs["dsn"] = dsn;
                if (ds.Has("user")) dsArgs["user"] = ds.Str("user");
                if (ds.Has("password")) dsArgs["password"] = ds.Str("password");
                dsArgs["mode"] = "new";   // hanya menyiapkan koneksi untuk add_table, bukan mengganti koneksi lama
                ops.Add(new ReportOp("set_datasource_dsn", dsArgs));
            }

            foreach (var t in Items(spec, "tables")) ops.Add(new ReportOp("add_table", t));
            foreach (var c in Items(spec, "commands")) ops.Add(new ReportOp("add_command", c));
            foreach (var l in Items(spec, "links")) ops.Add(new ReportOp("add_link", l));
            foreach (var p in Items(spec, "parameters")) ops.Add(new ReportOp("add_parameter", p));

            var layout = spec.Has("layout") ? LayoutCompiler.Compile(spec, layoutCtx ?? new LayoutContext()) : null;
            var groups = Items(spec, "groups").ToList();
            if (layout != null)
            {
                if (groups.Count > 0 && layout.Groups.Count > 0)
                    throw new ArgumentException("Pakai layout.groups atau spec.groups, jangan keduanya.");
                groups.AddRange(layout.Groups);
            }
            // Group field DB dulu, lalu formula (formula boleh memakai group), lalu group pada formula.
            foreach (var g in groups.Where(g => !IsFormulaRef(g.Str("field")))) ops.Add(new ReportOp("add_group", g));
            foreach (var f in Items(spec, "formulas")) ops.Add(new ReportOp("add_formula", f));
            foreach (var g in groups.Where(g => IsFormulaRef(g.Str("field")))) ops.Add(new ReportOp("add_group", g));
            // Formula total layout memakai Sum(x, {group}) -> harus setelah semua group.
            if (layout != null) foreach (var f in layout.Formulas) ops.Add(new ReportOp("add_formula", f));
            foreach (var s in Items(spec, "sorts")) ops.Add(new ReportOp("add_sort", s));

            if (spec.Has("recordSelection"))
            {
                var a = J.Obj(); a["text"] = spec.Str("recordSelection");
                ops.Add(new ReportOp("set_record_selection", a));
            }
            if (spec.Has("page")) ops.Add(new ReportOp("set_page", spec.ObjOf("page")));
            string title = spec.Str("title", layout != null ? layout.Title : null);   // spec.title menang atas layout.title
            if (!string.IsNullOrEmpty(title))
            {
                var a = J.Obj(); a["title"] = title;
                ops.Add(new ReportOp("set_title", a));
            }

            // Section baru (mis. Details:2) dibuat sebelum diisi objek.
            foreach (var s in Items(spec, "newSections")) ops.Add(new ReportOp("add_section", s));

            // Section hasil layout dulu, lalu spec.sections (bisa menambah objek / menimpa height & suppress).
            if (layout != null) AddSections(ops, layout.Sections, null);
            AddSections(ops, spec.ObjOf("sections"), spec.Get("defaultFont"));
            return ops;
        }

        /// <summary>
        /// sections = {NamaSection: {height, suppress, ..., objects[]}} -> set_section + add_object/add_chart/add_subreport.
        /// defaultFont diteruskan ke setiap add_object.
        /// </summary>
        static void AddSections(List<ReportOp> ops, Dictionary<string, object> sections, object defaultFont)
        {
            if (sections == null) return;
            foreach (var kv in sections)   // kv.Key = nama section, kv.Value = isinya
            {
                var sec = kv.Value as Dictionary<string, object>;
                if (sec == null) continue;
                // Semua properti section selain objects (height, suppress, newPageAfter, backgroundColor, conditional, ...).
                if (sec.Keys.Any(k => k != "objects"))
                {
                    var a = J.Obj();
                    foreach (var p in sec) if (p.Key != "objects") a[p.Key] = p.Value;
                    a["section"] = kv.Key;
                    ops.Add(new ReportOp("set_section", a));
                }
                var objs = sec.Arr("objects");
                if (objs == null) continue;
                foreach (var o in objs)
                {
                    // Chart dan subreport di dalam objects[] menjadi operasinya sendiri.
                    var od = o as Dictionary<string, object>;
                    var t = od == null ? "" : (od.Str("type") ?? "").ToLowerInvariant();
                    if (t == "chart" || t == "subreport")
                    {
                        var x = new Dictionary<string, object>(od);
                        x.Remove("type");
                        if (t == "chart") x["type"] = od.Str("chartType", "bar");   // di add_chart, 'type' = jenis chart
                        x.Remove("chartType");
                        x["section"] = kv.Key;
                        ops.Add(new ReportOp(t == "chart" ? "add_chart" : "add_subreport", x));
                        continue;
                    }
                    var a = J.Obj();
                    a["section"] = kv.Key;
                    a["object"] = o;
                    if (defaultFont != null) a["defaultFont"] = defaultFont;
                    ops.Add(new ReportOp("add_object", a));
                }
            }
        }

        /// <summary>True bila referensi field menunjuk formula ("@X" atau "{@X}").</summary>
        internal static bool IsFormulaRef(string f) { return f != null && f.TrimStart('{').StartsWith("@"); }

        /// <summary>Elemen objek dari spec[key] (array); elemen yang bukan objek dilewati.</summary>
        static IEnumerable<Dictionary<string, object>> Items(Dictionary<string, object> spec, string key)
        {
            var arr = spec.Arr(key);
            if (arr == null) yield break;
            foreach (var x in arr)
            {
                var d = x as Dictionary<string, object>;
                if (d != null) yield return d;
            }
        }
    }
}
