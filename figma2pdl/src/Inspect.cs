using System;
using System.Runtime.InteropServices;
using System.Text;
using GRAFEXELib;

namespace Figma2Pdl
{
    /// <summary>Read-only inspection of a saved picture: scripted objects, stored VBS and compile state.</summary>
    public static class Inspect
    {
        public static string Scripts(string pdl, string namePrefix, bool fullSource)
        {
            var sb = new StringBuilder();
            using (var s = new WinccSession(null, true))
            {
                Document d = s.App.Documents.Open(pdl, HMIOpenDocumentType.hmiOpenDocumentTypeInvisible);
                try
                {
                    int total = 0, scripts = 0, compiled = 0;
                    foreach (HMIObject o in d.HMIObjects)
                    {
                        total++;
                        string n = Convert.ToString(o.ObjectName.value);
                        bool listed = string.IsNullOrEmpty(namePrefix) || n.StartsWith(namePrefix, StringComparison.Ordinal);
                        var line = new StringBuilder();
                        line.Append(n.PadRight(22)).Append(' ').Append(o.Type.PadRight(18)).Append(" visible=").Append(Props.Get(o, "Visible"));
                        if (o.Type == "HMIPictureWindow") line.Append(" PictureName=").Append(Props.Get(o, "PictureName")).Append(" at ").Append(o.Left.value).Append(',').Append(o.Top.value).Append(' ').Append(o.Width.value).Append('x').Append(o.Height.value);
                        var detail = new StringBuilder();
                        foreach (HMIEvent e in o.Events)
                        {
                            if (e.Actions == null || e.Actions.Count == 0) continue;
                            foreach (HMIActionDynamic a in e.Actions)
                            {
                                var si = a as IHMIScriptInfo; if (si == null) continue;
                                scripts++; if (si.Compiled) compiled++;
                                detail.Append("    ").Append(e.EventName).Append(" VBS compiled=").Append(si.Compiled).Append(", ").Append(si.SourceCode.Split('\n').Length).Append(" lines\r\n");
                                if (fullSource) detail.Append(Indent(si.SourceCode));
                            }
                        }
                        foreach (HMIProperty p in o.Properties)
                        {
                            object dyn = null;
                            try { dyn = p.Dynamic; } catch (COMException) { }
                            var si = dyn as IHMIScriptInfo; if (si == null) continue;
                            scripts++; if (si.Compiled) compiled++;
                            detail.Append("    ").Append(p.Name).Append(" dynamic compiled=").Append(si.Compiled).Append(", trigger ").Append(si.Trigger.Type).Append('/').Append(si.Trigger.CycleType).Append(": ").Append(si.SourceCode.Replace("\r", "").Replace("\n", " | ")).Append("\r\n");
                        }
                        if (listed) sb.Append(line).Append("\r\n").Append(detail);
                    }
                    sb.Insert(0, "objects=" + total + " scripts=" + scripts + " compiled=" + compiled + " modified=" + d.Modified + "\r\n");
                }
                finally { d.Close(); }
            }
            return sb.ToString();
        }
        static string Indent(string s) { var sb = new StringBuilder(); foreach (var l in s.Replace("\r", "").Split('\n')) sb.Append("      | ").Append(l).Append("\r\n"); return sb.ToString(); }
    }
}