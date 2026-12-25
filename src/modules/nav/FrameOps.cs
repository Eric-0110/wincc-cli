using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Core;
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

        /// <summary>Start picture as one op list: old navigation objects out, design objects under the level-2 window hidden, window + tab dialogs + station clicks in. False: no helper (nothing changed).</summary>
        bool MainInDesigner(Pic p, Document doc)
        {
            var c = m.C;
            var rows = Inspect.FastRows(doc);
            if (rows == null) return false;
            var byName = new Dictionary<string, Inspect.ObjRow>(StringComparer.Ordinal);
            foreach (var r in rows) if (!byName.ContainsKey(r.Name)) byName[r.Name] = r;
            var tabRects = new Dictionary<int, int[]>();
            foreach (var s in c.Stations)
            {
                Inspect.ObjRow bg;
                if (!byName.TryGetValue("Nav_TabBg_" + s.Tab, out bg)) throw new InvalidOperationException("object not found: Nav_TabBg_" + s.Tab);
                tabRects[s.TabNo] = new[] { bg.X, bg.Y, bg.W, bg.H };
            }
            var ops = new List<string>();
            var old = rows.Where(r => OldNav.IsMatch(r.Name)).Select(r => r.Name).ToList();
            foreach (string n in old) ops.Add(T("del", n));
            Say("removed " + old.Count + " navigation object(s) of the single-frame layout");
            var gone = new HashSet<string>(old, StringComparer.Ordinal);
            int[] w = c.L2Window; int hidden = 0;
            foreach (var r in rows)
            {
                if (gone.Contains(r.Name)) continue;
                bool inside = r.X >= w[0] && r.Y >= w[1] && r.X + r.W <= w[0] + w[2] && r.Y + r.H <= w[1] + w[3];
                if (r.Name.StartsWith("Pop_", StringComparison.Ordinal)) inside = false;   // popup windows (popup apply) stay
                if (inside && r.Visible) { Set(ops, r.Name, "Visible", false); hidden++; }
            }
            Say("hid " + hidden + " design object(s) under the level-2 window (level-2 bar, sidebar, divider of the old layout)");
            foreach (var o in p.Objects)
            {
                if (o.Kind == "existing")
                {
                    foreach (var kv in o.Props) { ops.Add(T("rmdyn", o.Name, kv.Key)); Set(ops, o.Name, kv.Key, kv.Value); }
                    foreach (var kv in o.Dyns) DialogOp(o.Name, kv.Key, o.Tag ?? tag, kv.Value, ops);
                }
                else if (o.Kind == "hit")
                {
                    int[] r = tabRects[o.OverTab];
                    CreateOps(new Obj { Kind = "hit", Name = o.Name, X = r[0], Y = r[1], W = r[2], H = r[3] }, ops);
                    WireOps(o, ops);
                }
                else
                {
                    CreateOps(o, ops);
                    foreach (var kv in o.Dyns) DialogOp(o.Name, kv.Key, o.Tag ?? tag, kv.Value, ops);
                }
            }
            ops.Add("deselect");
            bool ok; using (Prof.Scope("nav main: macro")) ok = VbaHost.Apply(app, doc.Name, ops);
            if (!ok) throw new InvalidOperationException(p.Name + ": " + VbaHost.LastError);
            doc.Save();
            Say("saved " + p.Name + ": window " + NavModel.Frame2 + " shows " + p.WindowObj.Picture + ", " + c.Stations.Count + " station tabs switch it by direct connection (" + ops.Count + " ops in the Designer)");
            return true;
        }

        /// <summary>Jump areas of a content page as one op list. False: no helper (nothing changed).</summary>
        bool JumpsInDesigner(Pic p, Document doc)
        {
            var rows = Inspect.FastRows(doc);
            if (rows == null) return false;
            var exists = new HashSet<string>(rows.Select(r => r.Name), StringComparer.Ordinal);
            var ops = new List<string>();
            foreach (var o in p.Objects)
            {
                if (exists.Contains(o.Name)) ops.Add(T("del", o.Name));
                CreateOps(new Obj { Kind = "hit", Name = o.Name, X = o.X, Y = o.Y, W = o.W, H = o.H }, ops);
                WireOps(o, ops);
            }
            int pop = rows.Count(r => r.Name.StartsWith(CliAnything.WinCC.Modules.Popups.PopupModel.Prefix, StringComparison.Ordinal));
            if (pop > 0) ops.Add(T("ontop", CliAnything.WinCC.Modules.Popups.PopupModel.Prefix));
            ops.Add("deselect");
            bool ok; using (Prof.Scope("nav jumps: macro")) ok = VbaHost.Apply(app, doc.Name, ops);
            if (!ok) throw new InvalidOperationException(p.Name + ": " + VbaHost.LastError);
            doc.Save();
            Say("saved " + p.Name + ": " + p.Objects.Count + " jump area(s) " + string.Join(", ", p.Objects.Select(o => o.Name + " -> " + o.Links[0].Constant)) + (pop > 0 ? "; " + pop + " popup object(s) kept on top" : ""));
            return true;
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