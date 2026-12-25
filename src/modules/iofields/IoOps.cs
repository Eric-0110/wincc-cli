using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Modules.Nav;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.IoFields
{
    /// <summary>
    /// Pictures.Apply + InputBox.Apply + Simulation.Apply + KeepOnTop as one op list that runs inside the Graphics Designer, and the checks of
    /// Pictures / InputBox / Simulation .Verify on one snapshot. Same results as the COM way (which stays as the fallback).
    /// </summary>
    public static class IoOps
    {
        static readonly string[] CopyProps = { "FontName", "FontSize", "FontBold", "FontItalic", "ForeColor", "AlignmentLeft", "AlignmentTop" };
        static Table LockTable() { return new Table(false).Add(1, 1, true); }

        /// <summary>False: the helper is not available, nothing was changed (use the COM way). A failing op throws: the caller does not save.</summary>
        public static bool Apply(Application app, Document d, string pic, List<FieldSpec> fields, ImportConfig cfg, bool framework, List<string> notes)
        {
            var rows = Inspect.FastRows(d, InputBox.RowProps);
            if (rows == null) return false;
            var byName = new Dictionary<string, Inspect.ObjRow>(StringComparer.Ordinal);
            foreach (var r in rows) if (!byName.ContainsKey(r.Name)) byName[r.Name] = r;
            var exists = new HashSet<string>(byName.Keys, StringComparer.Ordinal);
            var ops = new OpList();
            var hidden = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in fields)
            {
                Inspect.ObjRow t = byName[f.Text];
                string io = f.FieldName;
                int width = t.W + (f.Input ? cfg.InputExtraWidth : 0);
                if (!exists.Contains(io)) ops.Add("HMIIOField", io, t.X, t.Y, width, t.H);
                else { ops.Set(io, "Left", t.X); ops.Set(io, "Top", t.Y); ops.Set(io, "Width", width); ops.Set(io, "Height", t.H); }
                ops.CopyProps(f.Text, io, CopyProps);
                ops.TrySet(io, "GlobalShadow", false);
                ops.TrySet(io, "GlobalColorScheme", false);
                ops.Set(io, "BorderWidth", 0);
                ops.Set(io, "FillStyle", 65536);
                ops.Set(io, "BoxType", f.Input ? 2 : 0);
                ops.Set(io, "OutputFormat", f.Format);
                ops.Set(io, "OutputValue", f.Start);
                ops.VarDirect(io, "OutputValue", f.Tag);
                // operator control: only while the enable tag is 1 (e.g. engineer unlock); fields without "enable" stay editable
                if (f.Enable != null) { ops.Set(io, "Operation", false); ops.Dialog(io, "Operation", f.Enable, LockTable()); }
                else ops.RemoveDynamic(io, "Operation");
                ops.Set(f.Text, "Visible", false);
                hidden.Add(f.Text);
                if (!exists.Contains(io) && t.Group != null) ops.TryGroupAdd(t.Group, io);
            }
            if (cfg.InputFit == "box") InputBox.ApplyOps(ops, rows, hidden, exists, fields);
            if (framework)
            {
                if (exists.Contains(Simulation.ClockName)) ops.Delete(Simulation.ClockName);
                int w = Convert.ToInt32(Pictures.Prop(d.Properties, "Width", d.Name).value), h = Convert.ToInt32(Pictures.Prop(d.Properties, "Height", d.Name).value);
                ops.Add("HMIStaticText", Simulation.ClockName, w - 1, h - 1, 1, 1);
                ops.TrySet(Simulation.ClockName, "Text", ""); ops.TrySet(Simulation.ClockName, "BorderWidth", 0); ops.TrySet(Simulation.ClockName, "FillStyle", 65536); ops.TrySet(Simulation.ClockName, "GlobalShadow", false);
                ops.Cyclic(Simulation.ClockName, "Text", Simulation.Script(cfg.Fields), HMICycleType.hmiCycleType_1s);
                ops.ToBack(Simulation.ClockName);   // a new object lands on top; the clock is a hidden 1x1 text: overlays (Nav_Dim, popups) must stay above everything
            }
            // popup triggers and the dim stay above the new fields
            if (rows.Any(r => r.Name.StartsWith(Popups.PopupModel.Prefix, StringComparison.Ordinal))) ops.OnTop(Popups.PopupModel.Prefix);
            if (Prof.On) Console.Error.WriteLine("  ops: " + ops.Count + " for " + fields.Count + " I/O fields");
            if (!ops.Run(app, d)) throw new InvalidOperationException(pic + ": " + VbaHost.LastError);
            notes.AddRange(VbaHost.Notes);
            return true;
        }

        /// <summary>The checks of Pictures.Verify, InputBox.Verify and Simulation.Verify on a snapshot; null when the helper is not available.</summary>
        public static List<string> Verify(Application app, Document d, List<FieldSpec> fields, ImportConfig cfg, bool framework)
        {
            bool box = cfg.InputFit == "box";
            var req = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Action<string, string, string> ask = (n, dyn, ev) => { if (seen.Add(n)) req.Add(n + "\t" + dyn + "\t" + ev); };
            foreach (var f in fields)
            {
                ask(f.FieldName, f.Enable != null ? "OutputValue,Operation" : "OutputValue", "");
                ask(f.Text, "", "");
                if (box && f.Input) foreach (string side in new[] { "L", "R", "T", "B" }) ask(f.FieldName + "_Hit" + side, "", "OnClick");
            }
            if (framework) ask(Simulation.ClockName, "Text", "");
            Snap s = Snap.Read(app, d.Name, req, null);
            if (s == null) return null;
            List<Inspect.ObjRow> rows = box ? Inspect.FastRows(d, InputBox.RowProps) : null;
            if (box && rows == null) return null;
            var bad = new List<string>();
            Func<object, int> N = v => Convert.ToInt32(v, CultureInfo.InvariantCulture);
            foreach (var f in fields)   // Pictures.Verify
            {
                ObjSnap io = s.Objs[f.FieldName], t = s.Objs[f.Text];
                if (!io.Found) { bad.Add(d.Name + ": " + f.FieldName + " missing"); continue; }
                if (io.Type != "HMIIOField") bad.Add(d.Name + ": " + f.FieldName + " is " + io.Type);
                KeyValuePair<string, int> v;
                if (!io.Var.TryGetValue("OutputValue", out v) || !string.Equals(v.Key, f.Tag, StringComparison.Ordinal)) bad.Add(d.Name + ": " + f.FieldName + " not bound to " + f.Tag);
                if (N(io.P("BoxType")) != (f.Input ? 2 : 0)) bad.Add(d.Name + ": " + f.FieldName + " BoxType " + io.P("BoxType"));
                if (t.Found && Convert.ToBoolean(t.P("Visible") ?? false)) bad.Add(d.Name + ": " + f.Text + " still visible");
                if (f.Enable != null)
                {
                    string e = Snap.CheckDialog(io, "Operation", f.Enable, LockTable(), new[] { 0, 1, 2 });
                    if (e != null) bad.Add(d.Name + ": " + f.FieldName + "." + e);
                }
            }
            if (box) bad.AddRange(InputBox.VerifyRows(d.Name, rows, s, fields));
            if (framework)   // Simulation.Verify
            {
                ObjSnap c = s.Objs[Simulation.ClockName];
                ScriptSnap si;
                if (!c.Found) bad.Add(d.Name + ": " + Simulation.ClockName + " missing");
                else if (!c.Script.TryGetValue("Text", out si) || !si.Compiled) bad.Add(d.Name + ": " + Simulation.ClockName + " script missing or not compiled");
                else if (si.CycleType != (int)HMICycleType.hmiCycleType_1s) bad.Add(d.Name + ": " + Simulation.ClockName + " cycle " + (HMICycleType)si.CycleType);
            }
            return bad;
        }
    }
}