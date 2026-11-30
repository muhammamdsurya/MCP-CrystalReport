// =====================================================================
// Interfaces.cs - Kontrak backend agar lapisan MCP bisa diuji tanpa
// runtime Crystal (FakeEngine di project test).
// Dibuat: 2026-11-29
// =====================================================================
using System.Collections.Generic;

namespace CrystalB1Mcp.Core
{
    /// <summary>Operasi terhadap file .rpt. Implementasi asli: Crystal.CrystalEngine.</summary>
    public interface IReportEngine
    {
        /// <summary>Versi runtime Crystal, bitness proses, dsb.</summary>
        Dictionary<string, object> Info();

        /// <summary>Baca struktur .rpt (engine API, read-only).</summary>
        Dictionary<string, object> Inspect(string rptPath, bool includeFormulaText, bool includeFields);

        /// <summary>Export .rpt ke pdf/text/xlsx/... dengan parameter & logon opsional.</summary>
        Dictionary<string, object> Export(string rptPath, string format, string outPath,
            Dictionary<string, object> parameters, Dictionary<string, object> logon, int previewChars);

        /// <summary>Muat basePath, jalankan ops (RAS), simpan ke outPath.</summary>
        Dictionary<string, object> Apply(string basePath, string outPath, List<ReportOp> ops, bool continueOnError);
    }

    /// <summary>Akses katalog ODBC. Implementasi asli: Odbc.OdbcCatalog.</summary>
    public interface IOdbcCatalog
    {
        /// <summary>Daftar DSN User + System yang terlihat oleh bitness proses ini.</summary>
        List<object> ListDsn();

        /// <summary>Tanpa table: daftar tabel. Dengan table: kolom + contoh baris (sampleRows).</summary>
        Dictionary<string, object> Describe(string dsn, string table, string user, string password, int sampleRows);
    }
}
