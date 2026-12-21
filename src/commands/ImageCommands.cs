using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Core;

namespace CliAnything.WinCC.Commands
{
    public static class ImageCommands
    {
        public static void Register(Registry r)
        {
            r.Group("image", "Image analysis for layout: align renders, recompose without layers, compare");
            r.Add(new Command { Group = "image", Name = "align", Usage = "<reference.png> <candidate.png>", Options = "scales=",
                Summary = "Scale + offset of candidate inside reference (alpha silhouettes, coarse-to-fine); --scales 0.9,1.1", Run = Align });
            r.Add(new Command { Group = "image", Name = "recompose", Usage = "<spec.json>", Summary = "Rebuild a group render without 'remove' layers; reports per-layer match with the reference", Run = Recompose });
            r.Add(new Command { Group = "image", Name = "compare", Usage = "<a.png> <b.png>", Options = "rect=,heat=,only-b,exclude=",
                Summary = "Place b into --rect x,y,w,h of a (default: whole a) and compare where either is opaque (--only-b: where b is opaque; --exclude x,y,w,h;... skips areas of a, e.g. animations)", Run = Compare });
        }

        static float[] Nums(string s, int count, string what)
        {
            var v = s.Split(',').Select(x => float.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToArray();
            if (v.Length != count) throw new CliException(what + " needs " + count + " comma-separated numbers");
            return v;
        }

        static string File1(Args a, int i, string what)
        {
            string p = Path.GetFullPath(a.Need(i, what));
            if (!File.Exists(p)) throw new CliException("not found: " + p);
            return p;
        }

        static int Align(Args a, Dictionary<string, object> data)
        {
            string refPng = File1(a, 0, "reference.png"), cand = File1(a, 1, "candidate.png");
            var s = Nums(a.Opt("scales", "0.8,1.2"), 2, "--scales");
            var res = ImageAlign.Find(refPng, cand, s[0], s[1]);
            data["scale"] = Math.Round(res.Scale, 4);
            data["x"] = Math.Round(res.X, 1);
            data["y"] = Math.Round(res.Y, 1);
            data["silhouette_mismatch"] = Math.Round(res.Score, 4);
            using (var img = Image.FromFile(cand))
            {
                data["placed_w"] = Math.Round(img.Width * res.Scale, 1);
                data["placed_h"] = Math.Round(img.Height * res.Scale, 1);
                var c = Stats(Pixels.Load(refPng), cand, new RectangleF((float)res.X, (float)res.Y, (float)(img.Width * res.Scale), (float)(img.Height * res.Scale)), null);
                data["color_mean_diff"] = c[0];
                data["color_over32_pct"] = c[1];
            }
            return 0;
        }

        static int Recompose(Args a, Dictionary<string, object> data)
        {
            foreach (var kv in ImageRecompose.Run(File1(a, 0, "spec.json"))) data[kv.Key] = kv.Value;
            return 0;
        }

        static int Compare(Args a, Dictionary<string, object> data)
        {
            string pa = File1(a, 0, "a.png"), pb = File1(a, 1, "b.png");
            Pixels A = Pixels.Load(pa);
            var r = a.Opt("rect") == null ? new[] { 0f, 0f, A.W, A.H } : Nums(a.Opt("rect"), 4, "--rect");
            var skip = (a.Opt("exclude") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => { var e = Nums(s, 4, "--exclude"); return new RectangleF(e[0], e[1], e[2], e[3]); }).ToList();
            var c = Stats(A, pb, new RectangleF(r[0], r[1], r[2], r[3]), a.Opt("heat"), a.Flag("only-b"), skip);
            data["mean_diff"] = c[0];
            data["over32_pct"] = c[1];
            data["compared_px"] = c[2];
            if (a.Opt("heat") != null) data["heat"] = Path.GetFullPath(a.Opt("heat"));
            return 0;
        }

        /// <summary>[mean diff 0..255, % of pixels over 32, pixel count] inside rect, where either image is opaque.</summary>
        static double[] Stats(Pixels A, string pngB, RectangleF rect, string heat, bool onlyB = false, List<RectangleF> skip = null)
        {
            Pixels B = Pixels.Place(pngB, rect, A.W, A.H);
            int x0 = Math.Max(0, (int)Math.Floor(rect.Left)), y0 = Math.Max(0, (int)Math.Floor(rect.Top));
            int x1 = Math.Min(A.W, (int)Math.Ceiling(rect.Right)), y1 = Math.Min(A.H, (int)Math.Ceiling(rect.Bottom));
            long cnt = 0, over = 0; double sum = 0;
            var map = heat == null ? null : new Pixels(A.W, A.H);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int i = y * A.W + x;
                    if (onlyB ? B.A[i] < 0.5f : A.A[i] < 0.5f && B.A[i] < 0.5f) continue;
                    if (skip != null && skip.Any(s => s.Contains(x + 0.5f, y + 0.5f))) continue;
                    int d = Pixels.Diff(A, i, B, i);
                    cnt++; sum += d; if (d > 32) over++;
                    if (map != null) { float v = Math.Min(1f, d / 96f); map.R[i] = v; map.B[i] = 1 - v; map.A[i] = 1; }
                }
            if (map != null) map.Save(Path.GetFullPath(heat));
            return new[] { cnt == 0 ? 0 : Math.Round(sum / cnt, 2), cnt == 0 ? 0 : Math.Round(100.0 * over / cnt, 2), cnt };
        }
    }
}
