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
    public class OdbcCatalog : IOdbcCatalog
    {
        public List<object> ListDsn()
        {
            var list = new List<object>();
            Read(Registry.CurrentUser, "User", list);
            Read(Registry.LocalMachine, "System", list);
            return list;
        }

        static void Read(RegistryKey hive, string scope, List<object> list)
        {
            using (var key = hive.OpenSubKey(@"Software\ODBC\ODBC.INI\ODBC Data Sources"))
            {
                if (key == null) return;
                foreach (var name in key.GetValueNames())
                {
                    var d = J.Obj();
                    d["name"] = name;
                    d["scope"] = scope;
                    d["driver"] = Convert.ToString(key.GetValue(name));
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

        public Dictionary<string, object> Describe(string dsn, string table, string user, string password, int sampleRows)
        {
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

                res["table"] = table;
                var cols = new List<object>();
                foreach (DataRow r in cn.GetSchema("Columns", new[] { null, null, table }).Rows)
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
                    Exception last = null;
                    foreach (var quoted in new[] { "[" + table + "]", "\"" + table + "\"", table })
                    {
                        try
                        {
                            using (var cmd = new OdbcCommand("SELECT * FROM " + quoted, cn))
                            using (var rd = cmd.ExecuteReader())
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
                                while (rows.Count < sampleRows && rd.Read())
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
    }
}
