// =====================================================================
// CoreTests.cs - Uji lapisan non-Crystal: JSON, path guard, translator spec,
// dan protokol MCP (dengan FakeEngine/FakeOdbc). Jalan di Windows maupun Mono.
//   Build (Windows): csc /r:Microsoft.CSharp.dll ... (lihat README) atau via build.ps1 -Test
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CrystalB1Mcp.Core;

namespace CrystalB1Mcp.Tests
{
    /// <summary>Pengganti CrystalEngine: mencatat operasi yang diterima dan menulis file palsu.</summary>
    class FakeEngine : IReportEngine
    {
        public List<ReportOp> LastOps;          // operasi terakhir yang dikirim ke Apply
        public string LastBase, LastOut;        // path template/source dan output terakhir
        public Dictionary<string, object> Info() { var d = J.Obj(); d["fake"] = true; return d; }
        public Dictionary<string, object> Inspect(string p, bool a, bool b) { var d = J.Obj(); d["path"] = p; return d; }
        public Dictionary<string, object> Export(string p, string f, string o, Dictionary<string, object> pr, Dictionary<string, object> l, int n)
        { var d = J.Obj(); d["success"] = true; d["output"] = o; return d; }
        public Dictionary<string, object> Apply(string b, string o, List<ReportOp> ops, bool c)
        {
            LastBase = b; LastOut = o; LastOps = ops;
            File.WriteAllText(o, "fake rpt");
            var d = J.Obj(); d["success"] = true; d["saved"] = true; d["opCount"] = ops.Count; return d;
        }
    }

    /// <summary>Pengganti OdbcCatalog: tanpa DSN.</summary>
    class FakeOdbc : IOdbcCatalog
    {
        public List<object> ListDsn() { return new List<object>(); }
        public Dictionary<string, object> Describe(string a, string b, string c, string d, int e) { return J.Obj(); }
    }

    /// <summary>Runner test sederhana tanpa framework. Exit code 0 = semua lulus.</summary>
    static class Program
    {
        static int _fail, _pass;   // jumlah test gagal / lulus

        /// <summary>Catat satu hasil test dan cetak PASS/FAIL.</summary>
        static void Check(bool cond, string name)
        {
            if (cond) { _pass++; Console.WriteLine("  PASS " + name); }
            else { _fail++; Console.WriteLine("  FAIL " + name); }
        }

        /// <summary>args[0] = folder examples (default "examples"). Semua file uji ditulis ke folder temp lalu dihapus.</summary>
        static int Main(string[] args)
        {
            string examples = args.Length > 0 ? args[0] : "examples";
            string tmp = Path.Combine(Path.GetTempPath(), "crmcp_test_" + Guid.NewGuid().ToString("N"));   // CRMCP_HOME sementara
            Directory.CreateDirectory(tmp);
            var env = new Dictionary<string, string> { { "CRMCP_HOME", tmp } };
            var cfg = ServerConfig.FromEnvironment(k => env.ContainsKey(k) ? env[k] : null);
            cfg.EnsureFolders();

            Console.WriteLine("[JSON]");
            var o = (Dictionary<string, object>)Json.Parse("{\"a\":\"x\\\"y\\n\\u00e9\",\"b\":[1,2.5,-3e2,true,null],\"c\":{}}");
            Check(o.Str("a") == "x\"y\né", "escape & unicode");
            Check(((List<object>)o["b"]).Count == 5 && (long)((List<object>)o["b"])[0] == 1L && (double)((List<object>)o["b"])[2] == -300.0, "angka");
            var rt = (Dictionary<string, object>)Json.Parse(Json.Serialize(o, true));
            Check(rt.Str("a") == o.Str("a") && rt.ObjOf("c") != null, "roundtrip serialize/parse");
            bool threw = false;
            try { Json.Parse("{\"a\":1,}"); } catch (FormatException) { threw = true; }
            Check(threw, "JSON invalid ditolak");

            Console.WriteLine("[Path guard]");
            var p1 = cfg.Resolve("x.rpt", cfg.OutputDir, ".rpt");
            Check(p1 == Path.Combine(cfg.OutputDir, "x.rpt"), "path relatif -> output dir");
            threw = false;
            try { cfg.Resolve("../../etc/x.rpt", cfg.OutputDir, ".rpt"); } catch (UnauthorizedAccessException) { threw = true; }
            Check(threw, "path traversal ditolak");
            threw = false;
            try { cfg.Resolve(tmp + "2" + Path.DirectorySeparatorChar + "x.rpt", cfg.OutputDir, ".rpt"); } catch (UnauthorizedAccessException) { threw = true; }
            Check(threw, "prefix folder mirip ditolak");
            threw = false;
            try { cfg.Resolve("x.pdf", cfg.OutputDir, ".rpt"); } catch (ArgumentException) { threw = true; }
            Check(threw, "ekstensi salah ditolak");

            Console.WriteLine("[Translator]");
            var create = (Dictionary<string, object>)Json.Parse(File.ReadAllText(Path.Combine(examples, "basic_create.json")));
            var spec = create.ObjOf("spec");
            var ops = SpecTranslator.FromCreateSpec(spec, null);
            var errs = SpecTranslator.Validate(ops);
            foreach (var e in errs) Console.WriteLine("    err: " + e);
            Check(errs.Count == 0, "spec contoh valid (" + ops.Count + " operasi)");
            Check(ops[0].Op == "set_datasource_dsn" && ops[0].Args.Str("dsn") == "DUMMY_HPP_CSV", "operasi pertama datasource");
            int lastGroup = ops.FindLastIndex(x => x.Op == "add_group");
            int firstFormula = ops.FindIndex(x => x.Op == "add_formula");
            Check(lastGroup >= 0 && firstFormula > lastGroup, "group (field DB) sebelum formula Sum()");
            int firstObj = ops.FindIndex(x => x.Op == "add_object");
            int lastSort = ops.FindLastIndex(x => x.Op == "add_sort");
            Check(firstObj > lastSort, "objek setelah sort/page");
            Check(ops.Where(x => x.Op == "add_object").All(x => x.Args.Has("defaultFont")), "defaultFont diteruskan ke objek");
            var gfIdx = ops.FindIndex(x => x.Op == "add_object" && x.Args.Str("section") == "GroupFooter2");
            Check(gfIdx > 0, "objek GroupFooter2 ada");

            var bad = SpecTranslator.FromOperationList((List<object>)Json.Parse(
                "[{\"op\":\"add_parameter\",\"name\":\"X\",\"type\":\"angka\"},{\"op\":\"nope\"},{\"op\":\"add_object\",\"section\":\"Details\",\"object\":{\"type\":\"field\",\"width\":10}},{\"op\":\"add_sort\",\"field\":\"A.b\",\"direction\":\"up\"}]"));
            var be = SpecTranslator.Validate(bad);
            Check(be.Count == 4, "validasi menangkap 4 kesalahan (dapat " + be.Count + ")");

            var mod = (Dictionary<string, object>)Json.Parse(File.ReadAllText(Path.Combine(examples, "basic_modify.json")));
            var mops = SpecTranslator.FromOperationList(mod.Arr("operations"));
            Check(SpecTranslator.Validate(mops).Count == 0 && mops.Count == 5, "contoh modify valid");

            Console.WriteLine("[Format tanggal]");
            var dp = DatePattern.Parse("dd-MMM-yyyy");
            Check(dp.Day == "crDayFormatLeadingZeroNumericDay" && dp.Month == "crMonthFormatShortMonth" && dp.Year == "crYearFormatLongYear"
                  && dp.Order == "crDateOrderDayMonthYear" && dp.FirstSeparator == "-" && dp.SecondSeparator == "-" && !dp.HasTime, "dd-MMM-yyyy");
            dp = DatePattern.Parse("yyyy/MM/dd HH:mm");
            Check(dp.Order == "crDateOrderYearMonthDay" && dp.FirstSeparator == "/" && dp.HasTime && dp.Hour == "crHourFormatNumericHour"
                  && dp.Second == "crSecondFormatNoSecond" && dp.DateTimeSeparator == " " && dp.TimeBase == "crTimeBase24Hour", "yyyy/MM/dd HH:mm");
            dp = DatePattern.Parse("MMMM yyyy");
            Check(dp.Day == "crDayFormatNoDay" && dp.Month == "crMonthFormatLongMonth" && dp.SecondSeparator == " ", "MMMM yyyy (tanpa hari)");
            dp = DatePattern.Parse("h:mm tt");
            Check(!dp.HasDate && dp.TimeBase == "crTimeBase12Hour" && dp.AmPm && !dp.AmPmBefore, "h:mm tt");
            threw = false;
            try { DatePattern.Parse("dddd, dd MMM"); } catch (ArgumentException) { threw = true; }
            Check(threw, "nama hari ditolak dengan pesan jelas");

            Console.WriteLine("[Operasi baru]");
            var nops = SpecTranslator.FromOperationList((List<object>)Json.Parse(
                "[{\"op\":\"add_section\",\"area\":\"Details\",\"height\":300}," +
                "{\"op\":\"format_object\",\"name\":\"f1\",\"dateFormat\":\"dd/MM/yyyy\",\"negative\":\"bracket\",\"conditional\":{\"color\":\"crRed\",\"background\":\"crYellow\"}}," +
                "{\"op\":\"add_chart\",\"section\":\"ReportFooter\",\"by\":\"WF.ItemCode\",\"value\":\"WF.AmountLC\",\"type\":\"pie\"}," +
                "{\"op\":\"add_subreport\",\"section\":\"ReportFooter\",\"name\":\"Rekap\",\"path\":\"Rekap.rpt\"}," +
                "{\"op\":\"set_section\",\"section\":\"GroupFooter1\",\"newPageAfter\":true,\"conditional\":{\"suppress\":\"true\"}}]"));
            var nerr = SpecTranslator.Validate(nops);
            foreach (var e in nerr) Console.WriteLine("    err: " + e);
            Check(nerr.Count == 0, "operasi section, format, chart, subreport valid");
            var bops = SpecTranslator.FromOperationList((List<object>)Json.Parse(
                "[{\"op\":\"add_chart\",\"section\":\"ReportFooter\",\"by\":\"A.b\",\"value\":\"A.c\",\"type\":\"radar\",\"summary\":\"median\"}," +
                "{\"op\":\"format_object\",\"name\":\"f1\",\"negative\":\"merah\",\"dateFormat\":\"tanpa pola\",\"conditional\":{\"warna\":\"crRed\"}}]"));
            Check(SpecTranslator.Validate(bops).Count == 5, "validasi menangkap type, summary, negative, dateFormat, conditional (dapat " + SpecTranslator.Validate(bops).Count + ")");
            var cspec = (Dictionary<string, object>)Json.Parse(
                "{\"output\":\"x.rpt\",\"newSections\":[{\"area\":\"Details\"}],\"sections\":{\"ReportFooter\":{\"objects\":[" +
                "{\"type\":\"chart\",\"chartType\":\"pie\",\"by\":\"WF.ItemCode\",\"value\":\"WF.AmountLC\",\"width\":5000}," +
                "{\"type\":\"subreport\",\"name\":\"Rekap\",\"path\":\"Rekap.rpt\",\"width\":5000}]}}}");
            var cops2 = SpecTranslator.FromCreateSpec(cspec, null);
            Check(cops2.Any(x => x.Op == "add_section") && cops2.Any(x => x.Op == "add_chart" && x.Args.Str("type") == "pie" && x.Args.Str("section") == "ReportFooter")
                  && cops2.Any(x => x.Op == "add_subreport") && cops2.FindIndex(x => x.Op == "add_section") < cops2.FindIndex(x => x.Op == "add_chart"),
                  "create spec: newSections + chart/subreport di objects[] jadi operasi");

            Console.WriteLine("[MCP protocol]");
            var fake = new FakeEngine();
            var handlers = new ToolHandlers(cfg, fake, new FakeOdbc()).All();
            var srv = new McpServer(new StringReader(""), new StringWriter(), new StringWriter(), handlers);

            var init = (Dictionary<string, object>)Json.Parse(srv.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"t\",\"version\":\"1\"}}}"));
            Check(init.ObjOf("result").Str("protocolVersion") == "2025-06-18", "initialize protocolVersion");
            Check(srv.HandleLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}") == null, "notifikasi tanpa respons");
            var list = (Dictionary<string, object>)Json.Parse(srv.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}"));
            var tools = list.ObjOf("result").Arr("tools");
            Check(tools.Count == 9, "tools/list = 9 tool");
            Check(tools.Cast<Dictionary<string, object>>().All(t => t.ObjOf("inputSchema").Str("type") == "object"), "semua inputSchema type=object");
            var unk = (Dictionary<string, object>)Json.Parse(srv.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"zzz\",\"arguments\":{}}}"));
            Check(unk.ObjOf("result").Bool("isError"), "tool tak dikenal -> isError");
            var mnf = (Dictionary<string, object>)Json.Parse(srv.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"foo/bar\"}"));
            Check(mnf.ObjOf("error").Int("code") == -32601, "method tak dikenal -> -32601");
            var perr = (Dictionary<string, object>)Json.Parse(srv.HandleLine("{bukan json"));
            Check(perr.ObjOf("error").Int("code") == -32700, "parse error -> -32700");
            var refr = (Dictionary<string, object>)Json.Parse(srv.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"get_spec_reference\",\"arguments\":{}}}"));
            var txt = ((Dictionary<string, object>)refr.ObjOf("result").Arr("content")[0]).Str("text");
            Check(txt.Contains("Section names"), "get_spec_reference mengembalikan dokumen");

            // create_report tanpa template -> error jelas
            string callCreate = "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\",\"params\":{\"name\":\"create_report\",\"arguments\":" + Json.Serialize(create) + "}}";
            var c1 = (Dictionary<string, object>)Json.Parse(srv.HandleLine(callCreate));
            Check(c1.ObjOf("result").Bool("isError") && ((Dictionary<string, object>)c1.ObjOf("result").Arr("content")[0]).Str("text").Contains("Template tidak ditemukan"), "create tanpa template -> error jelas");

            File.WriteAllText(Path.Combine(cfg.TemplateDir, spec.Str("template", "Blank_A4_Landscape.rpt")), "fake template");
            var c2 = (Dictionary<string, object>)Json.Parse(srv.HandleLine(callCreate));
            Check(!c2.ObjOf("result").Bool("isError") && fake.LastOps != null && fake.LastOps.Count == ops.Count, "create dengan template -> engine menerima " + ops.Count + " operasi");
            Check(fake.LastOut == Path.Combine(cfg.OutputDir, "Contoh_Dasar.rpt"), "output di folder output");

            // overwrite=false pada file yang sudah ada
            spec["overwrite"] = false;
            var c3 = (Dictionary<string, object>)Json.Parse(srv.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"create_report\",\"arguments\":" + Json.Serialize(create) + "}}"));
            Check(c3.ObjOf("result").Bool("isError"), "output sudah ada & overwrite=false -> ditolak");

            // modify overwrite source -> backup dibuat
            var margs = J.Obj();
            margs["source"] = "Contoh_Dasar.rpt";
            margs["operations"] = mod.Arr("operations");
            var mcall = J.Obj(); mcall["name"] = "modify_report"; mcall["arguments"] = margs;
            var req = J.Obj(); req["jsonrpc"] = "2.0"; req["id"] = 8; req["method"] = "tools/call"; req["params"] = mcall;
            var m1 = (Dictionary<string, object>)Json.Parse(srv.HandleLine(Json.Serialize(req)));
            Check(!m1.ObjOf("result").Bool("isError") && Directory.GetFiles(cfg.OutputDir, "*.bak").Length == 1, "modify overwrite -> backup .bak dibuat");

            Console.WriteLine("[Regresi perbaikan]");
            // call(tool, args) = kirim tools/call lewat server, kembalikan objek "result"
            Func<string, Dictionary<string, object>, Dictionary<string, object>> call = (tool, targs) =>
            {
                var p = J.Obj(); p["name"] = tool; p["arguments"] = targs;
                var rq = J.Obj(); rq["jsonrpc"] = "2.0"; rq["id"] = 99; rq["method"] = "tools/call"; rq["params"] = p;
                return ((Dictionary<string, object>)Json.Parse(srv.HandleLine(Json.Serialize(rq)))).ObjOf("result");
            };
            // text(result) = isi teks hasil tool
            Func<Dictionary<string, object>, string> text = r => ((Dictionary<string, object>)r.Arr("content")[0]).Str("text");

            // Backup berurutan cepat tidak boleh bentrok nama.
            var m2 = call("modify_report", margs);
            Check(!m2.Bool("isError") && Directory.GetFiles(cfg.OutputDir, "*.bak").Length == 2, "modify in-place dua kali -> 2 backup tanpa bentrok");

            // Output lain yang sudah ada hanya ditimpa dengan overwrite=true.
            File.WriteAllText(Path.Combine(cfg.OutputDir, "Lain.rpt"), "x");
            var margs2 = new Dictionary<string, object>(margs);
            margs2["output"] = "Lain.rpt";
            var m3 = call("modify_report", margs2);
            Check(m3.Bool("isError") && text(m3).Contains("sudah ada"), "modify ke output lain yang sudah ada tanpa overwrite -> ditolak");
            margs2["overwrite"] = true;
            Check(!call("modify_report", margs2).Bool("isError"), "modify ke output lain dengan overwrite=true -> jalan");

            // export dengan output "" memakai nama default, bukan error "Path kosong".
            var eargs = J.Obj(); eargs["path"] = "Contoh_Dasar.rpt"; eargs["output"] = "";
            var e1 = call("export_report", eargs);
            Check(!e1.Bool("isError") && text(e1).Contains("Contoh_Dasar.pdf"), "export output kosong -> nama default");

            // set_page: kertas/orientasi tak dikenal ditolak, nilai valid (beda huruf besar/kecil) lolos.
            var pops = SpecTranslator.FromOperationList((List<object>)Json.Parse(
                "[{\"op\":\"set_page\",\"paper\":\"A3\",\"orientation\":\"miring\"},{\"op\":\"set_page\",\"paper\":\"letter\",\"orientation\":\"Portrait\"}]"));
            Check(SpecTranslator.Validate(pops).Count == 2, "set_page: paper/orientation tak dikenal ditolak");

            // Layout: lebar konten dihitung dari ukuran kertas; kertas tak dikenal ditolak.
            var lspec = (Dictionary<string, object>)Json.Parse(
                "{\"page\":{\"paper\":\"Letter\",\"orientation\":\"portrait\"},\"layout\":{\"columns\":[{\"field\":\"T.A\"},{\"field\":\"T.B\",\"width\":2}]}}");
            var det = (List<object>)LayoutCompiler.Compile(lspec, new LayoutContext()).Sections.ObjOf("Details")["objects"];
            var lastCol = (Dictionary<string, object>)det[det.Count - 1];
            Check(lastCol.Int("left") + lastCol.Int("width") == 12240 - 2 * 567, "layout Letter portrait -> kolom terakhir pas di lebar konten");
            lspec.ObjOf("page")["paper"] = "A3";
            threw = false;
            try { LayoutCompiler.Compile(lspec, new LayoutContext()); } catch (ArgumentException) { threw = true; }
            Check(threw, "layout dengan kertas tak dikenal ditolak");

            // Password tidak boleh muncul di log operasi.
            var dsOp = new ReportOp("set_datasource_dsn", (Dictionary<string, object>)Json.Parse("{\"dsn\":\"X\",\"password\":\"rahasia\"}"));
            Check(dsOp.SafeArgs().Str("password") == "***" && dsOp.Args.Str("password") == "rahasia", "SafeArgs menyamarkan password tanpa mengubah argumen asli");

            // JSON: batas kedalaman, dan J.Num toleran seperti J.Int.
            threw = false;
            try { Json.Parse(new string('[', 300) + new string(']', 300)); } catch (FormatException) { threw = true; }
            Check(threw && Json.Parse(new string('[', 100) + new string(']', 100)) != null, "JSON terlalu dalam ditolak, kedalaman wajar lolos");
            Check(((Dictionary<string, object>)Json.Parse("{\"w\":\"abc\"}")).Num("w", 3) == 3, "J.Num teks bukan angka -> default");

            // Daftar format di tools.json harus sama dengan yang didukung server.
            var exportDef = tools.Cast<Dictionary<string, object>>().First(t => t.Str("name") == "export_report");
            var fmtEnum = exportDef.ObjOf("inputSchema").ObjOf("properties").ObjOf("format").Arr("enum").Select(x => (string)x).ToList();
            Check(fmtEnum.OrderBy(x => x).SequenceEqual(ToolHandlers.ExportFormats.Keys.OrderBy(x => x)), "enum format tools.json = ToolHandlers.ExportFormats");

            Directory.Delete(tmp, true);
            Console.WriteLine();
            Console.WriteLine("Hasil: " + _pass + " pass, " + _fail + " fail");
            return _fail == 0 ? 0 : 1;
        }
    }
}
