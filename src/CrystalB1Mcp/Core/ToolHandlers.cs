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
    /// <summary>Satu format export: ekstensi file hasil + nama member enum ExportFormatType Crystal.</summary>
    public class ExportFormat
    {
        public string Ext;           // mis. ".pdf"
        public string CrystalType;   // mis. "PortableDocFormat"
    }

    /// <summary>Handler untuk setiap tool di Docs/tools.json. Parameter 'a' di setiap handler = argumen tool dari agen.</summary>
    public class ToolHandlers
    {
        /// <summary>Format export yang didukung. Satu sumber untuk ToolHandlers dan CrystalEngine (tools.json dicek oleh test).</summary>
        public static readonly Dictionary<string, ExportFormat> ExportFormats = new Dictionary<string, ExportFormat>(StringComparer.OrdinalIgnoreCase)
        {
            { "pdf",  new ExportFormat { Ext = ".pdf",  CrystalType = "PortableDocFormat" } },
            { "text", new ExportFormat { Ext = ".txt",  CrystalType = "Text" } },
            { "csv",  new ExportFormat { Ext = ".csv",  CrystalType = "CharacterSeparatedValues" } },
            { "xls",  new ExportFormat { Ext = ".xls",  CrystalType = "Excel" } },
            { "xlsx", new ExportFormat { Ext = ".xlsx", CrystalType = "ExcelWorkbook" } },
            { "doc",  new ExportFormat { Ext = ".doc",  CrystalType = "WordForWindows" } },
            { "rtf",  new ExportFormat { Ext = ".rtf",  CrystalType = "RichText" } },
        };

        readonly ServerConfig _cfg;      // folder kerja + path guard
        readonly IReportEngine _engine;  // Crystal (asli) atau FakeEngine (test)
        readonly IOdbcCatalog _odbc;     // katalog ODBC (asli) atau FakeOdbc (test)

        public ToolHandlers(ServerConfig cfg, IReportEngine engine, IOdbcCatalog odbc)
        {
            _cfg = cfg;
            _engine = engine;
            _odbc = odbc;
        }

        /// <summary>Peta nama tool -> handler. Nama harus sama dengan Docs/tools.json.</summary>
        public Dictionary<string, Func<Dictionary<string, object>, ToolResult>> All()
        {
            return new Dictionary<string, Func<Dictionary<string, object>, ToolResult>>
            {
                { "server_info", ServerInfo },
                { "get_spec_reference", a => ToolResult.Ok(Resources.Read("SPEC_REFERENCE.md")) },
                { "list_odbc_dsn", ListDsn },
                { "describe_dsn", DescribeDsn },
                { "list_reports", ListReports },
                { "create_report", CreateReport },
                { "modify_report", ModifyReport },
                { "inspect_report", Inspect },
                { "export_report", Export },
            };
        }

        /// <summary>Konfigurasi, status template default, dan info runtime Crystal.</summary>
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

        /// <summary>Daftar DSN kedua bitness + bitness proses server, dengan petunjuk bila ada DSN yang tidak bisa dipakai.</summary>
        ToolResult ListDsn(Dictionary<string, object> a)
        {
            var r = J.Obj();
            var dsn = _odbc.ListDsn();
            r["processBitness"] = Environment.Is64BitProcess ? "64-bit" : "32-bit";
            r["dsn"] = dsn;
            if (dsn.OfType<Dictionary<string, object>>().Any(d => d.Has("usable") && !d.Bool("usable")))
                r["hint"] = "DSN dengan usable=false tidak bisa dibuka server ini: drivernya hanya ada di bit lain atau belum terpasang (lihat 'bitness'). " +
                            "Pakai DSN yang usable=true, atau build ulang server dengan bit yang sama (build.ps1 -Platform x86 / x64).";
            return ToolResult.Ok(r);
        }

        /// <summary>Daftar tabel atau kolom + contoh data dari DSN ODBC.</summary>
        ToolResult DescribeDsn(Dictionary<string, object> a)
        {
            var dsn = a.Str("dsn");
            if (string.IsNullOrWhiteSpace(dsn)) return ToolResult.Fail("Argumen 'dsn' wajib.");
            int rows = Math.Max(0, Math.Min(50, a.Int("sampleRows", 5)));   // dibatasi 0..50 baris
            return ToolResult.Ok(_odbc.Describe(dsn, a.Str("table"), a.Str("user"), a.Str("password"), rows));
        }

        /// <summary>Daftar .rpt di folder templates, output (default), atau folder lain yang diizinkan.</summary>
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

        /// <summary>Buat .rpt baru: template + spec -> daftar operasi -> engine.Apply.</summary>
        ToolResult CreateReport(Dictionary<string, object> a)
        {
            var spec = a.ObjOf("spec");
            if (spec == null) return ToolResult.Fail("Argumen 'spec' wajib berupa objek.");
            if (Opt(spec, "output") == null) return ToolResult.Fail("spec.output wajib (nama file .rpt).");

            string template = _cfg.Resolve(Opt(spec, "template") ?? _cfg.DefaultTemplate, _cfg.TemplateDir, ".rpt");
            if (!File.Exists(template))
                return ToolResult.Fail("Template tidak ditemukan: " + template +
                    ". Buat blank report di Crystal Designer (tanpa datasource) lalu simpan ke folder template, atau isi spec.template.");

            string output = _cfg.Resolve(Opt(spec, "output"), _cfg.OutputDir, ".rpt");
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

        /// <summary>
        /// Ubah .rpt yang ada. Output kosong = timpa source (dengan .bak).
        /// Output lain yang sudah ada hanya ditimpa bila overwrite=true (aturan sama dengan create_report).
        /// </summary>
        ToolResult ModifyReport(Dictionary<string, object> a)
        {
            string source = _cfg.Resolve(a.Str("source"), _cfg.OutputDir, ".rpt", mustExist: true);
            string output = Opt(a, "output") != null ? _cfg.Resolve(Opt(a, "output"), _cfg.OutputDir, ".rpt") : source;
            bool inPlace = string.Equals(source, output, StringComparison.OrdinalIgnoreCase);
            if (!inPlace && File.Exists(output) && !a.Bool("overwrite"))
                return ToolResult.Fail("File output sudah ada: " + output + ". Set overwrite=true, atau kosongkan output untuk menimpa source (dengan .bak).");

            var ops = SpecTranslator.FromOperationList(a.Arr("operations"));
            if (ops.Count == 0) return ToolResult.Fail("'operations' kosong.");
            var errors = SpecTranslator.Validate(ops);
            if (errors.Count > 0) return ToolResult.Fail("Operasi tidak valid.", errors);
            ResolveSubreportPaths(ops);

            string backup = null;
            if (inPlace && a.Bool("backup", true))
            {
                // Nama unik: milidetik, plus nomor urut bila tetap bentrok (dua modify di waktu yang sama).
                string stamp = source + "." + DateTime.Now.ToString("yyyyMMdd_HHmmssfff");
                backup = stamp + ".bak";
                for (int n = 2; File.Exists(backup); n++) backup = stamp + "_" + n + ".bak";
                File.Copy(source, backup, false);
            }
            var res = _engine.Apply(source, output, ops, a.Bool("continueOnError"));
            if (backup != null) res["backup"] = backup;
            return Wrap(res);
        }

        /// <summary>Baca struktur .rpt (relatif = folder output).</summary>
        ToolResult Inspect(Dictionary<string, object> a)
        {
            string path = _cfg.Resolve(a.Str("path"), _cfg.OutputDir, ".rpt", mustExist: true);
            return ToolResult.Ok(_engine.Inspect(path, a.Bool("includeFormulaText", true), a.Bool("includeFields", true)));
        }

        /// <summary>Export .rpt. Output default = nama report + ekstensi format, di folder output.</summary>
        ToolResult Export(Dictionary<string, object> a)
        {
            string path = _cfg.Resolve(a.Str("path"), _cfg.OutputDir, ".rpt", mustExist: true);
            string format = (a.Str("format", "pdf") ?? "pdf").ToLowerInvariant();
            ExportFormat fmt;
            if (!ExportFormats.TryGetValue(format, out fmt))
                return ToolResult.Fail("Format tidak didukung: " + format + ". Pilihan: " + string.Join(", ", ExportFormats.Keys));
            string output = Opt(a, "output") != null
                ? _cfg.Resolve(Opt(a, "output"), _cfg.OutputDir, fmt.Ext)
                : Path.Combine(_cfg.OutputDir, Path.GetFileNameWithoutExtension(path) + fmt.Ext);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            int preview = Math.Max(0, Math.Min(50000, a.Int("previewChars", 6000)));   // dibatasi 0..50000 karakter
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

        /// <summary>Argumen teks opsional: null bila tidak ada atau hanya spasi (string kosong = tidak diisi).</summary>
        static string Opt(Dictionary<string, object> a, string key)
        {
            var s = a.Str(key);
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        /// <summary>Hasil engine -> ToolResult; success=false menjadi isError.</summary>
        static ToolResult Wrap(Dictionary<string, object> res)
        {
            bool ok = res.Bool("success", true);
            return new ToolResult { Payload = res, IsError = !ok };
        }
    }
}
