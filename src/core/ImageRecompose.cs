using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CliAnything.WinCC.Core
{
    /// <summary>
    /// Rebuilds a group render without some layers. Spec: size, reference (render of the whole group), layers (bottom -> top,
    /// png + rect [x,y,w,h] in render pixels, remove flag), out. Anything not listed is assumed to lie below all layers.
    /// </summary>
    public static class ImageRecompose
    {
        static float F(object o) { return Convert.ToSingle(o, CultureInfo.InvariantCulture); }

        public static Dictionary<string, object> Run(string specPath)
        {
            var spec = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(specPath));
            Pixels refImg = Pixels.Load((string)spec["reference"]);
            int w = refImg.W, h = refImg.H, n = w * h;
            var names = new List<string>(); var remove = new List<bool>(); var layers = new List<Pixels>();
            foreach (Dictionary<string, object> l in (ArrayList)spec["layers"])
            {
                var r = ((ArrayList)l["rect"]).Cast<object>().Select(F).ToArray();
                layers.Add(Pixels.Place((string)l["png"], new RectangleF(r[0], r[1], r[2], r[3]), w, h));
                names.Add((string)l["name"]);
                remove.Add(l.ContainsKey("remove") && (bool)l["remove"]);
            }
            Pixels all = new Pixels(w, h), keep = new Pixels(w, h);
            for (int k = 0; k < layers.Count; k++) { all.Over(layers[k]); if (!remove[k]) keep.Over(layers[k]); }

            // verification: visible, opaque part of each layer vs the reference render
            var checks = new List<object>();
            for (int k = 0; k < layers.Count; k++)
            {
                long cnt = 0, over = 0; double sum = 0;
                for (int i = 0; i < n; i++)
                {
                    if (layers[k].A[i] < 0.99f) continue;
                    bool covered = false;
                    for (int m = k + 1; m < layers.Count && !covered; m++) covered = layers[m].A[i] >= 0.99f;   // translucent layers above stay in the comparison
                    if (covered) continue;
                    int d = Pixels.Diff(all, i, refImg, i); cnt++; sum += d; if (d > 32) over++;
                }
                checks.Add(new Dictionary<string, object> { { "layer", names[k] }, { "removed", remove[k] }, { "visible_px", cnt },
                    { "mean_diff", cnt == 0 ? 0 : Math.Round(sum / cnt, 2) }, { "over32_pct", cnt == 0 ? 0 : Math.Round(100.0 * over / cnt, 2) } });
            }

            // footprint of removed layers (dilated 2 px)
            var foot = new bool[n];
            for (int k = 0; k < layers.Count; k++) if (remove[k]) for (int i = 0; i < n; i++) if (layers[k].A[i] > 0.01f) foot[i] = true;
            for (int pass = 0; pass < 2; pass++)
            {
                var grow = (bool[])foot.Clone();
                for (int y = 1; y < h - 1; y++) for (int x = 1; x < w - 1; x++) { int i = y * w + x; if (foot[i - 1] || foot[i + 1] || foot[i - w] || foot[i + w]) grow[i] = true; }
                foot = grow;
            }

            // content below all listed layers: solve reference = all over under where 'all' is mostly transparent
            var under = new Pixels(w, h);
            var known = new bool[n];
            // pixels touched by the local composite (dilated 2 px) cannot tell what is underneath: edge pixels would smear
            var touched = new bool[n];
            for (int i = 0; i < n; i++) touched[i] = all.A[i] >= 0.05f;
            for (int pass = 0; pass < 2; pass++)
            {
                var grow = (bool[])touched.Clone();
                for (int y = 1; y < h - 1; y++) for (int x = 1; x < w - 1; x++) { int i = y * w + x; if (touched[i - 1] || touched[i + 1] || touched[i - w] || touched[i + w]) grow[i] = true; }
                touched = grow;
            }
            var bounds = new List<RectangleF>();
            if (spec.ContainsKey("underBounds"))
                foreach (ArrayList b in (ArrayList)spec["underBounds"]) bounds.Add(new RectangleF(F(b[0]), F(b[1]), F(b[2]), F(b[3])));
            for (int i = 0; i < n; i++)
            {
                if (bounds.Count > 0 && !bounds.Any(b => b.Contains(i % w + 0.5f, i / w + 0.5f))) { known[i] = true; continue; }   // nothing below here
                if (touched[i]) continue;
                under.A[i] = refImg.A[i]; under.R[i] = refImg.R[i]; under.G[i] = refImg.G[i]; under.B[i] = refImg.B[i];
                known[i] = true;
            }            int filled = Fill(under, known, foot);

            var outImg = new Pixels(w, h);
            int changed = 0;
            for (int i = 0; i < n; i++)
            {
                if (!foot[i]) { outImg.R[i] = refImg.R[i]; outImg.G[i] = refImg.G[i]; outImg.B[i] = refImg.B[i]; outImg.A[i] = refImg.A[i]; continue; }
                float t = 1 - keep.A[i];
                outImg.R[i] = keep.R[i] + under.R[i] * t; outImg.G[i] = keep.G[i] + under.G[i] * t;
                outImg.B[i] = keep.B[i] + under.B[i] * t; outImg.A[i] = keep.A[i] + under.A[i] * t;
                changed++;
            }
            string outPath = (string)spec["out"];
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            outImg.Save(outPath);
            return new Dictionary<string, object> { { "out", outPath }, { "size", w + "x" + h }, { "changed_px", changed },
                { "inpainted_px", filled }, { "layers", checks } };
        }

        static float Clamp(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }

        /// <summary>Unknown footprint pixels: linear interpolation along the row between the nearest known pixels (soft shadows).</summary>
        static int Fill(Pixels p, bool[] known, bool[] foot)
        {
            int w = p.W, h = p.H, total = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (known[i] || !foot[i]) continue;
                    int l = x - 1, r = x + 1;
                    while (l >= 0 && !known[y * w + l]) l--;
                    while (r < w && !known[y * w + r]) r++;
                    int li = y * w + l, ri = y * w + r;
                    float t = l >= 0 && r < w ? (float)(x - l) / (r - l) : l >= 0 ? 0f : 1f;
                    Func<float[], float> lerp = c => (l >= 0 ? c[li] : 0f) * (1 - t) + (r < w ? c[ri] : 0f) * t;
                    if (l < 0 && r >= w) { p.R[i] = p.G[i] = p.B[i] = p.A[i] = 0; }
                    else { p.R[i] = lerp(p.R); p.G[i] = lerp(p.G); p.B[i] = lerp(p.B); p.A[i] = lerp(p.A); }
                    total++;
                }
            return total;
        }    }
}
