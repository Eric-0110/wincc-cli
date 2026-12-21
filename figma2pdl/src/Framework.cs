using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Figma2Pdl
{
    public sealed class FwPage { public string Job, Picture, Station, Page; public bool Default; }
    public sealed class FwSpec
    {
        public string Main = "Start";
        public double[] Content = { 140, 140, 1780, 905 };     // picture window rectangle (x, y, w, h)
        public double[] TabRegion = { 400, 0, 1200, 80 };     // station tabs live here
        public double[] SideRegion = { 0, 140, 140, 905 };    // page navigation (sidebar)
        public bool Clock = true;
        public List<FwPage> Pages = new List<FwPage>();
    }

    /// <summary>Re-organises converted full pages into a main frame picture with a picture window plus content pictures.</summary>
    public static class Framework
    {
        sealed class Role { public PlanItem Bg, Txt; public double Cx; }

        public static Dictionary<string, object> Build(string specFile, string workRoot, WriterOptions wopt, bool noCapture)
        {
            var spec = J.Serializer().Deserialize<FwSpec>(File.ReadAllText(specFile, Encoding.UTF8));
            if (spec.Pages == null || spec.Pages.Count == 0) throw new InvalidDataException("framework spec has no pages");
            string fwDir = Path.Combine(workRoot, "framework");
            Directory.CreateDirectory(Path.Combine(fwDir, "assets"));
            Log.FilePath = Path.Combine(fwDir, "log.txt");
            var warnings = new List<string>();
            var plans = new Dictionary<FwPage, Plan>();
            foreach (var pg in spec.Pages)
            {
                string pj = Path.Combine(workRoot, pg.Job, "plan.json");
                if (!File.Exists(pj)) throw new FileNotFoundException("Convert the page first (missing " + pj + ")");
                plans[pg] = J.Serializer().Deserialize<Plan>(File.ReadAllText(pj, Encoding.UTF8));
            }
            FwPage def = spec.Pages.FirstOrDefault(p => p.Default) ?? spec.Pages[0];
            var stations = spec.Pages.Select(p => p.Station).Distinct().ToList();
            var pageTypes = spec.Pages.Select(p => p.Page).Distinct().ToList();
            Func<string, string> sKey = s => "S" + (stations.IndexOf(s) + 1);
            Func<string, string> pKey = p => "P" + (pageTypes.IndexOf(p) + 1);
            var content = new RectangleF((float)spec.Content[0], (float)spec.Content[1], (float)spec.Content[2], (float)spec.Content[3]);
            Plan shellPlan = plans[def];

            // ---------- content pictures
            var contentPlans = new List<KeyValuePair<FwPage, Plan>>();
            foreach (var pg in spec.Pages) contentPlans.Add(new KeyValuePair<FwPage, Plan>(pg, ContentPlan(pg, plans[pg], content, fwDir)));

            // ---------- main picture: shell of the default page
            List<PlanItem> mShell = new List<PlanItem>(), mInner = new List<PlanItem>(), mBg = new List<PlanItem>();
            Partition(shellPlan.Items.Select(Clone).ToList(), content, mShell, mInner, mBg);
            var tabRect = R(spec.TabRegion); var sideRect = R(spec.SideRegion);
            var leaves = Leaves(mShell).ToList();

            // station tabs: every text in the tab region, its own button background is the smallest rect around it
            var tabs = new List<Role>();
            foreach (var t in leaves.Where(i => i.Kind == "text" && tabRect.Contains(Center(i))))
            {
                PointF c = Center(t);
                var bg = leaves.Where(i => (i.Kind == "rect" || i.Kind == "roundrect") && i.Fill != null && Bounds(i).Contains(c) && i.W < tabRect.Width / 3).OrderBy(i => i.W * i.H).FirstOrDefault();
                tabs.Add(new Role { Txt = t, Bg = bg, Cx = c.X });
            }
            tabs = tabs.OrderBy(t => t.Cx).ToList();
            for (int i = 0; i < tabs.Count; i++)
            {
                tabs[i].Txt.FixedName = "Nav_TabTxt_" + (i + 1).ToString("D2", CultureInfo.InvariantCulture);
                if (tabs[i].Bg != null) tabs[i].Bg.FixedName = "Nav_TabBg_" + (i + 1).ToString("D2", CultureInfo.InvariantCulture);
            }
            Role selTab = tabs.FirstOrDefault(t => Norm(t.Txt.Text) == Norm(def.Station));
            if (selTab == null) throw new InvalidDataException("Default station '" + def.Station + "' not found among the tab texts: " + string.Join(" ", tabs.Select(t => t.Txt.Text)));
            Role normTab = tabs.FirstOrDefault(t => t != selTab && t.Bg != null);
            string selBg = selTab.Bg != null ? selTab.Bg.Fill : "#1D222C", selTx = selTab.Txt.Color, nBg = normTab != null ? normTab.Bg.Fill : "#FFFFFF", nTx = normTab != null ? normTab.Txt.Color : "#4D5972";
            foreach (var st in stations) if (!tabs.Any(t => Norm(t.Txt.Text) == Norm(st))) warnings.Add("Station '" + st + "' has no tab in the shell");

            // sidebar page navigation: label text + the icon raster right above it; the other state comes from another page
            var sides = new Dictionary<string, PlanItem[]>();   // page type -> [text, on, off]
            var extraAfter = new Dictionary<PlanItem, PlanItem>();
            foreach (string ptype in pageTypes)
            {
                PlanItem label = leaves.FirstOrDefault(i => i.Kind == "text" && sideRect.Contains(Center(i)) && Norm(i.Text) == Norm(ptype));
                if (label == null) { warnings.Add("Page '" + ptype + "' has no sidebar entry in the shell"); continue; }
                PlanItem icon = Icon(leaves, label, sideRect);
                label.FixedName = "Nav_SideTxt_" + pKey(ptype);
                bool selectedInShell = Norm(def.Page) == Norm(ptype);
                // a page where this entry has the opposite state
                FwPage other = spec.Pages.FirstOrDefault(p => (Norm(p.Page) == Norm(ptype)) != selectedInShell);
                PlanItem otherIcon = null;
                if (other != null && icon != null)
                {
                    var oShell = new List<PlanItem>(); Partition(plans[other].Items.Select(Clone).ToList(), content, oShell, new List<PlanItem>(), new List<PlanItem>());
                    var oLeaves = Leaves(oShell).ToList();
                    PlanItem oLabel = oLeaves.FirstOrDefault(i => i.Kind == "text" && sideRect.Contains(Center(i)) && Norm(i.Text) == Norm(ptype));
                    if (oLabel != null) { otherIcon = Icon(oLeaves, oLabel, sideRect); }
                    if (otherIcon != null) { otherIcon = Clone(otherIcon); otherIcon.X = icon.X; otherIcon.Y = icon.Y; otherIcon.Hidden = true; otherIcon.Clip = null; }
                }
                if (icon != null) icon.FixedName = "Nav_Side" + (selectedInShell ? "On_" : "Off_") + pKey(ptype);
                if (otherIcon != null) { otherIcon.FixedName = "Nav_Side" + (selectedInShell ? "Off_" : "On_") + pKey(ptype); extraAfter[icon] = otherIcon; }
                else if (icon != null) warnings.Add("No alternate state for sidebar entry '" + ptype + "' (needs a page where it is " + (selectedInShell ? "not " : "") + "selected)");
                sides[ptype] = new[] { label, icon, otherIcon };
            }

            // live clock in the footer
            if (spec.Clock)
                foreach (var t in leaves.Where(i => i.Kind == "text"))
                {
                    string tx = (t.Text ?? "").Trim();
                    if (Regex.IsMatch(tx, @"^\d{4}-\d{2}-\d{2}$")) { t.FixedName = "Nav_ClockDate"; t.DynText = "$RESULT = Year(Now) & \"-\" & Right(\"0\" & Month(Now), 2) & \"-\" & Right(\"0\" & Day(Now), 2)"; }
                    else if (Regex.IsMatch(tx, @"^\d{2}:\d{2}:\d{2}$")) { t.FixedName = "Nav_ClockTime"; t.DynText = "$RESULT = Right(\"0\" & Hour(Now), 2) & \":\" & Right(\"0\" & Minute(Now), 2) & \":\" & Right(\"0\" & Second(Now), 2)"; }
                }

            // scripted objects must not live inside groups (ScreenItems addresses picture-level objects)
            var mainItems = FlattenRoles(mShell);
            foreach (var kv in extraAfter) { int ix = IndexOfDeep(mainItems, kv.Key); if (ix >= 0) mainItems.Insert(ix + 1, kv.Value); else mainItems.Add(kv.Value); }
            string defPic = def.Picture + ".Pdl";
            mainItems.Add(new PlanItem { Kind = "picwin", FixedName = "Nav_Content", Name = "Nav_Content", X = content.X, Y = content.Y, W = content.Width, H = content.Height, PictureName = defPic });
            mainItems.Add(State("Nav_State_Station", sKey(def.Station)));
            mainItems.Add(State("Nav_State_Page", pKey(def.Page)));

            // click areas + generated VBS
            foreach (string st in stations)
            {
                Role tab = tabs.FirstOrDefault(t => Norm(t.Txt.Text) == Norm(st));
                if (tab == null) continue;
                RectangleF hb = tab.Bg != null ? Bounds(tab.Bg) : RectangleF.Inflate(Bounds(tab.Txt), 8, 8);
                mainItems.Add(new PlanItem { Kind = "hit", FixedName = "Nav_Hit_" + sKey(st), Name = "Nav_Hit_" + sKey(st), X = hb.X, Y = hb.Y, W = hb.Width, H = hb.Height, Script = StationScript(st, spec, sKey, pKey, tabs, sides, selBg, selTx, nBg, nTx) });
            }
            foreach (string ptype in pageTypes)
            {
                PlanItem[] s; if (!sides.TryGetValue(ptype, out s)) continue;
                RectangleF hb = Bounds(s[0]); if (s[1] != null) hb = RectangleF.Union(hb, Bounds(s[1]));
                hb = RectangleF.Inflate(hb, 6, 4);
                mainItems.Add(new PlanItem { Kind = "hit", FixedName = "Nav_Hit_" + pKey(ptype), Name = "Nav_Hit_" + pKey(ptype), X = hb.X, Y = hb.Y, W = hb.Width, H = hb.Height, Script = PageScript(ptype, spec, sKey, pKey, sides) });
            }
            // guard: nothing in the main picture may lie inside the picture window except the window itself and background rasters
            foreach (var leaf in Leaves(mainItems))
            {
                if (leaf.Kind == "picwin" || leaf.Kind == "image") continue;
                RectangleF lb = Bounds(leaf); RectangleF ix = RectangleF.Intersect(lb, content);
                if (!ix.IsEmpty && ix.Width * ix.Height > 0.5 * Math.Max(1, lb.Width * lb.Height)) throw new InvalidOperationException("Main picture would contain content object " + leaf.Name + " at " + lb);
            }
            var mainPlan = new Plan { Name = spec.Main, PictureName = spec.Main, Width = shellPlan.Width, Height = shellPlan.Height, Background = shellPlan.Background, Items = mainItems, FileKey = shellPlan.FileKey, NodeId = shellPlan.NodeId };

            // ---------- write: back up full pages, content pictures, then the main picture
            var result = new Dictionary<string, object>(); var pictures = new List<object>();
            string backup = Path.Combine(fwDir, "fullpage_backup");
            Directory.CreateDirectory(backup);
            var opt = new WriterOptions { ProjectFile = wopt.ProjectFile, OutputDir = wopt.OutputDir, Overwrite = true, EmbedImages = wopt.EmbedImages, StoreFigmaIds = wopt.StoreFigmaIds, StageDir = Path.Combine(fwDir, "staged") };
            foreach (var kv in contentPlans)
            {
                string gracsPdl = Path.Combine(string.IsNullOrEmpty(opt.OutputDir) ? GraCSOf(opt) : opt.OutputDir, PdlWriter.SafeFileName(kv.Value.PictureName) + ".Pdl");
                string bak = Path.Combine(backup, Path.GetFileName(gracsPdl));
                if (File.Exists(gracsPdl) && !File.Exists(bak)) File.Copy(gracsPdl, bak);
                J.WriteFile(Path.Combine(fwDir, PdlWriter.SafeFileName(kv.Value.PictureName) + ".plan.json"), kv.Value);
                var wr = PdlWriter.Write(kv.Value, opt);
                Log.Info("content " + wr.PdlPath + ": " + wr.Objects + " objects, reopen " + wr.ReopenVerified + ", " + wr.Seconds + " s");
                pictures.Add(new Dictionary<string, object> { { "picture", wr.PictureName }, { "pdl", wr.PdlPath }, { "role", "content " + kv.Key.Station + " / " + kv.Key.Page }, { "objects", wr.Objects }, { "reopenVerified", wr.ReopenVerified }, { "seconds", wr.Seconds } });
                kv.Key.Picture = Path.GetFileNameWithoutExtension(wr.PictureName);
            }
            J.WriteFile(Path.Combine(fwDir, PdlWriter.SafeFileName(spec.Main) + ".plan.json"), mainPlan);
            var mw = PdlWriter.Write(mainPlan, opt);
            Log.Info("main " + mw.PdlPath + ": " + mw.Objects + " objects, scripts " + mw.Scripts + ", picture windows " + mw.PictureWindows + ", reopen " + mw.ReopenVerified);
            pictures.Insert(0, new Dictionary<string, object> { { "picture", mw.PictureName }, { "pdl", mw.PdlPath }, { "role", "main frame" }, { "objects", mw.Objects }, { "scripts", mw.Scripts }, { "pictureWindows", mw.PictureWindows }, { "reopenVerified", mw.ReopenVerified }, { "seconds", mw.Seconds } });
            result["pictures"] = pictures;
            result["stations"] = stations.Select(s => sKey(s) + "=" + s).ToList();
            result["pages"] = pageTypes.Select(p => pKey(p) + "=" + p).ToList();
            result["navigation"] = spec.Pages.Select(p => sKey(p.Station) + "/" + pKey(p.Page) + " -> " + p.Picture + ".Pdl").ToList();

            // ---------- verification: real Designer renderings, composite main + content vs the Figma page
            if (!noCapture)
            {
                var checks = new List<object>();
                string mainPng = Path.Combine(fwDir, "main.png");
                PdlWriter.Capture(mw.PdlPath, mainPng, mainPlan.Width, mainPlan.Height);
                foreach (var kv in contentPlans)
                {
                    string cPdl = Path.Combine(Path.GetDirectoryName(mw.PdlPath), kv.Key.Picture + ".Pdl");
                    string cPng = Path.Combine(fwDir, kv.Key.Picture + ".png");
                    PdlWriter.Capture(cPdl, cPng, kv.Value.Width, kv.Value.Height);
                    string figma = Path.Combine(workRoot, kv.Key.Job, "figma.png");
                    string comp = Path.Combine(fwDir, kv.Key.Picture + ".composite.png");
                    Composite(mainPng, cPng, content, comp);
                    var cmp = Compare.Run(figma, comp, Path.Combine(fwDir, kv.Key.Picture + ".diff.png"), Path.Combine(fwDir, kv.Key.Picture + ".compare.png"));
                    var inner = CompareRegion(figma, comp, content);
                    checks.Add(new Dictionary<string, object> { { "page", kv.Key.Picture }, { "fullFrameSimilarity", cmp.Similarity }, { "contentAreaSimilarity", inner }, { "compare", cmp.SideBySide } });
                    Log.Info("composite " + kv.Key.Picture + ": full frame " + cmp.Similarity + " %, content area " + inner + " %");
                }
                result["checks"] = checks;
            }
            result["warnings"] = warnings;
            foreach (var w in warnings) Log.Warn(w);
            J.WriteFile(Path.Combine(fwDir, "result.json"), result);
            return result;
        }

        /// <summary>Content picture of one converted full page: items inside the picture window plus the clipped background rasters, shifted to 0,0.</summary>
        static Plan ContentPlan(FwPage pg, Plan src, RectangleF content, string fwDir)
        {
            List<PlanItem> shell = new List<PlanItem>(), inner = new List<PlanItem>(), bgs = new List<PlanItem>();
            // work on deep copies: the same plan objects are partitioned again for the main picture
            Partition(src.Items.Select(Clone).ToList(), content, shell, inner, bgs);
            var items = new List<PlanItem>();
            int n = 0;
            foreach (var b in bgs)
            {
                var copy = Clone(b);
                string f = Path.Combine(fwDir, "assets", PdlWriter.SafeFileName(pg.Picture) + "_bg" + (++n) + ".png");
                File.Copy(b.File, f, true);
                double x = copy.X, y = copy.Y, w = copy.W, h = copy.H;
                if (!Assets.ApplyClip(f, ref x, ref y, ref w, ref h, new double[] { content.X, content.Y, content.Width, content.Height, 0 })) continue;
                copy.File = f; copy.X = x; copy.Y = y; copy.W = w; copy.H = h; copy.Name = "Bg_" + b.Name;
                items.Add(copy);
            }
            items.AddRange(inner);
            foreach (var it in items) Shift(it, -content.X, -content.Y);
            var cp = new Plan { Name = pg.Picture, PictureName = pg.Picture, Width = (int)Math.Round(content.Width), Height = (int)Math.Round(content.Height), Background = src.Background, FileKey = src.FileKey, NodeId = src.NodeId, Items = items };
            return cp;
        }

        /// <summary>
        /// Writes only the content pictures of the listed pages (comma-separated picture names, required) and leaves the main frame alone:
        /// adds pages to a framework whose main picture has been edited since (navigation, simulation clock).
        /// Check: the real Designer rendering is pasted into the Figma page render and the content area compared.
        /// </summary>
        public static Dictionary<string, object> BuildContent(string specFile, string workRoot, WriterOptions wopt, bool noCapture, string only)
        {
            var spec = J.Serializer().Deserialize<FwSpec>(File.ReadAllText(specFile, Encoding.UTF8));
            if (spec.Pages == null || spec.Pages.Count == 0) throw new InvalidDataException("framework spec has no pages");
            var want = (only ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim())
                .Select(s => s.EndsWith(".Pdl", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s).Where(s => s.Length > 0).ToList();
            // no implicit "all": content pictures that were already worked on (buttons, I/O fields, texts) would be overwritten
            if (want.Count == 0) throw new InvalidDataException("name the pages to write (-Pages a,b): existing content pictures carry generated buttons, I/O fields and texts that a rewrite would remove");
            foreach (string w in want)
                if (!spec.Pages.Any(p => string.Equals(p.Picture, w, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("page '" + w + "' is not listed in " + specFile);
            var pages = spec.Pages.Where(p => want.Any(w => string.Equals(p.Picture, w, StringComparison.OrdinalIgnoreCase))).ToList();
            string fwDir = Path.Combine(workRoot, "framework");
            Directory.CreateDirectory(Path.Combine(fwDir, "assets"));
            Log.FilePath = Path.Combine(fwDir, "log.txt");
            var content = new RectangleF((float)spec.Content[0], (float)spec.Content[1], (float)spec.Content[2], (float)spec.Content[3]);
            var opt = new WriterOptions { ProjectFile = wopt.ProjectFile, OutputDir = wopt.OutputDir, Overwrite = true, EmbedImages = wopt.EmbedImages, StoreFigmaIds = wopt.StoreFigmaIds, StageDir = Path.Combine(fwDir, "staged") };
            var result = new Dictionary<string, object>(); var pictures = new List<object>(); var checks = new List<object>();
            foreach (var pg in pages)
            {
                string pj = Path.Combine(workRoot, pg.Job, "plan.json");
                if (!File.Exists(pj)) throw new FileNotFoundException("Convert the page first (missing " + pj + ")");
                Plan cp = ContentPlan(pg, J.Serializer().Deserialize<Plan>(File.ReadAllText(pj, Encoding.UTF8)), content, fwDir);
                J.WriteFile(Path.Combine(fwDir, PdlWriter.SafeFileName(cp.PictureName) + ".plan.json"), cp);
                var wr = PdlWriter.Write(cp, opt);
                Log.Info("content " + wr.PdlPath + ": " + wr.Objects + " objects, reopen " + wr.ReopenVerified + ", " + wr.Seconds + " s");
                pictures.Add(new Dictionary<string, object> { { "picture", wr.PictureName }, { "pdl", wr.PdlPath }, { "role", "content " + pg.Station + " / " + pg.Page }, { "objects", wr.Objects }, { "reopenVerified", wr.ReopenVerified }, { "seconds", wr.Seconds } });
                if (noCapture) continue;
                string name = Path.GetFileNameWithoutExtension(wr.PdlPath), figma = Path.Combine(workRoot, pg.Job, "figma.png");
                string cPng = Path.Combine(fwDir, name + ".png"), comp = Path.Combine(fwDir, name + ".composite.png");
                // the picture is written at this point: a capture problem (e.g. someone working in the Designer) must not stop the other pages
                try { PdlWriter.Capture(wr.PdlPath, cPng, cp.Width, cp.Height); }
                catch (Exception ex) { Log.Warn("check of " + name + " skipped: " + ex.Message); checks.Add(new Dictionary<string, object> { { "page", name }, { "note", "not checked, capture failed (picture is written): " + ex.Message } }); continue; }
                if (!File.Exists(figma)) { checks.Add(new Dictionary<string, object> { { "page", name }, { "capture", cPng }, { "note", "no Figma reference render" } }); continue; }
                Composite(figma, cPng, content, comp);
                var cmp = Compare.Run(figma, comp, Path.Combine(fwDir, name + ".diff.png"), Path.Combine(fwDir, name + ".compare.png"));
                double inner = CompareRegion(figma, comp, content);
                checks.Add(new Dictionary<string, object> { { "page", name }, { "contentAreaSimilarity", inner }, { "capture", cPng }, { "compare", cmp.SideBySide } });
                Log.Info("content " + name + " vs Figma page render: content area " + inner + " %");
            }
            result["pictures"] = pictures;
            if (!noCapture) result["checks"] = checks;
            result["warnings"] = new List<string>();
            J.WriteFile(Path.Combine(fwDir, "result-content.json"), result);
            return result;
        }

        static string GraCSOf(WriterOptions opt)
        {
            using (var s = new WinccSession(opt.ProjectFile, false)) return s.GraCS;
        }

        static string Rgb(string hex) { var c = Rgba.FromHex(hex); return "RGB(" + c.R255 + "," + c.G255 + "," + c.B255 + ")"; }
        static string Q(string s) { return "\"" + (s ?? "").Replace("\"", "\"\"") + "\""; }

        static void TabColors(StringBuilder b, List<Role> tabs, string station, string selBg, string selTx, string nBg, string nTx, string indent)
        {
            foreach (var t in tabs)
            {
                bool sel = Norm(t.Txt.Text) == Norm(station);
                if (t.Bg != null) b.Append(indent).Append("ScreenItems(").Append(Q(t.Bg.FixedName)).Append(").BackColor = ").Append(Rgb(sel ? selBg : nBg)).Append("\r\n");
                b.Append(indent).Append("ScreenItems(").Append(Q(t.Txt.FixedName)).Append(").ForeColor = ").Append(Rgb(sel ? selTx : nTx)).Append("\r\n");
            }
        }
        static void SideStates(StringBuilder b, Dictionary<string, PlanItem[]> sides, string page, string indent)
        {
            foreach (var kv in sides)
            {
                bool sel = Norm(kv.Key) == Norm(page);
                PlanItem a = kv.Value[1], c = kv.Value[2];
                foreach (var icon in new[] { a, c })
                {
                    if (icon == null || kv.Value[2] == null) continue;
                    bool isOn = icon.FixedName.StartsWith("Nav_SideOn_", StringComparison.Ordinal);
                    b.Append(indent).Append("ScreenItems(").Append(Q(icon.FixedName)).Append(").Visible = ").Append(isOn == sel ? "True" : "False").Append("\r\n");
                }
            }
        }

        static string StationScript(string station, FwSpec spec, Func<string, string> sKey, Func<string, string> pKey, List<Role> tabs, Dictionary<string, PlanItem[]> sides, string selBg, string selTx, string nBg, string nTx)
        {
            var own = spec.Pages.Where(p => Norm(p.Station) == Norm(station)).ToList();
            var b = new StringBuilder();
            b.Append("' figma2pdl navigation: station ").Append(station).Append("\r\n");
            b.Append("Dim p, pic\r\np = ScreenItems(\"Nav_State_Page\").Text\r\npic = \"\"\r\nSelect Case p\r\n");
            foreach (var pg in own) b.Append("Case ").Append(Q(pKey(pg.Page))).Append("\r\n    pic = ").Append(Q(pg.Picture + ".Pdl")).Append("\r\n");
            b.Append("End Select\r\nIf pic = \"\" Then\r\n    p = ").Append(Q(pKey(own[0].Page))).Append("\r\n    pic = ").Append(Q(own[0].Picture + ".Pdl")).Append("\r\nEnd If\r\n");
            b.Append("ScreenItems(\"Nav_State_Station\").Text = ").Append(Q(sKey(station))).Append("\r\n");
            b.Append("ScreenItems(\"Nav_State_Page\").Text = p\r\n");
            b.Append("ScreenItems(\"Nav_Content\").PictureName = pic\r\n");
            TabColors(b, tabs, station, selBg, selTx, nBg, nTx, "");
            if (sides.Values.Any(v => v[2] != null))
            {
                b.Append("Select Case p\r\n");
                foreach (var ptype in sides.Keys) { b.Append("Case ").Append(Q(pKey(ptype))).Append("\r\n"); SideStates(b, sides, ptype, "    "); }
                b.Append("End Select\r\n");
            }
            return b.ToString();
        }

        static string PageScript(string ptype, FwSpec spec, Func<string, string> sKey, Func<string, string> pKey, Dictionary<string, PlanItem[]> sides)
        {
            var own = spec.Pages.Where(p => Norm(p.Page) == Norm(ptype)).ToList();
            var b = new StringBuilder();
            b.Append("' figma2pdl navigation: page ").Append(ptype).Append("\r\n");
            b.Append("Dim s, pic\r\ns = ScreenItems(\"Nav_State_Station\").Text\r\npic = \"\"\r\nSelect Case s\r\n");
            foreach (var pg in own) b.Append("Case ").Append(Q(sKey(pg.Station))).Append("\r\n    pic = ").Append(Q(pg.Picture + ".Pdl")).Append("\r\n");
            b.Append("End Select\r\nIf pic <> \"\" Then\r\n");
            b.Append("    ScreenItems(\"Nav_State_Page\").Text = ").Append(Q(pKey(ptype))).Append("\r\n");
            b.Append("    ScreenItems(\"Nav_Content\").PictureName = pic\r\n");
            SideStates(b, sides, ptype, "    ");
            b.Append("End If\r\n");
            return b.ToString();
        }

        static PlanItem State(string name, string value)
        {
            return new PlanItem { Kind = "text", FixedName = name, Name = name, Text = value, X = 0, Y = 0, W = 40, H = 14, Font = "Arial", FontSize = 8, Color = "#000000", Hidden = true };
        }

        static PlanItem Icon(List<PlanItem> leaves, PlanItem label, RectangleF side)
        {
            RectangleF lb = Bounds(label);
            return leaves.Where(i => (i.Kind == "image" || i.Kind == "svg") && side.Contains(Center(i)) && Center(i).X >= lb.Left - 10 && Center(i).X <= lb.Right + 10 && Bounds(i).Bottom <= lb.Top + 4)
                         .OrderBy(i => lb.Top - Bounds(i).Bottom).FirstOrDefault();
        }

        static void Partition(List<PlanItem> items, RectangleF content, List<PlanItem> shell, List<PlanItem> inner, List<PlanItem> bgs)
        {
            foreach (var it in items)
            {
                if (it.Kind == "group")
                {
                    List<PlanItem> s = new List<PlanItem>(), c = new List<PlanItem>();
                    Partition(it.Children, content, s, c, bgs);
                    if (s.Count > 0) shell.Add(Regroup(it, s));
                    if (c.Count > 0) inner.Add(Regroup(it, c));
                    continue;
                }
                RectangleF b = Bounds(it);
                RectangleF x = RectangleF.Intersect(b, content);
                double area = b.Width * b.Height, ai = x.IsEmpty ? 0 : x.Width * x.Height;
                bool toContent = it.Kind == "text" || it.Kind == "line" || area < 1 ? content.Contains(Center(it)) : ai / area >= 0.5;
                if (toContent) inner.Add(it);
                else
                {
                    shell.Add(it);
                    if (it.Kind == "image" && it.File != null && ai > 1) bgs.Add(it);
                }
            }
        }
        static PlanItem Regroup(PlanItem g, List<PlanItem> children)
        {
            if (children.Count == 1) return children[0];
            var n = Clone(g); n.Children = children; return n;
        }

        static List<PlanItem> FlattenRoles(List<PlanItem> items)
        {
            var r = new List<PlanItem>();
            foreach (var it in items)
            {
                if (it.Kind == "group" && Leaves(it.Children).Any(l => !string.IsNullOrEmpty(l.FixedName))) r.AddRange(FlattenRoles(it.Children));
                else r.Add(it);
            }
            return r;
        }
        static int IndexOfDeep(List<PlanItem> list, PlanItem target)
        {
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], target)) return i;
            return -1;
        }
        static IEnumerable<PlanItem> Leaves(IEnumerable<PlanItem> items)
        {
            foreach (var i in items)
            {
                if (i.Kind == "group") { foreach (var c in Leaves(i.Children)) yield return c; }
                else yield return i;
            }
        }
        static void Shift(PlanItem it, double dx, double dy)
        {
            it.X += dx; it.Y += dy;
            if (it.Points != null) { var p = (double[])it.Points.Clone(); for (int i = 0; i + 1 < p.Length; i += 2) { p[i] += dx; p[i + 1] += dy; } it.Points = p; }
            if (it.Children != null) foreach (var c in it.Children) Shift(c, dx, dy);
        }
        static RectangleF Bounds(PlanItem i)
        {
            if (i.Kind == "line" && i.Points != null && i.Points.Length >= 4)
            {
                float x0 = (float)Math.Min(i.Points[0], i.Points[2]), y0 = (float)Math.Min(i.Points[1], i.Points[3]);
                return new RectangleF(x0, y0, (float)Math.Abs(i.Points[2] - i.Points[0]), (float)Math.Abs(i.Points[3] - i.Points[1]));
            }
            return new RectangleF((float)i.X, (float)i.Y, (float)i.W, (float)i.H);
        }
        static PointF Center(PlanItem i) { var b = Bounds(i); return new PointF(b.X + b.Width / 2, b.Y + b.Height / 2); }
        static RectangleF R(double[] a) { return new RectangleF((float)a[0], (float)a[1], (float)a[2], (float)a[3]); }
        static string Norm(string s) { return (s ?? "").Trim().Replace(" ", ""); }
        static PlanItem Clone(PlanItem p)
        {
            var c = (PlanItem)typeof(PlanItem).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(p, null);
            if (p.Children != null) c.Children = p.Children.Select(Clone).ToList();
            return c;
        }

        static void Composite(string mainPng, string contentPng, RectangleF content, string outPng)
        {
            using (var main = new Bitmap(mainPng))
            using (var cont = new Bitmap(contentPng))
            using (var outBmp = new Bitmap(main.Width, main.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(outBmp))
            {
                g.DrawImage(main, 0, 0, main.Width, main.Height);
                g.DrawImage(cont, new Rectangle((int)Math.Round(content.X), (int)Math.Round(content.Y), cont.Width, cont.Height));
                outBmp.Save(outPng, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        static double CompareRegion(string expectedPng, string actualPng, RectangleF region)
        {
            using (var e = new Bitmap(expectedPng))
            using (var a = new Bitmap(actualPng))
            {
                long total = 0, bad = 0;
                for (int y = (int)region.Top + 2; y < (int)region.Bottom - 2 && y < Math.Min(e.Height, a.Height); y += 2)
                    for (int x = (int)region.Left + 2; x < (int)region.Right - 2 && x < Math.Min(e.Width, a.Width); x += 2)
                    {
                        Color p = e.GetPixel(x, y), q = a.GetPixel(x, y);
                        total++;
                        if (Math.Max(Math.Abs(p.R - q.R), Math.Max(Math.Abs(p.G - q.G), Math.Abs(p.B - q.B))) > 48) bad++;
                    }
                return Math.Round(100.0 - 100.0 * bad / Math.Max(1, total), 2);
            }
        }
    }
}
