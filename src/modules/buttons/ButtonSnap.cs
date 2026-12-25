using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Modules.Nav;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Buttons
{
    /// <summary>Verify on a snapshot: the picture is read once inside the Designer (op=snap), then every check runs in memory. Same checks, same messages as the COM way.</summary>
    public sealed partial class ButtonBuilder
    {
        static int Int(object v) { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
        static bool Bool(object v) { return v != null && Convert.ToBoolean(v, CultureInfo.InvariantCulture); }

        /// <summary>The picture, once: generated objects with their dynamics and click events, the design objects that are hidden, the marked ones, the drawing order.</summary>
        Snap ReadSnap()
        {
            var req = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var x in Gens)
            {
                if (!seen.Add(x.Name)) continue;
                var dyns = x.Dyns.Keys.ToList();
                if ((x.Kind == "clock" || x.Kind == "simclock") && !dyns.Contains("Text")) dyns.Add("Text");
                req.Add(x.Name + "\t" + string.Join(",", dyns) + "\t" + ((x.Kind == "hit" || x.Links.Count > 0) ? string.Join(",", Kit.ClickEvents) : ""));
            }
            foreach (string n in Hide.Concat(Gens.Where(x => x.Kind == "text" && !x.Dyns.ContainsKey("Text") && x.Source != null).Select(x => x.Source)))
                if (seen.Add(n)) req.Add(n + "\t\t");
            using (Prof.Scope("button verify: snapshot in the Designer")) return Snap.Read(d.App, d.Doc.Name, req, HiddenMark);
        }

        /// <summary>null when the helper is not available.</summary>
        List<string> VerifyFast(Dictionary<string, object> data)
        {
            var s = ReadSnap();
            if (s == null) return null;
            var bad = new List<string>();
            int links = 0, dialogs = 0;
            using (Prof.Scope("button verify: checks in memory"))
            {
                foreach (var x in Gens)
                {
                    ObjSnap o;
                    if (!s.Objs.TryGetValue(x.Name, out o) || !o.Found) { bad.Add(x.Name + " missing (button apply)"); continue; }
                    int[] r = { Int(o.P("Left")), Int(o.P("Top")), Int(o.P("Width")), Int(o.P("Height")) };
                    if (r[0] != x.X || r[1] != x.Y || r[2] != x.W || r[3] != x.H) bad.Add(x.Name + " at " + string.Join(",", r) + ", expected " + x.X + "," + x.Y + "," + x.W + "," + x.H);
                    if (!x.Dyns.ContainsKey("Visible") && !Bool(o.P("Visible"))) bad.Add(x.Name + " is hidden");
                    if (x.Kind == "status" && Convert.ToString(o.P("GraphicList")) != c.ListName(x.List)) bad.Add(x.Name + " graphic list " + o.P("GraphicList"));
                    if (x.Kind == "image" && Bool(o.P("PicReferenced"))) bad.Add(x.Name + " picture is referenced, expected embedded");
                    if (x.Kind == "text" && !x.Dyns.ContainsKey("Text"))
                    {
                        ObjSnap src;
                        if (!s.Objs.TryGetValue(x.Source, out src) || !src.Found) bad.Add(x.Name + ": source " + x.Source + " not found");
                        else if (Convert.ToString(o.P("Text")) != Convert.ToString(src.P("Text"))) bad.Add(x.Name + " text differs from " + x.Source);
                    }
                    if (x.Kind == "hit" && Int(o.P("Transparency")) != 100) bad.Add(x.Name + " is not transparent");
                    if (x.Kind == "clock") { string e = CheckScript(o, Clock.Vbs(c), HMICycleType.hmiCycleType_250ms, "clock "); if (e != null) bad.Add(x.Name + ": " + e); }
                    if (x.Kind == "simclock") { string e = CheckScript(o, c.SimVbs(pic), HMICycleType.hmiCycleType_1s, ""); if (e != null) bad.Add(x.Name + ": " + e); }
                    foreach (var kv in x.Dyns) { dialogs++; string e = Snap.CheckDialog(o, kv.Key, kv.Value.Tag, kv.Value.Table, kv.Value.Codes); if (e != null) bad.Add(x.Name + "." + e); }
                    foreach (string ev in (x.Kind == "hit" || x.Links.Count > 0) ? Kit.ClickEvents : new string[0])
                    {
                        var l = x.Links.FirstOrDefault(k => k.Event == ev);
                        EvSnap e;
                        if (!o.Ev.TryGetValue(ev, out e)) { bad.Add(x.Name + ": has no event " + ev); continue; }
                        if (l == null) { int n = e.Acts.Count; if (n > 0) bad.Add(x.Name + "." + ev + ": " + n + " unexpected action(s)"); continue; }
                        links++;
                        string err = Snap.CheckConnection(e, ev, l, l.Tag);
                        if (err != null) bad.Add(x.Name + "." + err);
                    }
                }
                var hide = new HashSet<string>(Hide, StringComparer.Ordinal);
                foreach (string h in Hide) { ObjSnap o; if (s.Objs.TryGetValue(h, out o) && o.Found && Bool(o.P("Visible"))) bad.Add(h + " (design object) still visible"); }
                foreach (var m in s.Marked)
                    if (!hide.Contains(m.Key) && !m.Value) bad.Add(m.Key + " (design object) hidden by an earlier apply, no longer replaced: run button apply");
                if (c.StackAbove != null && ButtonConfig.Same(pic, c.Picture))
                {
                    var z = s.Z; int at = z.IndexOf(c.StackAbove);
                    var model = Gens.Where(x => x.Model).Select(x => x.Name).ToList();
                    var got = model.Select(n => z.IndexOf(n)).ToList();
                    var want = Enumerable.Range(at + 1, model.Count).ToList();
                    if (!got.SequenceEqual(want)) bad.Add("drawing order: model objects at " + string.Join(",", got) + ", expected " + string.Join(",", want) + " (directly above " + c.StackAbove + " at " + at + ")");
                }
            }
            data["generated_objects"] = Gens.Count; data["direct_connections"] = links; data["dynamic_dialogs"] = dialogs; data["hidden_design_objects"] = Hide.Distinct().Count();
            data["model_objects"] = Gens.Count(x => x.Model);
            return bad;
        }

        /// <summary>Text dynamic of a generated clock: compiled, equal to the generated script, standard cycle (the same as CheckScript / CheckClock, on the snapshot).</summary>
        static string CheckScript(ObjSnap o, string body, HMICycleType cycle, string what)
        {
            ScriptSnap si;
            if (!o.Script.TryGetValue("Text", out si)) return "Text has no VBS dynamic";
            if (!si.Compiled) return what + "script does not compile";
            string proto = si.Prototype ?? "";
            int i = proto.IndexOf("Function ", StringComparison.OrdinalIgnoreCase);
            string fn = i < 0 ? "" : proto.Substring(i + 9).Split('(')[0].Trim();
            Func<string, string> norm = t => (t ?? "").Replace("\r", "").Trim();
            if (norm(si.Source) != norm(body.Replace("$RESULT", fn))) return what == "" ? "script differs from the config (button apply)" : what + "script differs from the configured programs (button apply)";
            if (si.TrigType != (int)HMITriggerType.hmiTriggerTypeStandardCycle || si.CycleType != (int)cycle)
                return what == "" ? "trigger is " + (HMITriggerType)si.TrigType + " " + (HMICycleType)si.CycleType + ", expected standard cycle " + cycle
                                  : what + "trigger is " + (HMITriggerType)si.TrigType + " " + (HMICycleType)si.CycleType + ", expected standard cycle 250 ms";
            return null;
        }
    }
}