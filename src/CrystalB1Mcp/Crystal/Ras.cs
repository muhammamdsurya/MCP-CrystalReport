// =====================================================================
// Ras.cs - Helper late-binding untuk Report Application Server (RAS)
// in-process milik SAP Crystal Reports for Visual Studio.
//
// Kenapa late-binding: nama tipe/enum RAS sedikit berbeda antar service pack.
// Dengan lookup berdasarkan nama, kompilasi tidak bergantung pada versi RAS
// dan kegagalan muncul sebagai pesan jelas per operasi (bukan crash).
// Dibuat: 2026-11-29
// =====================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CrystalDecisions.CrystalReports.Engine;

namespace CrystalB1Mcp.Crystal
{
    internal static class Ras
    {
        static readonly string[] AssemblyNames =
        {
            "CrystalDecisions.ReportAppServer.DataDefModel",
            "CrystalDecisions.ReportAppServer.ReportDefModel",
            "CrystalDecisions.ReportAppServer.Controllers",
            "CrystalDecisions.ReportAppServer.ClientDoc",
            "CrystalDecisions.ReportAppServer.CommonObjectModel",
            "CrystalDecisions.ReportAppServer.CommLayer",
            "CrystalDecisions.ReportAppServer.CommonControls",
        };

        static List<Assembly> _asms;
        static readonly Dictionary<string, Type> _cache = new Dictionary<string, Type>(StringComparer.Ordinal);

        public static List<Assembly> Assemblies
        {
            get
            {
                if (_asms != null) return _asms;
                var list = new List<Assembly>();
                var eng = typeof(ReportDocument).Assembly.GetName();
                foreach (var n in AssemblyNames)
                {
                    Assembly a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == n);
                    if (a == null)
                    {
                        try
                        {
                            var an = new AssemblyName(n) { Version = eng.Version, CultureInfo = System.Globalization.CultureInfo.InvariantCulture };
                            an.SetPublicKeyToken(eng.GetPublicKeyToken());
                            a = Assembly.Load(an);
                        }
                        catch
                        {
#pragma warning disable 618
                            try { a = Assembly.LoadWithPartialName(n); } catch { a = null; }
#pragma warning restore 618
                        }
                    }
                    if (a != null) list.Add(a);
                }
                _asms = list;
                return _asms;
            }
        }

        /// <summary>Cari tipe RAS berdasarkan nama sederhana ("Table", "FieldObject", "CrSortDirectionEnum").</summary>
        public static Type FindType(string simpleName)
        {
            Type t;
            if (_cache.TryGetValue(simpleName, out t)) return t;
            foreach (var a in Assemblies)
            {
                Type[] types;
                try { types = a.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(x => x != null).ToArray(); }

                // Utamakan coclass "XxxClass", lalu tipe bernama persis.
                t = types.FirstOrDefault(x => x.Name == simpleName + "Class" && x.IsClass && !x.IsAbstract)
                    ?? types.FirstOrDefault(x => x.Name == simpleName);
                if (t != null) break;
            }
            if (t != null && t.IsInterface)
            {
                var co = t.GetCustomAttributes(typeof(System.Runtime.InteropServices.CoClassAttribute), false)
                          .Cast<System.Runtime.InteropServices.CoClassAttribute>().FirstOrDefault();
                if (co != null) t = co.CoClass;
            }
            if (t == null)
                throw new TypeLoadException("Tipe RAS '" + simpleName + "' tidak ditemukan di assembly: " +
                    string.Join(", ", Assemblies.Select(x => x.GetName().Name + " " + x.GetName().Version)));
            _cache[simpleName] = t;
            return t;
        }

        public static dynamic New(string simpleName)
        {
            return Activator.CreateInstance(FindType(simpleName));
        }

        /// <summary>Ambil nilai enum RAS berdasarkan nama enum + nama member (case-insensitive).</summary>
        public static object Enum(string enumName, params string[] memberCandidates)
        {
            var t = FindType(enumName);
            if (!t.IsEnum) throw new TypeLoadException(enumName + " bukan enum.");
            foreach (var m in memberCandidates)
            {
                var hit = System.Enum.GetNames(t).FirstOrDefault(n => string.Equals(n, m, StringComparison.OrdinalIgnoreCase));
                if (hit != null) return System.Enum.Parse(t, hit);
            }
            throw new ArgumentException("Member enum " + enumName + " tidak ditemukan (" + string.Join("/", memberCandidates) +
                "). Tersedia: " + string.Join(", ", System.Enum.GetNames(t)));
        }

        /// <summary>Set property dengan konversi tipe otomatis (reflection, fallback IDispatch).</summary>
        public static void Set(object target, string prop, object value)
        {
            if (target == null) throw new ArgumentNullException("target", "Objek null saat set " + prop);
            var p = target.GetType().GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
            if (p != null && p.CanWrite)
            {
                p.SetValue(target, Convert(value, p.PropertyType), null);
                return;
            }
            target.GetType().InvokeMember(prop, BindingFlags.SetProperty, null, target, new[] { value });
        }

        public static object Get(object target, string prop)
        {
            var p = target.GetType().GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
            if (p != null) return p.GetValue(target, null);
            return target.GetType().InvokeMember(prop, BindingFlags.GetProperty, null, target, null);
        }

        static object Convert(object value, Type to)
        {
            if (value == null) return null;
            if (to.IsInstanceOfType(value)) return value;
            if (to.IsEnum)
            {
                if (value is string) return System.Enum.Parse(to, (string)value, true);
                return System.Enum.ToObject(to, System.Convert.ToInt64(value));
            }
            var u = Nullable.GetUnderlyingType(to) ?? to;
            if (value is IConvertible && typeof(IConvertible).IsAssignableFrom(u))
                return System.Convert.ChangeType(value, u, System.Globalization.CultureInfo.InvariantCulture);
            return value;
        }

        /// <summary>Jalankan strategi satu per satu sampai ada yang berhasil; lempar gabungan error bila semua gagal.</summary>
        public static int Try(string label, params Action[] strategies)
        {
            var errs = new List<string>();
            for (int i = 0; i < strategies.Length; i++)
            {
                try { strategies[i](); return i; }
                catch (Exception ex) { errs.Add("cara" + (i + 1) + ": " + Core.McpServer.Unwrap(ex).Message); }
            }
            throw new InvalidOperationException(label + " gagal -> " + string.Join(" | ", errs));
        }

        /// <summary>Seperti Try tapi kegagalan hanya dicatat sebagai warning.</summary>
        public static void Best(List<string> warnings, string label, params Action[] strategies)
        {
            try { Try(label, strategies); }
            catch (Exception ex) { warnings.Add(ex.Message); }
        }

        public static int Count(dynamic coll)
        {
            if (coll == null) return 0;
            return (int)coll.Count;
        }

        public static IEnumerable<dynamic> Items(dynamic coll)
        {
            int n = Count(coll);
            for (int i = 0; i < n; i++) yield return coll[i];
        }

        /// <summary>Versi bertipe statis dari Items: panggil dengan (object)koleksi agar LINQ bisa dipakai.</summary>
        public static List<dynamic> List(object coll)
        {
            var l = new List<dynamic>();
            if (coll == null) return l;
            dynamic d = coll;
            int n = (int)d.Count;
            for (int i = 0; i < n; i++) l.Add(d[i]);
            return l;
        }

        /// <summary>"#RRGGBB" -> COLORREF (0x00BBGGRR) yang dipakai Crystal.</summary>
        public static uint ColorRef(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return 0;
            var h = hex.Trim().TrimStart('#');
            if (h.Length != 6) throw new FormatException("Warna harus #RRGGBB: " + hex);
            uint rgb = System.Convert.ToUInt32(h, 16);
            uint r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF;
            return (b << 16) | (g << 8) | r;
        }
    }
}
