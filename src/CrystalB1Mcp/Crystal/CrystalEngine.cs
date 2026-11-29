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
    public class CrystalEngine : IReportEngine
    {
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

        internal static Dictionary<string, object> Describe(ReportDocument rd, string path, bool formulaText, bool fields)
        {
            var r = J.Obj();
            r["path"] = path;
            var si = J.Obj();
            si["title"] = rd.SummaryInfo.ReportTitle;
            si["author"] = rd.SummaryInfo.ReportAuthor;
            si["comments"] = rd.SummaryInfo.ReportComments;
            r["summaryInfo"] = si;

            var po = J.Obj();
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
                    var ci = t.LogOnInfo.ConnectionInfo;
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

            var links = new List<object>();
            Safe(r, "_links", () =>
            {
                foreach (TableLink l in rd.Database.Links)
                {
                    var ld = J.Obj();
                    ld["from"] = l.SourceTable.Name + "." + string.Join(",", l.SourceFields.Cast<DatabaseFieldDefinition>().Select(x => x.Name));
                    ld["to"] = l.DestinationTable.Name + "." + string.Join(",", l.DestinationFields.Cast<DatabaseFieldDefinition>().Select(x => x.Name));
                    ld["join"] = l.JoinType.ToString();
                    links.Add(ld);
                }
                return null;
            });
            r.Remove("_links");
            r["links"] = links;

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
                pd["reportName"] = p.ReportName;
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
            int gi = 0;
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
            foreach (var kv in CanonicalSections(rd))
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

            var subs = new List<object>();
            Safe(r, "_subs", () =>
            {
                foreach (ReportDocument sr in rd.Subreports) subs.Add(sr.Name);
                return null;
            });
            r.Remove("_subs");
            r["subreports"] = subs;
            return r;
        }

        static Dictionary<string, object> DescribeObject(ReportObject o)
        {
            var d = J.Obj();
            d["name"] = o.Name;
            d["kind"] = o.Kind.ToString();
            d["left"] = o.Left; d["top"] = o.Top; d["width"] = o.Width; d["height"] = o.Height;
            Safe(d, "suppress", () => o.ObjectFormat.EnableSuppress);
            var fo = o as FieldObject;
            if (fo != null)
            {
                Safe(d, "dataSource", () => fo.DataSource.FormulaName);
                Safe(d, "font", () => fo.Font.Name + " " + fo.Font.SizeInPoints.ToString(CultureInfo.InvariantCulture) + (fo.Font.Bold ? " bold" : ""));
            }
            var to = o as TextObject;
            if (to != null)
            {
                Safe(d, "text", () => to.Text);
                Safe(d, "font", () => to.Font.Name + " " + to.Font.SizeInPoints.ToString(CultureInfo.InvariantCulture) + (to.Font.Bold ? " bold" : ""));
            }
            var so = o as SubreportObject;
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
            int gfTotal = areas.Count(a => a.Kind == AreaSectionKind.GroupFooter);
            int gh = 0, gf = 0;
            foreach (var a in areas)
            {
                string baseName;
                switch (a.Kind)
                {
                    case AreaSectionKind.ReportHeader: baseName = "ReportHeader"; break;
                    case AreaSectionKind.PageHeader: baseName = "PageHeader"; break;
                    case AreaSectionKind.GroupHeader: baseName = "GroupHeader" + (++gh); break;
                    case AreaSectionKind.Detail: baseName = "Details"; break;
                    case AreaSectionKind.GroupFooter: baseName = "GroupFooter" + (gfTotal - gf++); break;
                    case AreaSectionKind.PageFooter: baseName = "PageFooter"; break;
                    case AreaSectionKind.ReportFooter: baseName = "ReportFooter"; break;
                    default: baseName = a.Kind.ToString(); break;
                }
                int i = 0;
                foreach (Section s in a.Sections)
                {
                    i++;
                    result.Add(new KeyValuePair<string, Section>(i == 1 ? baseName : baseName + ":" + i, s));
                }
            }
            return result;
        }

        static void Safe(Dictionary<string, object> d, string key, Func<object> f)
        {
            try { d[key] = f(); }
            catch (Exception ex) { d[key] = "<n/a: " + McpServer.Unwrap(ex).Message + ">"; }
        }

        // ================================================================ Export
        static readonly Dictionary<string, string> FormatMap = new Dictionary<string, string>
        {
            { "pdf", "PortableDocFormat" }, { "text", "Text" }, { "csv", "CharacterSeparatedValues" },
            { "xls", "Excel" }, { "xlsx", "ExcelWorkbook" }, { "doc", "WordForWindows" }, { "rtf", "RichText" }
        };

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

                var missing = SetParameters(rd, parameters ?? J.Obj());
                if (missing.Count > 0)
                {
                    res["success"] = false;
                    res["error"] = "Parameter belum diisi: " + string.Join(", ", missing);
                    return res;
                }

                ExportFormatType fmt;
                try { fmt = (ExportFormatType)Enum.Parse(typeof(ExportFormatType), FormatMap[format]); }
                catch { throw new NotSupportedException("Format " + format + " tidak tersedia di runtime Crystal ini."); }

                if (File.Exists(outPath)) File.Delete(outPath);
                rd.ExportToDisk(fmt, outPath);
                res["success"] = true;
                res["output"] = outPath;
                res["sizeKB"] = Math.Round(new FileInfo(outPath).Length / 1024.0, 1);
                try { res["pages"] = rd.FormatEngine.GetLastPageNumber(new ReportPageRequestContext()); }
                catch (Exception ex) { warnings.Add("Jumlah halaman tidak terbaca: " + ex.Message); }

                if (previewChars > 0)
                {
                    try
                    {
                        string txtPath = format == "text" ? outPath : Path.Combine(Path.GetTempPath(), "crmcp_" + Guid.NewGuid().ToString("N") + ".txt");
                        if (format != "text") rd.ExportToDisk(ExportFormatType.Text, txtPath);
                        var text = File.ReadAllText(txtPath);
                        if (format != "text") File.Delete(txtPath);
                        res["textPreview"] = text.Length > previewChars ? text.Substring(0, previewChars) + "\n...[dipotong]" : text;
                    }
                    catch (Exception ex) { warnings.Add("Preview teks gagal: " + McpServer.Unwrap(ex).Message); }
                }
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

        internal static void ApplyLogon(ReportDocument rd, string dsn, string user, string password)
        {
            Action<ReportDocument> apply = doc =>
            {
                foreach (Table t in doc.Database.Tables)
                {
                    var li = t.LogOnInfo;
                    li.ConnectionInfo.ServerName = dsn;
                    if (!string.IsNullOrEmpty(user)) li.ConnectionInfo.UserID = user;
                    if (!string.IsNullOrEmpty(password)) li.ConnectionInfo.Password = password;
                    t.ApplyLogOnInfo(li);
                }
            };
            apply(rd);
            foreach (ReportDocument sr in rd.Subreports) apply(sr);
        }

        static List<string> SetParameters(ReportDocument rd, Dictionary<string, object> values)
        {
            var missing = new List<string>();
            foreach (ParameterFieldDefinition p in rd.DataDefinition.ParameterFields)
            {
                if (!string.IsNullOrEmpty(p.ReportName)) continue; // parameter subreport (biasanya linked)
                if (p.ParameterType != ParameterType.ReportParameter) continue;
                object v;
                if (!values.TryGetValue(p.Name, out v))
                {
                    if (!p.HasCurrentValue) missing.Add(p.Name + " (" + p.ParameterValueKind + ")");
                    continue;
                }
                var pvs = new ParameterValues();
                var arr = v as List<object>;
                foreach (var item in arr ?? new List<object> { v })
                {
                    var dv = new ParameterDiscreteValue();
                    dv.Value = ConvertParam(item, p.ParameterValueKind);
                    pvs.Add(dv);
                }
                p.ApplyCurrentValues(pvs);
            }
            return missing;
        }

        static object ConvertParam(object v, ParameterValueKind kind)
        {
            if (v == null) return null;
            var ci = CultureInfo.InvariantCulture;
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

        internal static void Close(ReportDocument rd)
        {
            try { rd.Close(); } catch { }
            try { rd.Dispose(); } catch { }
        }

        // ================================================================ Apply
        public Dictionary<string, object> Apply(string basePath, string outPath, List<ReportOp> ops, bool continueOnError)
        {
            return new RasBuilder().Apply(basePath, outPath, ops, continueOnError);
        }
    }
}
