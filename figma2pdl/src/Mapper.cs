using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Figma2Pdl
{
    public sealed class MapperOptions
    {
        public bool Groups = true;          // Figma frames/groups -> WinCC groups
        public bool SmoothShapes = false;   // rounded rects/ellipses as anti-aliased SVG instead of native objects
        public string Outside;              // popup: colour around a root frame with rounded corners (the picture window is rectangular)
        public bool Shadows = true;         // DROP_SHADOW -> blurred PNG under the native shape
        public bool IconHeuristic = true;   // small text-free groups -> one raster
        public int IconMaxSize = 64;
        public bool TextPerLine = true;     // per-line text objects when Figma line height != GDI line height
        public string AssetDir;
    }

    /// <summary>Figma node tree -> Plan. Text stays native; shapes native when representable; everything else raster/SVG.</summary>
    public sealed partial class Mapper
    {
        sealed class Ctx
        {
            public double Opacity = 1; public double[] Clip;   // x,y,w,h,r
            public Ctx With(double opacity, double[] clip) { return new Ctx { Opacity = opacity, Clip = clip }; }
        }

        readonly MapperOptions o; readonly Plan plan; readonly FontResolver fonts;
        double ox, oy; int assetNo;
        public readonly List<PlanItem> FigmaRenders = new List<PlanItem>();
        public readonly List<KeyValuePair<PlanItem, List<Dictionary<string, object>>>> ImageFills = new List<KeyValuePair<PlanItem, List<Dictionary<string, object>>>>();
        readonly Dictionary<PlanItem, double[]> imageFillRadii = new Dictionary<PlanItem, double[]>();

        public Mapper(Plan plan, MapperOptions options, FontResolver fonts) { this.plan = plan; o = options; this.fonts = fonts; Directory.CreateDirectory(o.AssetDir); }

        public double[] RadiiOf(PlanItem item) { double[] r; return imageFillRadii.TryGetValue(item, out r) ? r : new double[4]; }

        public void MapRoot(Dictionary<string, object> frame)
        {
            var bb = J.Obj(frame, "absoluteBoundingBox");
            if (bb == null) throw new InvalidDataException("Root node has no absoluteBoundingBox: " + J.Str(frame, "name", "?"));
            ox = J.Num(bb, "x", 0); oy = J.Num(bb, "y", 0);
            plan.Width = (int)Math.Round(J.Num(bb, "width", 1920)); plan.Height = (int)Math.Round(J.Num(bb, "height", 1080));
            var fills = Paints(frame, "fills");
            var ctx = new Ctx { Opacity = 1, Clip = new double[] { 0, 0, plan.Width, plan.Height, 0 } };
            if (!string.IsNullOrEmpty(o.Outside) && fills.Count > 0 && Radii(frame).Max() > 0)
            {
                // popup panel in a picture window: the window is a rectangle, so the picture background takes the colour seen behind the
                // popup and the panel itself becomes an anti-aliased rounded shape
                plan.Background = Rgba.FromHex(o.Outside).Hex;
                bool smooth = o.SmoothShapes; o.SmoothShapes = true;
                try { plan.Items.AddRange(EmitShape(frame, new double[] { 0, 0, plan.Width, plan.Height }, ctx, false, false, true)); }
                finally { o.SmoothShapes = smooth; }
                plan.Count("rounded-root");
            }
            else if (fills.Count > 0 && fills.All(p => J.Str(p, "type", "") == "SOLID"))
                plan.Background = Composite(fills, 1).Over(Rgba.White).Hex;
            else if (fills.Count > 0)
            {
                plan.Background = "#FFFFFF";
                plan.Items.AddRange(EmitShape(frame, new double[] { 0, 0, plan.Width, plan.Height }, ctx, false, false, true));
            }
            string rootType = J.Str(frame, "type", "");
            if (rootType != "FRAME" && rootType != "COMPONENT" && rootType != "INSTANCE" && rootType != "SECTION" && rootType != "COMPONENT_SET" && rootType != "GROUP")
                plan.Items.AddRange(MapNode(frame, ctx));
            else foreach (var kid in Children(frame)) plan.Items.AddRange(MapNode(kid, ctx));
        }

        List<PlanItem> MapNode(Dictionary<string, object> n, Ctx ctx)
        {
            var none = new List<PlanItem>();
            if (!J.Bool(n, "visible", true) || J.Num(n, "opacity", 1) <= 0.003) return none;
            if (J.Bool(n, "isMask", false)) return none;
            double[] box = Box(n);
            if (box == null) return none;
            if (ctx.Clip != null && Outside(RenderBox(n) ?? box, ctx.Clip)) { plan.Count("clipped-out"); return none; }
            string type = J.Str(n, "type", "");
            switch (type)
            {
                case "TEXT": return MapText(n, box, ctx);
                case "RECTANGLE": return NeedsRaster(n) ? Raster(n, ctx, "rect") : EmitShape(n, box, ctx, false, true, false);
                case "ELLIPSE": return NeedsRaster(n) ? Raster(n, ctx, "ellipse") : EmitShape(n, box, ctx, true, true, false);
                case "LINE": return MapLine(n, box, ctx);
                case "VECTOR": case "STAR": case "REGULAR_POLYGON": case "BOOLEAN_OPERATION": case "POLYGON":
                    return Raster(n, ctx, type.ToLowerInvariant());
                case "FRAME": case "GROUP": case "COMPONENT": case "COMPONENT_SET": case "INSTANCE": case "SECTION":
                    return MapContainer(n, box, ctx);
                case "SLICE": return none;
                default:
                    plan.Warn("Node type " + type + " is rendered as an image");
                    return Raster(n, ctx, type.ToLowerInvariant());
            }
        }

        List<PlanItem> MapContainer(Dictionary<string, object> n, double[] box, Ctx ctx)
        {
            string type = J.Str(n, "type", ""), name = J.Str(n, "name", "");
            bool hasText = HasText(n);
            if (!hasText)
            {
                if (SubtreeNeedsRaster(n) || Math.Abs(Rotation(n)) > 0.5) return Raster(n, ctx, "group");
                if (o.IconHeuristic && box[2] <= o.IconMaxSize && box[3] <= o.IconMaxSize && CountLeaves(n) >= 2) return Raster(n, ctx, "icon");
            }
            else
            {
                if (Math.Abs(Rotation(n)) > 0.5) plan.Warn("Rotated container '" + name + "' contains text; rotation ignored");
                string bm = J.Str(n, "blendMode", "PASS_THROUGH");
                if (bm != "PASS_THROUGH" && bm != "NORMAL") plan.Warn("Blend mode " + bm + " on '" + name + "' ignored");
            }
            double op = ctx.Opacity * J.Num(n, "opacity", 1);
            var items = new List<PlanItem>();
            bool isGroup = type == "GROUP";
            var strokeOnTop = new List<PlanItem>();
            if (!isGroup)
            {
                var bg = EmitShape(n, box, ctx.With(op, ctx.Clip), false, false, false);
                foreach (var b in bg) { if (b.Note == "frame-stroke") strokeOnTop.Add(b); else items.Add(b); }
            }
            double[] clip = ctx.Clip;
            if (J.Bool(n, "clipsContent", false) && !isGroup)
            {
                double r = Radii(n).Max();
                clip = Intersect(ctx.Clip, new[] { box[0], box[1], box[2], box[3], r });
            }
            var kids = Children(n);
            if (hasText && kids.Any(k => J.Bool(k, "isMask", false) && J.Bool(k, "visible", true)))
                plan.Warn("Mask inside '" + name + "' (which contains text): masked layers are drawn unmasked");
            var childCtx = ctx.With(op, clip);
            foreach (var kid in kids) items.AddRange(MapNode(kid, childCtx));
            items.AddRange(strokeOnTop);
            if (o.Groups && items.Count >= 2)
            {
                plan.Count("group");
                return new List<PlanItem> { new PlanItem { Kind = "group", Id = Id(n), Name = "Grp_" + name, FigmaType = type, Children = items } };
            }
            return items;
        }

        List<PlanItem> EmitShape(Dictionary<string, object> n, double[] box, Ctx ctx, bool ellipse, bool leaf, bool rootBackground)
        {
            var items = new List<PlanItem>();
            string name = J.Str(n, "name", "");
            var fills = Paints(n, "fills"); var strokes = Paints(n, "strokes");
            double sw = J.Num(n, "strokeWeight", 1); string align = J.Str(n, "strokeAlign", "INSIDE");
            double[] dashes = J.Arr(n, "strokeDashes").Select(d => Convert.ToDouble(d, CultureInfo.InvariantCulture)).ToArray();
            var isw = J.Obj(n, "individualStrokeWeights");
            double[] radii = ellipse ? new double[4] : Radii(n);
            if (!ellipse && ctx.Clip != null && ctx.Clip[4] > 0) AdaptToClip(box, radii, ctx.Clip);
            double opacity = leaf ? ctx.Opacity * J.Num(n, "opacity", 1) : ctx.Opacity;
            if (strokes.Count == 0 || sw <= 0) { strokes.Clear(); sw = 0; }

            foreach (object eo in J.Arr(n, "effects"))
            {
                var e = J.Obj(eo);
                if (!J.Bool(e, "visible", true)) continue;
                string et = J.Str(e, "type", "");
                if (et == "DROP_SHADOW" && o.Shadows && (fills.Count > 0 || strokes.Count > 0))
                {
                    string file = NextAsset("shadow", "png"); double offX, offY; int pw, ph;
                    Assets.Shadow(file, box[2], box[3], radii, ellipse, e, out offX, out offY, out pw, out ph);
                    items.Add(new PlanItem { Kind = "image", Source = "shadow", File = file, Id = Id(n), Name = "Shd_" + name, X = box[0] + offX, Y = box[1] + offY, W = pw, H = ph, Opacity = opacity });
                    plan.Count("shadow");
                }
                else if (et == "INNER_SHADOW" || et == "LAYER_BLUR" || et == "BACKGROUND_BLUR")
                    plan.Warn(et + " on '" + name + "' is not reproduced natively");
            }
            if (fills.Count == 0 && strokes.Count == 0) return items;

            bool imageFill = fills.Any(p => J.Str(p, "type", "") == "IMAGE");
            bool solidFills = fills.All(p => J.Str(p, "type", "") == "SOLID");
            bool solidStroke = strokes.Count <= 1 && strokes.All(p => J.Str(p, "type", "") == "SOLID");
            bool uniform = radii.Max() - radii.Min() < 0.01;
            bool curved = ellipse || radii.Max() > 0;
            bool perSide = isw != null && strokes.Count > 0 && !(J.Num(isw, "top", sw) == J.Num(isw, "right", sw) && J.Num(isw, "right", sw) == J.Num(isw, "bottom", sw) && J.Num(isw, "bottom", sw) == J.Num(isw, "left", sw));
            if (isw != null && !perSide) sw = J.Num(isw, "top", sw);

            if (imageFill)
            {
                // the whole fill stack (gradients, photo, tint overlays) becomes one anti-aliased raster with the frame's corners
                var it = new PlanItem { Kind = "image", Source = "image-fill", Id = Id(n), Name = "Img_" + name, X = box[0], Y = box[1], W = box[2], H = box[3], Opacity = opacity, Clip = ctx.Clip, Note = ellipse ? "ellipse" : null };
                imageFillRadii[it] = (double[])radii.Clone();
                ImageFills.Add(new KeyValuePair<PlanItem, List<Dictionary<string, object>>>(it, fills));
                items.Add(it);
                plan.Count("image-fill");
                if (strokes.Count > 0) items.AddRange(Tag(EmitPaintSet(n, box, new List<Dictionary<string, object>>(), strokes, sw, align, dashes, radii, ellipse, opacity, name, leaf), leaf));
                return items;
            }
            if (perSide)
            {
                items.AddRange(EmitPaintSet(n, box, fills, new List<Dictionary<string, object>>(), 0, align, dashes, radii, ellipse, opacity, name, leaf));
                if (!solidStroke || !uniform || radii.Max() > 0) plan.Warn("Per-side stroke on rounded/gradient '" + name + "' approximated");
                Rgba sc = Composite(strokes, 1);
                double t = J.Num(isw, "top", 0), r = J.Num(isw, "right", 0), b = J.Num(isw, "bottom", 0), l = J.Num(isw, "left", 0);
                double inset = align == "INSIDE" ? 1 : align == "CENTER" ? 0.5 : 0;
                var edges = new List<PlanItem>();
                if (t > 0) edges.Add(EdgeRect(name + "_T", box[0], box[1] - t + t * inset, box[2], t, sc, opacity, n));
                if (b > 0) edges.Add(EdgeRect(name + "_B", box[0], box[1] + box[3] - b * inset, box[2], b, sc, opacity, n));
                if (l > 0) edges.Add(EdgeRect(name + "_L", box[0] - l + l * inset, box[1], l, box[3], sc, opacity, n));
                if (r > 0) edges.Add(EdgeRect(name + "_R", box[0] + box[2] - r * inset, box[1], r, box[3], sc, opacity, n));
                items.AddRange(Tag(edges, leaf));
                return items;
            }
            bool needSvg = !solidFills || !solidStroke || !uniform || (o.SmoothShapes && curved);
            if (needSvg)
            {
                if (!leaf && strokes.Count > 0 && fills.Count > 0)
                {
                    items.AddRange(EmitPaintSet(n, box, fills, new List<Dictionary<string, object>>(), 0, align, dashes, radii, ellipse, opacity, name, leaf));
                    items.AddRange(Tag(EmitPaintSet(n, box, new List<Dictionary<string, object>>(), strokes, sw, align, dashes, radii, ellipse, opacity, name, leaf), false));
                    return items;
                }
                items.AddRange(Tag(EmitPaintSet(n, box, fills, strokes, sw, align, dashes, radii, ellipse, opacity, name, leaf), leaf || fills.Count > 0));
                return items;
            }
            Rgba fill = fills.Count > 0 ? Composite(fills, 1) : Rgba.Transparent;
            Rgba stroke = strokes.Count > 0 ? Composite(strokes, 1) : Rgba.Transparent;
            double r0 = radii[0];
            bool split = fills.Count > 0 && strokes.Count > 0 && (!leaf || Math.Abs(fill.A - stroke.A) > 0.02);
            if (split)
            {
                items.Add(NativeShape(n, name, box, ellipse, r0, fill, Rgba.Transparent, 0, align, dashes, opacity, ""));
                items.AddRange(Tag(new List<PlanItem> { NativeShape(n, name + "_Border", box, ellipse, r0, Rgba.Transparent, stroke, sw, align, dashes, opacity, "") }, leaf));
            }
            else items.AddRange(Tag(new List<PlanItem> { NativeShape(n, name, box, ellipse, r0, fill, stroke, sw, align, dashes, opacity, "") }, leaf || fills.Count > 0));
            return items;
        }
    }
}