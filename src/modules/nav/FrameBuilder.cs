using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using GRAFEXELib;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>Graphics Designer side of the framework: direct connections, dialog tables, picture events.</summary>
    public static class Kit
    {
        public static readonly string[] ClickEvents = { "OnClick", "OnLButtonDown", "OnLButtonUp" };

        public static HMIEvent Event(HMIObject o, string name)
        {
            foreach (HMIEvent e in o.Events) if (e.EventName == name) return e;
            throw new InvalidOperationException(Convert.ToString(o.ObjectName.value) + " has no event " + name);
        }

        public static HMIEvent OpenEvent(Document d)
        {
            foreach (HMIEvent e in d.Events) if (e.EventType == HMIEventType.hmiEventTypePictureOpen) return e;
            throw new InvalidOperationException(d.Name + " has no picture-open event");
        }

        public static List<HMIActionDynamic> Actions(HMIEvent e)
        {
            var list = new List<HMIActionDynamic>();
            if (e.Actions != null && e.Actions.Count > 0) foreach (HMIActionDynamic a in e.Actions) list.Add(a);   // enumerating an empty collection throws
            return list;
        }

        public static int Clear(HMIEvent e) { var l = Actions(e); foreach (var a in l) a.Delete(); return l.Count; }

        /// <summary>
        /// WinCC VBA reference (ObjectName property): a constant source and a tag target are named in ObjectName, AutomationName stays empty;
        /// AutomationName only names the property of an object. A constant or tag in AutomationName is ignored by the Runtime (empty value / no tag).
        /// </summary>
        public static void Connect(HMIEvent e, Link l, string tag)
        {
            var dc = (HMIDirectConnection)e.Actions.AddAction(HMIActionCreationType.hmiActionCreationTypeDirectConnection);
            dc.SourceLink.Type = HMISourceType.hmiSourceTypeConstant;
            dc.SourceLink.ObjectName = l.Constant;
            if (l.ToTag) { dc.DestinationLink.Type = HMIDestType.hmiDestTypeVariableDirect; dc.DestinationLink.ObjectName = l.Tag ?? tag; }
            else { dc.DestinationLink.Type = HMIDestType.hmiDestTypeProperty; dc.DestinationLink.ObjectName = l.Window; dc.DestinationLink.AutomationName = "PictureName"; }
        }

        /// <summary>One direct connection exactly as in the model, else a description of the difference.</summary>
        public static string CheckConnection(HMIEvent e, Link l, string tag)
        {
            var acts = Actions(e);
            if (acts.Count != 1) return e.EventName + ": " + acts.Count + " actions, expected one direct connection";
            var dc = acts[0] as HMIDirectConnection;
            if (dc == null) return e.EventName + ": action is " + acts[0].ActionType + ", expected a direct connection";
            string src = dc.SourceLink.ObjectName, srcAuto = Convert.ToString(dc.SourceLink.AutomationName, CultureInfo.InvariantCulture);
            if (dc.SourceLink.Type != HMISourceType.hmiSourceTypeConstant || src != l.Constant || srcAuto.Length > 0)
                return e.EventName + ": source " + dc.SourceLink.Type + " ObjectName '" + src + "' AutomationName '" + srcAuto + "', expected constant '" + l.Constant + "' in ObjectName";
            string dstObj = dc.DestinationLink.ObjectName, dst = Convert.ToString(dc.DestinationLink.AutomationName, CultureInfo.InvariantCulture);
            string want = l.Tag ?? tag;
            if (l.ToTag) { if (dc.DestinationLink.Type != HMIDestType.hmiDestTypeVariableDirect || dstObj != want || dst.Length > 0) return e.EventName + ": target " + dc.DestinationLink.Type + " ObjectName '" + dstObj + "' AutomationName '" + dst + "', expected tag " + want + " in ObjectName"; }
            else if (dc.DestinationLink.Type != HMIDestType.hmiDestTypeProperty || dstObj != l.Window || dst != "PictureName")
                return e.EventName + ": target " + dc.DestinationLink.Type + " " + dstObj + "." + dst + ", expected " + l.Window + ".PictureName";
            return null;
        }

        /// <summary>Dialog expression: a tag name in quotes, or an expression that already quotes its tags.</summary>
        public static string Expr(string tag) { return tag.Contains("'") ? tag : "'" + tag + "'"; }

        public static void RemoveDynamic(HMIObject o, string prop)
        {
            HMIProperty p = Designer.Prop(o, prop);
            object old = null;
            try { old = p.Dynamic; } catch (COMException) { }
            if (old != null) p.DeleteDynamic();
        }

        /// <summary>
        /// Dynamic dialog on the state tag, trigger on change. A new dialog holds one built-in entry: it is the "other" value
        /// (its value is ElseCase), WinCC keeps it as the last item, and the Runtime does not use its RangeTo as a range.
        /// So ElseCase is set and every row of the table is added explicitly; the built-in entry is never touched.
        /// (2026-12-16: setting its RangeTo to hold the first row made the Runtime lose that row: every button looked pressed at code 0.)
        /// </summary>
        public static void Dialog(HMIObject o, string prop, string tag, Table t)
        {
            CliAnything.WinCC.Utils.StepLog.Write("    remove dynamic " + prop);
            using (Prof.Scope("dialog: remove old dynamic")) RemoveDynamic(o, prop);
            HMIProperty p; using (Prof.Scope("dialog: property lookup")) p = Designer.Prop(o, prop);
            CliAnything.WinCC.Utils.StepLog.Write("    create dialog " + Expr(tag));
            HMIDynamicDialog dd;
            using (Prof.Scope("dialog: CreateDynamic")) dd = (HMIDynamicDialog)p.CreateDynamic(HMIDynamicCreationType.hmiDynamicCreationTypeDynamicDialog, Expr(tag));
            dd.ResultType = HMIResultType.hmiResultTypeAnalog;
            CliAnything.WinCC.Utils.StepLog.Write("    else " + Table.Fmt(t.Else));
            using (Prof.Scope("dialog: ElseCase")) dd.AnalogResultInfos.ElseCase = t.Else;
            using (Prof.Scope("dialog: add rows"))
                foreach (var row in t.Rows()) { CliAnything.WinCC.Utils.StepLog.Write("    add " + row.Key.ToString("R", CultureInfo.InvariantCulture) + " -> " + Table.Fmt(row.Value)); using (Prof.Scope("dialog: one row")) dd.AnalogResultInfos.Add(row.Key, row.Value); }
            CliAnything.WinCC.Utils.StepLog.Write("    trigger");
            // collect first, then change (changing items while enumerating their collection can crash the Graphics Designer)
            using (Prof.Scope("dialog: trigger on change"))
            {
                var triggers = new List<HMIVariableTrigger>();
                foreach (HMIVariableTrigger v in dd.Trigger.VariableTriggers) triggers.Add(v);
                foreach (var v in triggers) if (v.CycleType != HMIVariableCycleType.hmiVariableCycleTypeOnChange) v.CycleType = HMIVariableCycleType.hmiVariableCycleTypeOnChange;
            }
            using (Prof.Scope("dialog: Compiled check")) if (!dd.Compiled) throw new InvalidOperationException(Convert.ToString(o.ObjectName.value) + "." + prop + ": dynamic dialog does not compile");
        }

        /// <summary>Evaluates a dialog read back from WinCC: first row (ascending RangeTo) with value &lt;= RangeTo, else ElseCase.</summary>
        static object Eval(List<KeyValuePair<double, object>> rows, object otherwise, double v)
        {
            foreach (var r in rows) if (v <= r.Key) return r.Value;
            return otherwise;
        }

        public static string CheckDialog(HMIObject o, string prop, string tag, Table t, IEnumerable<int> codes)
        {
            object dyn = null;
            try { dyn = Designer.Prop(o, prop).Dynamic; } catch (COMException) { }
            var dd = dyn as HMIDynamicDialog;
            if (dd == null) return prop + ": no dynamic dialog";
            if (dd.SourceCode.Trim().Replace(" ", "") != Expr(tag).Replace(" ", "")) return prop + ": expression " + dd.SourceCode + ", expected " + Expr(tag);
            if (!dd.Compiled) return prop + ": not compiled";
            foreach (HMIVariableTrigger v in dd.Trigger.VariableTriggers)
                if (v.CycleType != HMIVariableCycleType.hmiVariableCycleTypeOnChange) return prop + ": trigger " + v.CycleType + " (must be on change)";
            // as the Runtime reads it: items 1..Count-1 are the ranges, the last item is the built-in "other" entry (value = ElseCase)
            var infos = dd.AnalogResultInfos;
            int count = infos.Count;
            if (count < 1) return prop + ": dialog has no entries";
            object otherwise = infos.ElseCase;
            if (Table.Fmt(infos[count].value) != Table.Fmt(otherwise)) return prop + ": last entry is '" + Table.Fmt(infos[count].value) + "', not the built-in 'other' entry '" + Table.Fmt(otherwise) + "'";
            var rows = new List<KeyValuePair<double, object>>();
            for (int k = 1; k < count; k++) rows.Add(new KeyValuePair<double, object>(infos[k].RangeTo, infos[k].value));
            rows = rows.OrderBy(r => r.Key).ToList();
            foreach (double v in t.Probes().Concat(codes.Select(c => (double)c)).Distinct())
            {
                string got = Table.Fmt(Eval(rows, otherwise, v)), want = Table.Fmt(t.At(v));
                if (got != want) return prop + ": at " + v.ToString("R", CultureInfo.InvariantCulture) + " gives '" + got + "', expected '" + want + "' (" + rows.Count + " rows, else '" + Table.Fmt(otherwise) + "')";
            }
            return null;
        }
    }

    /// <summary>Writes the three-level framework into WinCC: generated frame pictures (whole) and Start (in place).</summary>
    public sealed partial class FrameBuilder
    {
        readonly NavModel m;
        readonly Application app;
        readonly string gracs, stageDir, tag;
        readonly List<string> staged = new List<string>();
        int stageNo;
        readonly string runId = Guid.NewGuid().ToString("N").Substring(0, 6);
        public readonly List<string> Log = new List<string>();

        public FrameBuilder(NavModel model, Application application, string workDir)
        {
            m = model; app = application; gracs = app.ApplicationDataPath; tag = m.C.StateTag;
            stageDir = Path.Combine(workDir, @"nav\stage");
            Directory.CreateDirectory(stageDir);
            foreach (string old in Directory.GetFiles(stageDir, "nav_*.png")) { try { File.Delete(old); } catch (IOException) { } }
        }

        static void Say(string s) { Console.WriteLine(s); }

        /// <summary>Read-only checks before anything is written.</summary>
        public List<string> Check()
        {
            var bad = new List<string>();
            var c = m.C;
            if (!File.Exists(c.AbsPath(c.BackgroundImage))) bad.Add("background image missing: " + c.AbsPath(c.BackgroundImage));
            foreach (var o in m.All.SelectMany(p => p.Objects).Where(o => o.Kind == "status").GroupBy(o => o.List).Select(g => g.First()))
                for (int i = 0; i <= 1; i++)
                    if (!File.Exists(Path.Combine(gracs, ListPicture(o.List, i)))) bad.Add("graphic list picture missing: " + ListPicture(o.List, i) + " (graphiclist apply, then project restart-designer)");
            foreach (var p in c.Pages) if (!File.Exists(Path.Combine(gracs, p.Picture))) bad.Add("page missing: " + p.Picture);
            if (!File.Exists(Path.Combine(gracs, c.Framework))) bad.Add("main frame missing: " + c.Framework);
            foreach (var p in m.Generated)
            {
                Document open = OpenDoc(p.Name);
                if (open != null && open.Modified) bad.Add(p.Name + " is open in the Graphics Designer with unsaved changes; save or close it first");
            }
            foreach (var p in m.JumpPics)
            {
                if (!File.Exists(Path.Combine(gracs, p.Name))) { bad.Add("jump page missing: " + p.Name); continue; }
                Document open = OpenDoc(p.Name);
                if (open != null && open.Modified) bad.Add(p.Name + " is open in the Graphics Designer with unsaved changes; save or close it first (jump areas are added to it)");
            }
            return bad;
        }

        string ListPicture(string list, int index)
        {
            return Path.Combine(m.C.GracsSubdir, list, m.C.ListPrefix + list + "_" + index.ToString("00", CultureInfo.InvariantCulture) + ".png");
        }

        Document OpenDoc(string name)
        {
            foreach (Document d in app.Documents) if (string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        public void Backup(string dir, IEnumerable<Pic> extra = null)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            foreach (var p in m.All.Concat(extra ?? new Pic[0]))
            {
                string src = Path.Combine(gracs, p.Name);
                if (!File.Exists(src)) continue;
                string dst = Path.Combine(dir, Path.GetFileNameWithoutExtension(p.Name) + "_" + stamp + ".Pdl");
                File.Copy(src, dst, true);
                Say("backup " + dst);
            }
        }

        string Stage(int[] screenRect)
        {
            var c = m.C;
            string file = Path.Combine(stageDir, "nav_" + runId + "_" + (++stageNo).ToString("000", CultureInfo.InvariantCulture) + ".png");
            using (var src = new Bitmap(c.AbsPath(c.BackgroundImage)))
            using (var crop = new Bitmap(screenRect[2], screenRect[3], PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(crop))
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.DrawImage(src, new Rectangle(0, 0, screenRect[2], screenRect[3]),
                        new Rectangle(screenRect[0] - c.BackgroundRect[0], screenRect[1] - c.BackgroundRect[1], screenRect[2], screenRect[3]), GraphicsUnit.Pixel);
                }
                crop.Save(file, ImageFormat.Png);
            }
            staged.Add(Path.GetFileName(file));
            return file;
        }

        static void Common(HMIObject o)
        {
            Designer.TrySet(o, "GlobalShadow", false);
            Designer.TrySet(o, "GlobalColorScheme", false);
        }

        HMIObject Create(Designer d, Obj o)
        {
            switch (o.Kind)
            {
                case "image":
                {
                    HMIObject g = d.Add("HMIGraphicObject", o.Name, o.X, o.Y, o.W, o.H);
                    Designer.Set(g, "FillStyle", 65536); Designer.Set(g, "BorderWidth", 0); Designer.TrySet(g, "KeepAspectRatio", false); Common(g);
                    Designer.Set(g, "PicReferenced", false);
                    Designer.Set(g, "PictureName", Stage(o.ImageSource));
                    return g;
                }
                case "rect":
                case "hit":
                {
                    HMIObject r = d.Add("HMIRectangle", o.Name, o.X, o.Y, o.W, o.H);
                    Designer.Set(r, "BorderWidth", 0); Common(r);
                    Designer.Set(r, "BackColor", o.Kind == "hit" ? 16777215 : o.Props["BackColor"]);
                    Designer.Set(r, "Transparency", o.Kind == "hit" ? 100 : o.Props.ContainsKey("Transparency") ? o.Props["Transparency"] : 0);
                    if (o.Props.ContainsKey("Visible")) Designer.Set(r, "Visible", o.Props["Visible"]);
                    return r;
                }
                case "text":
                {
                    HMIObject t = d.Add("HMIStaticText", o.Name, o.X, o.Y, o.W, o.H);
                    Designer.Set(t, "BorderWidth", 0); Designer.Set(t, "FillStyle", 65536); Common(t); Designer.TrySet(t, "Transparency", 0);
                    foreach (var kv in o.Props) Designer.Set(t, kv.Key, kv.Value);
                    return t;
                }
                case "status":
                {
                    HMIObject s = d.Add("HMIStatusDisplay", o.Name, o.X, o.Y, o.W, o.H);
                    Designer.Set(s, "GraphicList", m.C.ListPrefix + o.List);
                    Designer.Set(s, "BasePicture", ListPicture(o.List, 0));
                    Designer.Set(s, "BasePicReferenced", true);
                    Designer.Set(s, "Index", o.Props["Index"]);
                    Designer.TrySet(s, "BorderWidth", 0); Common(s);
                    return s;
                }
                case "picwin":
                {
                    HMIObject w = d.Add("HMIPictureWindow", o.Name, o.X, o.Y, o.W, o.H);
                    foreach (var kv in new Dictionary<string, object> { { "Caption", false }, { "WindowBorder", false }, { "Sizeable", false }, { "Moveable", false }, { "MaximizeButton", false },
                                                                        { "CloseButton", false }, { "OnTop", false }, { "ScrollBars", false }, { "AdaptSize", false }, { "AdaptPicture", true },
                                                                        { "Zoom", 100 }, { "OffsetLeft", 0 }, { "OffsetTop", 0 }, { "IndependentWindow", false } })
                        Designer.TrySet(w, kv.Key, kv.Value);
                    Designer.Set(w, "PictureName", o.Picture);
                    return w;
                }
            }
            throw new InvalidOperationException("cannot create " + o.Kind + " " + o.Name);
        }

        void Wire(HMIObject h, Obj o)
        {
            foreach (string ev in Kit.ClickEvents) Kit.Clear(Kit.Event(h, ev));
            foreach (var l in o.Links) Kit.Connect(Kit.Event(h, l.Event), l, tag);
        }

        void Dynamics(HMIObject h, Obj o)
        {
            foreach (var kv in o.Dyns) Kit.Dialog(h, kv.Key, o.Tag ?? tag, kv.Value);
        }

        /// <summary>Generated picture: created from scratch and saved over the old file (backed up before).</summary>
        public void Write(Pic p)
        {
            string path = Path.Combine(gracs, p.Name);
            Document open = OpenDoc(p.Name);
            if (open != null)
            {
                if (open.Modified) throw new InvalidOperationException(p.Name + " has unsaved changes in the Graphics Designer");
                open.Close();
            }
            var before = new HashSet<string>(Directory.GetFiles(gracs).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            if (VbaHost.Enabled && WriteInDesigner(p, path)) { CleanStaged(before); return; }   // false: the helper is not available, the COM way below
            Document doc; using (Prof.Scope("nav write: new document")) doc = app.Documents.Add(HMIOpenDocumentType.hmiOpenDocumentTypeVisible);
            bool saved = false;
            try
            {
                var d = new Designer(app, doc);
                doc.Properties["Width"].value = p.W; doc.Properties["Height"].value = p.H;
                doc.Properties["BackColor"].value = m.C.Color("background");
                try { doc.Properties["GlobalColorScheme"].value = false; } catch (Exception) { }
                foreach (var o in p.Objects)
                {
                    HMIObject h;
                    using (Prof.Scope("nav write: create object (" + o.Kind + ")")) h = Create(d, o);
                    using (Prof.Scope("nav write: dynamic dialogs")) Dynamics(h, o);
                    if (o.Kind == "hit") using (Prof.Scope("nav write: direct connections")) Wire(h, o);
                }
                using (Prof.Scope("nav write: picture-open connection")) if (p.OpenCode != null) Kit.Connect(Kit.OpenEvent(doc), new Link { Event = "OnOpen", Constant = p.OpenCode }, tag);
                doc.Selection.DeselectAll();
                using (Prof.Scope("nav write: SaveAs")) doc.SaveAs(path);
                saved = true;
                Say("wrote " + p.Name + " (" + p.Role + "): " + p.Objects.Count + " objects" + (p.OpenCode != null ? ", on open " + tag + " = " + p.OpenCode : ""));
            }
            finally { try { doc.Close(); } catch (Exception) { } }
            if (saved) CleanStaged(before);
        }

        /// <summary>Background images copied into GraCS while a picture was written are removed again.</summary>
        void CleanStaged(HashSet<string> before)
        {
            foreach (string n in staged)
            {
                string copy = Path.Combine(gracs, n);
                if (!before.Contains(n) && File.Exists(copy)) { try { File.Delete(copy); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
        }


        /// <summary>
        /// Jump areas of one content page, changed in place: a transparent rectangle per jump on top of the page (objects with these names are replaced),
        /// OnClick = direct connection "code of the target" -> state tag. Popup windows of the page stay above.
        /// </summary>
        public void Jumps(Pic p)
        {
            Document doc = OpenDoc(p.Name);
            bool here = doc == null;
            if (here) doc = app.Documents.Open(Path.Combine(gracs, p.Name), HMIOpenDocumentType.hmiOpenDocumentTypeVisible);
            else if (doc.Modified) throw new InvalidOperationException(p.Name + " has unsaved changes in the Graphics Designer");
            try
            {
                var d = new Designer(app, doc);
                int pw = Convert.ToInt32(doc.Properties["Width"].value, CultureInfo.InvariantCulture), ph = Convert.ToInt32(doc.Properties["Height"].value, CultureInfo.InvariantCulture);
                foreach (var o in p.Objects)
                    if (o.X + o.W > pw || o.Y + o.H > ph) throw new InvalidOperationException(p.Name + ": jump " + o.Name + " (" + o.X + "," + o.Y + " " + o.W + "x" + o.H + ") lies outside the picture (" + pw + "x" + ph + ")");
                if (VbaHost.Enabled && JumpsInDesigner(p, doc)) return;   // false: no helper, the COM way below
                foreach (var o in p.Objects)
                {
                    d.Delete(o.Name);
                    HMIObject h = Create(d, new Obj { Kind = "hit", Name = o.Name, X = o.X, Y = o.Y, W = o.W, H = o.H });
                    Wire(h, o);
                }
                int pop = CliAnything.WinCC.Modules.Popups.PopupModel.KeepOnTop(doc);
                doc.Selection.DeselectAll();
                doc.Save();
                Say("saved " + p.Name + ": " + p.Objects.Count + " jump area(s) " + string.Join(", ", p.Objects.Select(o => o.Name + " -> " + o.Links[0].Constant)) + (pop > 0 ? "; " + pop + " popup object(s) kept on top" : ""));
            }
            finally { if (here) doc.Close(); }
        }

        static readonly Regex OldNav = new Regex("^(Nav2_.*|Nav3_.*|Nav_Hit_.*|Nav_State_.*|Nav_Next_.*|Nav_Empty|Nav_Content|" + NavModel.DimName + "|" + NavModel.Frame2 + ")$");

        /// <summary>Start: old navigation objects out, design objects under the level-2 window hidden, window + tab dialogs + station clicks in.</summary>
        public void Main()
        {
            var c = m.C; var p = m.Main;
            Document doc = OpenDoc(p.Name);
            bool here = doc == null;
            if (here) doc = app.Documents.Open(Path.Combine(gracs, p.Name), HMIOpenDocumentType.hmiOpenDocumentTypeVisible);
            else if (doc.Modified) Say(p.Name + " has unsaved edits in the Graphics Designer; they are saved too");
            try
            {
                if (VbaHost.Enabled && MainInDesigner(p, doc)) return;   // false: no helper, the COM way below
                var d = new Designer(app, doc);
                var tabRects = new Dictionary<int, int[]>();
                foreach (var s in c.Stations)
                {
                    HMIObject bg = d.Get("Nav_TabBg_" + s.Tab);
                    tabRects[s.TabNo] = new[] { Designer.Int(bg, "Left"), Designer.Int(bg, "Top"), Designer.Int(bg, "Width"), Designer.Int(bg, "Height") };
                }
                var names = new List<string>();
                foreach (HMIObject o in doc.HMIObjects) names.Add(Convert.ToString(o.ObjectName.value));
                int removed = 0;
                foreach (string n in names.Where(n => OldNav.IsMatch(n))) if (d.Delete(n)) removed++;
                Say("removed " + removed + " navigation object(s) of the single-frame layout");
                int[] w = c.L2Window; int hidden = 0;
                foreach (HMIObject o in doc.HMIObjects)
                {
                    int x = Designer.Int(o, "Left"), y = Designer.Int(o, "Top"), ww = Designer.Int(o, "Width"), hh = Designer.Int(o, "Height");
                    bool inside = x >= w[0] && y >= w[1] && x + ww <= w[0] + w[2] && y + hh <= w[1] + w[3];
                    if (Convert.ToString(o.ObjectName.value).StartsWith("Pop_", StringComparison.Ordinal)) inside = false;   // popup windows (popup apply) stay
                    if (inside && Convert.ToBoolean(Designer.Value(o, "Visible"))) { Designer.Set(o, "Visible", false); hidden++; }
                }
                Say("hid " + hidden + " design object(s) under the level-2 window (level-2 bar, sidebar, divider of the old layout)");
                foreach (var o in p.Objects)
                {
                    if (o.Kind == "existing")
                    {
                        HMIObject h = d.Get(o.Name);
                        foreach (var kv in o.Props) { Kit.RemoveDynamic(h, kv.Key); Designer.Set(h, kv.Key, kv.Value); }
                        Dynamics(h, o);
                    }
                    else if (o.Kind == "hit")
                    {
                        int[] r = tabRects[o.OverTab];
                        var hit = new Obj { Kind = "hit", Name = o.Name, X = r[0], Y = r[1], W = r[2], H = r[3] };
                        HMIObject h = Create(d, hit);
                        Wire(h, o);
                    }
                    else { HMIObject h = Create(d, o); Dynamics(h, o); }
                }
                doc.Selection.DeselectAll();
                doc.Save();
                Say("saved " + p.Name + ": window " + NavModel.Frame2 + " shows " + p.WindowObj.Picture + ", " + c.Stations.Count + " station tabs switch it by direct connection");
            }
            finally { if (here) doc.Close(); }
        }
    }
}
