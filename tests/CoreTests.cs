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
    class FakeEngine : IReportEngine
    {
        public List<ReportOp> LastOps;
        public string LastBase, LastOut;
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

    class FakeOdbc : IOdbcCatalog
    {
        public List<object> ListDsn() { return new List<object>(); }
        public Dictionary<string, object> Describe(string a, string b, string c, string d, int e) { return J.Obj(); }
    }

    static class Program
    {
        static int _fail, _pass;

        static void Check(bool cond, string name)
        {
            if (cond) { _pass++; Console.WriteLine("  PASS " + name); }
            else { _fail++; Console.WriteLine("  FAIL " + name); }
        }

        static int Main(string[] args)
        {
            string examples = args.Length > 0 ? args[0] : "examples";
            string tmp = Path.Combine(Path.GetTempPath(), "crmcp_test_" + Guid.NewGuid().ToString("N"));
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
            var create = (Dictionary<string, object>)Json.Parse(File.ReadAllText(Path.Combine(examples, "create_hpp_waterfall.json")));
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

            var mod = (Dictionary<string, object>)Json.Parse(File.ReadAllText(Path.Combine(examples, "modify_hpp_waterfall.json")));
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
            Check(fake.LastOut == Path.Combine(cfg.OutputDir, "HPP_Waterfall_Mockup.rpt"), "output di folder output");

            // overwrite=false pada file yang sudah ada
            spec["overwrite"] = false;
            var c3 = (Dictionary<string, object>)Json.Parse(srv.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"create_report\",\"arguments\":" + Json.Serialize(create) + "}}"));
            Check(c3.ObjOf("result").Bool("isError"), "output sudah ada & overwrite=false -> ditolak");

            // modify overwrite source -> backup dibuat
            var margs = J.Obj();
            margs["source"] = "HPP_Waterfall_Mockup.rpt";
            margs["operations"] = mod.Arr("operations");
            var mcall = J.Obj(); mcall["name"] = "modify_report"; mcall["arguments"] = margs;
            var req = J.Obj(); req["jsonrpc"] = "2.0"; req["id"] = 8; req["method"] = "tools/call"; req["params"] = mcall;
            var m1 = (Dictionary<string, object>)Json.Parse(srv.HandleLine(Json.Serialize(req)));
            Check(!m1.ObjOf("result").Bool("isError") && Directory.GetFiles(cfg.OutputDir, "*.bak").Length == 1, "modify overwrite -> backup .bak dibuat");

            Directory.Delete(tmp, true);
            Console.WriteLine();
            Console.WriteLine("Hasil: " + _pass + " pass, " + _fail + " fail");
            return _fail == 0 ? 0 : 1;
        }
    }
}
