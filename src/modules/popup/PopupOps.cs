using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Modules.Nav;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Popups
{
    /// <summary>Write and verify on the one-pass dump / snapshot inside the Designer; the COM way (PopupWriter.RemoveGenerated / Write / Verify) is the reference and the fallback.</summary>
    public sealed partial class PopupWriter
    {
        static int Int(object v) { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
        static bool Bool(object v) { return v != null && Convert.ToBoolean(v, CultureInfo.InvariantCulture); }

        /// <summary>RemoveGenerated + Write as one op list. False: the helper is not available, nothing was changed. A failing op throws (nothing is saved).</summary>
        public bool WriteInDesigner(Designer d, PPic p, out int removed)
        {
            removed = 0;
            var rows = Inspect.FastRows(d.Doc);
            if (rows == null) return false;
            var byName = new Dictionary<string, Inspect.ObjRow>(StringComparer.Ordinal);
            foreach (var r in rows) if (!byName.ContainsKey(r.Name)) byName[r.Name] = r;
            var ops = new OpList();
            var old = rows.Where(r => r.Name.StartsWith(PopupModel.Prefix, StringComparison.Ordinal)).Select(r => r.Name).ToList();
            foreach (string n in old) ops.Delete(n);
            removed = old.Count;
            foreach (var o in p.Objects)
            {
                string step = "create";
                try
                {
                    switch (o.Kind)
                    {
                        case "picwin":
                            ops.Add("HMIPictureWindow", o.Name, o.X, o.Y, o.W, o.H);
                            foreach (var kv in new Dictionary<string, object> { { "Caption", false }, { "WindowBorder", false }, { "Sizeable", false }, { "Moveable", false }, { "MaximizeButton", false },
                                                                                { "CloseButton", false }, { "ScrollBars", false }, { "AdaptSize", false }, { "AdaptPicture", true }, { "Zoom", 100 },
                                                                                { "OffsetLeft", 0 }, { "OffsetTop", 0 }, { "IndependentWindow", false } })
                                ops.TrySet(o.Name, kv.Key, kv.Value);
                            ops.Set(o.Name, "OnTop", true);
                            ops.Set(o.Name, "PictureName", o.Props["PictureName"]);
                            ops.Set(o.Name, "Visible", o.Props["Visible"]);
                            break;
                        case "hit":
                        {
                            ops.Add("HMIRectangle", o.Name, o.X, o.Y, o.W, o.H);
                            ops.Set(o.Name, "BorderWidth", 0); ops.Set(o.Name, "BackColor", 16777215); ops.Common(o.Name); ops.Set(o.Name, "Transparency", 100);
                            object v;
                            if (o.Props.TryGetValue("Operation", out v)) ops.Set(o.Name, "Operation", v);
                            if (o.Props.TryGetValue("Visible", out v)) ops.Set(o.Name, "Visible", v);
                            break;
                        }
                        case "dim":
                            ops.Add("HMIRectangle", o.Name, 0, 0, Int(d.Doc.Properties["Width"].value), Int(d.Doc.Properties["Height"].value));
                            ops.Set(o.Name, "BorderWidth", 0); ops.Common(o.Name);
                            ops.Set(o.Name, "BackColor", o.Props["BackColor"]); ops.Set(o.Name, "Transparency", o.Props["Transparency"]); ops.Set(o.Name, "Visible", o.Props["Visible"]);
                            break;
                        case "copy":
                        {
                            Inspect.ObjRow src;
                            if (!byName.TryGetValue(o.Source, out src)) throw new InvalidOperationException("object not found: " + o.Source);
                            ops.Add(src.Type, o.Name, src.X, src.Y, src.W, src.H);
                            ops.CopyProps(o.Source, o.Name, CopyProps);
                            if (src.Type == "HMIStaticText") ops.CopyLang(o.Source, o.Name);
                            ops.Common(o.Name);
                            ops.Set(o.Name, "Visible", true);      // the original may be hidden by an earlier run
                            ops.Set(o.Source, "Visible", false);
                            break;
                        }
                        default: throw new InvalidOperationException("cannot create " + o.Kind + " " + o.Name);
                    }
                    foreach (var kv in o.Dyns) { step = "dynamic dialog " + kv.Key + " on " + kv.Value.Tag; ops.Dialog(o.Name, kv.Key, kv.Value.Tag, kv.Value.Table); }
                    if (o.Kind == "hit") { step = "click events"; ops.Wire(o.Name, o.Links, null); }
                }
                catch (Exception ex)
                {
                    while (ex.InnerException != null) ex = ex.InnerException;
                    throw new InvalidOperationException(p.Name + ": " + o.Name + " (" + o.Kind + "): " + step + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            if (p.Objects.Any(o => o.Kind == "hit" || o.Kind == "dim" || o.Kind == "copy")) ops.OnTop(PopupModel.Prefix);
            if (p.CloseLink != null) ops.CloseConnect(p.CloseLink, p.CloseLink.Tag);
            if (!ops.Run(d.App, d.Doc)) throw new InvalidOperationException(p.Name + ": " + VbaHost.LastError);
            return true;
        }

        /// <summary>The checks of Verify on a snapshot (one pass inside the Designer); null when the helper is not available.</summary>
        public List<string> VerifyFast(Designer d, PPic p, Dictionary<string, int> counts)
        {
            var req = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var o in p.Objects)
                if (seen.Add(o.Name)) req.Add(o.Name + "\t" + string.Join(",", o.Dyns.Keys) + "\t" + (o.Kind == "hit" ? string.Join(",", Kit.ClickEvents) : ""));
            foreach (var o in p.Objects) if (o.Kind == "copy" && seen.Add(o.Source)) req.Add(o.Source + "\t\t");
            Snap s;
            using (Prof.Scope("popup verify: snapshot in the Designer")) s = Snap.Read(d.App, d.Doc.Name, req, null);
            if (s == null) return null;
            var gen = p.Objects.Where(o => o.Kind == "hit" || o.Kind == "dim" || o.Kind == "copy").Select(o => o.Name).ToList();
            List<Inspect.ObjRow> all = null;
            if (gen.Count > 0) { all = Inspect.FastRows(d.Doc); if (all == null) return null; }
            var bad = new List<string>();
            Action<string> fail = m => bad.Add(p.Name + ": " + m);
            int w = s.W, hh = s.H;
            foreach (var o in p.Objects)
            {
                ObjSnap h;
                if (!s.Objs.TryGetValue(o.Name, out h) || !h.Found) { fail(o.Name + " missing (popup apply)"); continue; }
                counts["objects"]++;
                int[] r = { Int(h.P("Left")), Int(h.P("Top")), Int(h.P("Width")), Int(h.P("Height")) };
                ObjSnap src = null;
                if (o.Kind == "copy" && (!s.Objs.TryGetValue(o.Source, out src) || !src.Found)) { fail("design object " + o.Source + " of " + o.Name + " missing"); continue; }
                int[] want = o.Kind == "dim" ? new[] { 0, 0, w, hh } : o.Kind == "copy" ? new[] { Int(src.P("Left")), Int(src.P("Top")), Int(src.P("Width")), Int(src.P("Height")) } : new[] { o.X, o.Y, o.W, o.H };
                if (!r.SequenceEqual(want)) fail(o.Name + " at " + string.Join(",", r) + ", expected " + string.Join(",", want));
                if (o.Kind == "copy")
                {
                    if (Bool(src.P("Visible"))) fail(o.Source + " (design object under " + o.Name + ") still visible");
                    if (!Bool(h.P("Visible"))) fail(o.Name + " is hidden");
                    if (h.Type != src.Type) fail(o.Name + " is " + h.Type + ", design object " + src.Type);
                }
                if (o.Kind == "hit" && Int(h.P("Transparency")) != 100) fail(o.Name + " is not transparent");
                if (o.Kind == "dim")
                {
                    if (Int(h.P("Transparency")) != Convert.ToInt32(o.Props["Transparency"])) fail(o.Name + " transparency " + h.P("Transparency"));
                    if (Int(h.P("BackColor")) != Convert.ToInt32(o.Props["BackColor"])) fail(o.Name + " colour " + h.P("BackColor"));
                }
                if (o.Kind == "picwin")
                {
                    if (!Bool(h.P("OnTop"))) fail(o.Name + " is not on top");
                    if (!string.Equals(Convert.ToString(h.P("PictureName")), Convert.ToString(o.Props["PictureName"]), StringComparison.OrdinalIgnoreCase)) fail(o.Name + " shows " + h.P("PictureName"));
                    if (Bool(h.P("IndependentWindow"))) fail(o.Name + " is an independent window");
                }
                foreach (var kv in o.Dyns) { counts["dialogs"]++; string e = Snap.CheckDialog(h, kv.Key, kv.Value.Tag, kv.Value.Table, kv.Value.Codes); if (e != null) fail(o.Name + "." + e); }
                if (o.Kind == "hit")
                    foreach (string ev in Kit.ClickEvents)
                    {
                        var l = o.Links.FirstOrDefault(x => x.Event == ev);
                        EvSnap e;
                        if (!h.Ev.TryGetValue(ev, out e)) { fail(o.Name + ": has no event " + ev); continue; }
                        if (l == null) { int k = e.Acts.Count; if (k > 0) fail(o.Name + "." + ev + ": " + k + " unexpected action(s)"); continue; }
                        counts["links"]++;
                        string err = Snap.CheckConnection(e, ev, l, l.Tag);
                        if (err != null) fail(o.Name + "." + err);
                    }
            }
            if (p.CloseLink != null)
            {
                counts["links"]++;
                string err = s.Close == null ? "has no picture-close event" : Snap.CheckConnection(s.Close, s.CloseName, p.CloseLink, p.CloseLink.Tag);
                if (err != null) fail("picture close: " + err);
            }
            // z-order: generated objects above everything else, click areas above the copies, the dim last
            if (gen.Count > 0)
            {
                var z = all.Where(r => r.Group == null).Select(r => r.Name).ToList();   // top-level objects, bottom to top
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