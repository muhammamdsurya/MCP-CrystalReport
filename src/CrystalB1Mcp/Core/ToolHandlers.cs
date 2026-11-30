// =====================================================================
// ToolHandlers.cs - Implementasi setiap tool MCP: validasi argumen,
// resolve path (path guard), lalu delegasi ke IReportEngine / IOdbcCatalog.
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CrystalB1Mcp.Core
{
    public class ToolHandlers
    {
        readonly ServerConfig _cfg;
        readonly IReportEngine _engine;
        readonly IOdbcCatalog _odbc;

        public ToolHandlers(ServerConfig cfg, IReportEngine engine, IOdbcCatalog odbc)
        {
            _cfg = cfg;
            _engine = engine;
            _odbc = odbc;
        }

        public Dictionary<string, Func<Dictionary<string, object>, ToolResult>> All()
        {
            return new Dictionary<string, Func<Dictionary<string, object>, ToolResult>>
            {
                { "server_info", ServerInfo },
                { "get_spec_reference", a => ToolResult.Ok(Resources.Read("SPEC_REFERENCE.md")) },
                { "list_odbc_dsn", a => { var r = J.Obj(); r["dsn"] = _odbc.ListDsn(); r["processBitness"] = Environment.Is64BitProcess ? "64-bit" : "32-bit"; return ToolResult.Ok(r); } },
                { "describe_dsn", DescribeDsn },
                { "list_reports", ListReports },
                { "create_report", CreateReport },
                { "modify_report", ModifyReport },
                { "inspect_report", Inspect },
                { "export_report", Export },
            };
        }

        ToolResult ServerInfo(Dictionary<string, object> a)
        {
            var r = J.Obj();
            r["server"] = McpServer.ServerName + " " + McpServer.ServerVersion;
            r["config"] = _cfg.ToJson();
            r["templateExists"] = File.Exists(Path.Combine(_cfg.TemplateDir, _cfg.DefaultTemplate));
            try { r["runtime"] = _engine.Info(); }
            catch (Exception ex) { r["runtime"] = "Runtime Crystal tidak bisa dimuat: " + McpServer.Unwrap(ex).Message; }
            return ToolResult.Ok(r);
        }

        ToolResult DescribeDsn(Dictionary<string, object> a)
        {
            var dsn = a.Str("dsn");
            if (string.IsNullOrWhiteSpace(dsn)) return ToolResult.Fail("Argumen 'dsn' wajib.");
            int rows = Math.Max(0, Math.Min(50, a.Int("sampleRows", 5)));
            return ToolResult.Ok(_odbc.Describe(dsn, a.Str("table"), a.Str("user"), a.Str("password"), rows));
        }

        ToolResult ListReports(Dictionary<string, object> a)
        {
            var f = a.Str("folder", "output");
            string dir;
            if (string.Equals(f, "templates", StringComparison.OrdinalIgnoreCase)) dir = _cfg.TemplateDir;
            else if (string.Equals(f, "output", StringComparison.OrdinalIgnoreCase)) dir = _cfg.OutputDir;
            else dir = _cfg.Resolve(f, _cfg.OutputDir);
            if (!Directory.Exists(dir)) return ToolResult.Fail("Folder tidak ada: " + dir);
            var list = new DirectoryInfo(dir).GetFiles("*.rpt").OrderBy(x => x.Name).Select(x =>
            {
                var d = J.Obj();
                d["name"] = x.Name;
                d["path"] = x.FullName;
                d["sizeKB"] = Math.Round(x.Length / 1024.0, 1);
                d["modified"] = x.LastWriteTime;
                return (object)d;
            }).ToList();
            var r = J.Obj();
            r["folder"] = dir;
            r["reports"] = list;
            return ToolResult.Ok(r);
        }

        ToolResult CreateReport(Dictionary<string, object> a)
        {
            var spec = a.ObjOf("spec");
            if (spec == null) return ToolResult.Fail("Argumen 'spec' wajib berupa objek.");
            if (!spec.Has("output")) return ToolResult.Fail("spec.output wajib (nama file .rpt).");

            string template = _cfg.Resolve(spec.Str("template", _cfg.DefaultTemplate), _cfg.TemplateDir, ".rpt");
            if (!File.Exists(template))
                return ToolResult.Fail("Template tidak ditemukan: " + template +
                    ". Buat blank report di Crystal Designer (tanpa datasource) lalu simpan ke folder template, atau isi spec.template.");

            string output = _cfg.Resolve(spec.Str("output"), _cfg.OutputDir, ".rpt");
            if (File.Exists(output) && !spec.Bool("overwrite"))
                return ToolResult.Fail("File output sudah ada: " + output + ". Set spec.overwrite=true atau pakai modify_report.");
            if (string.Equals(template, output, StringComparison.OrdinalIgnoreCase))
                return ToolResult.Fail("Output tidak boleh sama dengan template.");

            // Layout butuh tipe field & lebar halaman template (kolom angka rata kanan, lebar kolom proporsional).
            LayoutContext lctx = null;
            if (spec.Has("layout"))
            {
                try { lctx = LayoutContext.FromInspect(_engine.Inspect(template, false, true)); }
                catch { lctx = new LayoutContext(); } // template rusak/tidak terbaca akan dilaporkan oleh Apply
            }

            List<ReportOp> ops;
            try { ops = SpecTranslator.FromCreateSpec(spec, _cfg.DefaultDsn, lctx); }
            catch (ArgumentException ex) { return ToolResult.Fail(ex.Message); }

            if (ops.Count > 0 && ops[0].Op == "set_datasource_dsn" && string.IsNullOrWhiteSpace(ops[0].Args.Str("dsn")))
                return ToolResult.Fail("datasource.dsn kosong dan CRMCP_DEFAULT_DSN tidak di-set. " +
                    "Atau hapus datasource/tables dari spec bila template sudah berisi database (Database Expert).");

            var errors = SpecTranslator.Validate(ops);
            if (errors.Count > 0) return ToolResult.Fail("Spec tidak valid.", errors);
            ResolveSubreportPaths(ops);

            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var res = _engine.Apply(template, output, ops, spec.Bool("continueOnError"));
            return Wrap(res);
        }

        ToolResult ModifyReport(Dictionary<string, object> a)
        {
            string source = _cfg.Resolve(a.Str("source"), _cfg.OutputDir, ".rpt", mustExist: true);
            string output = a.Has("output") && a.Str("output").Trim().Length > 0
                ? _cfg.Resolve(a.Str("output"), _cfg.OutputDir, ".rpt")
                : source;

            var ops = SpecTranslator.FromOperationList(a.Arr("operations"));
            if (ops.Count == 0) return ToolResult.Fail("'operations' kosong.");
            var errors = SpecTranslator.Validate(ops);
            if (errors.Count > 0) return ToolResult.Fail("Operasi tidak valid.", errors);
            ResolveSubreportPaths(ops);

            string backup = null;
            if (string.Equals(source, output, StringComparison.OrdinalIgnoreCase) && a.Bool("backup", true))
            {
                backup = source + "." + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bak";
                File.Copy(source, backup, false);
            }
            var res = _engine.Apply(source, output, ops, a.Bool("continueOnError"));
            if (backup != null) res["backup"] = backup;
            return Wrap(res);
        }

        ToolResult Inspect(Dictionary<string, object> a)
        {
            string path = _cfg.Resolve(a.Str("path"), _cfg.OutputDir, ".rpt", mustExist: true);
            return ToolResult.Ok(_engine.Inspect(path, a.Bool("includeFormulaText", true), a.Bool("includeFields", true)));
        }

        ToolResult Export(Dictionary<string, object> a)
        {
            string path = _cfg.Resolve(a.Str("path"), _cfg.OutputDir, ".rpt", mustExist: true);
            string format = (a.Str("format", "pdf") ?? "pdf").ToLowerInvariant();
            var ext = new Dictionary<string, string>
            {
                { "pdf", ".pdf" }, { "text", ".txt" }, { "csv", ".csv" }, { "xls", ".xls" },
                { "xlsx", ".xlsx" }, { "doc", ".doc" }, { "rtf", ".rtf" }
            };
            if (!ext.ContainsKey(format)) return ToolResult.Fail("Format tidak didukung: " + format);
            string output = a.Has("output")
                ? _cfg.Resolve(a.Str("output"), _cfg.OutputDir, ext[format])
                : Path.Combine(_cfg.OutputDir, Path.GetFileNameWithoutExtension(path) + ext[format]);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            int preview = Math.Max(0, Math.Min(50000, a.Int("previewChars", 6000)));
            var res = _engine.Export(path, format, output, a.ObjOf("parameters"), a.ObjOf("logon"), preview);
            return Wrap(res);
        }

        /// <summary>Path .rpt subreport lewat path guard: relatif dicari di folder output, lalu templates.</summary>
        void ResolveSubreportPaths(List<ReportOp> ops)
        {
            foreach (var op in ops.Where(o => string.Equals(o.Op, "add_subreport", StringComparison.OrdinalIgnoreCase)))
            {
                string p = op.Args.Str("path");
                string full = _cfg.Resolve(p, _cfg.OutputDir, ".rpt");
                if (!File.Exists(full)) full = _cfg.Resolve(p, _cfg.TemplateDir, ".rpt", mustExist: true);
                op.Args["path"] = full;
            }
        }

        static ToolResult Wrap(Dictionary<string, object> res)
        {
            bool ok = res.Bool("success", true);
            return new ToolResult { Payload = res, IsError = !ok };
        }
    }
}
