// =====================================================================
// McpServer.cs - Implementasi minimal Model Context Protocol (JSON-RPC 2.0
// newline-delimited lewat stdio): initialize, tools/list, tools/call, ping.
// Semua log ke stderr; stdout hanya untuk pesan protokol.
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace CrystalB1Mcp.Core
{
    public class ToolResult
    {
        public object Payload;
        public bool IsError;

        public static ToolResult Ok(object payload) { return new ToolResult { Payload = payload }; }
        public static ToolResult Fail(string message, object detail = null)
        {
            var d = J.Obj();
            d["error"] = message;
            if (detail != null) d["detail"] = detail;
            return new ToolResult { Payload = d, IsError = true };
        }
    }

    public class McpServer
    {
        public const string ServerName = "crystal-b1-mcp";
        public const string ServerVersion = "0.3.0";
        static readonly string[] SupportedProtocols = { "2025-06-18", "2025-03-26", "2024-11-05" };

        readonly TextReader _in;
        readonly TextWriter _out;
        readonly TextWriter _log;
        readonly Dictionary<string, Func<Dictionary<string, object>, ToolResult>> _handlers;
        readonly List<object> _toolDefs;

        public McpServer(TextReader input, TextWriter output, TextWriter log,
            Dictionary<string, Func<Dictionary<string, object>, ToolResult>> handlers)
        {
            _in = input;
            _out = output;
            _log = log;
            _handlers = handlers;
            _toolDefs = (List<object>)Json.Parse(Resources.Read("tools.json"));
            var missing = _toolDefs.Cast<Dictionary<string, object>>().Select(t => t.Str("name")).Where(n => !_handlers.ContainsKey(n)).ToList();
            if (missing.Count > 0) throw new InvalidOperationException("Handler belum ada untuk tool: " + string.Join(", ", missing));
        }

        public void Run()
        {
            Log("start " + ServerName + " " + ServerVersion);
            string line;
            while ((line = _in.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                string response = HandleLine(line);
                if (response != null)
                {
                    _out.Write(response);
                    _out.Write('\n');
                    _out.Flush();
                }
            }
            Log("stdin ditutup, server berhenti");
        }

        /// <summary>Proses satu pesan JSON-RPC. Mengembalikan string respons, atau null untuk notifikasi.</summary>
        public string HandleLine(string line)
        {
            Dictionary<string, object> msg;
            try
            {
                msg = Json.Parse(line) as Dictionary<string, object>;
                if (msg == null) return Error(null, -32600, "Invalid Request");
            }
            catch (Exception ex)
            {
                return Error(null, -32700, "Parse error: " + ex.Message);
            }

            object id = msg.Get("id");
            bool isNotification = !msg.ContainsKey("id");
            string method = msg.Str("method");
            var prms = msg.ObjOf("params") ?? J.Obj();

            if (method == null)
            {
                // Respons dari client (mis. untuk request server->client) - tidak dipakai.
                return null;
            }

            try
            {
                switch (method)
                {
                    case "initialize":
                        return Result(id, Initialize(prms));
                    case "notifications/initialized":
                    case "notifications/cancelled":
                        return null;
                    case "ping":
                        return isNotification ? null : Result(id, J.Obj());
                    case "tools/list":
                        var r = J.Obj();
                        r["tools"] = _toolDefs;
                        return Result(id, r);
                    case "tools/call":
                        return Result(id, CallTool(prms));
                    default:
                        if (isNotification) return null;
                        return Error(id, -32601, "Method not found: " + method);
                }
            }
            catch (Exception ex)
            {
                Log("ERROR " + method + ": " + ex);
                return isNotification ? null : Error(id, -32603, "Internal error: " + ex.Message);
            }
        }

        Dictionary<string, object> Initialize(Dictionary<string, object> prms)
        {
            string requested = prms.Str("protocolVersion");
            var res = J.Obj();
            res["protocolVersion"] = SupportedProtocols.Contains(requested) ? requested : SupportedProtocols[0];
            var caps = J.Obj();
            var tools = J.Obj();
            tools["listChanged"] = false;
            caps["tools"] = tools;
            res["capabilities"] = caps;
            var info = J.Obj();
            info["name"] = ServerName;
            info["version"] = ServerVersion;
            res["serverInfo"] = info;
            res["instructions"] =
                "Crystal Reports builder for SAP Business One and other databases (Windows, SAP Crystal Reports for Visual Studio runtime). " +
                "Workflow: server_info -> get_spec_reference -> inspect_report on the template (or describe_dsn for ODBC) -> " +
                "create_report (prefer 'layout' with a template that holds the database) or modify_report -> " +
                "export_report (check the text preview). Positions and sizes are in twips (567 = 1 cm).";
            return res;
        }

        Dictionary<string, object> CallTool(Dictionary<string, object> prms)
        {
            string name = prms.Str("name");
            var args = prms.ObjOf("arguments") ?? J.Obj();
            ToolResult tr;
            Func<Dictionary<string, object>, ToolResult> h;
            if (name == null || !_handlers.TryGetValue(name, out h))
            {
                tr = ToolResult.Fail("Tool tidak dikenal: " + name);
            }
            else
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    tr = h(args);
                }
                catch (Exception ex)
                {
                    var inner = Unwrap(ex);
                    Log("tool " + name + " gagal: " + inner);
                    tr = ToolResult.Fail(inner.GetType().Name + ": " + inner.Message);
                }
                Log("tool " + name + " selesai " + sw.ElapsedMilliseconds + " ms" + (tr.IsError ? " (error)" : ""));
            }

            var content = new List<object>();
            var text = J.Obj();
            text["type"] = "text";
            text["text"] = tr.Payload is string ? (string)tr.Payload : Json.Serialize(tr.Payload, true);
            content.Add(text);
            var res = J.Obj();
            res["content"] = content;
            res["isError"] = tr.IsError;
            return res;
        }

        public static Exception Unwrap(Exception ex)
        {
            while ((ex is TargetInvocationException || ex is AggregateException) && ex.InnerException != null) ex = ex.InnerException;
            return ex;
        }

        string Result(object id, object result)
        {
            var d = J.Obj();
            d["jsonrpc"] = "2.0";
            d["id"] = id;
            d["result"] = result;
            return Json.Serialize(d);
        }

        string Error(object id, int code, string message)
        {
            var d = J.Obj();
            d["jsonrpc"] = "2.0";
            d["id"] = id;
            var e = J.Obj();
            e["code"] = code;
            e["message"] = message;
            d["error"] = e;
            return Json.Serialize(d);
        }

        void Log(string s)
        {
            try { _log.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s); _log.Flush(); } catch { }
        }
    }

    public static class Resources
    {
        /// <summary>Baca embedded resource berdasarkan akhiran nama (mis. "tools.json").</summary>
        public static string Read(string suffix)
        {
            var asm = typeof(Resources).Assembly;
            var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (name == null) throw new FileNotFoundException("Embedded resource tidak ditemukan: " + suffix);
            using (var s = asm.GetManifestResourceStream(name))
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }
    }
}
