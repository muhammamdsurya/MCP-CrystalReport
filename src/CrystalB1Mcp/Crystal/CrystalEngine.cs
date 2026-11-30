// =====================================================================
// CrystalEngine.cs - Implementasi IReportEngine.
//   Info/Inspect/Export : engine API (CrystalDecisions.CrystalReports.Engine) - typed.
//   Apply               : didelegasikan ke RasBuilder (RAS in-process, late-bound).
// Catatan runtime: SAP Crystal Reports for Visual Studio (13.0.x) harus ter-install
// dengan bitness yang sama dengan proses ini (default build: x64).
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
    /// <summary>Backend Crystal asli. Parameter 'rd' di kelas ini = ReportDocument (report yang sedang dibuka).</summary>
    public class CrystalEngine : IReportEngine
    {
        /// <summary>Versi dan lokasi runtime Crystal, bitness proses, CLR, OS, dan assembly RAS.</summary>
        public Dictionary<string, object> Info()
        {
            var asm = typeof(ReportDocument).Assembly;
            var d = J.Obj();
            d["crystalEngineVersion"] = asm.GetName().Version.ToString();
            d["crystalEngineLocation"] = asm.Location;
            d["processBitness"] = Environment.Is64BitProcess ? "64-bit" : "32-bit";
            d["clr"] = Environment.Version.ToString();
            d["os"] = Environment.OSVersion.ToString();
            d["rasAssemblies"] = Ras.Assemblies.Select(a => a.GetName().Name + " " + a.GetName().Version).ToList();
            return d;
        }

        // ================================================================ Inspect
        /// <summary>Buka .rpt (salinan sementara, file asli tidak dikunci) lalu ringkas isinya.</summary>
        public Dictionary<string, object> Inspect(string rptPath, bool includeFormulaText, bool includeFields)
        {
            var rd = new ReportDocument();
            try
            {
                rd.Load(rptPath, OpenReportMethod.OpenReportByTempCopy);
                return Describe(rd, rptPath, includeFormulaText, includeFields);
            }
            finally { Close(rd); }
        }

        /// <summary>
        /// Struktur report: summary, halaman, tabel+field, link, parameter, formula, group, sort,
        /// record selection, section+objek, subreport. Bagian yang gagal dibaca berisi teks "&lt;n/a: ...&gt;".
        /// </summary>
        internal static Dictionary<string, object> Describe(ReportDocument rd, string path, bool formulaText, bool fields)
        {
            var r = J.Obj();
            r["path"] = path;
            var si = J.Obj();   // si = summary info
            si["title"] = rd.SummaryInfo.ReportTitle;
            si["author"] = rd.SummaryInfo.ReportAuthor;
            si["comments"] = rd.SummaryInfo.ReportComments;
            r["summaryInfo"] = si;

            var po = J.Obj();   // po = page/print options
            Safe(po, "paperSize", () => rd.PrintOptions.PaperSize.ToString());
            Safe(po, "orientation", () => rd.PrintOptions.PaperOrientation.ToString());
            Safe(po, "marginsTwips", () =>
            {
                var m = rd.PrintOptions.PageMargins;
                var md = J.Obj();
                md["left"] = m.leftMargin; md["top"] = m.topMargin; md["right"] = m.rightMargin; md["bottom"] = m.bottomMargin;
                return md;
            });
            Safe(po, "pageContentWidthTwips", () => rd.PrintOptions.PageContentWidth);
            r["page"] = po;

            // ---- tables
            var tables = new List<object>();
            foreach (Table t in rd.Database.Tables)
            {
                var td = J.Obj();
                td["alias"] = t.Name;
                td["location"] = t.Location;
                Safe(td, "connection", () =>
                {
                    var ci = t.LogOnInfo.ConnectionInfo;   // ci = info koneksi tabel (password tidak ditampilkan)
                    var cd = J.Obj();
                    cd["server"] = ci.ServerName; cd["database"] = ci.DatabaseName; cd["user"] = ci.UserID; cd["type"] = ci.Type.ToString();
                    return cd;
                });
                if (fields)
                {
                    var fl = new List<object>();
                    foreach (DatabaseFieldDefinition f in t.Fields)
                    {
                        var fd = J.Obj();
                        fd["name"] = f.Name;
                        fd["type"] = f.ValueType.ToString();
                        fd["ref"] = f.FormulaName; // dipakai apa adanya di spec / formula, mis. {WF.CostPerUnit}
                        fl.Add(fd);
                    }
                    td["fields"] = fl;
                }
                tables.Add(td);
            }
            r["tables"] = tables;

            // Link antar tabel. Bila gagal dibaca, pesan error disimpan di "links" (tidak dibuang).
            Safe(r, "links", () =>
            {
                var links = new List<object>();
                foreach (TableLink l in rd.Database.Links)
                {
                    var ld = J.Obj();
                    ld["from"] = l.SourceTable.Name + "." + string.Join(",", l.SourceFields.Cast<DatabaseFieldDefinition>().Select(x => x.Name));
                    ld["to"] = l.DestinationTable.Name + "." + string.Join(",", l.DestinationFields.Cast<DatabaseFieldDefinition>().Select(x => x.Name));
                    ld["join"] = l.JoinType.ToString();
                    links.Add(ld);
                }
                return links;
            });

            // ---- data definition
            var prms = new List<object>();
            foreach (ParameterFieldDefinition p in rd.DataDefinition.ParameterFields)
            {
                var pd = J.Obj();
                pd["name"] = p.Name;
                pd["formulaName"] = p.FormulaName;
                pd["valueKind"] = p.ParameterValueKind.ToString();
                pd["prompt"] = p.PromptText;
                pd["multi"] = p.EnableAllowMultipleValue;
                pd["reportName"] = p.ReportName;   // terisi = parameter milik subreport
                pd["parameterType"] = p.ParameterType.ToString();
                prms.Add(pd);
            }
            r["parameters"] = prms;

            var forms = new List<object>();
            foreach (FormulaFieldDefinition f in rd.DataDefinition.FormulaFields)
            {
                var fd = J.Obj();
                fd["name"] = f.Name;
                fd["formulaName"] = f.FormulaName;
                fd["valueType"] = f.ValueType.ToString();
                if (formulaText) fd["text"] = f.Text;
                forms.Add(fd);
            }
            r["formulas"] = forms;

            var groups = new List<object>();
            int gi = 0;   // gi = level group (1 = terluar)
            foreach (Group g in rd.DataDefinition.Groups)
            {
                gi++;
                var gd = J.Obj();
                gd["level"] = gi;
                gd["field"] = g.ConditionField.FormulaName;
                gd["sections"] = "GroupHeader" + gi + " / GroupFooter" + gi;
                groups.Add(gd);
            }
            r["groups"] = groups;

            var sorts = new List<object>();
            foreach (SortField s in rd.DataDefinition.SortFields)
            {
                var sd = J.Obj();
                sd["field"] = s.Field.FormulaName;
                sd["direction"] = s.SortDirection.ToString();
                sd["type"] = s.SortType.ToString();
                sorts.Add(sd);
            }
            r["sorts"] = sorts;
            r["recordSelection"] = rd.RecordSelectionFormula;
            Safe(r, "groupSelection", () => rd.DataDefinition.GroupSelectionFormula);

            // ---- areas / sections / objects (nama kanonik sama dengan yang dipakai modify_report)
            var secs = new List<object>();
            foreach (var kv in CanonicalSections(rd))   // kv.Key = nama kanonik, kv.Value = Section engine
            {
                var s = kv.Value;
                var sd = J.Obj();
                sd["section"] = kv.Key;
                sd["name"] = s.Name;
                sd["heightTwips"] = s.Height;
                Safe(sd, "suppress", () => s.SectionFormat.EnableSuppress);
                var objs = new List<object>();
                foreach (ReportObject o in s.ReportObjects) objs.Add(DescribeObject(o));
                sd["objects"] = objs;
                secs.Add(sd);
            }
            r["sections"] = secs;

            // Nama subreport. Bila gagal dibaca, pesan error disimpan di "subreports".
            Safe(r, "subreports", () =>
            {
                var subs = new List<object>();
                foreach (ReportDocument sr in rd.Subreports) subs.Add(sr.Name);
                return subs;
            });
            return r;
        }

        /// <summary>Ringkasan satu objek: nama, jenis, posisi (twips), suppress, sumber data/teks, dan font.</summary>
        static Dictionary<string, object> DescribeObject(ReportObject o)
        {
            var d = J.Obj();
            d["name"] = o.Name;
            d["kind"] = o.Kind.ToString();
            d["left"] = o.Left; d["top"] = o.Top; d["width"] = o.Width; d["height"] = o.Height;
            Safe(d, "suppress", () => o.ObjectFormat.EnableSuppress);
            var fo = o as FieldObject;   // fo = objek field (null bila bukan field)
            if (fo != null)
            {
                Safe(d, "dataSource", () => fo.DataSource.FormulaName);
                Safe(d, "font", () => fo.Font.Name + " " + fo.Font.SizeInPoints.ToString(CultureInfo.InvariantCulture) + (fo.Font.Bold ? " bold" : ""));
            }
            var to = o as TextObject;    // to = objek teks
            if (to != null)
            {
                Safe(d, "text", () => to.Text);
                Safe(d, "font", () => to.Font.Name + " " + to.Font.SizeInPoints.ToString(CultureInfo.InvariantCulture) + (to.Font.Bold ? " bold" : ""));
            }
            var so = o as SubreportObject;   // so = objek subreport
            if (so != null) Safe(d, "subreport", () => so.SubreportName);
            return d;
        }

        /// <summary>
        /// Peta nama kanonik -> Section engine. Group footer disusun ulang sehingga
        /// GroupFooter1 = footer group terluar (urutan area: GH1, GH2, D, GF2, GF1).
        /// Area dengan lebih dari satu section diberi akhiran ":2", ":3".
        /// </summary>
        internal static List<KeyValuePair<string, Section>> CanonicalSections(ReportDocument rd)
        {
            var result = new List<KeyValuePair<string, Section>>();
            var areas = rd.ReportDefinition.Areas.Cast<Area>().ToList();
            int gfTotal = areas.Count(a => a.Kind == AreaSectionKind.GroupFooter);   // jumlah group footer
            int gh = 0, gf = 0;   // penghitung group header / group footer yang sudah dilewati
            foreach (var a in areas)
            {
                string baseName;
                switch (a.Kind)
                {
                    case AreaSectionKind.ReportHeader: baseName = "ReportHeader"; break;
                    case AreaSectionKind.PageHeader: baseName = "PageHeader"; break;
                    case AreaSectionKind.GroupHeader: baseName = "GroupHeader" + (++gh); break;
                    case AreaSectionKind.Detail: baseName = "Details"; break;
                    case AreaSectionKind.GroupFooter: baseName = "GroupFooter" + (gfTotal - gf++); break;   // footer pertama = group terdalam
                    case AreaSectionKind.PageFooter: baseName = "PageFooter"; break;
                    case AreaSectionKind.ReportFooter: baseName = "ReportFooter"; break;
                    default: baseName = a.Kind.ToString(); break;
                }
                int i = 0;   // nomor section di dalam area
                foreach (Section s in a.Sections)
                {
                    i++;
                    result.Add(new KeyValuePair<string, Section>(i == 1 ? baseName : baseName + ":" + i, s));
                }
            }
            return result;
        }

        /// <summary>d[key] = f(); bila f gagal, isi dengan "&lt;n/a: pesan&gt;" agar satu bagian rusak tidak menggagalkan Inspect.</summary>
        static void Safe(Dictionary<string, object> d, string key, Func<object> f)
        {
            try { d[key] = f(); }
            catch (Exception ex) { d[key] = "<n/a: " + McpServer.Unwrap(ex).Message + ">"; }
        }

        // ================================================================ Export
        /// <summary>
        /// Jalankan report ke database lalu export. Hasil: path, ukuran, jumlah halaman, dan textPreview.
        /// format sudah divalidasi ToolHandlers; logon opsional {dsn, user, password}.
        /// </summary>
        public Dictionary<string, object> Export(string rptPath, string format, string outPath,
            Dictionary<string, object> parameters, Dictionary<string, object> logon, int previewChars)
        {
            var res = J.Obj();
            var warnings = new List<string>();
            var rd = new ReportDocument();
            try
            {
                rd.Load(rptPath, OpenReportMethod.OpenReportByTempCopy);
                if (logon != null && logon.Has("dsn")) ApplyLogon(rd, logon.Str("dsn"), logon.Str("user"), logon.Str("password"));

                var missing = SetParameters(rd, parameters ?? J.Obj(), warnings);
                if (missing.Count > 0)
                {
                    res["success"] = false;
                    res["error"] = "Parameter belum diisi: " + string.Join(", ", missing);
                    if (warnings.Count > 0) res["warnings"] = warnings;   // mis. nama parameter salah ketik
                    return res;
                }

                ExportFormatType fmt;
                try { fmt = (ExportFormatType)Enum.Parse(typeof(ExportFormatType), ToolHandlers.ExportFormats[format].CrystalType); }
                catch { throw new NotSupportedException("Format " + format + " tidak tersedia di runtime Crystal ini."); }

                if (File.Exists(outPath)) File.Delete(outPath);   // export selalu menimpa file hasil sebelumnya
                rd.ExportToDisk(fmt, outPath);
                res["success"] = true;
                res["output"] = outPath;
                res["sizeKB"] = Math.Round(new FileInfo(outPath).Length / 1024.0, 1);
                try { res["pages"] = rd.FormatEngine.GetLastPageNumber(new ReportPageRequestContext()); }
                catch (Exception ex) { warnings.Add("Jumlah halaman tidak terbaca: " + ex.Message); }

                string preview = previewChars > 0 ? TextPreview(rd, format, outPath, previewChars, warnings) : null;
                if (preview != null) res["textPreview"] = preview;
            }
            catch (Exception ex)
            {
                res["success"] = false;
                res["error"] = McpServer.Unwrap(ex).GetType().Name + ": " + McpServer.Unwrap(ex).Message;
                res["hint"] = "Logon failed -> cek DSN & bitness (server_info). Missing parameter -> isi 'parameters'. " +
                              "Error formula -> inspect_report lalu perbaiki dengan modify_report set_formula.";
            }
            finally { Close(rd); }
            if (warnings.Count > 0) res["warnings"] = warnings;
            return res;
        }

        /// <summary>
        /// Teks hasil render (maks maxChars) agar agen bisa memeriksa isi tanpa membuka PDF.
        /// Format selain text di-export ulang ke file .txt sementara yang selalu dihapus. Null bila gagal.
        /// </summary>
        static string TextPreview(ReportDocument rd, string format, string outPath, int maxChars, List<string> warnings)
        {
            bool isText = format == "text";
            string txtPath = isText ? outPath : Path.Combine(Path.GetTempPath(), "crmcp_" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                if (!isText) rd.ExportToDisk(ExportFormatType.Text, txtPath);
                var text = File.ReadAllText(txtPath);
                return text.Length > maxChars ? text.Substring(0, maxChars) + "\n...[dipotong]" : text;
            }
            catch (Exception ex)
            {
                warnings.Add("Preview teks gagal: " + McpServer.Unwrap(ex).Message);
                return null;
            }
            finally
            {
                if (!isText) try { File.Delete(txtPath); } catch { }   // file sementara tidak boleh tertinggal
            }
        }

        /// <summary>Arahkan semua tabel (report utama + subreport) ke DSN lain, dengan user/password opsional.</summary>
        internal static void ApplyLogon(ReportDocument rd, string dsn, string user, string password)
        {
            Action<ReportDocument> apply = doc =>
            {
                foreach (Table t in doc.Database.Tables)
                {
                    var li = t.LogOnInfo;   // li = info logon tabel
                    li.ConnectionInfo.ServerName = dsn;   // untuk ODBC, ServerName = nama DSN
                    if (!string.IsNullOrEmpty(user)) li.ConnectionInfo.UserID = user;
                    if (!string.IsNullOrEmpty(password)) li.ConnectionInfo.Password = password;
                    t.ApplyLogOnInfo(li);
                }
            };
            apply(rd);
            foreach (ReportDocument sr in rd.Subreports) apply(sr);
        }

        /// <summary>
        /// Isi parameter report utama dari values (nama tidak peka huruf besar/kecil).
        /// Mengembalikan parameter wajib yang belum diisi; nama di values yang tidak ada di report dicatat ke warnings.
        /// </summary>
        static List<string> SetParameters(ReportDocument rd, Dictionary<string, object> values, List<string> warnings)
        {
            var missing = new List<string>();
            // byName = salinan values tanpa beda huruf: agen sering menulis "deliveryno" untuk {?DeliveryNo}
            var byName = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in values) byName[kv.Key] = kv.Value;
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // parameter report utama yang ada
            foreach (ParameterFieldDefinition p in rd.DataDefinition.ParameterFields)
            {
                if (!string.IsNullOrEmpty(p.ReportName)) continue; // parameter subreport (biasanya linked)
                if (p.ParameterType != ParameterType.ReportParameter) continue;
                known.Add(p.Name);
                object v;
                if (!byName.TryGetValue(p.Name, out v))
                {
                    if (!p.HasCurrentValue) missing.Add(p.Name + " (" + p.ParameterValueKind + ")");
                    continue;
                }
                var pvs = new ParameterValues();   // pvs = nilai parameter (bisa lebih dari satu untuk multi-value)
                var arr = v as List<object>;
                foreach (var item in arr ?? new List<object> { v })
                {
                    var dv = new ParameterDiscreteValue();
                    dv.Value = ConvertParam(item, p.ParameterValueKind);
                    pvs.Add(dv);
                }
                p.ApplyCurrentValues(pvs);
            }
            foreach (var k in byName.Keys)
                if (!known.Contains(k)) warnings.Add("Parameter '" + k + "' tidak ada di report utama; diabaikan. Lihat nama parameter dengan inspect_report.");
            return missing;
        }

        /// <summary>Ubah nilai JSON ke tipe .NET yang diminta parameter (decimal, bool, DateTime, string).</summary>
        static object ConvertParam(object v, ParameterValueKind kind)
        {
            if (v == null) return null;
            var ci = CultureInfo.InvariantCulture;   // tanggal "yyyy-MM-dd", desimal pakai titik
            switch (kind)
            {
                case ParameterValueKind.NumberParameter:
                case ParameterValueKind.CurrencyParameter:
                    return Convert.ToDecimal(v, ci);
                case ParameterValueKind.BooleanParameter:
                    return v is bool ? v : (object)Convert.ToBoolean(v, ci);
                case ParameterValueKind.DateParameter:
                case ParameterValueKind.DateTimeParameter:
                case ParameterValueKind.TimeParameter:
                    return v is DateTime ? v : (object)DateTime.Parse(Convert.ToString(v, ci), ci, DateTimeStyles.AssumeLocal);
                default:
                    return Convert.ToString(v, ci);
            }
        }

        /// <summary>Tutup dan bebaskan ReportDocument; error saat menutup diabaikan.</summary>
        internal static void Close(ReportDocument rd)
        {
            try { rd.Close(); } catch { }
            try { rd.Dispose(); } catch { }
        }

        // ================================================================ Apply
        /// <summary>Jalankan operasi create/modify lewat RasBuilder.</summary>
        public Dictionary<string, object> Apply(string basePath, string outPath, List<ReportOp> ops, bool continueOnError)
        {
            return new RasBuilder().Apply(basePath, outPath, ops, continueOnError);
        }
    }
}
