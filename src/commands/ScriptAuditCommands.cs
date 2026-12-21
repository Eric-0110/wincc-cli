using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Lists every event action and dynamic of a picture and classifies scripts with InteractionRules.</summary>
    public static class ScriptAuditCommands
    {
        public static void Register(Registry r)
        {
            r.Add(new Command { Group = "picture", Name = "rules", Summary = "Rules: which interactions are direct connections / dynamic dialogs and which stay scripts", Run = Rules });
            r.Add(new Command { Group = "picture", Name = "scripts", Usage = "[picture.Pdl]", Options = "all",
                Summary = "Audit scripts against the rules (default: all pictures; --all also lists direct connections, dialogs, tag links)", Run = Audit });
        }

        static int Rules(Args a, Dictionary<string, object> data)
        {
            data["rules"] = InteractionRules.All.Select(x => (object)new Dictionary<string, object> { { "id", x.Id }, { "verdict", x.Verdict }, { "title", x.Title }, { "why", x.Why }, { "how", x.How } }).ToList();
            return 0;
        }

        static void Row(List<object> rows, string pic, string obj, string where, string kind, string rule, string verdict)
        {
            rows.Add(new Dictionary<string, object> { { "picture", pic }, { "object", obj }, { "where", where }, { "kind", kind }, { "rule", rule }, { "verdict", verdict } });
        }

        static void Scan(Document d, List<object> rows, bool all)
        {
            foreach (HMIObject o in d.HMIObjects)
            {
                string name = Convert.ToString(o.ObjectName.value);
                foreach (HMIEvent e in o.Events)
                {
                    if (e.Actions == null || e.Actions.Count == 0) continue;   // enumerating an empty collection throws
                    foreach (HMIActionDynamic act in e.Actions)
                    {
                        if (act is HMIDirectConnection) { if (all) Row(rows, d.Name, name, e.EventName, "direct connection", "D1/D2", "done"); continue; }
                        var si = act as IHMIScriptInfo;
                        if (si == null) continue;
                        var rule = InteractionRules.Classify(name, true, si.SourceCode);
                        Row(rows, d.Name, name, e.EventName, si.ScriptType == HMIScriptType.hmiScriptTypeVBScript ? "VBS" : "C", rule.Id, rule.Verdict == "direct" ? "convertible" : rule.Verdict);
                    }
                }
                foreach (HMIProperty p in o.Properties)
                {
                    object dyn = null;
                    try { dyn = p.Dynamic; } catch (COMException) { }
                    if (dyn == null) continue;
                    if (dyn is HMIDynamicDialog) { if (all) Row(rows, d.Name, name, p.Name, "dynamic dialog", "D3", "done"); continue; }
                    if (dyn is HMIVariableTrigger) { if (all) Row(rows, d.Name, name, p.Name, "tag connection", "D3", "done"); continue; }
                    var si = dyn as IHMIScriptInfo;
                    if (si == null) continue;
                    var rule = InteractionRules.Classify(name, false, si.SourceCode);
                    Row(rows, d.Name, name, p.Name, si.ScriptType == HMIScriptType.hmiScriptTypeVBScript ? "VBS (cyclic)" : "C (cyclic)", rule.Id, rule.Verdict == "direct" ? "convertible" : rule.Verdict);
                }
            }
        }

        static int Audit(Args a, Dictionary<string, object> data)
        {
            var pictures = a.Pos(0) != null ? new List<string> { a.Pos(0) }
                : Directory.GetFiles(Backend.Settings.GracsDir, "*.pdl").Select(Path.GetFileName).Where(n => !n.StartsWith("zz_", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            Application app = Backend.Designer();
            var rows = new List<object>();
            foreach (string pic in pictures)
            {
                bool here;
                Document d = Backend.Open(app, pic, false, out here);
                try { Scan(d, rows, a.Flag("all")); }
                finally { if (here) d.Close(); }
            }
            var list = rows.Cast<Dictionary<string, object>>().ToList();
            data["summary"] = list.GroupBy(x => x["picture"] + " | " + x["verdict"] + " | " + x["rule"]).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => (object)new Dictionary<string, object> { { "picture | verdict | rule", g.Key }, { "count", g.Count() } }).ToList();
            data["items"] = rows;
            int convertible = list.Count(x => (string)x["verdict"] == "convertible");
            data["convertible"] = convertible;
            data["note"] = convertible == 0 ? "nothing left to convert: every remaining script falls under S1-S3 (or needs review)" : "convertible scripts found: D2 navigation -> 'nav apply' (three-level frames); D1 -> replace by a direct connection";
            return 0;
        }
    }
}
