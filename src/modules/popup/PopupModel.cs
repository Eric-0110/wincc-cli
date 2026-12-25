using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using CliAnything.WinCC.Modules.Nav;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Popups
{
    /// <summary>A property that follows a tag through a dynamic dialog.</summary>
    public sealed class PDyn { public string Tag; public Table Table; public List<int> Codes; }

    /// <summary>Generated object: picwin, hit, dim, or copy (top-level copy of design object Source whose properties follow a tag; the original is hidden).</summary>
    public sealed class PObj
    {
        public string Name, Kind, Source;
        public int X, Y, W, H;                 // dim: 0 = the picture's size
        public readonly Dictionary<string, object> Props = new Dictionary<string, object>();
        public readonly Dictionary<string, PDyn> Dyns = new Dictionary<string, PDyn>();
        public readonly List<Link> Links = new List<Link>();
    }

    /// <summary>CloseLink: picture-close direct connection (a page that opens popups closes them when it is left).</summary>
    public sealed class PPic { public string Name, Role; public Link CloseLink; public readonly List<PObj> Objects = new List<PObj>(); }

    public static class PopupModel
    {
        public const string Prefix = "Pop_", DimName = "Pop_Dim";
        static string N(int v) { return v.ToString(CultureInfo.InvariantCulture); }
        static PDyn D(string tag, Table t, IEnumerable<int> codes) { return new PDyn { Tag = tag, Table = t, Codes = codes.ToList() }; }
        static PObj Hit(string name, int[] r) { return new PObj { Name = name, Kind = "hit", X = r[0], Y = r[1], W = r[2], H = r[3] }; }

        static IEnumerable<int> ProbeOf(Table t) { int max = t.Bands.Count == 0 ? 0 : t.Bands.Max(b => b.Hi); return Enumerable.Range(0, max + 2); }

        public static List<PPic> Build(PopupConfig c)
        {
            var pics = new List<PPic>();
            // host: one picture window per popup layout
            var host = new PPic { Name = c.Host, Role = "host (popup windows)" };
            foreach (var w in c.Windows)
            {
                var o = new PObj { Name = w.Name, Kind = "picwin", X = w.Rect[0], Y = w.Rect[1], W = w.Rect[2], H = w.Rect[3] };
                o.Props["PictureName"] = w.Pages[0].Picture; o.Props["Visible"] = false;
                var vis = new Table(false); foreach (var p in w.Pages) vis.Add(p.Code, p.Code, true);
                o.Dyns["Visible"] = D(c.Tag, vis, c.Probe);
                if (w.Pages.Select(p => p.Picture).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                {
                    var pn = new Table(w.Pages[0].Picture); foreach (var p in w.Pages.Skip(1)) pn.Add(p.Code, p.Code, p.Picture);
                    o.Dyns["PictureName"] = D(c.Tag, pn, c.Probe);
                }
                host.Objects.Add(o);
            }
            pics.Add(host);
            // content pages: triggers, then the dim on top
            foreach (string pic in c.ContentPictures)
            {
                var p = new PPic { Name = pic, Role = "content page (triggers" + (c.DimPictures.Contains(pic, StringComparer.OrdinalIgnoreCase) ? ", dim)" : ")") };
                foreach (var t in c.Triggers.Where(x => string.Equals(x.Picture, pic, StringComparison.OrdinalIgnoreCase)))
                {
                    var b = t.Button != null ? c.Btn(t.Button) : null;
                    var o = Hit(Prefix + "Hit_" + t.Name, t.Rect ?? b.Button.Rect);
                    o.Links.Add(new Link { Event = "OnClick", Constant = N(t.Open), Tag = c.Tag });
                    if (b != null) { o.Dyns["Operation"] = D(b.Tag, b.Operation, b.Group.Codes); o.Props["Operation"] = b.Operation.At(b.Group.Initial); }
                    p.Objects.Add(o);
                }
                if (c.DimPictures.Contains(pic, StringComparer.OrdinalIgnoreCase)) p.Objects.Add(Dim(c));
                if (c.Triggers.Any(x => string.Equals(x.Picture, pic, StringComparison.OrdinalIgnoreCase))) p.CloseLink = new Link { Event = "OnClose", Constant = "0", Tag = c.Tag };
                pics.Add(p);
            }
            // popup pictures: live copies first, click areas on top of them (close, tabs, clicks)
            foreach (var w in c.Windows)
                foreach (string pic in w.Pages.Select(x => x.Picture).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var p = new PPic { Name = pic, Role = "popup " + w.Name + " (codes " + string.Join(",", w.Pages.Where(x => string.Equals(x.Picture, pic, StringComparison.OrdinalIgnoreCase)).Select(x => x.Code)) + ")" };
                    foreach (var f in c.Follows.Where(x => string.Equals(x.Picture, pic, StringComparison.OrdinalIgnoreCase)))
                    {
                        string name = Prefix + "F_" + f.Object;
                        var o = p.Objects.FirstOrDefault(x => x.Kind == "copy" && x.Name == name);
                        if (o == null) { o = new PObj { Name = name, Kind = "copy", Source = f.Object }; p.Objects.Add(o); }
                        var t = new Table(f.Else); foreach (var kv in f.When) t.Add(kv.Key, kv.Key, kv.Value);
                        string tag = f.Tag ?? c.Tag;
                        o.Dyns[f.Property] = D(tag, t, tag == c.Tag ? c.Probe : ProbeOf(t));
                    }
                    if (w.Close != null) { var o = Hit(Prefix + "Close", w.Close); o.Links.Add(new Link { Event = "OnClick", Constant = "0", Tag = c.Tag }); p.Objects.Add(o); }
                    foreach (var pg in w.Pages.Where(x => x.Tab != null)) { var o = Hit(Prefix + "Tab_" + pg.Code, pg.Tab); o.Links.Add(new Link { Event = "OnClick", Constant = N(pg.Code), Tag = c.Tag }); p.Objects.Add(o); }
                    foreach (var k in c.Clicks.Where(x => string.Equals(x.Picture, pic, StringComparison.OrdinalIgnoreCase)))
                    {
                        var o = Hit(Prefix + k.Name, k.Rect);
                        if (k.Button != null)
                        {
                            // confirm: the press goes first (button down), closing the popup last (button up)
                            var b = c.Btn(k.Button);
                            o.Links.Add(new Link { Event = "OnLButtonDown", Constant = N(b.Pressed), Tag = b.Tag });
                            o.Links.Add(new Link { Event = "OnLButtonUp", Constant = N(k.Set), Tag = c.Tag });
                            o.Dyns["Operation"] = D(b.Tag, b.Operation, b.Group.Codes); o.Props["Operation"] = b.Operation.At(b.Group.Initial);
                        }
                        else o.Links.Add(new Link { Event = "OnClick", Constant = N(k.Set), Tag = c.Tag });
                        if (k.When != null) { o.Dyns["Visible"] = D(c.Tag, new Table(false).Add(k.When.Value, k.When.Value, true), c.Probe); o.Props["Visible"] = false; }
                        p.Objects.Add(o);
                    }
                    pics.Add(p);
                }
            return pics;
        }

        static PObj Dim(PopupConfig c)
        {
            var o = new PObj { Name = DimName, Kind = "dim" };
            o.Props["BackColor"] = c.DimColor; o.Props["Transparency"] = c.DimTransparency; o.Props["Visible"] = false;
            var t = new Table(false); foreach (int code in c.DimCodes.OrderBy(x => x)) t.Add(code, code, true);
            o.Dyns["Visible"] = D(c.Tag, t, c.Probe);
            return o;
        }

        /// <summary>Overlay objects (Pop_*) to the front, keeping their order: generators that add objects to a content page call this before saving.</summary>
        public static int KeepOnTop(Document doc)
        {
            var names = new List<string>();
            foreach (HMIObject o in doc.HMIObjects) { string n = Convert.ToString(o.ObjectName.value); if (n.StartsWith(Prefix, StringComparison.Ordinal)) names.Add(n); }
            if (names.Count == 0) return 0;
            foreach (HMIView v in doc.Views) { v.Activate(); break; }
            foreach (string n in names)
            {
                doc.Selection.DeselectAll();
                HMIObject o = doc.HMIObjects[n];
                o.Selected = true;
                doc.Selection.BringToFront();
            }
            doc.Selection.DeselectAll();
            return names.Count;
        }

        public static HMIEvent CloseEvent(Document d)
        {
            foreach (HMIEvent e in d.Events) if (e.EventType == HMIEventType.hmiEventTypePictureClose) return e;
            throw new InvalidOperationException(d.Name + " has no picture-close event");
        }

        /// <summary>Names of the top-level objects from bottom to top (group members excluded).</summary>
        public static List<string> Order(Document doc)
        {
            var z = new List<string>();
            foreach (HMIObject o in doc.HMIObjects)
            {
                object parent = null;
                try { parent = o.GroupParent; } catch (COMException) { }
                if (parent == null) z.Add(Convert.ToString(o.ObjectName.value));
            }
            return z;
        }
    }

    /// <summary>Writes and verifies the generated objects of one picture.</summary>
    public sealed partial class PopupWriter
    {
        readonly PopupConfig c; readonly Application app;
        public PopupWriter(PopupConfig config, Application application) { c = config; app = application; }

        static void Common(HMIObject o) { Designer.TrySet(o, "GlobalShadow", false); Designer.TrySet(o, "GlobalColorScheme", false); }
        static readonly string[] CopyProps = { "Text", "FontName", "FontSize", "FontBold", "FontItalic", "FontUnderline", "AlignmentLeft", "AlignmentTop", "Orientation", "WordWrap",
                                               "ForeColor", "BackColor", "BorderColor", "BorderBackColor", "BorderWidth", "BorderStyle", "FillStyle", "RoundCornerHeight", "RoundCornerWidth", "Transparency" };

        /// <summary>Read-only: problems that stop apply (missing pictures and design objects, design colours that are none of the configured values, unsaved edits).</summary>
        public List<string> Check(List<PPic> pics)
        {
            var bad = new List<string>();
            string gracs = app.ApplicationDataPath;
            foreach (var p in pics)
            {
                if (!File.Exists(Path.Combine(gracs, p.Name))) { bad.Add(p.Name + " missing in GraCS"); continue; }
                foreach (Document d in app.Documents) if (string.Equals(d.Name, p.Name, StringComparison.OrdinalIgnoreCase) && d.Modified) bad.Add(p.Name + " has unsaved changes in the Graphics Designer; save or close it first");
                var copies = p.Objects.Where(o => o.Kind == "copy").ToList();
                if (copies.Count == 0 && p.CloseLink == null) continue;
                bool here; Document doc = Utils.Backend.Open(app, p.Name, false, out here);
                try
                {
                    var d = new Designer(app, doc);
                    if (p.CloseLink != null)
                        foreach (var a in Kit.Actions(PopupModel.CloseEvent(doc)))
                        {
                            var dc = a as HMIDirectConnection;
                            if (dc == null || dc.DestinationLink.ObjectName != c.Tag) bad.Add(p.Name + ": the picture-close event already has another action (" + a.ActionType + "); popup apply would replace it");
                        }
                    foreach (var o in copies)
                    {
                        HMIObject src = d.Find(o.Source);
                        if (src == null) { bad.Add(p.Name + ": design object " + o.Source + " not found (figma convert renamed it?)"); continue; }
                        foreach (var kv in o.Dyns.Where(x => x.Key != "Text"))
                        {
                            string now = Table.Fmt(Designer.Value(src, kv.Key));
                            var values = new[] { kv.Value.Table.Else }.Concat(kv.Value.Table.Bands.Select(b => b.Value)).Select(Table.Fmt).ToList();
                            if (!values.Contains(now)) bad.Add(p.Name + ": " + o.Source + "." + kv.Key + " is " + now + " in the design, none of the configured values (" + string.Join(", ", values) + ")");
                        }
                    }
                }
                finally { if (here) doc.Close(); }
            }
            foreach (var w in c.Windows) foreach (var pg in w.Pages) if (!File.Exists(Path.Combine(gracs, pg.Picture))) bad.Add("popup picture missing: " + pg.Picture);
            return bad;
        }

        public int RemoveGenerated(Designer d)
        {
            var names = new List<string>();
            foreach (HMIObject o in d.Doc.HMIObjects) { string n = Convert.ToString(o.ObjectName.value); if (n.StartsWith(PopupModel.Prefix, StringComparison.Ordinal)) names.Add(n); }
            return names.Count(n => d.Delete(n));
        }

        HMIObject Create(Designer d, PObj o)
        {
            switch (o.Kind)
            {
                case "picwin":
                {
                    HMIObject w = d.Add("HMIPictureWindow", o.Name, o.X, o.Y, o.W, o.H);
                    foreach (var kv in new Dictionary<string, object> { { "Caption", false }, { "WindowBorder", false }, { "Sizeable", false }, { "Moveable", false }, { "MaximizeButton", false },
                                                                        { "CloseButton", false }, { "ScrollBars", false }, { "AdaptSize", false }, { "AdaptPicture", true }, { "Zoom", 100 },
                                                                        { "OffsetLeft", 0 }, { "OffsetTop", 0 }, { "IndependentWindow", false } })
                        Designer.TrySet(w, kv.Key, kv.Value);
                    Designer.Set(w, "OnTop", true);
                    Designer.Set(w, "PictureName", o.Props["PictureName"]);
                    Designer.Set(w, "Visible", o.Props["Visible"]);
                    return w;
                }
                case "hit":
                {
                    HMIObject h = d.Add("HMIRectangle", o.Name, o.X, o.Y, o.W, o.H);
                    Designer.Set(h, "BorderWidth", 0); Designer.Set(h, "BackColor", 16777215); Common(h); Designer.Set(h, "Transparency", 100);
                    object v;
                    if (o.Props.TryGetValue("Operation", out v)) Designer.Set(h, "Operation", v);
                    if (o.Props.TryGetValue("Visible", out v)) Designer.Set(h, "Visible", v);
                    return h;
                }
                case "dim":
                {
                    int w = Convert.ToInt32(d.Doc.Properties["Width"].value), hh = Convert.ToInt32(d.Doc.Properties["Height"].value);
                    HMIObject r = d.Add("HMIRectangle", o.Name, 0, 0, w, hh);
                    Designer.Set(r, "BorderWidth", 0); Common(r);
                    Designer.Set(r, "BackColor", o.Props["BackColor"]); Designer.Set(r, "Transparency", o.Props["Transparency"]); Designer.Set(r, "Visible", o.Props["Visible"]);
                    return r;
                }
                case "copy":
                {
                    HMIObject src = d.Get(o.Source);
                    HMIObject n = d.Add(src.Type, o.Name, Designer.Int(src, "Left"), Designer.Int(src, "Top"), Designer.Int(src, "Width"), Designer.Int(src, "Height"));
                    foreach (string prop in CopyProps)
                    {
                        object v;
                        try { v = Designer.Value(src, prop); } catch (MissingMemberException) { continue; } catch (COMException) { continue; }
                        Designer.TrySet(n, prop, v);
                    }
                    if (src.Type == "HMIStaticText") Buttons.ButtonBuilder.CopyLanguageTexts(src, n);
                    Common(n);
                    Designer.Set(n, "Visible", true);      // the original may be hidden by an earlier run
                    Designer.Set(src, "Visible", false);
                    return n;
                }
            }
            throw new InvalidOperationException("cannot create " + o.Kind + " " + o.Name);
        }

        public void Write(Designer d, PPic p)
        {
            foreach (var o in p.Objects)
            {
                string step = "create";
                try
                {
                    HMIObject h = Create(d, o);
                    foreach (var kv in o.Dyns) { step = "dynamic dialog " + kv.Key + " on " + kv.Value.Tag; Kit.Dialog(h, kv.Key, kv.Value.Tag, kv.Value.Table); }
                    if (o.Kind == "hit")
                    {
                        step = "click events";
                        foreach (string ev in Kit.ClickEvents) Kit.Clear(Kit.Event(h, ev));
                        foreach (var l in o.Links) Kit.Connect(Kit.Event(h, l.Event), l, l.Tag);
                    }
                }
                catch (Exception ex)
                {
                    while (ex.InnerException != null) ex = ex.InnerException;
                    throw new InvalidOperationException(p.Name + ": " + o.Name + " (" + o.Kind + "): " + step + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            if (p.Objects.Any(o => o.Kind == "hit" || o.Kind == "dim" || o.Kind == "copy")) PopupModel.KeepOnTop(d.Doc);
            if (p.CloseLink != null) { var e = PopupModel.CloseEvent(d.Doc); Kit.Clear(e); Kit.Connect(e, p.CloseLink, p.CloseLink.Tag); }
        }

        public List<string> Verify(Designer d, PPic p, Dictionary<string, int> counts)
        {
            var bad = new List<string>();
            Action<string> fail = s => bad.Add(p.Name + ": " + s);
            int w = Convert.ToInt32(d.Doc.Properties["Width"].value), hh = Convert.ToInt32(d.Doc.Properties["Height"].value);
            foreach (var o in p.Objects)
            {
                HMIObject h = d.Find(o.Name);
                if (h == null) { fail(o.Name + " missing (popup apply)"); continue; }
                counts["objects"]++;
                int[] r = { Designer.Int(h, "Left"), Designer.Int(h, "Top"), Designer.Int(h, "Width"), Designer.Int(h, "Height") };
                HMIObject src = o.Kind == "copy" ? d.Find(o.Source) : null;
                if (o.Kind == "copy" && src == null) { fail("design object " + o.Source + " of " + o.Name + " missing"); continue; }
                int[] want = o.Kind == "dim" ? new[] { 0, 0, w, hh } : o.Kind == "copy" ? new[] { Designer.Int(src, "Left"), Designer.Int(src, "Top"), Designer.Int(src, "Width"), Designer.Int(src, "Height") } : new[] { o.X, o.Y, o.W, o.H };
                if (!r.SequenceEqual(want)) fail(o.Name + " at " + string.Join(",", r) + ", expected " + string.Join(",", want));
                if (o.Kind == "copy")
                {
                    if (Convert.ToBoolean(Designer.Value(src, "Visible"))) fail(o.Source + " (design object under " + o.Name + ") still visible");
                    if (!Convert.ToBoolean(Designer.Value(h, "Visible"))) fail(o.Name + " is hidden");
                    if (h.Type != src.Type) fail(o.Name + " is " + h.Type + ", design object " + src.Type);
                }
                if (o.Kind == "hit" && Convert.ToInt32(Designer.Value(h, "Transparency")) != 100) fail(o.Name + " is not transparent");
                if (o.Kind == "dim")
                {
                    if (Convert.ToInt32(Designer.Value(h, "Transparency")) != Convert.ToInt32(o.Props["Transparency"])) fail(o.Name + " transparency " + Designer.Value(h, "Transparency"));
                    if (Convert.ToInt32(Designer.Value(h, "BackColor")) != Convert.ToInt32(o.Props["BackColor"])) fail(o.Name + " colour " + Designer.Value(h, "BackColor"));
                }
                if (o.Kind == "picwin")
                {
                    if (!Convert.ToBoolean(Designer.Value(h, "OnTop"))) fail(o.Name + " is not on top");
                    if (!string.Equals(Convert.ToString(Designer.Value(h, "PictureName")), Convert.ToString(o.Props["PictureName"]), StringComparison.OrdinalIgnoreCase)) fail(o.Name + " shows " + Designer.Value(h, "PictureName"));
                    if (Convert.ToBoolean(Designer.Value(h, "IndependentWindow"))) fail(o.Name + " is an independent window");
                }
                foreach (var kv in o.Dyns) { counts["dialogs"]++; string e = Kit.CheckDialog(h, kv.Key, kv.Value.Tag, kv.Value.Table, kv.Value.Codes); if (e != null) fail(o.Name + "." + e); }
                if (o.Kind == "hit")
                    foreach (string ev in Kit.ClickEvents)
                    {
                        var l = o.Links.FirstOrDefault(x => x.Event == ev);
                        HMIEvent e = Kit.Event(h, ev);
                        if (l == null) { int k = Kit.Actions(e).Count; if (k > 0) fail(o.Name + "." + ev + ": " + k + " unexpected action(s)"); continue; }
                        counts["links"]++;
                        string err = Kit.CheckConnection(e, l, l.Tag);
                        if (err != null) fail(o.Name + "." + err);
                    }
            }
            if (p.CloseLink != null) { counts["links"]++; string err = Kit.CheckConnection(PopupModel.CloseEvent(d.Doc), p.CloseLink, p.CloseLink.Tag); if (err != null) fail("picture close: " + err); }
            // z-order: generated objects above everything else, click areas above the copies, the dim last
            var gen = p.Objects.Where(o => o.Kind == "hit" || o.Kind == "dim" || o.Kind == "copy").Select(o => o.Name).ToList();
            if (gen.Count > 0)
            {
                var z = PopupModel.Order(d.Doc);
                int firstGen = z.FindIndex(n => n.StartsWith(PopupModel.Prefix, StringComparison.Ordinal));
                var above = firstGen < 0 ? new List<string>() : z.Skip(firstGen).Where(n => !n.StartsWith(PopupModel.Prefix, StringComparison.Ordinal)).ToList();
                if (above.Count > 0) fail(string.Join(", ", above.Take(5)) + (above.Count > 5 ? " ..." : "") + " lie above the popup objects (popup apply puts them back on top)");
                if (p.Objects.Any(o => o.Kind == "dim") && z.LastOrDefault() != PopupModel.DimName) fail(PopupModel.DimName + " is not the top-most object (" + z.LastOrDefault() + ")");
                int lastCopy = z.FindLastIndex(n => p.Objects.Any(o => o.Kind == "copy" && o.Name == n)), firstHit = z.FindIndex(n => p.Objects.Any(o => o.Kind == "hit" && o.Name == n));
                if (lastCopy >= 0 && firstHit >= 0 && lastCopy > firstHit) fail(z[lastCopy] + " lies above the click area " + z[firstHit] + " (it would catch the clicks)");
            }
            return bad;
        }
    }
}