// =====================================================================
// Program.cs - Entry point CrystalB1Mcp.exe
//   (tanpa argumen)            : MCP server stdio untuk Claude Desktop
//   --call <tool> [args.json]  : jalankan satu tool langsung (debug tanpa Claude)
//   --info                     : tampilkan konfigurasi & runtime Crystal
// Thread utama STA karena objek Crystal/RAS berbasis COM.
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CrystalB1Mcp.Core;
using CrystalB1Mcp.Crystal;
using CrystalB1Mcp.Odbc;

namespace CrystalB1Mcp
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            var utf8 = new UTF8Encoding(false);
            var stdout = new StreamWriter(Console.OpenStandardOutput(), utf8);
            var stdin = new StreamReader(Console.OpenStandardInput(), utf8);
            var stderr = new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true };
            // Output tak sengaja (Console.WriteLine) dialihkan ke stderr agar stdout bersih untuk protokol.
            Console.SetOut(stderr);

            var cfg = ServerConfig.FromEnvironment();
            cfg.EnsureFolders();
            var handlers = new ToolHandlers(cfg, new CrystalEngine(), new OdbcCatalog()).All();

            try
            {
                if (args.Length > 0 && args[0] == "--info")
                    return RunTool(handlers, "server_info", J.Obj(), stdout);

                if (args.Length > 1 && args[0] == "--call")
                {
                    var a = args.Length > 2
                        ? (Dictionary<string, object>)Json.Parse(File.ReadAllText(args[2], Encoding.UTF8))
                        : J.Obj();
                    return RunTool(handlers, args[1], a, stdout);
                }

                new McpServer(stdin, stdout, stderr, handlers).Run();
                return 0;
            }
            catch (Exception ex)
            {
                stderr.WriteLine("FATAL: " + ex);
                return 1;
            }
        }

        static int RunTool(Dictionary<string, Func<Dictionary<string, object>, ToolResult>> handlers,
            string name, Dictionary<string, object> args, StreamWriter stdout)
        {
            Func<Dictionary<string, object>, ToolResult> h;
            if (!handlers.TryGetValue(name, out h))
            {
                stdout.WriteLine("Tool tidak dikenal: " + name + ". Pilihan: " + string.Join(", ", handlers.Keys));
                stdout.Flush();
                return 2;
            }
            ToolResult r;
            try { r = h(args); }
            catch (Exception ex) { r = ToolResult.Fail(McpServer.Unwrap(ex).ToString()); }
            stdout.WriteLine(r.Payload is string ? (string)r.Payload : Json.Serialize(r.Payload, true));
            stdout.Flush();
            return r.IsError ? 1 : 0;
        }
    }
}
