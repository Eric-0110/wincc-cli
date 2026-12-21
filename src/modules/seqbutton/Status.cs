using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.SeqButton
{
    /// <summary>
    /// Status callouts (e.g. 閘門狀態 打開/關閉). The design objects sit inside groups, which Runtime scripts cannot address
    /// reliably, so top-level copies Sts_&lt;id&gt;_Txt/_Dot/_Halo are generated on the same spot and the originals are hidden.
    /// </summary>
    public static class Status
    {
        static IEnumerable<string[]> Parts(StatusSpec s)
        {
            if (s.Halo != null) yield return new[] { s.Halo, s.HaloName };
            yield return new[] { s.Dot, s.DotName };
            yield return new[] { s.Text, s.TextName };
        }

        public static int Remove(Designer d)
        {
            int n = 0;
            foreach (var s in Spec.Statuses) foreach (var p in Parts(s)) if (d.Delete(p[1])) n++;
            return n;
        }

        /// <summary>Copy of a design object with all its properties (position, colours, font, transparency ...).</summary>
        static void Copy(Designer d, string source, string name)
        {
            HMIObject src = d.Get(source);
            HMIObject o = d.Doc.HMIObjects.AddHMIObject(name, src.Type);
            foreach (HMIProperty p in src.Properties)
            {
                if (p.Name == "ObjectName") continue;
                try { object v = p.value; Designer.TrySet(o, p.Name, v); }
                catch (COMException) { }
                catch (FormatException) { }
                catch (OverflowException) { }
            }
            Designer.Set(o, "Visible", true);
            Designer.Set(src, "Visible", false);
        }

        public static void Create(Designer d)
        {
            foreach (var s in Spec.Statuses)
            {
                foreach (var p in Parts(s)) Copy(d, p[0], p[1]);
                Console.WriteLine("  status " + s.Id + ": " + s.TextName + " (" + Designer.Value(d.Get(s.TextName), "Text") + "), states " + string.Join("/", s.States.Keys));
            }
        }

        static string Q(string s) { return "\"" + s.Replace("\"", "\"\"") + "\""; }

        /// <summary>VBS for the clock's "sequence finished" branch: Select Case on the button name.</summary>
        public static string DoneCases()
        {
            var buttons = Spec.Buttons.Where(b => b.OnDone.Count > 0).ToList();
            if (buttons.Count == 0) return "";
            var s = new StringBuilder();
            s.Append("      Select Case e(0)\r\n");
            foreach (var b in buttons)
            {
                s.Append("      Case ").Append(Q(b.Name)).Append("\r\n");
                foreach (var kv in b.OnDone)
                {
                    var st = Spec.Statuses.First(x => x.Id == kv.Key);
                    string[] v = st.States[kv.Value];
                    s.Append("        ScreenItems(").Append(Q(st.TextName)).Append(").Text = ").Append(Q(v[0])).Append("\r\n");
                    s.Append("        ScreenItems(").Append(Q(st.TextName)).Append(").ForeColor = ").Append(v[1]).Append("\r\n");
                    s.Append("        ScreenItems(").Append(Q(st.DotName)).Append(").BackColor = ").Append(v[2]).Append("\r\n");
                    if (st.Halo != null) s.Append("        ScreenItems(").Append(Q(st.HaloName)).Append(").BackColor = ").Append(v[2]).Append("\r\n");
                }
            }
            s.Append("      End Select\r\n");
            return s.ToString();
        }

        /// <summary>Read-only: copies exist and are visible, design originals are hidden.</summary>
        public static List<string> Check(Designer d)
        {
            var bad = new List<string>();
            foreach (var s in Spec.Statuses)
                foreach (var p in Parts(s))
                {
                    HMIObject copy = d.Find(p[1]), src = d.Find(p[0]);
                    if (copy == null) bad.Add(p[1] + " missing");
                    else if (!Convert.ToBoolean(Designer.Value(copy, "Visible"))) bad.Add(p[1] + " hidden");
                    if (src != null && Convert.ToBoolean(Designer.Value(src, "Visible"))) bad.Add(p[0] + " (design original) still visible");
                }
            return bad;
        }
    }
}
