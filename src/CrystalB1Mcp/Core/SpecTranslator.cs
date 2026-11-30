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
    public class ReportOp
    {
        public int Index;
        public string Op;
        public Dictionary<string, object> Args;

        public ReportOp(string op, Dictionary<string, object> args)
        {
            Op = op;
            Args = args ?? J.Obj();
        }

        public override string ToString() { return "#" + Index + " " + Op; }
    }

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

        static readonly string[] ParamTypes = { "string", "number", "currency", "date", "datetime", "boolean" };
        static readonly string[] ObjectTypes = { "field", "text", "line", "box" };
        public static readonly string[] ChartTypes = { "bar", "line", "area", "pie", "doughnut" };
        public static readonly string[] SummaryOps = { "sum", "count", "avg", "max", "min", "distinctcount" };
        public static readonly string[] NegativeFormats = { "minus", "trailing", "bracket", "none" };
        public static readonly string[] ConditionKeys = { "suppress", "color", "bold", "italic", "background", "align", "displayString" };
        public static readonly string[] SectionConditionKeys = { "suppress", "newPageBefore", "newPageAfter", "keepTogether", "background" };

        public static List<string> Validate(List<ReportOp> ops)
        {
            var errors = new List<string>();
            for (int i = 0; i < ops.Count; i++)
            {
                var op = ops[i];
                op.Index = i;
                string[] req;
                if (!Ops.TryGetValue(op.Op ?? "", out req))
                {
                    errors.Add(op + ": operasi tidak dikenal. Pilihan: " + string.Join(", ", Ops.Keys));
                    continue;
                }
                foreach (var k in req)
                    if (!op.Args.Has(k)) errors.Add(op + ": argumen '" + k + "' wajib diisi.");

                if (Eq(op.Op, "add_parameter") && op.Args.Has("type") && !ParamTypes.Contains(op.Args.Str("type").ToLowerInvariant()))
                    errors.Add(op + ": type parameter harus salah satu dari " + string.Join("/", ParamTypes));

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
                    var ct = (op.Args.Str("type") ?? "bar").ToLowerInvariant();
                    if (!ChartTypes.Contains(ct)) errors.Add(op + ": type chart harus salah satu dari " + string.Join("/", ChartTypes));
                    var so = (op.Args.Str("summary") ?? "sum").ToLowerInvariant();
                    if (!SummaryOps.Contains(so)) errors.Add(op + ": summary harus salah satu dari " + string.Join("/", SummaryOps));
                }
                if (Eq(op.Op, "set_section")) CheckKeys(op, op.Args.ObjOf("conditional"), SectionConditionKeys, "conditional", errors);
            }
            return errors;
        }

        static void ValidateFormat(ReportOp op, Dictionary<string, object> o, List<string> errors)
        {
            if (o.Has("negative") && !NegativeFormats.Contains(o.Str("negative").ToLowerInvariant()))
                errors.Add(op + ": negative harus salah satu dari " + string.Join("/", NegativeFormats));
            if (o.Has("dateFormat"))
            {
                try { DatePattern.Parse(o.Str("dateFormat")); }
                catch (ArgumentException ex) { errors.Add(op + ": " + ex.Message); }
            }
            CheckKeys(op, o.ObjOf("conditional"), ConditionKeys, "conditional", errors);
        }

        static void CheckKeys(ReportOp op, Dictionary<string, object> d, string[] allowed, string what, List<string> errors)
        {
            if (d == null) return;
            foreach (var k in d.Keys)
                if (!allowed.Contains(k)) errors.Add(op + ": " + what + "." + k + " tidak dikenal. Pilihan: " + string.Join(", ", allowed));
        }

        static bool Eq(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// <summary>Parse argumen 'operations' dari modify_report.</summary>
        public static List<ReportOp> FromOperationList(List<object> list)
        {
            var ops = new List<ReportOp>();
            if (list == null) return ops;
            foreach (var item in list)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) { ops.Add(new ReportOp("<invalid>", null)); continue; }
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
        /// </summary>
        public static List<ReportOp> FromCreateSpec(Dictionary<string, object> spec, string defaultDsn, LayoutContext layoutCtx = null)
        {
            var ops = new List<ReportOp>();
            // Tanpa datasource/tables/commands: template dianggap sudah berisi database (Database Expert).
            bool newDatasource = spec.Has("datasource") || Items(spec, "tables").Any() || Items(spec, "commands").Any();
            if (newDatasource)
            {
                var ds = spec.ObjOf("datasource") ?? J.Obj();
                var dsn = ds.Str("dsn", defaultDsn);
                var type = (ds.Str("type", "odbc_dsn") ?? "odbc_dsn").ToLowerInvariant();
                if (type != "odbc_dsn") throw new ArgumentException("datasource.type yang didukung hanya 'odbc_dsn'. Untuk SQL Server/HANA/B1: buat koneksi lewat Database Expert di template, lalu hapus 'datasource' dari spec.");
                var dsArgs = J.Obj();
                dsArgs["dsn"] = dsn;
                if (ds.Has("user")) dsArgs["user"] = ds.Str("user");
                if (ds.Has("password")) dsArgs["password"] = ds.Str("password");
                dsArgs["mode"] = "new";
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
            string title = spec.Str("title", layout != null ? layout.Title : null);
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

        static void AddSections(List<ReportOp> ops, Dictionary<string, object> sections, object defaultFont)
        {
            if (sections == null) return;
            foreach (var kv in sections)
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
                        if (t == "chart") x["type"] = od.Str("chartType", "bar");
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

        internal static bool IsFormulaRef(string f) { return f != null && f.TrimStart('{').StartsWith("@"); }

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
