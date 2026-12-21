using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Figma2Pdl
{
    public sealed partial class Mapper
    {
        static List<PlanItem> Tag(List<PlanItem> list, bool keep) { if (!keep) foreach (var i in list) i.Note = "frame-stroke"; return list; }

        PlanItem EdgeRect(string name, double x, double y, double w, double h, Rgba c, double opacity, Dictionary<string, object> n)
        {
            plan.Count("native-rect");
            return new PlanItem { Kind = "rect", Id = Id(n), Name = "Rect_" + name, X = x, Y = y, W = w, H = h, Fill = c.Hex, FillAlpha = c.A, Opacity = opacity };
        }

        PlanItem NativeShape(Dictionary<string, object> n, string name, double[] box, bool ellipse, double radius, Rgba fill, Rgba stroke, double sw, string align, double[] dashes, double opacity, string note)
        {
            double x = box[0], y = box[1], w = box[2], h = box[3], r = radius;
            bool hasStroke = !stroke.IsInvisible && sw > 0;
            if (hasStroke && align == "OUTSIDE") { x -= sw; y -= sw; w += 2 * sw; h += 2 * sw; if (r > 0) r += sw; }
            string kind = ellipse ? "ellipse" : r > 0.01 ? "roundrect" : "rect";
            plan.Count("native-" + kind);
            var it = new PlanItem { Kind = kind, Id = Id(n), Name = (ellipse ? "Ell_" : "Rect_") + name, FigmaType = J.Str(n, "type", ""), X = x, Y = y, W = w, H = h, Radius = r, Opacity = opacity };
            if (!fill.IsInvisible) { it.Fill = fill.Hex; it.FillAlpha = fill.A; } else it.Fill = null;
            if (hasStroke)
            {
                it.Stroke = stroke.Hex; it.StrokeWidth = sw; it.StrokeAlign = align == "CENTER" ? "CENTER" : "INSIDE";
                if (it.Fill == null) it.FillAlpha = stroke.A;
                if (dashes != null && dashes.Length > 0) it.BorderStyle = dashes[0] >= 2.5 * Math.Max(1, sw) ? 1 : 2;
            }
            return it;
        }

        List<PlanItem> EmitPaintSet(Dictionary<string, object> n, double[] box, List<Dictionary<string, object>> fills, List<Dictionary<string, object>> strokes, double sw, string align, double[] dashes, double[] radii, bool ellipse, double opacity, string name, bool leaf)
        {
            var list = new List<PlanItem>();
            if (fills.Count == 0 && strokes.Count == 0) return list;
            if (fills.All(p => J.Str(p, "type", "") == "SOLID") && strokes.Count <= 1 && strokes.All(p => J.Str(p, "type", "") == "SOLID") && radii.Max() - radii.Min() < 0.01 && !(o.SmoothShapes && (ellipse || radii.Max() > 0)))
            {
                Rgba fc = fills.Count > 0 ? Composite(fills, 1) : Rgba.Transparent, sc = strokes.Count > 0 ? Composite(strokes, 1) : Rgba.Transparent;
                list.Add(NativeShape(n, name, box, ellipse, radii[0], fc, sc, sw, align, dashes, opacity, ""));
                return list;
            }
            string svg = Assets.ShapeSvg(box[2], box[3], radii, ellipse, fills, strokes, sw, align, dashes, plan);
            if (svg == null) { plan.Warn("Unsupported paint on '" + name + "' skipped"); return list; }
            string file = NextAsset("shape", "svg");
            File.WriteAllText(file, svg, new UTF8Encoding(false));
            double pad = strokes.Count > 0 && align == "OUTSIDE" ? sw : strokes.Count > 0 && align == "CENTER" ? sw / 2 : 0;
            plan.Count("svg-shape");
            list.Add(new PlanItem { Kind = "svg", Source = "generated-svg", File = file, Id = Id(n), Name = "Svg_" + name, X = box[0] - pad, Y = box[1] - pad, W = Math.Ceiling(box[2] + 2 * pad), H = Math.Ceiling(box[3] + 2 * pad), Opacity = opacity });
            return list;
        }

        List<PlanItem> MapLine(Dictionary<string, object> n, double[] box, Ctx ctx)
        {
            var strokes = Paints(n, "strokes");
            var list = new List<PlanItem>();
            if (strokes.Count == 0) return list;
            string cap = J.Str(n, "strokeCap", "NONE");
            if (strokes.Any(p => J.Str(p, "type", "") != "SOLID") || (cap != "NONE" && cap != "ROUND" && cap != "SQUARE"))
                return Raster(n, ctx, "line");
            Rgba c = Composite(strokes, 1);
            double sw = Math.Max(1, J.Num(n, "strokeWeight", 1)), opacity = ctx.Opacity * J.Num(n, "opacity", 1);
            double[] dashes = J.Arr(n, "strokeDashes").Select(d => Convert.ToDouble(d, CultureInfo.InvariantCulture)).ToArray();
            string name = J.Str(n, "name", "");
            if (dashes.Length == 0 && (box[3] < 0.5 || box[2] < 0.5))
            {
                bool horizontal = box[3] < 0.5;
                plan.Count("native-rect");
                list.Add(new PlanItem { Kind = "rect", Id = Id(n), Name = "Line_" + name, FigmaType = "LINE", X = horizontal ? box[0] : box[0] - sw / 2, Y = horizontal ? box[1] - sw / 2 : box[1], W = horizontal ? box[2] : sw, H = horizontal ? sw : box[3], Fill = c.Hex, FillAlpha = c.A, Opacity = opacity });
                return list;
            }
            double m00 = 1, m10 = 0;
            object[] rt = J.Arr(n, "relativeTransform");
            if (rt.Length == 2) { object[] r0 = J.AsArray(rt[0]), r1 = J.AsArray(rt[1]); m00 = Convert.ToDouble(r0[0], CultureInfo.InvariantCulture); m10 = Convert.ToDouble(r1[0], CultureInfo.InvariantCulture); }
            bool down = (m00 >= 0) == (m10 >= 0);
            double[] pts = box[3] < 0.5 ? new[] { box[0], box[1], box[0] + box[2], box[1] } : box[2] < 0.5 ? new[] { box[0], box[1], box[0], box[1] + box[3] } :
                down ? new[] { box[0], box[1], box[0] + box[2], box[1] + box[3] } : new[] { box[0], box[1] + box[3], box[0] + box[2], box[1] };
            plan.Count("native-line");
            list.Add(new PlanItem { Kind = "line", Id = Id(n), Name = "Line_" + name, FigmaType = "LINE", Points = pts, Stroke = c.Hex, StrokeWidth = sw, FillAlpha = c.A, Opacity = opacity, BorderStyle = dashes.Length > 0 ? (dashes[0] >= 2.5 * sw ? 1 : 2) : 0, X = box[0], Y = box[1], W = box[2], H = box[3] });
            return list;
        }

        List<PlanItem> Raster(Dictionary<string, object> n, Ctx ctx, string reason)
        {
            double[] rb = RenderBox(n) ?? Box(n);
            var it = new PlanItem { Kind = "image", Source = "figma-render", Id = Id(n), Name = "Img_" + J.Str(n, "name", ""), FigmaType = J.Str(n, "type", ""), X = rb[0], Y = rb[1], W = rb[2], H = rb[3], Opacity = ctx.Opacity, Clip = ctx.Clip, Note = reason, ExportBox = ExportBounds(n) };
            FigmaRenders.Add(it);
            plan.Count("raster-" + reason);
            return new List<PlanItem> { it };
        }
    }
}