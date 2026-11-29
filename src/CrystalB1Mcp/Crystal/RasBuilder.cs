// =====================================================================
// RasBuilder.cs - Eksekutor operasi create/modify .rpt memakai RAS in-process
// (ReportDocument.ReportClientDocument) dari SAP Crystal Reports for VS.
//
// Pola tiap operasi: coba API RAS utama, bila gagal coba alternatif (mis.
// engine API). Semua kegagalan dilaporkan per operasi agar mudah diperbaiki.
// Satuan posisi/ukuran: twips (1440 = 1 inch, 567 = 1 cm).
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CrystalB1Mcp.Core;
using CrystalDecisions.CrystalReports.Engine;
using CrystalDecisions.Shared;

namespace CrystalB1Mcp.Crystal
{
    internal class RasContext
    {
        public ReportDocument Rd;
        public dynamic Rcd;
        public dynamic Conn;
        public List<string> Warnings = new List<string>();
        public HashSet<string> UsedNames;
        public Dictionary<string, int> HeightRequests = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public int Counter;
    }

    internal class RasBuilder
    {
        public Dictionary<string, object> Apply(string basePath, string outPath, List<ReportOp> ops, bool continueOnError)
        {
            var res = J.Obj();
            var log = new List<object>();
            bool anyError = false;
            var rd = new ReportDocument();
            try
            {
                rd.Load(basePath, OpenReportMethod.OpenReportByTempCopy);
                var ctx = new RasContext { Rd = rd, Rcd = rd.ReportClientDocument };

                foreach (var op in ops)
                {
                    var entry = J.Obj();
                    entry["index"] = op.Index;
                    entry["op"] = op.Op;
                    ctx.Warnings = new List<string>();
                    try
                    {
                        var msg = Dispatch(ctx, op);
                        entry["ok"] = true;
                        if (msg != null) entry["result"] = msg;
                    }
                    catch (Exception ex)
                    {
                        anyError = true;
                        entry["ok"] = false;
                        entry["error"] = McpServer.Unwrap(ex).Message;
                        entry["args"] = op.Args;
                    }
                    if (ctx.Warnings.Count > 0) entry["warnings"] = ctx.Warnings;
                    log.Add(entry);
                    if (anyError && !continueOnError) break;
                }
                res["operations"] = log;

                if (anyError && !continueOnError)
                {
                    res["success"] = false;
                    res["saved"] = false;
                    res["message"] = "Ada operasi gagal; file TIDAK disimpan. Perbaiki operasi yang gagal lalu jalankan ulang.";
                    return res;
                }
                // Terapkan ulang tinggi section yang diminta (ada section bawaan template yang tidak
                // mempertahankan SetProperty sampai disimpan).
                var finalPass = new List<string>();
                foreach (var kv in ctx.HeightRequests)
                {
                    try
                    {
                        dynamic sec = FindSection(ctx, kv.Key);
                        string secName = sec.Name;
                        int hh = kv.Value;
                        try { ctx.Rcd.ReportDefController.ReportSectionController.SetProperty(sec,
                                (dynamic)Ras.Enum("CrReportSectionPropertyEnum", "crReportSectionPropertyHeight"), hh); } catch { }
                        try { if (ctx.Rd.ReportDefinition.Sections[secName].Height != hh) ctx.Rd.ReportDefinition.Sections[secName].Height = hh; } catch { }
                    }
                    catch (Exception ex) { finalPass.Add(kv.Key + ": " + McpServer.Unwrap(ex).Message); }
                }
                if (finalPass.Count > 0) res["finalPassWarnings"] = finalPass;
                Save(ctx, outPath);
                res["saved"] = true;
                res["_heights"] = ctx.HeightRequests;
                res["output"] = outPath;
                res["success"] = !anyError;
            }
            finally { CrystalEngine.Close(rd); }

            // Verifikasi: buka ulang file hasil dan ringkas isinya.
            try
            {
                var full = new CrystalEngine().Inspect(outPath, false, false);
                var v = J.Obj();
                v["tables"] = ((List<object>)full["tables"]).Count;
                v["parameters"] = ((List<object>)full["parameters"]).Count;
                v["formulas"] = ((List<object>)full["formulas"]).Count;
                v["groups"] = ((List<object>)full["groups"]).Count;
                var secList = ((List<object>)full["sections"]).Cast<Dictionary<string, object>>().ToList();
                v["sections"] = secList.Select(s => s["section"] + ": " + ((List<object>)s["objects"]).Count + " objek, tinggi " + s["heightTwips"]).ToList();
                var req = res.ContainsKey("_heights") ? (Dictionary<string, int>)res["_heights"] : new Dictionary<string, int>();
                var mismatch = new List<string>();
                foreach (var kv in req)
                {
                    var sec = secList.FirstOrDefault(s => string.Equals((string)s["section"], kv.Key, StringComparison.OrdinalIgnoreCase));
                    if (sec != null && Convert.ToInt32(sec["heightTwips"]) != kv.Value)
                        mismatch.Add(kv.Key + ": diminta " + kv.Value + ", tersimpan " + sec["heightTwips"]);
                }
                if (mismatch.Count > 0) v["heightMismatch"] = mismatch;
                res["verify"] = v;
            }
            catch (Exception ex) { res["verifyError"] = McpServer.Unwrap(ex).Message; }
            res.Remove("_heights");
            return res;
        }

        // ------------------------------------------------------------------ save
        static void Save(RasContext ctx, string outPath)
        {
            string dir = Path.GetDirectoryName(outPath);
            Directory.CreateDirectory(dir);
            string tmpName = "~crmcp_" + Guid.NewGuid().ToString("N") + ".rpt";
            string tmpPath = Path.Combine(dir, tmpName);
            Ras.Try("Simpan report",
                () =>
                {
                    object folder = dir;
                    ctx.Rcd.SaveAs(tmpName, ref folder, 1);
                    if (!File.Exists(tmpPath)) throw new IOException("SaveAs RAS tidak menghasilkan file.");
                },
                () => ctx.Rd.SaveAs(tmpPath));
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tmpPath, outPath);
        }

        // -------------------------------------------------------------- dispatch
        static string Dispatch(RasContext c, ReportOp op)
        {
            var a = op.Args;
            switch (op.Op.ToLowerInvariant())
            {
                case "set_datasource_dsn": return SetDatasource(c, a);
                case "add_table": return AddTable(c, a, false);
                case "add_command": return AddTable(c, a, true);
                case "add_link": return AddLink(c, a);
                case "add_parameter": return AddParameter(c, a);
                case "add_formula": return AddFormula(c, a);
                case "set_formula": return SetFormula(c, a);
                case "remove_formula": return RemoveFormula(c, a);
                case "set_record_selection": return SetRecordSelection(c, a);
                case "add_group": return AddGroup(c, a);
                case "add_sort": return AddSort(c, a);
                case "set_page": return SetPage(c, a);
                case "set_title": return SetTitle(c, a);
                case "set_section": return SetSection(c, a);
                case "add_object": return AddObject(c, a);
                case "remove_object": return RemoveObject(c, a);
                case "move_object": return MoveObject(c, a);
                case "set_text": return SetText(c, a);
                default: throw new NotSupportedException("Operasi tidak dikenal: " + op.Op);
            }
        }

        // ============================================================ datasource
        static dynamic BuildConn(string dsn, string user, string password)
        {
            dynamic logon = Ras.New("PropertyBag");
            BagSet(logon, "DSN", dsn);
            BagSet(logon, "UseDSNProperties", false);

            dynamic attrs = Ras.New("PropertyBag");
            BagSet(attrs, "Database DLL", "crdb_odbc.dll");
            BagSet(attrs, "QE_DatabaseName", "");
            BagSet(attrs, "QE_DatabaseType", "ODBC (RDO)");
            BagSet(attrs, "QE_LogonProperties", logon);
            BagSet(attrs, "QE_ServerDescription", dsn);
            BagSet(attrs, "QE_SQLDB", true);
            BagSet(attrs, "SSO Enabled", false);

            dynamic ci = Ras.New("ConnectionInfo");
            ci.Attributes = attrs;
            ci.Kind = (dynamic)Ras.Enum("CrConnectionInfoKindEnum", "crConnectionInfoKindCRQE");
            if (!string.IsNullOrEmpty(user)) ci.UserName = user;
            if (!string.IsNullOrEmpty(password)) ci.Password = password;
            return ci;
        }

        static void BagSet(dynamic bag, string key, object value)
        {
            Ras.Try("PropertyBag[" + key + "]",
                () => { bag[key] = (dynamic)value; },
                () => { bag.Add(key, (dynamic)value); });
        }

        static dynamic CloneConn(dynamic ci)
        {
            try { return ci.Clone(true); } catch { return ci; }
        }

        static string SetDatasource(RasContext c, Dictionary<string, object> a)
        {
            string dsn = a.Str("dsn");
            c.Conn = BuildConn(dsn, a.Str("user"), a.Str("password"));
            if (a.Str("mode") == "new") return "koneksi ODBC DSN '" + dsn + "' disiapkan untuk tabel baru";

            int tableCount = Ras.Count(c.Rcd.Database.Tables);
            if (tableCount == 0) return "report belum punya tabel; koneksi '" + dsn + "' dipakai untuk add_table berikutnya";

            int replaced = 0;
            Ras.Try("Ganti koneksi ke DSN " + dsn,
                () =>
                {
                    dynamic conns = c.Rcd.DatabaseController.GetConnectionInfos(null);
                    foreach (var old in Ras.Items(conns))
                    {
                        c.Rcd.DatabaseController.ReplaceConnection(old, CloneConn(c.Conn), null,
                            (dynamic)Ras.Enum("CrDBOptionsEnum", "crDBOptionDoNotVerifyDB"));
                        replaced++;
                    }
                },
                () =>
                {
                    replaced = 0;
                    foreach (var t in Ras.List((object)c.Rcd.Database.Tables))
                    {
                        dynamic nt = t.Clone(true);
                        nt.ConnectionInfo = CloneConn(c.Conn);
                        c.Rcd.DatabaseController.SetTableLocation(t, nt);
                        replaced++;
                    }
                },
                () =>
                {
                    replaced = 0;
                    CrystalEngine.ApplyLogon(c.Rd, dsn, a.Str("user"), a.Str("password"));
                    replaced = c.Rd.Database.Tables.Count;
                });
            if (c.Rd.Subreports.Count > 0)
                c.Warnings.Add("Report punya " + c.Rd.Subreports.Count + " subreport; koneksi subreport tidak diganti di v1.");
            return replaced + " koneksi diganti ke DSN '" + dsn + "'";
        }

        static string AddTable(RasContext c, Dictionary<string, object> a, bool isCommand)
        {
            if (c.Conn == null)
                throw new InvalidOperationException("Belum ada koneksi. Jalankan set_datasource_dsn dulu.");
            string alias = isCommand ? a.Str("alias") : a.Str("alias", a.Str("name"));
            if (FindTableOrNull(c, alias) != null) throw new InvalidOperationException("Alias tabel '" + alias + "' sudah dipakai.");

            dynamic t;
            if (isCommand)
            {
                t = Ras.New("CommandTable");
                t.CommandText = a.Str("sql");
                t.Name = alias;
            }
            else
            {
                t = Ras.New("Table");
                t.Name = a.Str("name");
                t.QualifiedName = a.Str("qualifiedName", a.Str("name"));
            }
            t.Alias = alias;
            t.ConnectionInfo = CloneConn(c.Conn);
            try { c.Rcd.DatabaseController.AddTable(t, null); }
            catch (Exception ex)
            {
                // CSV lewat ODBC: driver Jet (32-bit) memberi nama "X.csv", driver ACE (64-bit) "X#csv".
                string name = isCommand ? null : (string)a.Str("name");
                string alt = name == null ? null
                    : name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) + "#csv"
                    : name.EndsWith("#csv", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) + ".csv"
                    : null;
                if (alt == null) throw;
                t.Name = alt;
                t.QualifiedName = alt;
                try { c.Rcd.DatabaseController.AddTable(t, null); }
                catch { throw ex; }
                c.Warnings.Add("Tabel '" + name + "' tidak ada di driver ini; dipakai '" + alt + "'.");
            }

            dynamic added = FindTableOrNull(c, alias);
            if (added == null) throw new InvalidOperationException("Tabel ditambahkan tetapi alias '" + alias + "' tidak ditemukan.");
            int fc = Ras.Count(added.DataFields);
            if (fc == 0)
                c.Warnings.Add("Tabel '" + alias + "' tidak punya field. Cek nama tabel dengan describe_dsn dan bitness driver ODBC.");
            var names = Ras.List((object)added.DataFields).Select(f => (string)f.Name).Take(40).ToList();
            return (isCommand ? "command '" : "tabel '") + alias + "' ditambahkan, " + fc + " field: " + string.Join(", ", names);
        }

        static string AddLink(RasContext c, Dictionary<string, object> a)
        {
            var from = SplitRef(a.Str("from"));
            var to = SplitRef(a.Str("to"));
            string join = (a.Str("join", "inner") ?? "inner").ToLowerInvariant();
            dynamic link = Ras.New("TableLink");
            link.SourceTableAlias = from.Item1;
            link.TargetTableAlias = to.Item1;
            dynamic sf = Ras.New("Strings"); sf.Add(from.Item2); link.SourceFieldNames = sf;
            dynamic tf = Ras.New("Strings"); tf.Add(to.Item2); link.TargetFieldNames = tf;
            link.JoinType = (dynamic)Ras.Enum("CrTableJoinTypeEnum",
                join == "left" ? "crTableJoinTypeLeftOuterJoin" : join == "right" ? "crTableJoinTypeRightOuterJoin" : "crTableJoinTypeEqualJoin");
            c.Rcd.DatabaseController.AddTableLink(link);
            return "link " + a.Str("from") + " -> " + a.Str("to") + " (" + join + ")";
        }

        static Tuple<string, string> SplitRef(string r)
        {
            r = (r ?? "").Trim().TrimStart('{').TrimEnd('}');
            int dot = r.LastIndexOf('.');
            if (dot <= 0) throw new ArgumentException("Referensi field harus 'Alias.Field': " + r);
            return Tuple.Create(r.Substring(0, dot), r.Substring(dot + 1));
        }

        // ============================================================ data definition
        static object ValueType(string t)
        {
            switch ((t ?? "string").ToLowerInvariant())
            {
                case "number": return Ras.Enum("CrFieldValueTypeEnum", "crFieldValueTypeNumberField");
                case "currency": return Ras.Enum("CrFieldValueTypeEnum", "crFieldValueTypeCurrencyField");
                case "date": return Ras.Enum("CrFieldValueTypeEnum", "crFieldValueTypeDateField");
                case "datetime": return Ras.Enum("CrFieldValueTypeEnum", "crFieldValueTypeDateTimeField");
                case "boolean": return Ras.Enum("CrFieldValueTypeEnum", "crFieldValueTypeBooleanField");
                default: return Ras.Enum("CrFieldValueTypeEnum", "crFieldValueTypeStringField");
            }
        }

        static string AddParameter(RasContext c, Dictionary<string, object> a)
        {
            string name = a.Str("name").TrimStart('?');
            if (FindByName(c.Rcd.DataDefinition.ParameterFields, name) != null)
                throw new InvalidOperationException("Parameter '" + name + "' sudah ada.");
            dynamic pf = Ras.New("ParameterField");
            pf.Name = name;
            pf.Type = (dynamic)ValueType(a.Str("type"));
            pf.ParameterType = (dynamic)Ras.Enum("CrParameterFieldTypeEnum", "crParameterFieldTypeReportParameter");
            Ras.Best(c.Warnings, "ReportName", () => pf.ReportName = "");
            Ras.Best(c.Warnings, "AllowMultiValue", () => pf.AllowMultiValue = a.Bool("multi"));
            Ras.Best(c.Warnings, "AllowCustomCurrentValues", () => pf.AllowCustomCurrentValues = true);
            if (a.Has("prompt"))
                Ras.Best(c.Warnings, "Prompt text", () => Ras.Set(pf, "Description", a.Str("prompt")),
                    () => Ras.Set(pf, "PromptText", a.Str("prompt")));
            c.Rcd.DataDefController.ParameterFieldController.Add(pf);
            return "parameter {?" + name + "} (" + a.Str("type") + ") ditambahkan";
        }

        static string AddFormula(RasContext c, Dictionary<string, object> a)
        {
            string name = a.Str("name").TrimStart('@');
            if (FindByName(c.Rcd.DataDefinition.FormulaFields, name) != null)
                throw new InvalidOperationException("Formula '@" + name + "' sudah ada. Pakai set_formula untuk mengubah.");
            dynamic ff = Ras.New("FormulaField");
            ff.Name = name;
            ff.Text = a.Str("text");
            ff.Syntax = (dynamic)Ras.Enum("CrFormulaSyntaxEnum",
                string.Equals(a.Str("syntax"), "basic", StringComparison.OrdinalIgnoreCase) ? "crFormulaSyntaxBasic" : "crFormulaSyntaxCrystal");
            if (a.Has("type")) Ras.Best(c.Warnings, "Tipe formula", () => ff.Type = (dynamic)ValueType(a.Str("type")));
            c.Rcd.DataDefController.FormulaFieldController.Add(ff);
            return "formula {@" + name + "} ditambahkan";
        }

        static string SetFormula(RasContext c, Dictionary<string, object> a)
        {
            string name = a.Str("name").TrimStart('@');
            string text = a.Str("text");
            dynamic f = FindByName(c.Rcd.DataDefinition.FormulaFields, name);
            if (f == null) throw new InvalidOperationException("Formula '@" + name + "' tidak ada. Formula tersedia: " + Names(c.Rcd.DataDefinition.FormulaFields));
            int way = Ras.Try("Ubah formula @" + name,
                () =>
                {
                    dynamic nf = f.Clone(true);
                    nf.Text = text;
                    c.Rcd.DataDefController.FormulaFieldController.Modify(f, nf);
                },
                () => { c.Rd.DataDefinition.FormulaFields[name].Text = text; });
            return "formula {@" + name + "} diubah (cara " + (way + 1) + ")";
        }

        static string RemoveFormula(RasContext c, Dictionary<string, object> a)
        {
            string name = a.Str("name").TrimStart('@');
            dynamic f = FindByName(c.Rcd.DataDefinition.FormulaFields, name);
            if (f == null) throw new InvalidOperationException("Formula '@" + name + "' tidak ada.");
            c.Rcd.DataDefController.FormulaFieldController.Remove(f);
            return "formula {@" + name + "} dihapus";
        }

        static string SetRecordSelection(RasContext c, Dictionary<string, object> a)
        {
            string text = a.Str("text") ?? "";
            Ras.Try("Record selection",
                () => c.Rcd.DataDefController.RecordFilterController.SetFormulaText(text),
                () => { c.Rd.RecordSelectionFormula = text; });
            return text.Length == 0 ? "record selection dikosongkan" : "record selection di-set";
        }

        static string AddGroup(RasContext c, Dictionary<string, object> a)
        {
            dynamic f = ResolveField(c, a.Str("field"));
            dynamic g = Ras.New("Group");
            g.ConditionField = f;
            c.Rcd.DataDefController.GroupController.Add(-1, g);
            int n = Ras.Count(c.Rcd.DataDefinition.Groups);
            if (string.Equals(a.Str("direction"), "desc", StringComparison.OrdinalIgnoreCase))
                c.Warnings.Add("Urutan group descending belum didukung di v1; group dibuat ascending.");
            return "group " + n + " pada " + (string)f.FormulaForm + " -> section GroupHeader" + n + " / GroupFooter" + n;
        }

        static string AddSort(RasContext c, Dictionary<string, object> a)
        {
            dynamic f = ResolveField(c, a.Str("field"));
            bool desc = string.Equals(a.Str("direction"), "desc", StringComparison.OrdinalIgnoreCase);
            dynamic s = Ras.New("Sort");
            s.SortField = f;
            s.Direction = (dynamic)Ras.Enum("CrSortDirectionEnum", desc ? "crSortDirectionDescendingOrder" : "crSortDirectionAscendingOrder");
            c.Rcd.DataDefController.SortController.Add(-1, s);
            return "sort " + (string)f.FormulaForm + (desc ? " desc" : " asc");
        }

        static string SetPage(RasContext c, Dictionary<string, object> a)
        {
            var done = new List<string>();
            if (a.Has("orientation"))
            {
                bool land = string.Equals(a.Str("orientation"), "landscape", StringComparison.OrdinalIgnoreCase);
                Ras.Try("Orientasi kertas",
                    () => c.Rcd.PrintOutputController.ModifyPaperOrientation((dynamic)Ras.Enum("CrPaperOrientationEnum",
                        land ? "crPaperOrientationLandscape" : "crPaperOrientationPortrait")),
                    () => { c.Rd.PrintOptions.PaperOrientation = land ? PaperOrientation.Landscape : PaperOrientation.Portrait; });
                done.Add(land ? "landscape" : "portrait");
            }
            if (a.Has("paper"))
            {
                string p = a.Str("paper").ToUpperInvariant();
                string ras = p == "LETTER" ? "crPaperSizePaperLetter" : p == "LEGAL" ? "crPaperSizePaperLegal" : p == "FOLIO" ? "crPaperSizePaperFolio" : "crPaperSizePaperA4";
                PaperSize eng = p == "LETTER" ? PaperSize.PaperLetter : p == "LEGAL" ? PaperSize.PaperLegal : p == "FOLIO" ? PaperSize.PaperFolio : PaperSize.PaperA4;
                Ras.Try("Ukuran kertas",
                    () =>
                    {
                        dynamic po = c.Rcd.PrintOutputController.GetPrintOptions();
                        po.PaperSize = (dynamic)Ras.Enum("CrPaperSizeEnum", ras);
                        c.Rcd.PrintOutputController.ModifyPrintOptions(po);
                    },
                    () => { c.Rd.PrintOptions.PaperSize = eng; });
                done.Add(p);
            }
            var m = a.ObjOf("margins");
            if (m != null)
            {
                int l = m.Int("left", 567), t = m.Int("top", 567), r = m.Int("right", 567), b = m.Int("bottom", 567);
                Ras.Try("Margin halaman",
                    () => c.Rcd.PrintOutputController.ModifyPageMargins(l, r, t, b), // urutan API: left, right, top, bottom
                    () => c.Rd.PrintOptions.ApplyPageMargins(new PageMargins(l, t, r, b)));
                done.Add("margin " + l + "/" + t + "/" + r + "/" + b);
            }
            return "page: " + string.Join(", ", done);
        }

        static string SetTitle(RasContext c, Dictionary<string, object> a)
        {
            string title = a.Str("title");
            Ras.Try("Judul report",
                () =>
                {
                    dynamic si = c.Rcd.SummaryInfo;
                    si.Title = title;
                    c.Rcd.SummaryInfo = si;
                },
                () => { c.Rd.SummaryInfo.ReportTitle = title; });
            return "judul: " + title;
        }

        // ============================================================ sections
        /// <summary>
        /// Kategori area: ReportHeader/PageHeader/GroupHeader/Details/GroupFooter/PageFooter/ReportFooter.
        /// Lewat COM, area.Kind bisa berupa enum atau angka mentah; keduanya ditangani, plus fallback ke area.Name.
        /// </summary>
        static string AreaCategory(dynamic area, out string raw)
        {
            object kindObj = null;
            try { kindObj = area.Kind; } catch { }
            string k = kindObj == null ? "" : kindObj.ToString();
            int n;
            if (int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
            {
                try { k = Enum.ToObject(Ras.FindType("CrAreaSectionKindEnum"), n).ToString(); } catch { }
                int n2;
                if (int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out n2))
                {
                    switch (n2)
                    {
                        case 1: k = "ReportHeader"; break;
                        case 2: k = "PageHeader"; break;
                        case 3: k = "GroupHeader"; break;
                        case 4: k = "Detail"; break;
                        case 5: k = "GroupFooter"; break;
                        case 7: k = "PageFooter"; break;
                        case 8: k = "ReportFooter"; break;
                    }
                }
            }
            string name = "";
            try { name = (string)area.Name; } catch { }
            raw = "Name=" + name + " Kind=" + (kindObj == null ? "null" : kindObj.ToString()) + "->" + k;
            string probe = k + "|" + name;
            foreach (var cat in new[] { "ReportHeader", "PageHeader", "GroupHeader", "GroupFooter", "PageFooter", "ReportFooter" })
                if (probe.IndexOf(cat, StringComparison.OrdinalIgnoreCase) >= 0) return cat;
            if (probe.IndexOf("Detail", StringComparison.OrdinalIgnoreCase) >= 0) return "Details";
            return null;
        }

        /// <summary>Semua section RAS (urut area), lewat enumerator; fallback indexer.</summary>
        static List<dynamic> SectionsOf(dynamic area)
        {
            var l = new List<dynamic>();
            try { foreach (var x in (System.Collections.IEnumerable)area.Sections) l.Add(x); } catch { l.Clear(); }
            if (l.Count == 0) l = Ras.List((object)area.Sections);
            return l;
        }

        static dynamic RasSectionByName(RasContext c, string secName)
        {
            foreach (var area in Ras.List((object)c.Rcd.ReportDefinition.Areas))
                foreach (var s in SectionsOf(area))
                    if (string.Equals((string)s.Name, secName, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        /// <summary>Nama kanonik: ReportHeader, PageHeader, GroupHeaderN, Details, GroupFooterN, PageFooter, ReportFooter, opsional ":2".</summary>
        static dynamic FindSection(RasContext c, string name)
        {
            string canon = name.Trim();
            if (canon.StartsWith("Detail:", StringComparison.OrdinalIgnoreCase) || canon.Equals("Detail", StringComparison.OrdinalIgnoreCase))
                canon = "Details" + canon.Substring(6);

            // 1) Peta kanonik dari engine API -> nama section asli -> cari section RAS dengan nama itu.
            try
            {
                foreach (var kv in CrystalEngine.CanonicalSections(c.Rd))
                {
                    if (!string.Equals(kv.Key, canon, StringComparison.OrdinalIgnoreCase)) continue;
                    dynamic hit = RasSectionByName(c, kv.Value.Name);
                    if (hit != null) return hit;
                }
            }
            catch (Exception ex) { c.Warnings.Add("Peta section engine tidak terbaca: " + McpServer.Unwrap(ex).Message); }

            // 2) Fallback: susun peta dari area RAS (untuk section yang belum terlihat engine, mis. group baru).
            string baseName = canon;
            int idx = 1;
            int colon = canon.IndexOf(':');
            if (colon > 0)
            {
                baseName = canon.Substring(0, colon);
                idx = int.Parse(canon.Substring(colon + 1), CultureInfo.InvariantCulture);
            }
            var map = new Dictionary<string, dynamic>(StringComparer.OrdinalIgnoreCase);
            var diag = new List<string>();
            List<dynamic> areas = Ras.List((object)c.Rcd.ReportDefinition.Areas);
            var cats = new List<string>();
            foreach (var area in areas)
            {
                string raw;
                cats.Add(AreaCategory(area, out raw));
                diag.Add(raw + " sections=[" + string.Join(",", SectionsOf((object)area).Select(x => (string)x.Name)) + "]");
            }
            int gfTotal = cats.Count(x => x == "GroupFooter");
            int gh = 0, gf = 0;
            for (int i = 0; i < areas.Count; i++)
            {
                string cat = cats[i];
                if (cat == null) continue;
                string key = cat == "GroupHeader" ? "GroupHeader" + (++gh)
                           : cat == "GroupFooter" ? "GroupFooter" + (gfTotal - gf++)
                           : cat;
                map[key] = areas[i];
            }
            dynamic ar;
            if (map.TryGetValue(baseName, out ar))
            {
                List<dynamic> secs = SectionsOf((object)ar);
                if (idx < 1 || idx > secs.Count) throw new ArgumentException("Section " + name + " tidak ada (area " + baseName + " punya " + secs.Count + " section).");
                return secs[idx - 1];
            }
            dynamic byName = RasSectionByName(c, name);
            if (byName != null) return byName;
            throw new ArgumentException("Section '" + name + "' tidak ditemukan. Tersedia: " + string.Join(", ", map.Keys) +
                ". Area terbaca (" + areas.Count + "): " + string.Join(" ; ", diag) +
                ". GroupHeaderN/GroupFooterN baru ada setelah add_group.");
        }

        static string SetSection(RasContext c, Dictionary<string, object> a)
        {
            string name = a.Str("section");
            dynamic sec = FindSection(c, name);
            dynamic ctl = c.Rcd.ReportDefController.ReportSectionController;
            var done = new List<string>();
            if (a.Has("height"))
            {
                int h = a.Int("height");
                // Tinggi tidak boleh lebih kecil dari batas bawah objek yang sudah ada di section.
                int maxBottom = 0;
                var objs = new List<string>();
                try
                {
                    foreach (var ro in Ras.Items(sec.ReportObjects))
                    {
                        int bottom = (int)ro.Top + (int)ro.Height;
                        if (bottom > maxBottom) maxBottom = bottom;
                        objs.Add((string)ro.Name + "@" + (int)ro.Top + "+" + (int)ro.Height);
                    }
                }
                catch (Exception ex) { c.Warnings.Add("Objek section tidak terbaca: " + McpServer.Unwrap(ex).Message); }
                if (h < maxBottom)
                {
                    c.Warnings.Add("Tinggi " + h + " < batas bawah objek " + maxBottom + "; dinaikkan ke " + maxBottom + ".");
                    h = maxBottom;
                }
                c.HeightRequests[name] = h;
                string diag = "section=" + (string)sec.Name + " tinggiSekarang=" + (int)sec.Height + " objek=[" + string.Join(", ", objs) + "]";
                try
                {
                    int hh = h;
                    string secName = sec.Name;
                    Ras.Try("Tinggi section " + name,
                        () => ctl.SetProperty(sec, (dynamic)Ras.Enum("CrReportSectionPropertyEnum", "crReportSectionPropertyHeight"), hh),
                        () => { c.Rd.ReportDefinition.Sections[secName].Height = hh; });
                    // Baca ulang: SetProperty kadang diam-diam tidak diterapkan pada section bawaan template.
                    int now = (int)FindSection(c, name).Height;
                    if (now != hh)
                    {
                        try { c.Rd.ReportDefinition.Sections[secName].Height = hh; } catch { }
                        now = (int)FindSection(c, name).Height;
                    }
                    if (now != hh) c.Warnings.Add("Tinggi diminta " + hh + " tetapi section " + secName + " tetap " + now + ".");
                    done.Add("height " + now + " (section " + secName + ")");
                }
                catch (Exception ex)
                {
                    // Tidak fatal: section tetap dengan tinggi semula, report tetap bisa disimpan.
                    c.Warnings.Add(McpServer.Unwrap(ex).Message + " | " + diag);
                    done.Add("height tetap " + (int)sec.Height);
                }
                sec = FindSection(c, name);
            }
            if (a.Has("suppress"))
            {
                bool sup = a.Bool("suppress");
                Ras.Try("Suppress section " + name,
                    () =>
                    {
                        dynamic fmt = sec.Format.Clone(true);
                        fmt.EnableSuppress = sup;
                        ctl.SetProperty(sec, (dynamic)Ras.Enum("CrReportSectionPropertyEnum", "crReportSectionPropertyFormat"), fmt);
                    },
                    () => { c.Rd.ReportDefinition.Sections[(string)sec.Name].SectionFormat.EnableSuppress = sup; });
                done.Add("suppress " + sup);
            }
            return name + ": " + (done.Count == 0 ? "tidak ada perubahan" : string.Join(", ", done));
        }

        // ============================================================ objects
        static string AddObject(RasContext c, Dictionary<string, object> a)
        {
            string secName = a.Str("section");
            dynamic sec = FindSection(c, secName);
            var o = a.ObjOf("object");
            var font = o.ObjOf("font") ?? a.ObjOf("defaultFont");
            string type = o.Str("type").ToLowerInvariant();
            int left = o.Int("left"), top = o.Int("top"), width = o.Int("width"), height = o.Int("height", type == "line" ? 0 : 240);
            string name = UniqueName(c, o.Str("name"), type);
            dynamic obj;

            switch (type)
            {
                case "field":
                    {
                        dynamic f = ResolveField(c, o.Str("field"));
                        if (IsDbRef(o.Str("field"))) EnsureResultField(c, f);
                        obj = Ras.New("FieldObject");
                        obj.DataSourceName = f.FormulaForm;
                        obj.FieldValueType = f.Type;
                        break;
                    }
                case "text":
                    obj = Ras.New("TextObject");
                    obj.Paragraphs = BuildParagraphs(c, o.Str("text"), font, o.Str("align"));
                    break;
                case "line":
                    obj = Ras.New("LineObject");
                    break;
                case "box":
                    obj = Ras.New("BoxObject");
                    break;
                default:
                    throw new ArgumentException("object.type tidak dikenal: " + type);
            }

            obj.Name = name;
            obj.Left = left;
            obj.Top = top;
            if (type == "line" || type == "box")
            {
                dynamic ob = obj;
                Ras.Try("Geometri " + type,
                    () =>
                    {
                        ob.Right = left + width;
                        ob.Bottom = top + height;
                        ob.SectionName = sec.Name;
                        ob.EndSectionName = sec.Name;
                    });
                Ras.Best(c.Warnings, "Ketebalan garis", () => ob.LineThickness = o.Int("thickness", 10));
                Ras.Best(c.Warnings, "Gaya garis", () => ob.LineStyle = (dynamic)Ras.Enum("CrLineStyleEnum", "crLineStyleSingle"));
                if (o.Has("color")) Ras.Best(c.Warnings, "Warna garis", () => Ras.Set(ob, "LineColor", Ras.ColorRef(o.Str("color"))));
            }
            else
            {
                obj.Width = width;
                obj.Height = height;
                ApplyFont(c, obj, font);
                ApplyFormat(c, obj, o);
                if (type == "field" && (o.Has("decimals") || o.Has("thousands"))) ApplyNumberFormat(c, obj, o);
            }

            c.Rcd.ReportDefController.ReportObjectController.Add(obj, sec, -1);
            c.UsedNames.Add(name);
            return type + " '" + name + "' di " + secName + " [" + (string)sec.Name + "] (" + left + "," + top + " " + width + "x" + height + ")";
        }

        static dynamic BuildParagraphs(RasContext c, string text, Dictionary<string, object> font, string align)
        {
            dynamic paras = Ras.New("Paragraphs");
            foreach (var line in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                dynamic p = Ras.New("Paragraph");
                dynamic els = Ras.New("ParagraphElements");
                dynamic te = Ras.New("ParagraphTextElement");
                te.Text = line;
                te.Kind = (dynamic)Ras.Enum("CrParagraphElementKindEnum", "crParagraphElementKindText");
                if (font != null) ApplyFont(c, te, font);
                els.Add(te);
                p.ParagraphElements = els;
                if (!string.IsNullOrEmpty(align)) Ras.Best(c.Warnings, "Alignment paragraf", () => p.Alignment = (dynamic)AlignEnum(align));
                paras.Add(p);
            }
            return paras;
        }

        static object AlignEnum(string align)
        {
            switch ((align ?? "").ToLowerInvariant())
            {
                case "center": return Ras.Enum("CrAlignmentEnum", "crAlignmentHorizontalCenter", "crAlignmentCenter");
                case "right": return Ras.Enum("CrAlignmentEnum", "crAlignmentRight");
                case "justify": return Ras.Enum("CrAlignmentEnum", "crAlignmentJustified");
                case "left": return Ras.Enum("CrAlignmentEnum", "crAlignmentLeft");
                default: return Ras.Enum("CrAlignmentEnum", "crAlignmentDefault", "crAlignmentLeft");
            }
        }

        static void ApplyFont(RasContext c, dynamic target, Dictionary<string, object> font)
        {
            if (font == null) return;
            Ras.Best(c.Warnings, "Font",
                () =>
                {
                    dynamic fc = null;
                    try { fc = target.FontColor; } catch { }
                    if (fc == null) fc = Ras.New("FontColor");
                    dynamic f = NewFont();
                    // Ras.Set mengonversi ke tipe property sebenarnya (decimal/float/double).
                    Ras.Set(f, "Name", font.Str("name", "Arial"));
                    Ras.Set(f, "Size", (decimal)font.Num("size", 9));
                    Ras.Set(f, "Bold", font.Bool("bold"));
                    Ras.Set(f, "Italic", font.Bool("italic"));
                    fc.Font = f;
                    if (font.Has("color")) Ras.Set(fc, "Color", Ras.ColorRef(font.Str("color")));
                    target.FontColor = fc;
                });
        }

        static dynamic NewFont()
        {
            try { return Ras.New("Font"); }
            catch
            {
                var t = Type.GetTypeFromProgID("StdFont");
                if (t == null) throw new TypeLoadException("Tipe font RAS maupun StdFont (stdole) tidak tersedia.");
                return Activator.CreateInstance(t);
            }
        }

        static void ApplyFormat(RasContext c, dynamic obj, Dictionary<string, object> o)
        {
            if (!o.Has("align") && !o.Has("canGrow") && !o.Has("suppressIfDuplicated")) return;
            Ras.Best(c.Warnings, "Format objek",
                () =>
                {
                    dynamic fmt = null;
                    try { fmt = obj.Format; } catch { }
                    if (fmt == null) fmt = Ras.New("ObjectFormat");
                    else fmt = fmt.Clone(true);
                    if (o.Has("align")) fmt.HorizontalAlignment = (dynamic)AlignEnum(o.Str("align"));
                    if (o.Has("canGrow")) fmt.EnableCanGrow = o.Bool("canGrow");
                    obj.Format = fmt;
                });
            if (o.Has("suppressIfDuplicated"))
                Ras.Best(c.Warnings, "Suppress if duplicated",
                    () =>
                    {
                        dynamic ff = null;
                        try { ff = obj.FieldFormat; } catch { }
                        if (ff == null) ff = Ras.New("FieldFormat");
                        dynamic cf = null;
                        try { cf = ff.CommonFormat; } catch { }
                        if (cf == null) cf = Ras.New("CommonFieldFormat");
                        cf.EnableSuppressIfDuplicated = o.Bool("suppressIfDuplicated");
                        cf.EnableSystemDefault = false;
                        ff.CommonFormat = cf;
                        obj.FieldFormat = ff;
                    });
        }

        static readonly string[] RoundingNames =
        {
            "crRoundingTypeRoundToUnit", "crRoundingTypeRoundToTenth", "crRoundingTypeRoundToHundredth",
            "crRoundingTypeRoundToThousandth", "crRoundingTypeRoundToTenThousandth",
            "crRoundingTypeRoundToHundredThousandth", "crRoundingTypeRoundToMillionth"
        };

        static void ApplyNumberFormat(RasContext c, dynamic obj, Dictionary<string, object> o)
        {
            Ras.Best(c.Warnings, "Format angka (pakai formula ToText bila gagal)",
                () =>
                {
                    dynamic ff = null;
                    try { ff = obj.FieldFormat; } catch { }
                    if (ff == null) ff = Ras.New("FieldFormat");
                    dynamic nf = null;
                    try { nf = ff.NumericFormat; } catch { }
                    if (nf == null) nf = Ras.New("NumericFieldFormat");
                    if (o.Has("decimals"))
                    {
                        int d = Math.Max(0, Math.Min(6, o.Int("decimals")));
                        nf.NDecimalPlaces = d;
                        try { nf.EnableUseLeadZero = true; } catch (Exception ex) { c.Warnings.Add("Lead zero: " + ex.Message); }
                        try { nf.RoundingFormat = (dynamic)Ras.Enum("CrRoundingTypeEnum", RoundingNames[d]); }
                        catch (Exception ex) { c.Warnings.Add("Rounding: " + ex.Message); }
                    }
                    var nfi = CultureInfo.CurrentCulture.NumberFormat;
                    string decSym = o.Str("decimalSymbol", nfi.NumberDecimalSeparator);
                    string thSym = o.Str("thousandSymbol", nfi.NumberGroupSeparator);
                    try { nf.DecimalSymbol = decSym; } catch (Exception ex) { c.Warnings.Add("Simbol desimal: " + ex.Message); }
                    // Nol: tampilkan (default RAS baru menyembunyikan), kecuali suppressIfZero=true.
                    bool supZero = o.Bool("suppressIfZero");
                    try { nf.EnableSuppressIfZero = supZero; } catch (Exception ex) { c.Warnings.Add("Suppress nol: " + ex.Message); }
                    if (!supZero)
                    {
                        int dz = o.Has("decimals") ? Math.Max(0, Math.Min(6, o.Int("decimals"))) : 2;
                        string zero = o.Str("zeroAs", dz == 0 ? "0" : "0" + decSym + new string('0', dz));
                        try { nf.ZeroValueString = zero; } catch (Exception ex) { c.Warnings.Add("Tampilan nol: " + ex.Message); }
                    }
                    try { nf.ThousandSymbol = thSym; } catch (Exception ex) { c.Warnings.Add("Simbol ribuan: " + ex.Message); }
                    if (o.Has("thousands"))
                    {
                        bool th = o.Bool("thousands");
                        Ras.Try("Pemisah ribuan",
                            () => nf.ThousandsSeparator = th,
                            () => Ras.Set(nf, "ThousandsSeparator", th));
                    }
                    ff.NumericFormat = nf;
                    dynamic cf = null;
                    try { cf = ff.CommonFormat; } catch { }
                    if (cf == null) cf = Ras.New("CommonFieldFormat");
                    cf.EnableSystemDefault = false;   // tanpa ini Crystal memakai format default sistem
                    ff.CommonFormat = cf;
                    obj.FieldFormat = ff;
                });
        }

        static dynamic FindObject(RasContext c, string name)
        {
            dynamic all = c.Rcd.ReportDefController.ReportObjectController.GetAllReportObjects();
            foreach (var o in Ras.Items(all))
                if (string.Equals((string)o.Name, name, StringComparison.OrdinalIgnoreCase)) return o;
            throw new ArgumentException("Objek '" + name + "' tidak ditemukan. Lihat nama objek dengan inspect_report.");
        }

        static string RemoveObject(RasContext c, Dictionary<string, object> a)
        {
            dynamic o = FindObject(c, a.Str("name"));
            c.Rcd.ReportDefController.ReportObjectController.Remove(o);
            return "objek '" + a.Str("name") + "' dihapus";
        }

        static string MoveObject(RasContext c, Dictionary<string, object> a)
        {
            string name = a.Str("name");
            dynamic o = FindObject(c, name);
            Ras.Try("Pindah/ubah ukuran " + name,
                () =>
                {
                    dynamic n = o.Clone(true);
                    if (a.Has("left")) n.Left = a.Int("left");
                    if (a.Has("top")) n.Top = a.Int("top");
                    if (a.Has("width")) n.Width = a.Int("width");
                    if (a.Has("height")) n.Height = a.Int("height");
                    c.Rcd.ReportDefController.ReportObjectController.Modify(o, n);
                },
                () =>
                {
                    var eo = c.Rd.ReportDefinition.ReportObjects[name];
                    if (a.Has("left")) eo.Left = a.Int("left");
                    if (a.Has("top")) eo.Top = a.Int("top");
                    if (a.Has("width")) eo.Width = a.Int("width");
                    if (a.Has("height")) eo.Height = a.Int("height");
                });
            return "objek '" + name + "' dipindah";
        }

        static string SetText(RasContext c, Dictionary<string, object> a)
        {
            string name = a.Str("name");
            string text = a.Str("text");
            dynamic o = FindObject(c, name);
            Ras.Try("Ubah teks " + name,
                () =>
                {
                    dynamic n = o.Clone(true);
                    dynamic oldFc = null;
                    object oldAlign = null;
                    try
                    {
                        dynamic p0 = n.Paragraphs[0];
                        oldAlign = p0.Alignment;
                        oldFc = p0.ParagraphElements[0].FontColor;
                    }
                    catch { }
                    dynamic paras = BuildParagraphs(c, text, a.ObjOf("font"), a.Str("align"));
                    foreach (var p in Ras.Items(paras))
                    {
                        if (oldAlign != null && !a.Has("align")) p.Alignment = (dynamic)oldAlign;
                        if (oldFc != null && !a.Has("font"))
                            foreach (var e in Ras.Items(p.ParagraphElements)) e.FontColor = oldFc.Clone(true);
                    }
                    n.Paragraphs = paras;
                    c.Rcd.ReportDefController.ReportObjectController.Modify(o, n);
                },
                () => { ((CrystalDecisions.CrystalReports.Engine.TextObject)c.Rd.ReportDefinition.ReportObjects[name]).Text = text; });
            return "teks '" + name + "' diubah";
        }

        static string UniqueName(RasContext c, string requested, string type)
        {
            if (c.UsedNames == null)
            {
                c.UsedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (var o in Ras.Items(c.Rcd.ReportDefController.ReportObjectController.GetAllReportObjects()))
                        c.UsedNames.Add((string)o.Name);
                }
                catch (Exception ex) { c.Warnings.Add("Daftar nama objek tidak terbaca: " + ex.Message); }
            }
            if (!string.IsNullOrWhiteSpace(requested))
            {
                if (c.UsedNames.Contains(requested)) throw new ArgumentException("Nama objek '" + requested + "' sudah dipakai.");
                return requested;
            }
            string prefix = type == "field" ? "fld" : type == "text" ? "txt" : type == "line" ? "ln" : "box";
            string n;
            do { n = prefix + (++c.Counter); } while (c.UsedNames.Contains(n));
            return n;
        }

        // ============================================================ field resolution
        static bool IsDbRef(string r)
        {
            r = (r ?? "").Trim().TrimStart('{');
            return !(r.StartsWith("@") || r.StartsWith("?"));
        }

        /// <summary>"Alias.Field" | "@Formula" | "?Parameter" (kurung kurawal opsional).</summary>
        static dynamic ResolveField(RasContext c, string reference)
        {
            if (string.IsNullOrWhiteSpace(reference)) throw new ArgumentException("Referensi field kosong.");
            string r = reference.Trim().TrimStart('{').TrimEnd('}').Trim();
            if (r.StartsWith("@"))
            {
                dynamic f = FindByName(c.Rcd.DataDefinition.FormulaFields, r.Substring(1));
                if (f == null) throw new ArgumentException("Formula " + r + " tidak ada. Tersedia: " + Names(c.Rcd.DataDefinition.FormulaFields));
                return f;
            }
            if (r.StartsWith("?"))
            {
                dynamic p = FindByName(c.Rcd.DataDefinition.ParameterFields, r.Substring(1));
                if (p == null) throw new ArgumentException("Parameter " + r + " tidak ada. Tersedia: " + Names(c.Rcd.DataDefinition.ParameterFields));
                return p;
            }
            var parts = SplitRef(r);
            dynamic t = FindTableOrNull(c, parts.Item1);
            if (t == null)
                throw new ArgumentException("Tabel/alias '" + parts.Item1 + "' tidak ada. Tersedia: " +
                    string.Join(", ", Ras.List((object)c.Rcd.Database.Tables).Select(x => (string)x.Alias)));
            foreach (var f in Ras.Items(t.DataFields))
                if (string.Equals((string)f.Name, parts.Item2, StringComparison.OrdinalIgnoreCase)) return f;
            throw new ArgumentException("Field '" + parts.Item2 + "' tidak ada di '" + parts.Item1 + "'. Field tersedia: " + Names(t.DataFields));
        }

        static dynamic FindTableOrNull(RasContext c, string alias)
        {
            foreach (var t in Ras.Items(c.Rcd.Database.Tables))
            {
                if (string.Equals((string)t.Alias, alias, StringComparison.OrdinalIgnoreCase)) return t;
                if (string.Equals((string)t.Name, alias, StringComparison.OrdinalIgnoreCase)) return t;
            }
            return null;
        }

        static dynamic FindByName(dynamic coll, string name)
        {
            foreach (var x in Ras.Items(coll))
                if (string.Equals((string)x.Name, name, StringComparison.OrdinalIgnoreCase)) return x;
            return null;
        }

        static string Names(dynamic coll)
        {
            var l = new List<string>();
            foreach (var x in Ras.Items(coll)) l.Add((string)x.Name);
            return l.Count == 0 ? "(kosong)" : string.Join(", ", l);
        }

        static void EnsureResultField(RasContext c, dynamic f)
        {
            string form = f.FormulaForm;
            foreach (var x in Ras.Items(c.Rcd.DataDefinition.ResultFields))
                if (string.Equals((string)x.FormulaForm, form, StringComparison.OrdinalIgnoreCase)) return;

            // ResultFieldController.Add juga memasang field object otomatis di Details.
            // Catat objek sebelum Add, lalu hapus objek baru yang bukan buatan kita.
            var before = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in Ras.Items(c.Rcd.ReportDefController.ReportObjectController.GetAllReportObjects()))
                before.Add((string)o.Name);
            Ras.Best(c.Warnings, "Tambah result field " + form,
                () => c.Rcd.DataDefController.ResultFieldController.Add(-1, f));
            int removed = 0;
            foreach (var o in Ras.List((object)c.Rcd.ReportDefController.ReportObjectController.GetAllReportObjects()))
            {
                if (before.Contains((string)o.Name)) continue;
                try { c.Rcd.ReportDefController.ReportObjectController.Remove(o); removed++; }
                catch (Exception ex) { c.Warnings.Add("Objek otomatis '" + (string)o.Name + "' tidak bisa dihapus: " + McpServer.Unwrap(ex).Message); }
            }
        }
    }
}
