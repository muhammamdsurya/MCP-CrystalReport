// =====================================================================
// Program.cs - Entry point CrystalB1Mcp.exe
//   (tanpa argumen)            : MCP server stdio untuk agen AI
//   --call <tool> [args.json]  : jalankan satu tool langsung (debug tanpa agen AI)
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
    /// <summary>Titik masuk aplikasi: pilih mode server MCP atau mode uji satu tool.</summary>
    internal static class Program
    {
        const string Usage =
            "Pemakaian:\n" +
            "  CrystalB1Mcp.exe                              jalankan MCP server (stdio)\n" +
            "  CrystalB1Mcp.exe --info                       tampilkan konfigurasi dan runtime Crystal\n" +
            "  CrystalB1Mcp.exe --call <tool> [args.json]    jalankan satu tool";

        [STAThread]   // COM Crystal/RAS butuh single-threaded apartment
        static int Main(string[] args)
        {
            var utf8 = new UTF8Encoding(false);   // UTF-8 tanpa BOM (BOM merusak pesan JSON-RPC pertama)
            var stdout = new StreamWriter(Console.OpenStandardOutput(), utf8);
            var stdin = new StreamReader(Console.OpenStandardInput(), utf8);
            var stderr = new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true };
            // Output tak sengaja (Console.WriteLine) dialihkan ke stderr agar stdout bersih untuk protokol.
            Console.SetOut(stderr);

            try
            {
                var cfg = ServerConfig.FromEnvironment();
                cfg.EnsureFolders();
                // handlers = peta nama tool -> fungsi pelaksananya
                var handlers = new ToolHandlers(cfg, new CrystalEngine(), new OdbcCatalog()).All();

                if (args.Length == 0)
                {
                    new McpServer(stdin, stdout, stderr, handlers).Run();   // berjalan sampai stdin ditutup
                    return 0;
                }
                if (args[0] == "--info")
                    return RunTool(handlers, "server_info", J.Obj(), stdout);

                if (args[0] == "--call" && args.Length > 1)
                {
                    // a = argumen tool dari file JSON (opsional)
                    var a = args.Length > 2
                        ? (Dictionary<string, object>)Json.Parse(File.ReadAllText(args[2], Encoding.UTF8))
                        : J.Obj();
                    return RunTool(handlers, args[1], a, stdout);
                }

                // Argumen tidak dikenal (termasuk --call tanpa nama tool): jangan masuk mode server diam-diam.
                stderr.WriteLine(Usage);
                return 2;
            }
            catch (Exception ex)
            {
                stderr.WriteLine("FATAL: " + ex);
                return 1;
            }
        }

        /// <summary>Jalankan satu tool lalu cetak hasilnya ke stdout. Exit code: 0 sukses, 1 error, 2 tool tidak dikenal.</summary>
        static int RunTool(Dictionary<string, Func<Dictionary<string, object>, ToolResult>> handlers,
            string name, Dictionary<string, object> args, StreamWriter stdout)
        {
            Func<Dictionary<string, object>, ToolResult> h;   // h = handler tool yang diminta
            if (!handlers.TryGetValue(name, out h))
            {
                stdout.WriteLine("Tool tidak dikenal: " + name + ". Pilihan: " + string.Join(", ", handlers.Keys));
                stdout.Flush();
                return 2;
            }
            ToolResult r;
            try { r = h(args); }
            catch (Exception ex) { r = ToolResult.Fail(McpServer.Unwrap(ex).ToString()); }   // mode debug: stack trace lengkap
            stdout.WriteLine(r.Payload is string ? (string)r.Payload : Json.Serialize(r.Payload, true));
            stdout.Flush();
            return r.IsError ? 1 : 0;
        }
    }
}
