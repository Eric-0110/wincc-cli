using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Modules.Nav;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Buttons
{
    /// <summary>The writing half of the button generator inside the Graphics Designer: the model becomes one list of ops, one macro run executes it.</summary>
    public sealed partial class ButtonBuilder
    {
        /// <summary>Create + dialogs + clicks of one generated object, the way Create / Write do it through COM.</summary>
        void CreateOps(OpList ops, Gen x)
        {
            switch (x.Kind)
            {
                case "status":
                    ops.Add("HMIStatusDisplay", x.Name, x.X, x.Y, x.W, x.H);
                    ops.Set(x.Name, "GraphicList", c.ListName(x.List));
                    ops.Set(x.Name, "BasePicture", c.ListPicture(x.List, 0));
                    ops.Set(x.Name, "BasePicReferenced", true);
                    ops.Set(x.Name, "Index", x.Dyns["Index"].Initial);
                    ops.TrySet(x.Name, "BorderWidth", 0); ops.Common(x.Name);
                    { Dyn v; if (x.Dyns.TryGetValue("Visible", out v)) ops.Set(x.Name, "Visible", v.Initial); }
                    return;
                case "image":
                    ops.Add("HMIGraphicObject", x.Name, x.X, x.Y, x.W, x.H);
                    ops.Set(x.Name, "FillStyle", 65536); ops.Set(x.Name, "BorderWidth", 0); ops.TrySet(x.Name, "KeepAspectRatio", false); ops.Common(x.Name);
                    ops.Set(x.Name, "PicReferenced", false);
                    ops.Set(x.Name, "PictureName", Stage(x.Png));
                    return;
                case "text":
                    ops.Add("HMIStaticText", x.Name, x.X, x.Y, x.W, x.H);
                    ops.CopyProps(x.Source, x.Name, TextProps);
                    if (x.AlignH != null) ops.TrySet(x.Name, "AlignmentLeft", x.AlignH.Value);
                    ops.CopyLang(x.Source, x.Name);
                    ops.TrySet(x.Name, "BorderWidth", 0); ops.TrySet(x.Name, "FillStyle", 65536); ops.Common(x.Name); ops.TrySet(x.Name, "Transparency", 0);
                    ops.CopyProps(x.Source, x.Name, new[] { "ForeColor" });
                    foreach (var kv in x.Dyns) ops.Set(x.Name, kv.Key, kv.Value.Initial);
                    if (x.Dyns.ContainsKey("Text")) ops.SetLang(x.Name, Convert.ToString(x.Dyns["Text"].Initial, CultureInfo.InvariantCulture));
                    return;
                case "shape":
                    ops.Add(x.Type, x.Name, x.X, x.Y, x.W, x.H);
                    ops.CopyProps(x.Source, x.Name, ShapeProps);
                    ops.Common(x.Name);
                    foreach (var kv in x.Dyns) ops.Set(x.Name, kv.Key, kv.Value.Initial);
                    return;
                case "hit":
                    ops.Add("HMIRectangle", x.Name, x.X, x.Y, x.W, x.H);
                    ops.TrySet(x.Name, "BorderWidth", 0); ops.TrySet(x.Name, "BackColor", 16777215); ops.TrySet(x.Name, "GlobalColorScheme", false); ops.TrySet(x.Name, "GlobalShadow", false);
                    ops.Set(x.Name, "Transparency", 100);
                    if (x.Operation != null) ops.Set(x.Name, "Operation", x.Operation);
                    { Dyn hv; if (x.Dyns.TryGetValue("Visible", out hv)) ops.Set(x.Name, "Visible", hv.Initial); }
                    return;
                case "clock":
                    ops.Add("HMIStaticText", x.Name, x.X, x.Y, x.W, x.H);
                    ops.TrySet(x.Name, "Text", ""); ops.TrySet(x.Name, "BorderWidth", 0); ops.TrySet(x.Name, "FillStyle", 65536); ops.TrySet(x.Name, "GlobalShadow", false);
                    ops.Cyclic(x.Name, "Text", Clock.Vbs(c), HMICycleType.hmiCycleType_250ms);
                    return;
                case "simclock":
                    ops.Add("HMIStaticText", x.Name, x.X, x.Y, x.W, x.H);
                    ops.TrySet(x.Name, "Text", ""); ops.TrySet(x.Name, "BorderWidth", 0); ops.TrySet(x.Name, "FillStyle", 65536); ops.TrySet(x.Name, "GlobalShadow", false);
                    ops.Cyclic(x.Name, "Text", c.SimVbs(pic), HMICycleType.hmiCycleType_1s);
                    return;
            }
            throw new InvalidOperationException("cannot create " + x.Kind);
        }

        /// <summary>Everything Write does, as ops. False: no helper (nothing was changed). A failing op throws: the caller does not save.</summary>
        bool WriteInDesigner()
        {
            var rows = Inspect.FastRows(d.Doc, "UserData");
            if (rows == null) return false;
            var ops = new OpList();
            var model = new List<Gen>();
            foreach (var x in Gens)
            {
                CreateOps(ops, x);
                foreach (var kv in x.Dyns) ops.Dialog(x.Name, kv.Key, kv.Value.Tag, kv.Value.Table);
                if (x.Kind == "hit" || x.Links.Count > 0) ops.Wire(x.Name, x.Links, null);
                if (x.Model) model.Add(x);
            }
            if (c.StackAbove != null && model.Count > 0) ops.Stack(c.StackAbove, model.Select(m => m.Name));
            // HideDesign: show again what an earlier apply hid and the model no longer replaces, hide what it replaces now (marked in UserData)
            var hide = new HashSet<string>(Hide, StringComparer.Ordinal);
            var stale = rows.Where(r => !hide.Contains(r.Name) && r.S("UserData").Contains(HiddenMark)).ToList();
            foreach (var r in stale) { ops.Set(r.Name, "Visible", true); ops.Set(r.Name, "UserData", r.S("UserData").Replace(" " + HiddenMark, "").Replace(HiddenMark, "")); }
            foreach (string h in hide)
            {
                var r = rows.FirstOrDefault(q => q.Name == h);
                if (r == null) throw new InvalidOperationException("object not found: " + h);
                ops.Set(h, "Visible", false);
                string u = r.S("UserData");
                if (!u.Contains(HiddenMark)) ops.Set(h, "UserData", u.Length > 0 ? u + " " + HiddenMark : HiddenMark);
            }
            int popups = rows.Count(r => r.Name.StartsWith(Popups.PopupModel.Prefix, StringComparison.Ordinal));
            if (popups > 0) ops.OnTop(Popups.PopupModel.Prefix);   // popup triggers and the dim stay above the new objects
            if (Prof.On) Console.Error.WriteLine("  ops: " + ops.Count + ", dynamic dialogs " + ops.Dialogs + " (" + ops.DistinctDialogs + " distinct)");
            if (!ops.Run(d.App, d.Doc)) throw new InvalidOperationException(pic + ": " + VbaHost.LastError);
            if (c.StackAbove != null && model.Count > 0) Console.WriteLine("  stacked " + model.Count + " model object(s) directly above " + c.StackAbove);
            if (stale.Count > 0) Console.WriteLine("  showed " + stale.Count + " design object(s) again that no button / status replaces any more: " + string.Join(", ", stale.Select(r => r.Name)));
            if (popups > 0) Console.WriteLine("  kept " + popups + " popup object(s) on top");
            return true;
        }
    }
}