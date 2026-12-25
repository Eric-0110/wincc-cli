using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GRAFEXELib;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>Read-only: every framework picture equals the model (objects, windows, direct connections, dialog tables, OnOpen).</summary>
    public static class FrameVerify
    {
        /// <summary>only: pictures to check (default all); done(picture, failures of that picture) after each one.</summary>
        public static List<string> Run(NavModel m, Application app, Dictionary<string, object> data, IEnumerable<Pic> only = null, Action<Pic, int> done = null)
        {
            var bad = new List<string>();
            var codes = m.Codes().Select(k => k.Key).ToList();
            int links = 0, dialogs = 0, objects = 0;
            foreach (var p in only ?? m.All)
            {
                int before = bad.Count;
                string path = Path.Combine(app.ApplicationDataPath, p.Name);
                if (!File.Exists(path)) { bad.Add(p.Name + " missing (nav apply)"); if (done != null) done(p, 1); continue; }
                Document doc = null; bool here = false;
                foreach (Document d in app.Documents) if (string.Equals(d.Name, p.Name, StringComparison.OrdinalIgnoreCase)) doc = d;
                if (doc == null) { doc = app.Documents.Open(path, HMIOpenDocumentType.hmiOpenDocumentTypeInvisible); here = true; }
                try
                {
                    var d = new Designer(app, doc);
                    Action<string> fail = s => bad.Add(p.Name + ": " + s);
                    if (!p.Existing)
                    {
                        int w = Convert.ToInt32(doc.Properties["Width"].value), h = Convert.ToInt32(doc.Properties["Height"].value);
                        if (w != p.W || h != p.H) fail("size " + w + "x" + h + ", expected " + p.W + "x" + p.H);
                        int n = doc.HMIObjects.Count;
                        if (n != p.Objects.Count) fail(n + " objects, expected " + p.Objects.Count);
                    }
                    foreach (var o in p.Objects)
                    {
                        HMIObject h = d.Find(o.Name);
                        if (h == null) { fail(o.Name + " missing"); continue; }
                        objects++;
                        if (o.Kind != "existing" && o.Kind != "hit" || o.Kind == "hit" && !p.Existing)
                        {
                            int x = Designer.Int(h, "Left"), y = Designer.Int(h, "Top"), w = Designer.Int(h, "Width"), hh = Designer.Int(h, "Height");
                            if (x != o.X || y != o.Y || w != o.W || hh != o.H) fail(o.Name + " at " + x + "," + y + " " + w + "x" + hh + ", expected " + o.X + "," + o.Y + " " + o.W + "x" + o.H);
                        }
                        if (o.Kind == "status" && Convert.ToString(Designer.Value(h, "GraphicList")) != m.C.ListPrefix + o.List) fail(o.Name + " graphic list " + Designer.Value(h, "GraphicList"));
                        if (o.Kind == "picwin" && !string.Equals(Convert.ToString(Designer.Value(h, "PictureName")), o.Picture, StringComparison.OrdinalIgnoreCase)) fail(o.Name + " shows " + Designer.Value(h, "PictureName") + ", expected " + o.Picture);
                        if (o.Kind == "text" && Convert.ToString(Designer.Value(h, "Text")) != Convert.ToString(o.Props["Text"])) fail(o.Name + " text '" + Designer.Value(h, "Text") + "'");
                        if (o.Kind != "existing" && !p.Existing && !o.Dyns.ContainsKey("Visible") && !Convert.ToBoolean(Designer.Value(h, "Visible"))) fail(o.Name + " is hidden");
                        if (o.Props.ContainsKey("Transparency") && Convert.ToInt32(Designer.Value(h, "Transparency")) != Convert.ToInt32(o.Props["Transparency"])) fail(o.Name + " transparency " + Designer.Value(h, "Transparency") + ", expected " + o.Props["Transparency"]);
                        foreach (var kv in o.Dyns) { dialogs++; string e = Kit.CheckDialog(h, kv.Key, o.Tag ?? m.C.StateTag, kv.Value, o.Tag != null ? m.OverlayCodes : codes); if (e != null) fail(o.Name + "." + e); }
                        if (o.Kind == "hit")
                        {
                            if (Convert.ToInt32(Designer.Value(h, "Transparency")) != 100) fail(o.Name + " is not transparent");
                            foreach (string ev in Kit.ClickEvents)
                            {
                                var l = o.Links.FirstOrDefault(x => x.Event == ev);
                                HMIEvent e = Kit.Event(h, ev);
                                if (l == null) { int k = Kit.Actions(e).Count; if (k > 0) fail(o.Name + "." + ev + ": " + k + " unexpected action(s)"); continue; }
                                links++;
                                string err = Kit.CheckConnection(e, l, m.C.StateTag);
                                if (err != null) fail(o.Name + "." + err);
                            }
                        }
                    }
                    if (p.Find(NavModel.DimName) != null)
                    {
                        string last = null; foreach (HMIObject o in doc.HMIObjects) { string n = Convert.ToString(o.ObjectName.value); if (!n.StartsWith("Pop_", StringComparison.Ordinal)) last = n; }   // popup windows (popup apply) lie above
                        if (last != NavModel.DimName) fail(NavModel.DimName + " is not the top-most object (" + last + " is above it): nav apply");
                    }
                    var open = Kit.OpenEvent(doc);
                    if (p.OpenCode != null) { links++; string err = Kit.CheckConnection(open, new Link { Event = "OnOpen", Constant = p.OpenCode }, m.C.StateTag); if (err != null) fail(err); }
                    else if (!p.Existing && Kit.Actions(open).Count > 0) fail("unexpected picture-open action");
                    if (p.Existing)
                        foreach (HMIObject o in doc.HMIObjects)
                        {
                            string n = Convert.ToString(o.ObjectName.value);
                            if ((n.StartsWith("Nav2_") || n.StartsWith("Nav3_") || n.StartsWith("Nav_State_") || n == "Nav_Content" || n == "Nav_Empty" || n.StartsWith("Nav_Next_")) && p.Find(n) == null)
                                fail(n + " is left over from the single-frame layout");
                        }
                }
                finally { if (here) doc.Close(); }
                if (done != null) done(p, bad.Count - before);
            }
            data["pictures"] = m.All.Count(); data["objects_checked"] = objects; data["direct_connections"] = links; data["dynamic_dialogs"] = dialogs;
            return bad;
        }

        /// <summary>Read-only: every jump area is in its content page as modelled (rectangle, transparent, OnClick = code -> state tag, above the page, below the popup windows).</summary>
        public static List<string> RunJumps(NavModel m, Application app, IEnumerable<Pic> only, Action<Pic, int> done, Dictionary<string, object> data)
        {
            var bad = new List<string>();
            int checkedJumps = 0;
            foreach (var p in only)
            {
                int before = bad.Count;
                string path = Path.Combine(app.ApplicationDataPath, p.Name);
                if (!File.Exists(path)) { bad.Add(p.Name + " missing"); if (done != null) done(p, 1); continue; }
                Document doc = null; bool here = false;
                foreach (Document d in app.Documents) if (string.Equals(d.Name, p.Name, StringComparison.OrdinalIgnoreCase)) doc = d;
                if (doc == null) { using (Prof.Scope("verify: open picture")) doc = app.Documents.Open(path, HMIOpenDocumentType.hmiOpenDocumentTypeInvisible); here = true; }
                try
                {
                    var d = new Designer(app, doc);
                    Action<string> fail = s => bad.Add(p.Name + ": " + s);
                    var order = new List<string>();
                    foreach (HMIObject o in doc.HMIObjects) order.Add(Convert.ToString(o.ObjectName.value));
                    foreach (var o in p.Objects)
                    {
                        HMIObject h = d.Find(o.Name);
                        if (h == null) { fail("jump " + o.Name + " missing (nav apply)"); continue; }
                        checkedJumps++;
                        int x = Designer.Int(h, "Left"), y = Designer.Int(h, "Top"), w = Designer.Int(h, "Width"), hh = Designer.Int(h, "Height");
                        if (x != o.X || y != o.Y || w != o.W || hh != o.H) fail(o.Name + " at " + x + "," + y + " " + w + "x" + hh + ", expected " + o.X + "," + o.Y + " " + o.W + "x" + o.H);
                        if (h.Type != "HMIRectangle") fail(o.Name + " is a " + h.Type + ", expected HMIRectangle");
                        if (Convert.ToInt32(Designer.Value(h, "Transparency")) != 100) fail(o.Name + " is not transparent");
                        if (!Convert.ToBoolean(Designer.Value(h, "Visible"))) fail(o.Name + " is hidden");
                        foreach (string ev in Kit.ClickEvents)
                        {
                            var l = o.Links.FirstOrDefault(k => k.Event == ev);
                            HMIEvent e = Kit.Event(h, ev);
                            if (l == null) { int k = Kit.Actions(e).Count; if (k > 0) fail(o.Name + "." + ev + ": " + k + " unexpected action(s)"); continue; }
                            string err = Kit.CheckConnection(e, l, m.C.StateTag);
                            if (err != null) fail(o.Name + "." + err);
                        }
                        int at = order.IndexOf(o.Name);
                        foreach (string above in order.Skip(at + 1))
                            if (!above.StartsWith("Pop_", StringComparison.Ordinal) && p.Find(above) == null) { fail(o.Name + " is covered by " + above + " (nav apply puts it back on top)"); break; }
                    }
                }
                finally { if (here) doc.Close(); }
                if (done != null) done(p, bad.Count - before);
            }
            data["jump_areas_checked"] = checkedJumps;
            return bad;
        }
    }
}
