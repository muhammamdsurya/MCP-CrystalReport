// =====================================================================
// ServerConfig.cs - Konfigurasi server dari environment variable + path guard.
//   CRMCP_HOME              : folder kerja default (default: C:\CrystalMcp)
//   CRMCP_TEMPLATE_DIR      : folder template .rpt (default: {HOME}\templates)
//   CRMCP_OUTPUT_DIR        : folder output .rpt/.pdf (default: {HOME}\output)
//   CRMCP_ALLOWED_DIRS      : daftar folder yang boleh diakses, dipisah ';'
//                             (default: HOME, TEMPLATE_DIR, OUTPUT_DIR)
//   CRMCP_DEFAULT_TEMPLATE  : nama file template default (default: Template_Logo.rpt)
//   CRMCP_DEFAULT_DSN       : DSN ODBC default bila spec tidak menyebutkan
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CrystalB1Mcp.Core
{
    public class ServerConfig
    {
        public string Home { get; private set; }
        public string TemplateDir { get; private set; }
        public string OutputDir { get; private set; }
        public string DefaultTemplate { get; private set; }
        public string DefaultDsn { get; private set; }
        public List<string> AllowedRoots { get; private set; }

        public static ServerConfig FromEnvironment(Func<string, string> env = null)
        {
            env = env ?? Environment.GetEnvironmentVariable;
            var c = new ServerConfig();
            // Default sama dengan dokumentasi; di luar Documents agar tidak ikut sinkron OneDrive.
            string defHome = Path.DirectorySeparatorChar == '\\' ? @"C:\CrystalMcp" : Path.Combine(Path.GetTempPath(), "CrystalMcp");
            c.Home = Full(Nz(env("CRMCP_HOME"), defHome));
            c.TemplateDir = Full(Nz(env("CRMCP_TEMPLATE_DIR"), Path.Combine(c.Home, "templates")));
            c.OutputDir = Full(Nz(env("CRMCP_OUTPUT_DIR"), Path.Combine(c.Home, "output")));
            c.DefaultTemplate = Nz(env("CRMCP_DEFAULT_TEMPLATE"), "Template_Logo.rpt");
            c.DefaultDsn = env("CRMCP_DEFAULT_DSN");

            var roots = new List<string>();
            var allowed = env("CRMCP_ALLOWED_DIRS");
            if (!string.IsNullOrWhiteSpace(allowed))
                roots.AddRange(allowed.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).Select(Full));
            roots.Add(c.Home);
            roots.Add(c.TemplateDir);
            roots.Add(c.OutputDir);
            c.AllowedRoots = roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return c;
        }

        public void EnsureFolders()
        {
            foreach (var d in new[] { Home, TemplateDir, OutputDir })
            {
                try { Directory.CreateDirectory(d); } catch { /* diabaikan; dilaporkan saat dipakai */ }
            }
        }

        static string Nz(string a, string b) { return string.IsNullOrWhiteSpace(a) ? b : a.Trim(); }

        static string Full(string p)
        {
            var f = Path.GetFullPath(Environment.ExpandEnvironmentVariables(p));
            return f.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        /// <summary>
        /// Resolve path dari argumen tool. Path relatif digabung ke baseDir.
        /// Melempar UnauthorizedAccessException bila di luar AllowedRoots.
        /// </summary>
        public string Resolve(string path, string baseDir, string requiredExt = null, bool mustExist = false)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path kosong.");
            string p = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (!Path.IsPathRooted(p)) p = Path.Combine(baseDir, p);
            p = Path.GetFullPath(p);

            if (requiredExt != null && !p.EndsWith(requiredExt, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("File harus berekstensi " + requiredExt + ": " + p);

            if (!IsAllowed(p))
                throw new UnauthorizedAccessException(
                    "Path di luar folder yang diizinkan: " + p + ". Folder yang diizinkan: " + string.Join("; ", AllowedRoots) +
                    ". Tambahkan lewat env CRMCP_ALLOWED_DIRS bila perlu.");

            if (mustExist && !File.Exists(p)) throw new FileNotFoundException("File tidak ditemukan: " + p);
            return p;
        }

        public bool IsAllowed(string fullPath)
        {
            foreach (var r in AllowedRoots)
            {
                if (string.Equals(fullPath, r, StringComparison.OrdinalIgnoreCase)) return true;
                var withSep = r + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(withSep, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public Dictionary<string, object> ToJson()
        {
            var d = J.Obj();
            d["home"] = Home;
            d["templateDir"] = TemplateDir;
            d["outputDir"] = OutputDir;
            d["defaultTemplate"] = DefaultTemplate;
            d["defaultDsn"] = DefaultDsn;
            d["allowedRoots"] = AllowedRoots;
            return d;
        }
    }
}
