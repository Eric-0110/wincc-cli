using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Nav
{
    public sealed class DynSnap
    {
        public int State; public string Source = ""; public bool Compiled; public readonly List<int> Cycles = new List<int>(); public int Count; public object Else;
        public readonly List<KeyValuePair<object, object>> Rows = new List<KeyValuePair<object, object>>();   // every entry in order: the last one is the built-in "other" entry
    }
    public sealed class ActSnap { public string TypeName = "", Source = ""; public bool IsDc, IsScript, Compiled; public int SrcType, DstType; public string SrcObj = "", SrcAuto = "", DstObj = "", DstAuto = ""; }
    public sealed class EvSnap { public readonly List<ActSnap> Acts = new List<ActSnap>(); }
    /// <summary>A VBS dynamic (clock text): the script, whether it compiles and its trigger.</summary>
    public sealed class ScriptSnap { public bool Compiled; public string Prototype = "", Source = ""; public int TrigType, CycleType; }
    public sealed class ObjSnap
    {
        public bool Found; public string Type = "";
        public readonly Dictionary<string, object> Props = new Dictionary<string, object>(StringComparer.Ordinal);
        public readonly Dictionary<string, DynSnap> Dyn = new Dictionary<string, DynSnap>(StringComparer.Ordinal);
        public readonly Dictionary<string, EvSnap> Ev = new Dictionary<string, EvSnap>(StringComparer.Ordinal);
        public readonly Dictionary<string, ScriptSnap> Script = new Dictionary<string, ScriptSnap>(StringComparer.Ordinal);
        /// <summary>Variable-direct dynamics: property -> tag and trigger cycle.</summary>
        public readonly Dictionary<string, KeyValuePair<string, int>> Var = new Dictionary<string, KeyValuePair<string, int>>(StringComparer.Ordinal);
        public object P(string name) { object v; return Props.TryGetValue(name, out v) ? v : null; }
    }

    /// <summary>What the Graphics Designer holds for a picture, read in one pass inside the Designer (op=snap): the checks then run in memory.</summary>
    public sealed class Snap
    {
        public static readonly string[] PropNames = { "Left", "Top", "Width", "Height", "Visible", "Transparency", "GraphicList", "PictureName", "Text", "PicReferenced", "UserData", "BoxType", "EditAtOnce", "FillStyle", "BackColor", "Layer", "OnTop", "IndependentWindow" };
        public int W, H, Count;
        public readonly List<string> Z = new List<string>();
        public readonly Dictionary<string, ObjSnap> Objs = new Dictionary<string, ObjSnap>(StringComparer.Ordinal);
        public EvSnap Open = new EvSnap();
        /// <summary>The picture-close event (null when the picture has none) and its name.</summary>
        public EvSnap Close; public string CloseName = "";
        /// <summary>Objects whose UserData contains the requested mark: name and Visible.</summary>
        public readonly List<KeyValuePair<string, bool>> Marked = new List<KeyValuePair<string, bool>>();

        /// <summary>null when the helper is not available (the caller reads through COM).</summary>
        public static Snap Read(Application app, Document doc, IEnumerable<Obj> model)
        {
            var req = new List<string>();
            foreach (var o in model)
                req.Add(o.Name + "\t" + string.Join(",", o.Dyns.Keys) + "\t" + (o.Kind == "hit" ? string.Join(",", Kit.ClickEvents) : ""));
            return Read(app, doc.Name, req, null);
        }

        /// <summary>One pass over request lines "name TAB dynamic properties TAB events"; mark: also list every object whose UserData contains it.</summary>
        public static Snap Read(Application app, string docName, List<string> req, string mark)
        {
            var lines = VbaHost.Snap(app, docName, req, mark);
            if (lines == null) return null;
            var s = new Snap();
            var evs = new Dictionary<string, EvSnap>(StringComparer.Ordinal);
            var dyns = new Dictionary<string, DynSnap>(StringComparer.Ordinal);
            ObjSnap cur = null;
            foreach (string ln in lines)
            {
                string[] f = ln.Split('\t');
                switch (f[0])
                {
                    case "S": s.W = Convert.ToInt32(VbaHost.Untag(f[1])); s.H = Convert.ToInt32(VbaHost.Untag(f[2])); s.Count = Convert.ToInt32(VbaHost.Untag(f[3])); break;
                    case "Z": for (int i = 1; i < f.Length; i++) s.Z.Add(VbaHost.Unesc(f[i])); break;
                    case "O":
                    {
                        cur = new ObjSnap { Found = Convert.ToBoolean(VbaHost.Untag(f[2])) };
                        string name = VbaHost.Unesc(f[1]);
                        if (cur.Found)
                        {
                            cur.Type = VbaHost.Unesc(f[3]);
                            for (int i = 0; i < PropNames.Length; i++) cur.Props[PropNames[i]] = VbaHost.Untag(f[4 + i]);
                        }
                        s.Objs[name] = cur;
                        break;
                    }
                    case "D":
                    {
                        string key = VbaHost.Unesc(f[1]) + "|" + VbaHost.Unesc(f[2]);
                        var d = new DynSnap { State = Convert.ToInt32(VbaHost.Untag(f[3])) };
                        if (f.Length > 4)
                        {
                            d.Source = VbaHost.Unesc(f[4]); d.Compiled = Convert.ToBoolean(VbaHost.Untag(f[5]));
                            foreach (string c in f[6].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) d.Cycles.Add(int.Parse(c, CultureInfo.InvariantCulture));
                            d.Count = Convert.ToInt32(VbaHost.Untag(f[7])); d.Else = VbaHost.Untag(f[8]);
                        }
                        dyns[key] = d;
                        if (cur != null) cur.Dyn[VbaHost.Unesc(f[2])] = d;
                        break;
                    }
                    case "V":
                    {
                        ObjSnap o; if (!s.Objs.TryGetValue(VbaHost.Unesc(f[1]), out o) || f.Length < 8) break;
                        o.Script[VbaHost.Unesc(f[2])] = new ScriptSnap { Compiled = Convert.ToBoolean(VbaHost.Untag(f[3])), Prototype = VbaHost.Unesc(f[4]), TrigType = Convert.ToInt32(VbaHost.Untag(f[5])), CycleType = Convert.ToInt32(VbaHost.Untag(f[6])), Source = VbaHost.Unesc(f[7]) };
                        break;
                    }
                    case "W":
                    {
                        ObjSnap o; if (!s.Objs.TryGetValue(VbaHost.Unesc(f[1]), out o) || f.Length < 5) break;
                        o.Var[VbaHost.Unesc(f[2])] = new KeyValuePair<string, int>(VbaHost.Unesc(f[3]), Convert.ToInt32(VbaHost.Untag(f[4])));
                        break;
                    }
                    case "U": s.Marked.Add(new KeyValuePair<string, bool>(VbaHost.Unesc(f[1]), Convert.ToBoolean(VbaHost.Untag(f[2])))); break;
                    case "R": { DynSnap d; if (dyns.TryGetValue(VbaHost.Unesc(f[1]) + "|" + VbaHost.Unesc(f[2]), out d)) d.Rows.Add(new KeyValuePair<object, object>(VbaHost.Untag(f[3]), VbaHost.Untag(f[4]))); break; }
                    case "E":
                    {
                        string name = VbaHost.Unesc(f[1]), ev = VbaHost.Unesc(f[2]);
                        var e = new EvSnap(); evs[name + "|" + ev] = e;
                        if (name == "*doc*") s.Open = e; else if (name == "*close*") { s.Close = e; s.CloseName = ev; } else { ObjSnap o; if (s.Objs.TryGetValue(name, out o)) o.Ev[ev] = e; }
                        break;
                    }
                    case "A":
                    {
                        EvSnap e; if (!evs.TryGetValue(VbaHost.Unesc(f[1]) + "|" + VbaHost.Unesc(f[2]), out e)) break;
                        var a = new ActSnap { TypeName = VbaHost.Unesc(f[4]) };
                        a.IsDc = a.TypeName.IndexOf("DirectConnection", StringComparison.Ordinal) >= 0;
                        if (a.IsDc && f.Length >= 11)
                        {
                            a.SrcType = Convert.ToInt32(VbaHost.Untag(f[5])); a.SrcObj = VbaHost.Unesc(f[6]); a.SrcAuto = VbaHost.Unesc(f[7]);
                            a.DstType = Convert.ToInt32(VbaHost.Untag(f[8])); a.DstObj = VbaHost.Unesc(f[9]); a.DstAuto = VbaHost.Unesc(f[10]);
                        }
                        if (a.TypeName.IndexOf("ScriptInfo", StringComparison.Ordinal) >= 0 && f.Length >= 7) { a.IsScript = true; a.Compiled = Convert.ToBoolean(VbaHost.Untag(f[5])); a.Source = VbaHost.Unesc(f[6]); }
                        e.Acts.Add(a);
                        break;
                    }
                }
            }
            return s;
        }

        static object Eval(List<KeyValuePair<double, object>> rows, object otherwise, double v)
        {
            foreach (var r in rows) if (v <= r.Key) return r.Value;
            return otherwise;
        }

        /// <summary>The same checks as Kit.CheckDialog, on what was read.</summary>
        public static string CheckDialog(ObjSnap o, string prop, string tag, Table t, IEnumerable<int> codes)
        {
            DynSnap dd;
            if (!o.Dyn.TryGetValue(prop, out dd) || dd.State != (int)HMIDynamicStateType.hmiDynamicStateTypeDynamicDialog) return prop + ": no dynamic dialog";
            if (dd.Source.Trim().Replace(" ", "") != Kit.Expr(tag).Replace(" ", "")) return prop + ": expression " + dd.Source + ", expected " + Kit.Expr(tag);
            if (!dd.Compiled) return prop + ": not compiled";
            foreach (int c in dd.Cycles) if (c != (int)HMIVariableCycleType.hmiVariableCycleTypeOnChange) return prop + ": trigger " + (HMIVariableCycleType)c + " (must be on change)";
            int count = dd.Count;
            if (count < 1 || dd.Rows.Count < count) return prop + ": dialog has no entries";
            object otherwise = dd.Else;
            if (Table.Fmt(dd.Rows[count - 1].Value) != Table.Fmt(otherwise)) return prop + ": last entry is '" + Table.Fmt(dd.Rows[count - 1].Value) + "', not the built-in 'other' entry '" + Table.Fmt(otherwise) + "'";
            var rows = new List<KeyValuePair<double, object>>();
            for (int k = 0; k < count - 1; k++) rows.Add(new KeyValuePair<double, object>(Convert.ToDouble(dd.Rows[k].Key, CultureInfo.InvariantCulture), dd.Rows[k].Value));
            rows = rows.OrderBy(r => r.Key).ToList();
            foreach (double v in t.Probes().Concat(codes.Select(c => (double)c)).Distinct())
            {
                string got = Table.Fmt(Eval(rows, otherwise, v)), want = Table.Fmt(t.At(v));
                if (got != want) return prop + ": at " + v.ToString("R", CultureInfo.InvariantCulture) + " gives '" + got + "', expected '" + want + "' (" + rows.Count + " rows, else '" + Table.Fmt(otherwise) + "')";
            }
            return null;
        }

        /// <summary>The same checks as Kit.CheckConnection, on what was read.</summary>
        public static string CheckConnection(EvSnap e, string evName, Link l, string tag)
        {
            if (e.Acts.Count != 1) return evName + ": " + e.Acts.Count + " actions, expected one direct connection";
            var dc = e.Acts[0];
            if (!dc.IsDc) return evName + ": action is " + dc.TypeName + ", expected a direct connection";
            if (dc.SrcType != (int)HMISourceType.hmiSourceTypeConstant || dc.SrcObj != l.Constant || dc.SrcAuto.Length > 0)
                return evName + ": source " + (HMISourceType)dc.SrcType + " ObjectName '" + dc.SrcObj + "' AutomationName '" + dc.SrcAuto + "', expected constant '" + l.Constant + "' in ObjectName";
            string want = l.Tag ?? tag;
            if (l.ToTag) { if (dc.DstType != (int)HMIDestType.hmiDestTypeVariableDirect || dc.DstObj != want || dc.DstAuto.Length > 0) return evName + ": target " + (HMIDestType)dc.DstType + " ObjectName '" + dc.DstObj + "' AutomationName '" + dc.DstAuto + "', expected tag " + want + " in ObjectName"; }
            else if (dc.DstType != (int)HMIDestType.hmiDestTypeProperty || dc.DstObj != l.Window || dc.DstAuto != "PictureName")
                return evName + ": target " + (HMIDestType)dc.DstType + " " + dc.DstObj + "." + dc.DstAuto + ", expected " + l.Window + ".PictureName";
            return null;
        }
    }
}