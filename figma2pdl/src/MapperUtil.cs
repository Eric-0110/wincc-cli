using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Figma2Pdl
{
    public sealed partial class Mapper
    {
        bool NeedsRaster(Dictionary<string, object> n)
        {
            if (Math.Abs(Rotation(n)) > 0.5) return true;
            string bm = J.Str(n, "blendMode", "NORMAL");
            if (bm != "NORMAL" && bm != "PASS_THROUGH") return true;
            if (Paints(n, "fills").Any(p => { string t = J.Str(p, "type", ""); return t != "SOLID" && !t.StartsWith("GRADIENT_", StringComparison.Ordinal); })) return true;
            if (Paints(n, "strokes").Any(p => { string t = J.Str(p, "type", ""); return t != "SOLID" && !t.StartsWith("GRADIENT_", StringComparison.Ordinal); })) return true;
            foreach (object eo in J.Arr(n, "effects"))
            {
                var e = J.Obj(eo); string t = J.Str(e, "type", "");
                if (J.Bool(e, "visible", true) && (t == "LAYER_BLUR" || t == "INNER_SHADOW" || t == "BACKGROUND_BLUR")) return true;
            }
            var arc = J.Obj(n, "arcData");
            if (arc != null && (J.Num(arc, "innerRadius", 0) > 0.001 || Math.Abs(J.Num(arc, "endingAngle", 2 * Math.PI) - J.Num(arc, "startingAngle", 0)) < 2 * Math.PI - 0.001)) return true;
            return false;
        }

        bool SubtreeNeedsRaster(Dictionary<string, object> n)
        {
            foreach (var k in Children(n))
            {
                if (!J.Bool(k, "visible", true)) continue;
                string t = J.Str(k, "type", "");
                if (J.Bool(k, "isMask", false)) return true;
                if (t == "VECTOR" || t == "STAR" || t == "REGULAR_POLYGON" || t == "BOOLEAN_OPERATION" || t == "POLYGON") return true;
                if ((t == "RECTANGLE" || t == "ELLIPSE") && NeedsRaster(k)) return true;
                if (t == "LINE") { string cap = J.Str(k, "strokeCap", "NONE"); if (cap != "NONE" && cap != "ROUND" && cap != "SQUARE") return true; }
                if (Paints(k, "fills").Any(p => J.Str(p, "type", "") == "IMAGE")) return true;
                if (SubtreeNeedsRaster(k)) return true;
            }
            if (Paints(n, "fills").Any(p => J.Str(p, "type", "") == "IMAGE")) return true;
            return false;
        }

        static bool HasText(Dictionary<string, object> n)
        {
            foreach (var k in Children(n))
            {
                if (!J.Bool(k, "visible", true)) continue;
                if (J.Str(k, "type", "") == "TEXT" && J.Str(k, "characters", "").Trim().Length > 0) return true;
                if (HasText(k)) return true;
            }
            return false;
        }
        static int CountLeaves(Dictionary<string, object> n)
        {
            int c = 0;
            foreach (var k in Children(n)) { if (!J.Bool(k, "visible", true)) continue; c += Children(k).Count == 0 ? 1 : CountLeaves(k); }
            return c;
        }
        static List<Dictionary<string, object>> Children(Dictionary<string, object> n) { return J.Arr(n, "children").Select(J.Obj).Where(c => c != null).ToList(); }
        static List<Dictionary<string, object>> Paints(Dictionary<string, object> n, string key)
        {
            return J.Arr(n, key).Select(J.Obj).Where(p => p != null && J.Bool(p, "visible", true) && J.Num(p, "opacity", 1) > 0.003).ToList();
        }
        static Rgba Composite(List<Dictionary<string, object>> paints, double opacity)
        {
            Rgba acc = Rgba.Transparent;
            foreach (var p in paints)
            {
                if (J.Str(p, "type", "") != "SOLID") continue;
                acc = Rgba.FromFigma(J.Obj(p, "color"), J.Num(p, "opacity", 1) * opacity).Over(acc);
            }
            return acc;
        }
        static double[] Radii(Dictionary<string, object> n)
        {
            object[] rc = J.Arr(n, "rectangleCornerRadii");
            if (rc.Length == 4) return rc.Select(v => Convert.ToDouble(v, CultureInfo.InvariantCulture)).ToArray();
            double r = J.Num(n, "cornerRadius", 0);
            return new[] { r, r, r, r };
        }
        static void AdaptToClip(double[] b, double[] radii, double[] clip)
        {
            double cr = clip[4]; const double e = 1.01;
            bool left = Math.Abs(b[0] - clip[0]) <= e, top = Math.Abs(b[1] - clip[1]) <= e, right = Math.Abs(b[0] + b[2] - clip[0] - clip[2]) <= e, bottom = Math.Abs(b[1] + b[3] - clip[1] - clip[3]) <= e;
            if (left && top) radii[0] = Math.Max(radii[0], cr);
            if (right && top) radii[1] = Math.Max(radii[1], cr);
            if (right && bottom) radii[2] = Math.Max(radii[2], cr);
            if (left && bottom) radii[3] = Math.Max(radii[3], cr);
        }
        double[] Box(Dictionary<string, object> n)
        {
            var bb = J.Obj(n, "absoluteBoundingBox");
            if (bb == null) return null;
            return new[] { J.Num(bb, "x", 0) - ox, J.Num(bb, "y", 0) - oy, J.Num(bb, "width", 0), J.Num(bb, "height", 0) };
        }
        double[] RenderBox(Dictionary<string, object> n)
        {
            var bb = J.Obj(n, "absoluteRenderBounds");
            if (bb == null) return null;
            return new[] { J.Num(bb, "x", 0) - ox, J.Num(bb, "y", 0) - oy, J.Num(bb, "width", 0), J.Num(bb, "height", 0) };
        }
        static double Rotation(Dictionary<string, object> n)
        {
            object[] rt = J.Arr(n, "relativeTransform");
            if (rt.Length == 2)
            {
                object[] r0 = J.AsArray(rt[0]), r1 = J.AsArray(rt[1]);
                if (r0.Length >= 1 && r1.Length >= 1)
                {
                    double a = Math.Atan2(Convert.ToDouble(r1[0], CultureInfo.InvariantCulture), Convert.ToDouble(r0[0], CultureInfo.InvariantCulture)) * 180 / Math.PI;
                    return Math.Abs(a) < 0.01 ? 0 : a;
                }
            }
            return J.Num(n, "rotation", 0);
        }
        static bool Outside(double[] b, double[] clip) { return b[0] >= clip[0] + clip[2] || b[1] >= clip[1] + clip[3] || b[0] + b[2] <= clip[0] || b[1] + b[3] <= clip[1]; }
        static double[] Intersect(double[] a, double[] b)
        {
            if (a == null) return b;
            double x0 = Math.Max(a[0], b[0]), y0 = Math.Max(a[1], b[1]), x1 = Math.Min(a[0] + a[2], b[0] + b[2]), y1 = Math.Min(a[1] + a[3], b[1] + b[3]);
            return new[] { x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0), b[4] };
        }
        /// <summary>Unclipped bounds of what Figma's image export of this node contains (own effects/strokes and visible children).</summary>
        double[] ExportBounds(Dictionary<string, object> n)
        {
            double[] b = Box(n);
            if (b == null) return null;
            double x0 = b[0], y0 = b[1], x1 = b[0] + b[2], y1 = b[1] + b[3];
            string type = J.Str(n, "type", "");
            if (type == "GROUP" || type == "BOOLEAN_OPERATION" || !J.Bool(n, "clipsContent", false))
                foreach (var k in Children(n))
                {
                    if (!J.Bool(k, "visible", true) || J.Bool(k, "isMask", false)) continue;
                    double[] cb = ExportBounds(k);
                    if (cb == null) continue;
                    x0 = Math.Min(x0, cb[0]); y0 = Math.Min(y0, cb[1]); x1 = Math.Max(x1, cb[0] + cb[2]); y1 = Math.Max(y1, cb[1] + cb[3]);
                }
            double l = 0, t = 0, r = 0, bt = 0;
            double sw = J.Num(n, "strokeWeight", 0);
            if (Paints(n, "strokes").Count > 0 && sw > 0)
            {
                string al = J.Str(n, "strokeAlign", "INSIDE");
                double e = al == "OUTSIDE" ? sw : al == "CENTER" ? sw / 2 : 0;
                l = t = r = bt = e;
            }
            foreach (object eo in J.Arr(n, "effects"))
            {
                var e = J.Obj(eo);
                if (!J.Bool(e, "visible", true)) continue;
                string et = J.Str(e, "type", "");
                double rad = J.Num(e, "radius", 0);
                if (et == "LAYER_BLUR") { l = Math.Max(l, rad); t = Math.Max(t, rad); r = Math.Max(r, rad); bt = Math.Max(bt, rad); }
                else if (et == "DROP_SHADOW")
                {
                    var off = J.Obj(e, "offset"); double dx = J.Num(off, "x", 0), dy = J.Num(off, "y", 0), s = J.Num(e, "spread", 0);
                    l = Math.Max(l, rad + s - dx); r = Math.Max(r, rad + s + dx); t = Math.Max(t, rad + s - dy); bt = Math.Max(bt, rad + s + dy);
                }
            }
            return new[] { x0 - l, y0 - t, (x1 + r) - (x0 - l), (y1 + bt) - (y0 - t) };
        }

        static string Id(Dictionary<string, object> n) { return J.Str(n, "id", ""); }
        static string Short(string s) { return s.Length > 40 ? s.Substring(0, 40) + "..." : s; }
        string NextAsset(string prefix, string ext) { return Path.Combine(o.AssetDir, prefix + "_" + (++assetNo).ToString("D3", CultureInfo.InvariantCulture) + "." + ext); }
        static PlanItem Clone(PlanItem p) { return (PlanItem)typeof(PlanItem).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(p, null); }
    }
}