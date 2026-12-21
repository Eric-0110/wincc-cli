using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Core
{
    /// <summary>Simplified -> Traditional Chinese for displayed object texts. Object names, file names and scripts are identifiers and are not touched.</summary>
    public static class ZhHant
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int LCMapStringEx(string locale, uint flags, string src, int srcLen, StringBuilder dest, int destLen, IntPtr ver, IntPtr res, IntPtr param);
        const uint LCMAP_TRADITIONAL_CHINESE = 0x04000000;
        static readonly Regex Cjk = new Regex("[\u3400-\u9FFF]");

        public static string Convert(string s, IList<string[]> replace)
        {
            if (string.IsNullOrEmpty(s)) return s;
            foreach (var r in replace) s = s.Replace(r[0], r[1]);   // words the character mapping gets wrong (后 -> 後, 松开 -> 鬆開)
            var sb = new StringBuilder(s.Length * 2 + 4);
            int n = LCMapStringEx("zh-CN", LCMAP_TRADITIONAL_CHINESE, s, s.Length, sb, sb.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (n == 0) throw new InvalidOperationException("LCMapStringEx failed " + Marshal.GetLastWin32Error());
            return sb.ToString(0, n);
        }

        /// <summary>mode plan | apply | verify. Returns problems; fills data with per-picture counts and (plan) the distinct changes.</summary>
        public static List<string> Run(string mode, string configPath, string only, string backupDir, Dictionary<string, object> data)
        {
            var cfg = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(configPath));
            int lang = System.Convert.ToInt32(cfg["language"]);
            var pictures = ((ArrayList)cfg["pictures"]).Cast<object>().Select(x => x.ToString()).ToList();
            var replace = cfg.ContainsKey("replace") ? ((ArrayList)cfg["replace"]).Cast<ArrayList>().Select(p => new[] { p[0].ToString(), p[1].ToString() }).ToList() : new List<string[]>();
            var problems = new List<string>();
            var mapping = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var stats = new List<object>();
            Application app = Backend.Designer();
            foreach (string pic in pictures.Where(p => only == null || string.Equals(p, only, StringComparison.OrdinalIgnoreCase)))
            {
                if (mode == "apply")
                    File.Copy(Path.Combine(Backend.Settings.GracsDir, pic), Path.Combine(backupDir, Path.GetFileNameWithoutExtension(pic) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".Pdl"), false);
                bool here;
                Document d = Backend.Open(app, pic, mode == "apply", out here);
                try
                {
                    if (!here && d.Modified && mode == "apply") Console.WriteLine(pic + ": had unsaved edits in the Designer; they are saved too");
                    int texts = 0, changed = 0;
                    foreach (HMIObject o in d.HMIObjects)
                    {
                        if (o.Type == "HMIGroup") continue;
                        IEnumerable ld = null;
                        try { ld = o.GetType().InvokeMember("LDTexts", BindingFlags.GetProperty, null, o, null) as IEnumerable; } catch (TargetInvocationException) { } catch (COMException) { } catch (MissingMethodException) { }
                        if (ld == null) continue;
                        foreach (HMILanguageText t in ld)
                        {
                            if (t.LanguageID != lang) continue;
                            string old = t.DisplayName ?? "";
                            if (!Cjk.IsMatch(old)) continue;
                            texts++;
                            string neu = Convert(old, replace);
                            if (neu == old) continue;
                            string name = System.Convert.ToString(o.ObjectName.value);
                            if (mode == "verify") { problems.Add(pic + ": " + name + " still simplified: " + old); continue; }
                            mapping[old] = neu;
                            changed++;
                            if (mode == "apply") { t.DisplayName = neu; if (t.DisplayName != neu) problems.Add(pic + ": " + name + " write failed"); }
                        }
                    }
                    if (mode == "apply" && changed > 0) { d.Selection.DeselectAll(); d.Save(); }
                    Console.WriteLine(pic + ": CJK texts " + texts + ", " + (mode == "verify" ? "left" : mode == "apply" ? "changed" : "to change") + " " + (mode == "verify" ? problems.Count(p => p.StartsWith(pic + ":")) : changed));
                    stats.Add(new Dictionary<string, object> { { "picture", pic }, { "cjk_texts", texts }, { "changed", mode == "verify" ? 0 : changed } });
                }
                finally { if (here) d.Close(); }
            }
            data["language"] = lang;
            data["pictures"] = stats;
            if (mode == "plan") data["changes"] = mapping.Select(kv => (object)new Dictionary<string, object> { { "from", kv.Key }, { "to", kv.Value } }).ToList();
            return problems;
        }
    }
}
