using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>Writing a framework picture inside the Designer: the model becomes a list of ops (add / set / dialog / connect), one macro run executes them.</summary>
    public sealed partial class FrameBuilder
    {
        static string T(params string[] f) { return string.Join("\t", f); }
        static string V(object v) { return VbaHost.Tag(v); }

        /// <summary>The ops that Create + Dynamics + Wire do through COM, in the same order.</summary>
        List<string> Ops(Pic p)
        {
            var ops = new List<string>();
            ops.Add(T("docprop", "Width", V(p.W))); ops.Add(T("docprop", "Height", V(p.H))); ops.Add(T("docprop", "BackColor", V(m.C.Color("background"))));
            ops.Add(T("trydocprop", "GlobalColorScheme", V(false)));
            foreach (var o in p.Objects)
            {
                CreateOps(o, ops);
                foreach (var kv in o.Dyns) DialogOp(o.Name, kv.Key, o.Tag ?? tag, kv.Value, ops);
                if (o.Kind == "hit") WireOps(o, ops);
            }
            if (p.OpenCode != null) ops.Add(T("openconnect", VbaHost.Esc(p.OpenCode), tag));
            ops.Add("deselect");
            return ops;
        }

        static void Add(List<string> ops, string progId, Obj o) { ops.Add(T("add", progId, o.Name, V(o.X), V(o.Y), V(Math.Max(1, o.W)), V(Math.Max(1, o.H)))); }
        static void Set(List<string> ops, string name, string prop, object v) { ops.Add(T("set", name, prop, V(v))); }
        static void TrySet(List<string> ops, string name, string prop, object v) { ops.Add(T("tryset", name, prop, V(v))); }
        static void CommonOps(List<string> ops, string name) { TrySet(ops, name, "GlobalShadow", false); TrySet(ops, name, "GlobalColorScheme", false); }

        void CreateOps(Obj o, List<string> ops)
        {
            switch (o.Kind)
            {
                case "image":
                    Add(ops, "HMIGraphicObject", o);
                    Set(ops, o.Name, "FillStyle", 65536); Set(ops, o.Name, "BorderWidth", 0); TrySet(ops, o.Name, "KeepAspectRatio", false); CommonOps(ops, o.Name);
                    Set(ops, o.Name, "PicReferenced", false);
                    Set(ops, o.Name, "PictureName", Stage(o.ImageSource));
                    return;
                case "rect":
                case "hit":
                    Add(ops, "HMIRectangle", o);
                    Set(ops, o.Name, "BorderWidth", 0); CommonOps(ops, o.Name);
                    Set(ops, o.Name, "BackColor", o.Kind == "hit" ? 16777215 : o.Props["BackColor"]);
                    Set(ops, o.Name, "Transparency", o.Kind == "hit" ? 100 : o.Props.ContainsKey("Transparency") ? o.Props["Transparency"] : 0);
                    if (o.Props.ContainsKey("Visible")) Set(ops, o.Name, "Visible", o.Props["Visible"]);
                    return;
                case "text":
                    Add(ops, "HMIStaticText", o);
                    Set(ops, o.Name, "BorderWidth", 0); Set(ops, o.Name, "FillStyle", 65536); CommonOps(ops, o.Name); TrySet(ops, o.Name, "Transparency", 0);
                    foreach (var kv in o.Props) Set(ops, o.Name, kv.Key, kv.Value);
                    return;
                case "status":
                    Add(ops, "HMIStatusDisplay", o);
                    Set(ops, o.Name, "GraphicList", m.C.ListPrefix + o.List);
                    Set(ops, o.Name, "BasePicture", ListPicture(o.List, 0));
                    Set(ops, o.Name, "BasePicReferenced", true);
                    Set(ops, o.Name, "Index", o.Props["Index"]);
                    TrySet(ops, o.Name, "BorderWidth", 0); CommonOps(ops, o.Name);
                    return;
                case "picwin":
                    Add(ops, "HMIPictureWindow", o);
                    foreach (var kv in new Dictionary<string, object> { { "Caption", false }, { "WindowBorder", false }, { "Sizeable", false }, { "Moveable", false }, { "MaximizeButton", false },
                                                                        { "CloseButton", false }, { "OnTop", false }, { "ScrollBars", false }, { "AdaptSize", false }, { "AdaptPicture", true },
                                                                        { "Zoom", 100 }, { "OffsetLeft", 0 }, { "OffsetTop", 0 }, { "IndependentWindow", false } })
                        TrySet(ops, o.Name, kv.Key, kv.Value);
                    Set(ops, o.Name, "PictureName", o.Picture);
                    return;
            }
            throw new InvalidOperationException("cannot create " + o.Kind + " " + o.Name);
        }

        /// <summary>Kit.Dialog as one op: expression, "other" value, then every row of the table.</summary>
        static void DialogOp(string name, string prop, string tagName, Table t, List<string> ops)
        {
            var f = new List<string> { "dialog", name, prop, VbaHost.Esc(Kit.Expr(tagName)), V(t.Else) };
            var rows = t.Rows();
            f.Add(V(rows.Count));
            foreach (var r in rows) { f.Add(V(Convert.ToDouble(r.Key, CultureInfo.InvariantCulture))); f.Add(V(r.Value)); }
            ops.Add(string.Join("\t", f));
        }

        /// <summary>Wire: the three click events are emptied, then every link is added.</summary>
        void WireOps(Obj o, List<string> ops)
        {
            foreach (string ev in Kit.ClickEvents) ops.Add(T("clearev", o.Name, ev));
            foreach (var l in o.Links)
                ops.Add(l.ToTag ? T("connect", o.Name, l.Event, VbaHost.Esc(l.Constant), "tag", l.Tag ?? tag, "") : T("connect", o.Name, l.Event, VbaHost.Esc(l.Constant), "prop", l.Window, "PictureName"));
        }

        /// <summary>
        /// A new picture, built by one macro run inside the Designer, then saved from here. False: the helper is not available (nothing written, the caller uses COM).
        /// An op that fails (the helper itself works) throws, like the COM way does: the picture is not saved.
        /// </summary>
        bool WriteInDesigner(Pic p, string path)
        {
            List<string> ops;
            using (Prof.Scope("nav write: ops for " + p.Name)) ops = Ops(p);
            Document doc;
            using (Prof.Scope("nav write: new document")) doc = app.Documents.Add(HMIOpenDocumentType.hmiOpenDocumentTypeVisible);
            bool saved = false;
            try
            {
                bool ok;
                using (Prof.Scope("nav write: macro")) ok = VbaHost.Apply(app, doc.Name, ops);
                if (!ok)
                {
                    if (VbaHost.Enabled) throw new InvalidOperationException(p.Name + ": " + VbaHost.LastError);
                    return false;
                }
                doc.Selection.DeselectAll();
                using (Prof.Scope("nav write: SaveAs")) doc.SaveAs(path);
                saved = true;
                Say("wrote " + p.Name + " (" + p.Role + "): " + p.Objects.Count + " objects, " + ops.Count + " ops in the Designer" + (p.OpenCode != null ? ", on open " + tag + " = " + p.OpenCode : ""));
            }
            finally { try { doc.Close(); } catch (Exception) { } }
            return saved;
        }
    }
}