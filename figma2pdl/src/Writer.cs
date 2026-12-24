using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using GRAFEXELib;

namespace Figma2Pdl
{
    public sealed class WriterOptions
    {
        public string ProjectFile;          // Designer must be connected to this MCP
        public string OutputDir;            // default: project GraCS
        public bool Overwrite;
        public bool EmbedImages = true;     // PicReferenced=false: the PDL is self-contained
        public bool StoreFigmaIds = true;   // UserData = figma:<node id>
        public string StageDir;             // unique-named copies of assets (WinCC imports PictureName sources into GraCS)
    }

    public sealed class WriteResult
    {
        public string PdlPath, PictureName, Project, Designer;
        public int Objects, TopLevel, Groups, Texts, Images, Svgs, Shapes, GraCSCopiesRemoved, Scripts, PictureWindows;
        public bool ReopenVerified;
        public double Seconds;
        public List<string> Warnings = new List<string>();
        public Dictionary<string, string> ObjectToFigma = new Dictionary<string, string>();
    }

    public static class PdlWriter
    {
        public static WriteResult Write(Plan plan, WriterOptions opt)
        {
            var sw = Stopwatch.StartNew();
            var r = new WriteResult();
            using (var s = new WinccSession(opt.ProjectFile, true))
            {
                r.Project = s.ProjectFile; r.Designer = s.Version;
                string dir = string.IsNullOrEmpty(opt.OutputDir) ? s.GraCS : opt.OutputDir;
                string baseName = SafeFileName(plan.PictureName);
                string path = Path.Combine(dir, baseName + ".Pdl");
                if (File.Exists(path) && !opt.Overwrite) { int k = 2; while (File.Exists(path)) path = Path.Combine(dir, baseName + "_" + (k++).ToString(CultureInfo.InvariantCulture) + ".Pdl"); }
                else if (File.Exists(path))
                {
                    Document open = s.FindOpenDocument(path);
                    if (open != null)
                    {
                        if (open.Modified) throw new InvalidOperationException("The picture is open in Graphics Designer with unsaved changes; save or close it first: " + path);
                        open.Close();
                        if (s.FindOpenDocument(path) != null) throw new InvalidOperationException("Could not close the open picture " + path);
                    }
                }
                r.PdlPath = path; r.PictureName = Path.GetFileName(path);
                foreach (string stale in s.CloseStaleCanvases()) r.Warnings.Add("Closed an unsaved empty canvas " + stale + " left by an aborted earlier run");
                string gracs = s.GraCS;
                var before = new HashSet<string>(Directory.GetFiles(gracs).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
                staged.Clear(); runId = Guid.NewGuid().ToString("N").Substring(0, 8); stageNo = 0;
                stageDir = string.IsNullOrEmpty(opt.StageDir) ? Path.Combine(Path.GetTempPath(), "figma2pdl_stage") : opt.StageDir;
                Directory.CreateDirectory(stageDir);
                foreach (string old in Directory.GetFiles(stageDir, "f2p_*")) { try { File.Delete(old); } catch (IOException) { } }
                var canvas = new PdlCanvas(s);
                Document d = canvas.Doc;
                bool saved = false;
                try
                {
                    Props.Set(d, "Width", plan.Width); Props.Set(d, "Height", plan.Height);
                    Props.Set(d, "BackColor", Rgba.FromHex(plan.Background).Ole);
                    Props.TrySet(d, "GlobalColorScheme", false);
                    var top = new List<HMIObject>();
                    foreach (var item in plan.Items) { var o = Create(canvas, item, opt, r); if (o != null) top.Add(o); }
                    d.Selection.DeselectAll();
                    r.TopLevel = d.HMIObjects.Count;
                    d.SaveAs(path); saved = true;
                }
                finally { try { d.Close(); } catch (Exception) { } }
                if (saved)
                {
                    Document re = s.App.Documents.Open(path, HMIOpenDocumentType.hmiOpenDocumentTypeInvisible);
                    try
                    {
                        int count = re.HMIObjects.Count;
                        r.ReopenVerified = count == r.TopLevel;
                        if (!r.ReopenVerified) r.Warnings.Add("Object count after reopen " + count + " != " + r.TopLevel);
                    }
                    finally { re.Close(); }
                }
                // never leave the written picture open: a crashed Close() would block the next write ("open with unsaved changes")
                Document left = s.FindOpenDocument(path);
                if (left != null)
                {
                    bool dirty = false; try { dirty = left.Modified; } catch (Exception) { }
                    try { left.Close(); } catch (Exception) { }
                    if (s.FindOpenDocument(path) != null) r.Warnings.Add("The picture stayed open in the Graphics Designer after writing" + (dirty ? " with unsaved changes (close it without saving: the file on disk is the result)" : "") + ": " + path);
                }
                // the Designer imports every PictureName source into GraCS; the PDL embeds the data, so drop our copies
                foreach (string n in staged)
                {
                    string copy = Path.Combine(gracs, n);
                    if (!before.Contains(n) && File.Exists(copy)) { try { File.Delete(copy); r.GraCSCopiesRemoved++; } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                }
            }
            r.Seconds = Math.Round(sw.Elapsed.TotalSeconds, 1);
            return r;
        }

        static HMIObject Create(PdlCanvas c, PlanItem it, WriterOptions opt, WriteResult r)
        {
            if (it.Kind == "group")
            {
                var members = new List<HMIObject>();
                foreach (var child in it.Children) { var m = Create(c, child, opt, r); if (m != null) members.Add(m); }
                if (members.Count < 2) return members.Count == 1 ? members[0] : null;
                try
                {
                    c.Doc.Selection.DeselectAll();
                    foreach (var m in members) m.Selected = true;
                    HMIObject g = c.Doc.Selection.CreateGroup();
                    string gname = c.UniqueName(it.Name);
                    g.ObjectName.value = gname;
                    c.Doc.Selection.DeselectAll();
                    r.Groups++; r.Objects++;
                    if (opt.StoreFigmaIds && !string.IsNullOrEmpty(it.Id)) { Props.TrySet(g, "UserData", "figma:" + it.Id); r.ObjectToFigma[gname] = it.Id; }
                    return g;
                }
                catch (Exception ex) { r.Warnings.Add("Grouping '" + it.Name + "' failed: " + ex.Message); return members[members.Count - 1]; }
            }
            int x0 = (int)Math.Round(it.X), y0 = (int)Math.Round(it.Y);
            int w = Math.Max(1, (int)Math.Round(it.X + it.W) - x0), h = Math.Max(1, (int)Math.Round(it.Y + it.H) - y0);
            string name = !string.IsNullOrEmpty(it.FixedName) ? c.ReserveName(it.FixedName) : c.UniqueName(it.Name);
            HMIObject o;
            switch (it.Kind)
            {
                case "rect": case "roundrect": case "ellipse":
                {
                    o = c.Add(it.Kind == "rect" ? "HMIRectangle" : it.Kind == "roundrect" ? "HMIRoundRectangle" : "HMIEllipse", name, x0, y0, w, h);
                    if (it.Fill != null) { Props.Set(o, "BackColor", Rgba.FromHex(it.Fill).Ole); Props.Set(o, "FillStyle", 0); }
                    else Props.Set(o, "FillStyle", 65536);
                    if (it.Stroke != null && it.StrokeWidth > 0)
                    {
                        Props.Set(o, "BorderColor", Rgba.FromHex(it.Stroke).Ole);
                        Props.Set(o, "BorderWidth", Math.Max(1, (int)Math.Round(it.StrokeWidth)));
                        Props.TrySet(o, "DrawInsideFrame", it.StrokeAlign != "CENTER");
                        Props.TrySet(o, "BorderStyle", it.BorderStyle);
                    }
                    else Props.Set(o, "BorderWidth", 0);
                    if (it.Kind == "roundrect")
                    {
                        int dia = (int)Math.Round(Math.Min(2 * it.Radius, Math.Min(w, h)));
                        Props.Set(o, "CornerRadiusMode", true); Props.Set(o, "RoundCornerHeight", dia); Props.Set(o, "RoundCornerWidth", dia);
                    }
                    Alpha(o, it.FillAlpha * it.Opacity);
                    r.Shapes++;
                    break;
                }
                case "text":
                {
                    if (Math.Abs(it.Rotation) < 0.01)
                    {
                        // the Designer draws static text with a 1/6 em inset on the left and right (measured, V8.1):
                        // widen the box symmetrically so the ink lands where GDI/Figma put it, for all alignments
                        double pad = it.FontSize / 6.0;
                        x0 = (int)Math.Round(it.X - pad);
                        w = Math.Max(1, (int)Math.Round(it.X + it.W + pad) - x0);
                    }
                    o = c.Add("HMIStaticText", name, x0, y0, w, h);
                    Props.Set(o, "Text", it.Text ?? "");
                    Props.Set(o, "FontName", it.Font); Props.Set(o, "FontSize", it.FontSize);
                    Props.Set(o, "FontBold", it.Bold); Props.Set(o, "FontItalic", it.Italic); Props.Set(o, "FontUnderline", it.Underline);
                    Props.Set(o, "ForeColor", Rgba.FromHex(it.Color).Ole);
                    Props.Set(o, "AlignmentLeft", it.AlignH); Props.Set(o, "AlignmentTop", it.AlignV);
                    Props.Set(o, "FillStyle", 65536); Props.Set(o, "BorderWidth", 0);
                    if (Math.Abs(it.Rotation) > 0.01) Props.TrySet(o, "RotationAngle", (int)Math.Round(it.Rotation));
                    Alpha(o, it.Opacity);
                    r.Texts++;
                    break;
                }
                case "image":
                {
                    o = c.Add("HMIGraphicObject", name, x0, y0, w, h);
                    Props.Set(o, "FillStyle", 65536); Props.Set(o, "BorderWidth", 0);
                    Props.TrySet(o, "KeepAspectRatio", false);
                    Props.Set(o, "PicReferenced", !opt.EmbedImages);
                    Props.Set(o, "PictureName", opt.EmbedImages ? Stage(it.File) : CopyToProject(c, it.File));
                    Alpha(o, it.Opacity);
                    r.Images++;
                    break;
                }
                case "svg":
                {
                    o = c.Add("HMISVGObject", name, x0, y0, w, h);
                    Props.Set(o, "FillStyle", 65536); Props.Set(o, "BorderWidth", 0);
                    Props.TrySet(o, "KeepAspectRatio", false);
                    Props.Set(o, "PictureReferenced", !opt.EmbedImages);
                    Props.Set(o, "PictureName", opt.EmbedImages ? Stage(it.File) : CopyToProject(c, it.File));
                    Alpha(o, it.Opacity);
                    r.Svgs++;
                    break;
                }
                case "line":
                {
                    o = c.Doc.HMIObjects.AddHMIObject(name, "HMILine");
                    Props.TrySet(o, "GlobalColorScheme", false); Props.TrySet(o, "GlobalShadow", false);
                    Props.Set(o, "BorderColor", Rgba.FromHex(it.Stroke).Ole);
                    Props.Set(o, "BorderWidth", Math.Max(1, (int)Math.Round(it.StrokeWidth)));
                    Props.TrySet(o, "BorderStyle", it.BorderStyle);
                    SetPoint(o, 1, it.Points[0], it.Points[1]);
                    SetPoint(o, 2, it.Points[2], it.Points[3]);
                    Alpha(o, it.FillAlpha * it.Opacity);
                    r.Shapes++;
                    break;
                }
                case "picwin":
                {
                    o = c.Add("HMIPictureWindow", name, x0, y0, w, h);
                    Props.Set(o, "PictureName", it.PictureName ?? "");
                    Props.TrySet(o, "ScrollBars", false); Props.TrySet(o, "WindowBorder", false); Props.TrySet(o, "Caption", false);
                    Props.TrySet(o, "AdaptPicture", false); Props.TrySet(o, "AdaptSize", false);
                    r.PictureWindows++;
                    break;
                }
                case "hit":
                {
                    // invisible click area: fully transparent objects stay operable in Runtime
                    o = c.Add("HMIRectangle", name, x0, y0, w, h);
                    Props.Set(o, "BackColor", 0xFFFFFF); Props.Set(o, "FillStyle", 0); Props.Set(o, "BorderWidth", 0);
                    Props.Set(o, "Transparency", 100);
                    break;
                }
                default:
                    r.Warnings.Add("Unknown plan item kind " + it.Kind);
                    return null;
            }
            if (it.Hidden) Props.Set(o, "Visible", false);
            if (!string.IsNullOrEmpty(it.DynText)) { TextDynamic(o, it.DynText); r.Scripts++; }
            if (!string.IsNullOrEmpty(it.Script)) { ClickAction(o, it.Script); r.Scripts++; }
            r.Objects++;
            if (opt.StoreFigmaIds && !string.IsNullOrEmpty(it.Id)) { Props.TrySet(o, "UserData", "figma:" + it.Id); r.ObjectToFigma[name] = it.Id; }
            return o;
        }

        static readonly List<string> staged = new List<string>();
        static string runId, stageDir; static int stageNo;
        static string Stage(string file)
        {
            string name = "f2p_" + runId + "_" + (++stageNo).ToString("D3", CultureInfo.InvariantCulture) + Path.GetExtension(file).ToLowerInvariant();
            string target = Path.Combine(stageDir, name);
            File.Copy(file, target, true);
            staged.Add(name);
            return target;
        }

        static void ClickAction(HMIObject o, string body)
        {
            HMIEvent ev = null;
            foreach (HMIEvent e in o.Events) if (e.EventName == "OnClick") { ev = e; break; }
            if (ev == null) throw new InvalidOperationException("Object has no OnClick event: " + o.ObjectName.value);
            var script = (IHMIScriptInfo)ev.Actions.AddAction(HMIActionCreationType.hmiActionCreationTypeVBScript);
            script.SourceCode = body;
            if (!script.Compiled) throw new InvalidOperationException("VBS OnClick of " + o.ObjectName.value + " does not compile:\r\n" + body);
        }

        static void TextDynamic(HMIObject o, string body)
        {
            HMIProperty p = Props.Find(o, "Text");
            var script = (IHMIScriptInfo)p.CreateDynamic(HMIDynamicCreationType.hmiDynamicCreationTypeVBScript, "");
            string proto = script.Prototype ?? "";
            int i = proto.IndexOf("Function ", StringComparison.OrdinalIgnoreCase);
            if (i < 0) throw new InvalidOperationException("Unexpected dynamic prototype: " + proto);
            string fn = proto.Substring(i + 9).Split('(')[0].Trim();
            script.SourceCode = body.Replace("$RESULT", fn);
            script.Trigger.Type = HMITriggerType.hmiTriggerTypeStandardCycle;
            script.Trigger.CycleType = HMICycleType.hmiCycleType_1s;
            if (!script.Compiled) throw new InvalidOperationException("VBS Text dynamic of " + o.ObjectName.value + " does not compile:\r\n" + body);
        }

        static void SetPoint(HMIObject o, int index, double x, double y)
        {
            int ix = (int)Math.Round(x), iy = (int)Math.Round(y);
            Props.Set(o, "Index", index);
            // a write equal to the current value is ignored by WinCC: nudge first
            Props.Set(o, "ActualPointLeft", ix + 1); Props.Set(o, "ActualPointLeft", ix);
            Props.Set(o, "ActualPointTop", iy + 1); Props.Set(o, "ActualPointTop", iy);
        }

        static void Alpha(HMIObject o, double alpha)
        {
            int t = (int)Math.Round((1 - Math.Max(0, Math.Min(1, alpha))) * 100);
            if (t > 0) Props.TrySet(o, "Transparency", t);
        }

        static string CopyToProject(PdlCanvas c, string file)
        {
            string gracs = c.Doc.Application.ApplicationDataPath;
            string sub = Path.Combine("Figma", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) ?? "assets");
            string dir = Path.Combine(gracs, sub); Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, Path.GetFileName(file));
            File.Copy(file, target, true);
            return Path.Combine(sub, Path.GetFileName(file));
        }

        public static string SafeFileName(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in (s ?? "").Trim()) sb.Append(Path.GetInvalidFileNameChars().Contains(ch) || ch == '.' || char.IsWhiteSpace(ch) ? '_' : ch);
            string r = sb.ToString().Trim().Trim('_');
            if (r.Length == 0) r = "Figma_Picture";
            return r.Length > 60 ? r.Substring(0, 60) : r;
        }

        /// <summary>Opens the picture visibly in Graphics Designer for the user.</summary>
        public static void OpenInDesigner(string pdlPath)
        {
            using (var s = new WinccSession(null, false))
            {
                Document d = s.FindOpenDocument(pdlPath) ?? s.App.Documents.Open(pdlPath, HMIOpenDocumentType.hmiOpenDocumentTypeVisible);
                s.App.Visible = true;
                try { if (s.App.WindowState != HMIWindowState.hmiWindowStateMaximized) s.App.WindowState = HMIWindowState.hmiWindowStateMaximized; s.App.Activate(); } catch (Exception) { }
                foreach (HMIView v in d.Views) { v.Activate(); v.Zoom = 100; break; }
                s.KeepVisible();
            }
        }

        /// <summary>
        /// Real Graphics Designer rendering of a saved picture as PNG, through interfaces only: a temporary copy is opened in the hidden
        /// Designer, objects with Visible = False are removed (Runtime look), the picture is exported as EMF (Document.Export) and the
        /// EMF is drawn with GDI+. No window is shown, moved or captured. FIGMA2PDL_CAPTURE=window selects the old screen capture.
        /// </summary>
        public static string Capture(string pdlPath, string pngOut, int width, int height)
        {
            if (string.Equals(Environment.GetEnvironmentVariable("FIGMA2PDL_CAPTURE"), "window", StringComparison.OrdinalIgnoreCase)) return CaptureWindow(pdlPath, pngOut, width, height);
            return CaptureEmf(pdlPath, pngOut, width, height);
        }

        public static string CaptureEmf(string pdlPath, string pngOut, int width, int height)
        {
            string tmpDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(pngOut)), "capture");
            Directory.CreateDirectory(tmpDir);
            string id = Guid.NewGuid().ToString("N").Substring(0, 8);
            string tmp = Path.Combine(tmpDir, "f2p_capture_" + id + ".Pdl"), emf = Path.Combine(tmpDir, "f2p_capture_" + id + ".emf");
            File.Copy(pdlPath, tmp, true);
            int back = 0xFFFFFF, removed = 0, images = 0;
            try
            {
                using (var s = new WinccSession(null, true))
                {
                    Document d = s.App.Documents.Open(tmp, HMIOpenDocumentType.hmiOpenDocumentTypeVisible);   // document type only: the Designer stays hidden
                    try
                    {
                        try { back = Convert.ToInt32(Props.Get(d, "BackColor"), CultureInfo.InvariantCulture); } catch (Exception) { }
                        removed = RemoveInvisible(d);
                        foreach (HMIObject ho in d.HMIObjects) if (ho.Type == "HMIGraphicObject") images++;
                        d.Selection.DeselectAll();
                        d.Export(HMIImportExportType.hmiImportExportTypeEMF, emf);
                    }
                    finally { try { d.Close(); } catch (Exception) { } }
                }
                if (!File.Exists(emf)) throw new InvalidOperationException("the Graphics Designer wrote no EMF: " + emf);
                EmfTrace.RenderPng(emf, pngOut, width, height, Color.FromArgb(back & 0xFF, (back >> 8) & 0xFF, (back >> 16) & 0xFF));
                return "EMF export (Graphics Designer COM, no window; " + removed + " hidden / fully transparent object(s) left out" + (images > 0 ? "; " + images + " embedded image(s): the EMF export drops their transparency (black behind icons), use the Runtime or --window for exact pixels" : "") + ")";
            }
            finally
            {
                foreach (string f in new[] { tmp, Path.ChangeExtension(tmp, ".sav"), emf })
                    try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>
        /// Runtime look in a throw-away copy: deletes objects with Visible = False or Transparency 100 (the Designer and its EMF export draw
        /// them). Objects inside a group cannot be deleted directly (E_FAIL): they are taken out of their groups (innermost first) first.
        /// </summary>
        static int RemoveInvisible(Document d)
        {
            var parent = new Dictionary<string, string>(StringComparer.Ordinal);
            var names = new List<string>();
            foreach (HMIObject o in d.HMIObjects)
            {
                string n = Convert.ToString(o.ObjectName.value, CultureInfo.InvariantCulture);
                if (o.Type == "HMIGroup")
                {
                    object members = o.GetType().InvokeMember("GroupedHMIObjects", System.Reflection.BindingFlags.GetProperty, null, o, null);
                    foreach (object m in (System.Collections.IEnumerable)members) parent[Convert.ToString(((HMIObject)m).ObjectName.value, CultureInfo.InvariantCulture)] = n;
                    continue;
                }
                object v = null; int tr = 0;
                try { v = Props.Get(o, "Visible"); } catch (Exception) { }
                try { tr = Convert.ToInt32(Props.Get(o, "Transparency"), CultureInfo.InvariantCulture); } catch (Exception) { }
                if ((v is bool && !(bool)v) || tr >= 100) names.Add(n);
            }
            int removed = 0;
            foreach (string n in names)
            {
                string g = n; var chain = new List<string>();
                while (parent.TryGetValue(g, out g)) chain.Add(g);
                foreach (string grp in chain)
                {
                    try { var gr = d.HMIObjects[grp]; ((HMIGroupedObjects)gr.GetType().InvokeMember("GroupedHMIObjects", System.Reflection.BindingFlags.GetProperty, null, gr, null)).Remove(n); }
                    catch (Exception) { }
                }
                try { d.HMIObjects[n].Delete(); removed++; } catch (Exception) { }
            }
            return removed;
        }

        /// <summary>Old method (FIGMA2PDL_CAPTURE=window): shows and maximizes the Designer, adds temporary corner markers (never saved), captures the screen.</summary>
        public static string CaptureWindow(string pdlPath, string pngOut, int width, int height)
        {
            // never open the real picture: markers are added to a temporary copy that is discarded afterwards
            string tmpDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(pngOut)), "capture");
            Directory.CreateDirectory(tmpDir);
            string tmp = Path.Combine(tmpDir, "f2p_capture_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".Pdl");
            File.Copy(pdlPath, tmp, true);
            try { return CaptureCopy(tmp, pngOut, width, height); }
            finally
            {
                foreach (string f in new[] { tmp, Path.ChangeExtension(tmp, ".sav") })
                    try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        static string CaptureCopy(string pdlPath, string pngOut, int width, int height)
        {
            ScreenCapture.EnsureDpiAware();
            using (var s = new WinccSession(null, false))
            {
                bool wasVisible = s.App.Visible;
                // lay out the frame window first: maximizing after the document is open re-centres the view
                s.App.Visible = true;
                try { if (s.App.WindowState != HMIWindowState.hmiWindowStateMaximized) { s.App.WindowState = HMIWindowState.hmiWindowStateMaximized; System.Threading.Thread.Sleep(1500); } } catch (Exception) { }
                Document d = s.App.Documents.Open(pdlPath, HMIOpenDocumentType.hmiOpenDocumentTypeVisible);
                try
                {
                    // Runtime look: the Designer also draws objects whose Visible = False; this is a throw-away copy, so remove them
                    RemoveInvisible(d);

                    HMIObject a = d.HMIObjects.AddHMIObject("__F2P_MarkTL", "HMIRectangle");
                    HMIObject b = d.HMIObjects.AddHMIObject("__F2P_MarkBR", "HMIRectangle");
                    foreach (var m in new[] { a, b })
                    {
                        Props.Set(m, "Width", 4); Props.Set(m, "Height", 4); Props.Set(m, "BackColor", 0xFF00FF); Props.Set(m, "BorderWidth", 0); Props.Set(m, "FillStyle", 0);
                        Props.TrySet(m, "GlobalColorScheme", false); Props.TrySet(m, "GlobalShadow", false);
                    }
                    Props.Set(a, "Left", 0); Props.Set(a, "Top", 0); Props.Set(b, "Left", width - 4); Props.Set(b, "Top", height - 4);
                    Props.TrySet(d, "Grid", false);   // editor grid dots are not part of the runtime picture (not saved)
                    d.Selection.DeselectAll();
                    var diag = new System.Text.StringBuilder();
                    int[] zooms = { 100, 100, 100, 75, 50, 25 }; int[] waits = { 2500, 3500, 5000, 3000, 3000, 3000 };
                    for (int attempt = 0; attempt < zooms.Length; attempt++)
                    {
                        int zoom = zooms[attempt];
                        HMIView view = null; foreach (HMIView v in d.Views) { view = v; break; }
                        if (view != null)
                        {
                            view.Activate();
                            // a zoom-out/zoom-in round trip re-anchors the page at the top-left of the view
                            if (attempt > 0) { view.Zoom = 25; System.Threading.Thread.Sleep(600); }
                            view.Zoom = zoom;
                        }
                        System.Threading.Thread.Sleep(waits[attempt]);
                        IntPtr hwnd = ScreenCapture.DesignerWindow();
                        using (var shot = ScreenCapture.CaptureWindow(hwnd))
                        {
                            int count; Rectangle m = ScreenCapture.FindMarkers(shot, out count);
                            double scale = m.Width / (double)width;
                            diag.Append("[zoom " + zoom + ": window " + shot.Width + "x" + shot.Height + ", magenta " + count + ", box " + m.X + "," + m.Y + " " + m.Width + "x" + m.Height + "] ");
                            if (attempt == 0) shot.Save(Path.ChangeExtension(pngOut, ".window.png"), ImageFormat.Png);
                            if (count >= 2 && Math.Abs(scale - zoom / 100.0) < 0.03 && Math.Abs(m.Height / (double)height - zoom / 100.0) < 0.03)
                            {
                                using (var crop = shot.Clone(m, PixelFormat.Format32bppArgb))
                                using (var full = new Bitmap(width, height, PixelFormat.Format32bppArgb))
                                using (var g = Graphics.FromImage(full))
                                {
                                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                    g.DrawImage(crop, new Rectangle(0, 0, width, height));
                                    full.Save(pngOut, ImageFormat.Png);
                                }
                                return "zoom " + zoom + "% " + diag;
                            }
                        }
                    }
                    throw new InvalidOperationException("Could not locate the picture in the Graphics Designer window " + diag);
                }
                finally
                {
                    bool closed = false;
                    try { d.Close(); closed = true; } catch (Exception) { }
                    if (!closed) { try { d.SaveAs(pdlPath); d.Close(); closed = true; } catch (Exception) { } }   // temp copy only
                    if (!closed) { try { s.App.Documents.Close(pdlPath); } catch (Exception) { } }
                    try { s.App.Visible = wasVisible; } catch (Exception) { }
                }
            }
        }
    }
}