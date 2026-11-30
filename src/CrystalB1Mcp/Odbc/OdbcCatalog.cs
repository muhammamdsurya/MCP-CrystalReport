// =====================================================================
// OdbcCatalog.cs - Daftar DSN ODBC dari registry dan deskripsi tabel/kolom
// lewat System.Data.Odbc. Hasil mengikuti bitness proses (x64 -> DSN/driver 64-bit).
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Odbc;
using CrystalB1Mcp.Core;
using Microsoft.Win32;

namespace CrystalB1Mcp.Odbc
{
    /// <summary>Implementasi IOdbcCatalog: registry untuk daftar DSN, System.Data.Odbc untuk isi database.</summary>
    public class OdbcCatalog : IOdbcCatalog
    {
        /// <summary>DSN User (HKCU) lalu System (HKLM).</summary>
        public List<object> ListDsn()
        {
            var list = new List<object>();
            Read(Registry.CurrentUser, "User", list);
            Read(Registry.LocalMachine, "System", list);
            return list;
        }

        /// <summary>Baca DSN dari satu hive registry. scope = label "User" / "System" di hasil.</summary>
        static void Read(RegistryKey hive, string scope, List<object> list)
        {
            // Daftar DSN: nama value = nama DSN, isi value = nama driver.
            using (var key = hive.OpenSubKey(@"Software\ODBC\ODBC.INI\ODBC Data Sources"))
            {
                if (key == null) return;
                foreach (var name in key.GetValueNames())
                {
                    var d = J.Obj();
                    d["name"] = name;
                    d["scope"] = scope;
                    d["driver"] = Convert.ToString(key.GetValue(name));
                    // Detail DSN (dk = key DSN): folder CSV, server, database, atau node HANA.
                    using (var dk = hive.OpenSubKey(@"Software\ODBC\ODBC.INI\" + name))
                    {
                        if (dk != null)
                        {
                            foreach (var v in new[] { "DefaultDir", "DBQ", "Server", "Database", "ServerNode" })
                            {
                                var val = dk.GetValue(v);
                                if (val != null) d[v] = Convert.ToString(val);
                            }
                        }
                    }
                    list.Add(d);
                }
            }
        }

        /// <summary>
        /// Tanpa table: daftar tabel. Dengan table: kolom + contoh baris.
        /// Nama tabel dicocokkan dulu ke katalog database; yang dipakai di SQL adalah nama dari katalog,
        /// bukan input agen, sehingga input tidak bisa menyisipkan perintah SQL.
        /// </summary>
        public Dictionary<string, object> Describe(string dsn, string table, string user, string password, int sampleRows)
        {
            // cs = connection string; builder meng-escape nilai DSN/UID/PWD.
            var cs = new OdbcConnectionStringBuilder();
            cs["DSN"] = dsn;
            if (!string.IsNullOrEmpty(user)) cs["UID"] = user;
            if (!string.IsNullOrEmpty(password)) cs["PWD"] = password;

            var res = J.Obj();
            res["dsn"] = dsn;
            using (var cn = new OdbcConnection(cs.ConnectionString))
            {
                cn.Open();
                res["driver"] = cn.Driver;
                res["database"] = cn.Database;

                if (string.IsNullOrWhiteSpace(table))
                {
                    var tables = new List<object>();
                    foreach (DataRow r in cn.GetSchema("Tables").Rows)
                    {
                        var t = J.Obj();
                        t["name"] = Convert.ToString(r["TABLE_NAME"]);
                        t["type"] = Convert.ToString(r["TABLE_TYPE"]);
                        tables.Add(t);
                    }
                    res["tables"] = tables;
                    res["hint"] = "Pakai 'name' persis seperti di atas untuk add_table / spec.tables[].name.";
                    return res;
                }

                string name = FindTable(cn, table.Trim());   // nama resmi dari katalog
                if (name == null)
                    throw new ArgumentException("Tabel '" + table + "' tidak ada di DSN " + dsn +
                        ". Jalankan describe_dsn tanpa 'table' untuk melihat nama yang tersedia.");
                res["table"] = name;
                var cols = new List<object>();
                foreach (DataRow r in cn.GetSchema("Columns", new[] { null, null, name }).Rows)
                {
                    var c = J.Obj();
                    c["name"] = Convert.ToString(r["COLUMN_NAME"]);
                    c["odbcType"] = Convert.ToString(r["TYPE_NAME"]);
                    c["size"] = r["COLUMN_SIZE"] == DBNull.Value ? null : (object)Convert.ToInt64(r["COLUMN_SIZE"]);
                    cols.Add(c);
                }
                res["columns"] = cols;

                if (sampleRows > 0)
                {
                    // Cara mengutip nama tabel beda antar driver: [x] (Jet/SQL Server), "x" (HANA/standar), lalu tanpa kutip.
                    Exception last = null;
                    foreach (var quoted in new[] { "[" + name.Replace("]", "]]") + "]", "\"" + name.Replace("\"", "\"\"") + "\"", name })
                    {
                        try
                        {
                            using (var cmd = new OdbcCommand("SELECT * FROM " + quoted, cn))
                            using (var rd = cmd.ExecuteReader())   // rd = reader hasil query
                            {
                                var types = new List<object>();
                                for (int i = 0; i < rd.FieldCount; i++)
                                {
                                    var t = J.Obj();
                                    t["name"] = rd.GetName(i);
                                    t["dotnetType"] = rd.GetFieldType(i).Name;
                                    types.Add(t);
                                }
                                res["resultTypes"] = types;
                                var rows = new List<object>();
                                while (rows.Count < sampleRows && rd.Read())   // baca seperlunya saja
                                {
                                    var row = J.Obj();
                                    for (int i = 0; i < rd.FieldCount; i++)
                                        row[rd.GetName(i)] = rd.IsDBNull(i) ? null : rd.GetValue(i);
                                    rows.Add(row);
                                }
                                res["sample"] = rows;
                            }
                            last = null;
                            break;
                        }
                        catch (Exception ex) { last = ex; }
                    }
                    if (last != null) res["sampleError"] = last.Message;
                }
            }
            return res;
        }

        /// <summary>
        /// Cari nama tabel/view di katalog (tanpa beda huruf besar/kecil). Null bila tidak ada.
        /// Filter katalog ODBC berupa pola (_ dan % wildcard), jadi hasilnya dicocokkan persis lagi.
        /// </summary>
        static string FindTable(OdbcConnection cn, string table)
        {
            foreach (var coll in new[] { "Tables", "Views" })
            {
                DataTable dt;
                try { dt = cn.GetSchema(coll, new[] { null, null, table }); }
                catch
                {
                    try { dt = cn.GetSchema(coll); }   // driver yang tidak mendukung filter: ambil semua
                    catch { continue; }                // driver tanpa koleksi ini (mis. Views)
                }
                if (!dt.Columns.Contains("TABLE_NAME")) continue;
                foreach (DataRow r in dt.Rows)
                {
                    var n = Convert.ToString(r["TABLE_NAME"]);
                    if (string.Equals(n, table, StringComparison.OrdinalIgnoreCase)) return n;
                }
            }
            return null;
        }
    }
}
