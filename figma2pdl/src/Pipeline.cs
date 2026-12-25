using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Figma2Pdl
{
    public sealed class PipelineOptions
    {
        public string Url, NodeId, Token, Picture, WorkRoot, Fixture, FixtureRenders, FixtureReference, Job;
        public bool Offline, DryRun, NoCapture, ListOnly, OpenAfter;
        public double Scale = 1;
        public MapperOptions Mapper = new MapperOptions();
        public WriterOptions Writer = new WriterOptions();
        public Dictionary<string, object> Fonts;
    }

    public static class Pipeline
    {
        public static Dictionary<string, object> Run(PipelineOptions p)
        {
            Log.Warnings.Clear();
            Func<string, string> nz = v => string.IsNullOrWhiteSpace(v) ? null : v.Trim();   // PowerShell passes "" for omitted strings
            p.Url = nz(p.Url); p.NodeId = nz(p.NodeId); p.Token = nz(p.Token); p.Picture = nz(p.Picture); p.Job = nz(p.Job);
            p.Fixture = nz(p.Fixture); p.FixtureRenders = nz(p.FixtureRenders); p.FixtureReference = nz(p.FixtureReference);
            p.Writer.OutputDir = nz(p.Writer.OutputDir); p.Writer.ProjectFile = nz(p.Writer.ProjectFile);
            string fileKey = null, nodeId = string.IsNullOrEmpty(p.NodeId) ? null : FigmaLink.NormalizeId(p.NodeId);
            if (!string.IsNullOrEmpty(p.Url)) { var link = FigmaLink.Parse(p.Url, p.NodeId); fileKey = link.FileKey; nodeId = link.NodeId; }
            if (fileKey == null && p.Fixture == null) throw new ArgumentException("Provide a Figma link (-Url) or a fixture (-Fixture).");
            string job = !string.IsNullOrEmpty(p.Job) ? p.Job : (fileKey ?? "fixture") + "_" + (nodeId ?? "outline").Replace(':', '-').Replace(';', '_');
            string jobDir = Path.Combine(p.WorkRoot, FigmaClient.SafeId(job));
            Directory.CreateDirectory(jobDir);
            Log.FilePath = Path.Combine(jobDir, "log.txt");
            Log.Info("job " + jobDir);
            FigmaClient client = p.Fixture == null ? new FigmaClient(p.Token, Path.Combine(jobDir, "cache"), p.Offline) : null;
            var result = new Dictionary<string, object>();
            result["job"] = jobDir; result["fileKey"] = fileKey;

            if (p.ListOnly || (nodeId == null && p.Fixture == null))
            {
                var outline = client.GetFileOutline(fileKey);
                var frames = new List<Dictionary<string, object>>();
                foreach (object po in J.Arr(J.Obj(outline, "document"), "children"))
                {
                    var page = J.Obj(po);
                    foreach (object fo in J.Arr(page, "children"))
                    {
                        var f = J.Obj(fo); string t = J.Str(f, "type", "");
                        if (t != "FRAME" && t != "COMPONENT" && t != "SECTION" && t != "COMPONENT_SET" && t != "INSTANCE") continue;
                        var bb = J.Obj(f, "absoluteBoundingBox");
                        frames.Add(new Dictionary<string, object> { { "page", J.Str(page, "name", "") }, { "id", J.Str(f, "id", "") }, { "name", J.Str(f, "name", "") }, { "type", t }, { "size", Math.Round(J.Num(bb, "width", 0)) + "x" + Math.Round(J.Num(bb, "height", 0)) } });
                    }
                }
                result["file"] = J.Str(outline, "name", ""); result["frames"] = frames;
                J.WriteFile(Path.Combine(jobDir, "frames.json"), result);
                if (!p.ListOnly && frames.Count == 1) nodeId = J.Str(frames[0], "id", null);
                else return result;
            }

            Dictionary<string, object> resp = p.Fixture != null ? J.Obj(J.ParseFile(p.Fixture)) : client.GetNodes(fileKey, new[] { nodeId });
            var nodes = J.Obj(resp, "nodes");
            if (nodeId == null && nodes != null && nodes.Count > 0) nodeId = nodes.Keys.First();
            var root = J.Obj(J.Obj(nodes, nodeId ?? ""), "document");
            if (root == null) throw new InvalidDataException("Node " + nodeId + " not found in the Figma response (check node-id and file access).");

            var plan = new Plan { Name = J.Str(root, "name", "Figma"), FileKey = fileKey, NodeId = nodeId, FileName = J.Str(resp, "name", ""), LastModified = J.Str(resp, "lastModified", ""), FigmaVersion = J.Str(resp, "version", ""), Generated = DateTime.Now.ToString("s", CultureInfo.InvariantCulture) };
            plan.PictureName = PdlWriter.SafeFileName(string.IsNullOrEmpty(p.Picture) ? plan.Name : p.Picture);
            p.Mapper.AssetDir = Path.Combine(jobDir, "assets");
            if (Directory.Exists(p.Mapper.AssetDir)) foreach (string old in Directory.GetFiles(p.Mapper.AssetDir)) File.Delete(old);
            string version = FigmaClient.SafeId(string.IsNullOrEmpty(plan.FigmaVersion) ? "v" : plan.FigmaVersion);
            var mapper = new Mapper(plan, p.Mapper, new FontResolver(p.Fonts));
            mapper.MapRoot(root);
            Log.Info("mapped: " + string.Join(", ", plan.Stats.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));

            // Figma renders for raster items
            var ids = mapper.FigmaRenders.Select(i => i.Id).Distinct().ToList();
            bool combinedReference = p.Fixture == null && Math.Abs(p.Scale - 1) < 1e-9;
            if (combinedReference && !ids.Contains(nodeId)) ids.Add(nodeId);   // reference render in the same request
            Dictionary<string, string> files;
            if (p.Fixture != null)
            {
                files = new Dictionary<string, string>();
                foreach (string id in ids) { string f = p.FixtureRenders == null ? null : Path.Combine(p.FixtureRenders, FigmaClient.SafeId(id) + ".png"); files[id] = f != null && File.Exists(f) ? f : null; }
            }
            else files = ids.Count == 0 ? new Dictionary<string, string>() : client.Render(fileKey, ids, "png", p.Scale, Path.Combine(jobDir, "renders", version));
            int clipNo = 0;
            foreach (var it in mapper.FigmaRenders)
            {
                string f; files.TryGetValue(it.Id, out f);
                if (f == null) { plan.Warn("Figma returned no image for '" + it.Name + "' (" + it.Id + ")"); it.Kind = "skip"; continue; }
                var size = Assets.PngSize(f);
                double iw = size.Width / p.Scale, ih = size.Height / p.Scale;
                var eb = it.ExportBox;
                if (eb != null && Math.Abs(iw - eb[2]) <= 2.5 && Math.Abs(ih - eb[3]) <= 2.5) { it.X = eb[0] + (eb[2] - iw) / 2; it.Y = eb[1] + (eb[3] - ih) / 2; }
                else if (Math.Abs(iw - it.W) > 1.5 || Math.Abs(ih - it.H) > 1.5)
                {
                    // export not explained by our bounds model: centre it on the node's own export box (render bounds may be clipped)
                    double cx = eb != null ? eb[0] + eb[2] / 2 : it.X + it.W / 2, cy = eb != null ? eb[1] + eb[3] / 2 : it.Y + it.H / 2;
                    it.X = cx - iw / 2; it.Y = cy - ih / 2;
                    plan.Warn("Render of '" + it.Name + "' is " + Math.Round(iw) + "x" + Math.Round(ih) + ", expected " + (eb != null ? Math.Round(eb[2]) + "x" + Math.Round(eb[3]) : "?") + "; centred");
                }
                it.W = iw; it.H = ih;
                string local = Path.Combine(p.Mapper.AssetDir, "render_" + FigmaClient.SafeId(it.Id) + ".png");
                File.Copy(f, local, true);
                if (it.Clip != null)
                {
                    double x = it.X, y = it.Y, w = it.W, h = it.H;
                    if (!Assets.ApplyClip(local, ref x, ref y, ref w, ref h, it.Clip)) { it.Kind = "skip"; continue; }
                    if (x != it.X || y != it.Y || w != it.W || h != it.H) clipNo++;
                    it.X = x; it.Y = y; it.W = w; it.H = h;
                }
                it.File = local;
            }
            if (clipNo > 0) Log.Info("clipped rasters: " + clipNo);
            int fillNo = 0;
            foreach (var kv in mapper.ImageFills)
            {
                var it = kv.Key; var imageFiles = new Dictionary<string, string>(); bool missing = false;
                foreach (var fillPaint in kv.Value.Where(x => J.Str(x, "type", "") == "IMAGE"))
                {
                    string imageRef = J.Str(fillPaint, "imageRef", null), src = null;
                    if (imageRef == null) { missing = true; continue; }
                    if (p.Fixture != null) { string f = p.FixtureRenders == null ? null : Path.Combine(p.FixtureRenders, "fill_" + FigmaClient.SafeId(imageRef) + ".png"); src = f != null && File.Exists(f) ? f : null; }
                    else src = client.DownloadImageFill(fileKey, imageRef, Path.Combine(jobDir, "renders"));
                    if (src == null) missing = true; else imageFiles[imageRef] = src;
                }
                if (missing) plan.Warn("Image fill of '" + it.Name + "' could not be downloaded" + (imageFiles.Count == 0 ? "; other fills kept" : ""));
                string outFile = Path.Combine(p.Mapper.AssetDir, "imagefill_" + (++fillNo).ToString("D3", CultureInfo.InvariantCulture) + ".png");
                // rendered at the render scale (crisp when the Runtime zooms); the object keeps its 1x size, WinCC scales the picture to it
                double[] radii = mapper.RadiiOf(it); if (radii != null) radii = radii.Select(r => r * p.Scale).ToArray();
                it.File = Assets.PaintStack(kv.Value, imageFiles, outFile, it.W * p.Scale, it.H * p.Scale, radii, it.Note == "ellipse");
                if (it.Clip != null) { double x = it.X, y = it.Y, w = it.W, h = it.H; if (!Assets.ApplyClip(it.File, ref x, ref y, ref w, ref h, it.Clip)) { it.Kind = "skip"; continue; } it.X = x; it.Y = y; it.W = w; it.H = h; }
            }
            Prune(plan.Items);

            // Figma reference render of the whole frame (for visual comparison)
            string figmaPng = Path.Combine(jobDir, "figma.png");
            try
            {
                if (p.Fixture != null) { if (p.FixtureReference != null && File.Exists(p.FixtureReference)) File.Copy(p.FixtureReference, figmaPng, true); else figmaPng = null; }
                else
                {
                    var refFiles = combinedReference ? files : client.Render(fileKey, new[] { nodeId }, "png", 1, Path.Combine(jobDir, "reference", version));
                    string rf; if (refFiles.TryGetValue(nodeId, out rf) && rf != null) File.Copy(rf, figmaPng, true); else figmaPng = null;
                }
            }
            catch (Exception ex) { plan.Warn("Reference render failed: " + ex.Message); figmaPng = null; }

            J.WriteFile(Path.Combine(jobDir, "plan.json"), plan);
            result["picture"] = plan.PictureName; result["size"] = plan.Width + "x" + plan.Height; result["stats"] = plan.Stats; result["figmaRequests"] = client == null ? 0 : client.Requests;
            if (p.DryRun) { result["dryRun"] = true; Finish(jobDir, plan, result, null, null); return result; }

            p.Writer.StageDir = Path.Combine(jobDir, "staged");
            WriteResult wr; using (CliAnything.WinCC.Utils.Prof.Scope("figma: write the picture")) wr = PdlWriter.Write(plan, p.Writer);
            result["pdl"] = wr.PdlPath; result["objects"] = wr.Objects; result["topLevel"] = wr.TopLevel; result["groups"] = wr.Groups; result["texts"] = wr.Texts; result["images"] = wr.Images; result["svgs"] = wr.Svgs; result["shapes"] = wr.Shapes; result["reopenVerified"] = wr.ReopenVerified; result["gracsCopiesRemoved"] = wr.GraCSCopiesRemoved; result["writeSeconds"] = wr.Seconds;
            foreach (var w in wr.Warnings) plan.Warn(w);
            Compare.Result cmp = null;
            if (!p.NoCapture)
            {
                string winccPng = Path.Combine(jobDir, "wincc.png");
                try
                {
                    result["capture"] = PdlWriter.Capture(wr.PdlPath, winccPng, plan.Width, plan.Height);
                    result["winccPng"] = winccPng;
                    if (figmaPng != null)
                    {
                        using (CliAnything.WinCC.Utils.Prof.Scope("figma capture: compare with the Figma render")) cmp = Compare.Run(figmaPng, winccPng, Path.Combine(jobDir, "diff.png"), Path.Combine(jobDir, "compare.png"));
                        result["similarity"] = cmp.Similarity; result["meanAbsDiff"] = cmp.MeanAbsDiff; result["compare"] = cmp.SideBySide;
                    }
                }
                catch (Exception ex) { plan.Warn("Visual capture failed: " + ex.Message); }
            }
            if (p.OpenAfter) { try { PdlWriter.OpenInDesigner(wr.PdlPath); } catch (Exception ex) { plan.Warn("Open in Graphics Designer failed: " + ex.Message); } }
            Finish(jobDir, plan, result, wr, cmp);
            return result;
        }

        static void Prune(List<PlanItem> items)
        {
            items.RemoveAll(i => i.Kind == "skip");
            foreach (var i in items.Where(x => x.Kind == "group").ToList())
            {
                Prune(i.Children);
                if (i.Children.Count == 0) items.Remove(i);
            }
        }

        static void Finish(string jobDir, Plan plan, Dictionary<string, object> result, WriteResult wr, Compare.Result cmp)
        {
            result["warnings"] = plan.Warnings;
            J.WriteFile(Path.Combine(jobDir, "result.json"), result);
            var md = new StringBuilder();
            md.AppendLine("# Figma -> WinCC PDL: " + plan.PictureName);
            md.AppendLine();
            md.AppendLine("- Figma: " + plan.FileName + " / node " + plan.NodeId + " (" + plan.Name + "), version " + plan.FigmaVersion);
            md.AppendLine("- Picture size: " + plan.Width + " x " + plan.Height + ", background " + plan.Background);
            if (wr != null)
            {
                md.AppendLine("- PDL: `" + wr.PdlPath + "`");
                md.AppendLine("- Native objects: " + wr.Objects + " (texts " + wr.Texts + ", shapes " + wr.Shapes + ", images " + wr.Images + ", svg " + wr.Svgs + ", groups " + wr.Groups + "); reopen verified: " + wr.ReopenVerified + "; " + wr.Seconds + " s");
            }
            if (cmp != null) md.AppendLine("- Visual similarity vs Figma: " + cmp.Similarity.ToString("0.##", CultureInfo.InvariantCulture) + " % of pixels within tolerance (mean abs diff " + cmp.MeanAbsDiff.ToString("0.##", CultureInfo.InvariantCulture) + ")");
            md.AppendLine("- Mapping: " + string.Join(", ", plan.Stats.OrderBy(k => k.Key).Select(k => k.Key + " " + k.Value)));
            md.AppendLine();
            md.AppendLine("## Warnings");
            if (plan.Warnings.Count == 0) md.AppendLine("- none");
            foreach (var w in plan.Warnings) md.AppendLine("- " + w);
            File.WriteAllText(Path.Combine(jobDir, "report.md"), md.ToString(), new UTF8Encoding(false));
        }
    }
}