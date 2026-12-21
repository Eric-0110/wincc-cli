using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Figma2Pdl
{
    /// <summary>Locally generated assets: SVG shapes (gradients, per-corner radii), blurred shadows, image fills, clipping.</summary>
    public static class Assets
    {
        static string N(double v) { return Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture); }

        public static string PathD(double x, double y, double w, double h, double[] r)
        {
            double max = Math.Min(w, h) / 2;
            double tl = Math.Min(r[0], max), tr = Math.Min(r[1], max), br = Math.Min(r[2], max), bl = Math.Min(r[3], max);
            var sb = new StringBuilder();
            sb.Append("M").Append(N(x + tl)).Append(' ').Append(N(y));
            sb.Append(" H").Append(N(x + w - tr));
            if (tr > 0) sb.Append(" A").Append(N(tr)).Append(' ').Append(N(tr)).Append(" 0 0 1 ").Append(N(x + w)).Append(' ').Append(N(y + tr));
            sb.Append(" V").Append(N(y + h - br));
            if (br > 0) sb.Append(" A").Append(N(br)).Append(' ').Append(N(br)).Append(" 0 0 1 ").Append(N(x + w - br)).Append(' ').Append(N(y + h));
            sb.Append(" H").Append(N(x + bl));
            if (bl > 0) sb.Append(" A").Append(N(bl)).Append(' ').Append(N(bl)).Append(" 0 0 1 ").Append(N(x)).Append(' ').Append(N(y + h - bl));
            sb.Append(" V").Append(N(y + tl));
            if (tl > 0) sb.Append(" A").Append(N(tl)).Append(' ').Append(N(tl)).Append(" 0 0 1 ").Append(N(x + tl)).Append(' ').Append(N(y));
            sb.Append(" Z");
            return sb.ToString();
        }

        static string Geometry(double x, double y, double w, double h, double[] r, bool ellipse, string attrs)
        {
            if (ellipse) return "<ellipse cx=\"" + N(x + w / 2) + "\" cy=\"" + N(y + h / 2) + "\" rx=\"" + N(Math.Max(0, w / 2)) + "\" ry=\"" + N(Math.Max(0, h / 2)) + "\" " + attrs + "/>";
            return "<path d=\"" + PathD(x, y, w, h, r) + "\" " + attrs + "/>";
        }

        /// <summary>Paint -> SVG paint attribute (adds gradient definitions to defs).</summary>
        static string Paint(Dictionary<string, object> paint, double w, double h, double opacity, StringBuilder defs, ref int gid, Plan plan, string what)
        {
            string type = J.Str(paint, "type", "SOLID");
            double po = J.Num(paint, "opacity", 1) * opacity;
            if (type == "SOLID")
            {
                Rgba c = Rgba.FromFigma(J.Obj(paint, "color"), 1);
                return "\"" + c.Hex + "\" " + what + "-opacity=\"" + N(c.A * po) + "\"";
            }
            if (type.StartsWith("GRADIENT_", StringComparison.Ordinal))
            {
                object[] hp = J.Arr(paint, "gradientHandlePositions");
                if (hp.Length < 2) return "\"none\"";
                Func<int, double[]> P = i => { var d = J.Obj(hp[Math.Min(i, hp.Length - 1)]); return new[] { J.Num(d, "x", 0) * w, J.Num(d, "y", 0) * h }; };
                double[] h0 = P(0), h1 = P(1), h2 = hp.Length > 2 ? P(2) : new[] { h0[0] - (h1[1] - h0[1]), h0[1] + (h1[0] - h0[0]) };
                string id = "g" + (gid++).ToString(CultureInfo.InvariantCulture);
                var stops = new StringBuilder();
                foreach (object so in J.Arr(paint, "gradientStops"))
                {
                    var s = J.Obj(so); Rgba c = Rgba.FromFigma(J.Obj(s, "color"), 1);
                    stops.Append("<stop offset=\"").Append(N(J.Num(s, "position", 0))).Append("\" stop-color=\"").Append(c.Hex).Append("\" stop-opacity=\"").Append(N(c.A * po)).Append("\"/>");
                }
                if (type == "GRADIENT_LINEAR")
                    defs.Append("<linearGradient id=\"").Append(id).Append("\" gradientUnits=\"userSpaceOnUse\" x1=\"").Append(N(h0[0])).Append("\" y1=\"").Append(N(h0[1])).Append("\" x2=\"").Append(N(h1[0])).Append("\" y2=\"").Append(N(h1[1])).Append("\">").Append(stops).Append("</linearGradient>");
                else
                {
                    if (type != "GRADIENT_RADIAL") plan.Warn(type + " approximated as a radial gradient");
                    defs.Append("<radialGradient id=\"").Append(id).Append("\" gradientUnits=\"userSpaceOnUse\" cx=\"0\" cy=\"0\" r=\"1\" gradientTransform=\"matrix(")
                        .Append(N(h1[0] - h0[0])).Append(' ').Append(N(h1[1] - h0[1])).Append(' ').Append(N(h2[0] - h0[0])).Append(' ').Append(N(h2[1] - h0[1])).Append(' ').Append(N(h0[0])).Append(' ').Append(N(h0[1])).Append(")\">").Append(stops).Append("</radialGradient>");
                }
                return "\"url(#" + id + ")\"";
            }
            return null;
        }

        /// <summary>Builds an SVG for a rectangle/ellipse with Figma fills and strokes. Returns null if a paint is not representable.</summary>
        public static string ShapeSvg(double w, double h, double[] radii, bool ellipse, List<Dictionary<string, object>> fills, List<Dictionary<string, object>> strokes, double strokeWeight, string strokeAlign, double[] dashes, Plan plan)
        {
            int W = (int)Math.Ceiling(w), H = (int)Math.Ceiling(h);
            double pad = strokes.Count > 0 && strokeAlign == "OUTSIDE" ? strokeWeight : strokes.Count > 0 && strokeAlign == "CENTER" ? strokeWeight / 2 : 0;
            double ox = pad, oy = pad;
            var defs = new StringBuilder(); var body = new StringBuilder(); int gid = 0;
            foreach (var f in fills)
            {
                string p = Paint(f, w, h, 1, defs, ref gid, plan, "fill");
                if (p == null) return null;
                body.Append("<g transform=\"translate(").Append(N(ox)).Append(' ').Append(N(oy)).Append(")\">").Append(Geometry(0, 0, w, h, radii, ellipse, "fill=" + p)).Append("</g>");
            }
            foreach (var s in strokes)
            {
                string p = Paint(s, w, h, 1, defs, ref gid, plan, "stroke");
                if (p == null) return null;
                double inset = strokeAlign == "INSIDE" ? strokeWeight / 2 : strokeAlign == "OUTSIDE" ? -strokeWeight / 2 : 0;
                double[] r2 = new double[4];
                for (int i = 0; i < 4; i++) r2[i] = Math.Max(0, radii[i] - inset);
                string dash = dashes != null && dashes.Length > 0 ? " stroke-dasharray=\"" + string.Join(" ", Array.ConvertAll(dashes, N)) + "\"" : "";
                body.Append("<g transform=\"translate(").Append(N(ox)).Append(' ').Append(N(oy)).Append(")\">")
                    .Append(Geometry(inset, inset, Math.Max(0, w - 2 * inset), Math.Max(0, h - 2 * inset), r2, ellipse, "fill=\"none\" stroke=" + p.Replace("fill-opacity", "stroke-opacity") + " stroke-width=\"" + N(strokeWeight) + "\"" + dash)).Append("</g>");
            }
            int tw = (int)Math.Ceiling(w + 2 * pad), th = (int)Math.Ceiling(h + 2 * pad);
            return "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"" + tw + "\" height=\"" + th + "\" viewBox=\"0 0 " + tw + " " + th + "\">" + (defs.Length > 0 ? "<defs>" + defs + "</defs>" : "") + body + "</svg>";
        }

        public static GraphicsPath RoundedPath(RectangleF r, double[] radii, bool ellipse)
        {
            var p = new GraphicsPath();
            if (ellipse) { p.AddEllipse(r); return p; }
            float max = Math.Min(r.Width, r.Height) / 2f;
            float tl = (float)Math.Min(radii[0], max), tr = (float)Math.Min(radii[1], max), br = (float)Math.Min(radii[2], max), bl = (float)Math.Min(radii[3], max);
            if (tl + tr + br + bl <= 0.01f) { p.AddRectangle(r); return p; }
            p.StartFigure();
            if (tl > 0) p.AddArc(r.X, r.Y, 2 * tl, 2 * tl, 180, 90); else p.AddLine(r.X, r.Y, r.X, r.Y);
            if (tr > 0) p.AddArc(r.Right - 2 * tr, r.Y, 2 * tr, 2 * tr, 270, 90); else p.AddLine(r.Right, r.Y, r.Right, r.Y);
            if (br > 0) p.AddArc(r.Right - 2 * br, r.Bottom - 2 * br, 2 * br, 2 * br, 0, 90); else p.AddLine(r.Right, r.Bottom, r.Right, r.Bottom);
            if (bl > 0) p.AddArc(r.X, r.Bottom - 2 * bl, 2 * bl, 2 * bl, 90, 90); else p.AddLine(r.X, r.Bottom, r.X, r.Bottom);
            p.CloseFigure();
            return p;
        }

        /// <summary>Renders a Figma DROP_SHADOW as a blurred PNG. Offsets are relative to the node box.</summary>
        public static string Shadow(string file, double w, double h, double[] radii, bool ellipse, Dictionary<string, object> effect, out double offX, out double offY, out int pw, out int ph)
        {
            double blur = Math.Max(0, J.Num(effect, "radius", 0)), spread = J.Num(effect, "spread", 0);
            var off = J.Obj(effect, "offset"); double dx = J.Num(off, "x", 0), dy = J.Num(off, "y", 0);
            Rgba color = Rgba.FromFigma(J.Obj(effect, "color"), 1);
            bool behind = J.Bool(effect, "showShadowBehindNode", false);
            int margin = (int)Math.Ceiling(blur * 1.5) + 2;
            double sw = Math.Max(0, w + 2 * spread), sh = Math.Max(0, h + 2 * spread);
            pw = (int)Math.Ceiling(sw) + 2 * margin; ph = (int)Math.Ceiling(sh) + 2 * margin;
            var alpha = new byte[pw * ph];
            using (var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                    double[] r2 = new double[4]; for (int i = 0; i < 4; i++) r2[i] = Math.Max(0, radii[i] + spread);
                    using (var path = RoundedPath(new RectangleF(margin, margin, (float)sw, (float)sh), r2, ellipse)) g.FillPath(Brushes.White, path);
                }
                ReadAlpha(bmp, alpha);
            }
            if (blur > 0.5) GaussianBlur(alpha, pw, ph, blur / 2.0);
            double nodeX = margin + spread - dx, nodeY = margin + spread - dy;   // node position inside the shadow bitmap
            byte[] cut = null;
            if (!behind)
            {
                cut = new byte[pw * ph];
                using (var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                        using (var path = RoundedPath(new RectangleF((float)nodeX, (float)nodeY, (float)w, (float)h), radii, ellipse)) g.FillPath(Brushes.White, path);
                    }
                    ReadAlpha(bmp, cut);
                }
            }
            using (var outBmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb))
            {
                var data = outBmp.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var buf = new byte[data.Stride * ph];
                for (int y = 0; y < ph; y++) for (int x = 0; x < pw; x++)
                {
                    double a = alpha[y * pw + x] / 255.0 * color.A;
                    if (cut != null) a *= 1 - cut[y * pw + x] / 255.0;
                    int o = y * data.Stride + x * 4;
                    buf[o] = (byte)color.B255; buf[o + 1] = (byte)color.G255; buf[o + 2] = (byte)color.R255; buf[o + 3] = (byte)Math.Round(a * 255);
                }
                Marshal.Copy(buf, 0, data.Scan0, buf.Length); outBmp.UnlockBits(data);
                outBmp.Save(file, ImageFormat.Png);
            }
            offX = -nodeX; offY = -nodeY;
            return file;
        }

        static void ReadAlpha(Bitmap bmp, byte[] alpha)
        {
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var buf = new byte[data.Stride * bmp.Height]; Marshal.Copy(data.Scan0, buf, 0, buf.Length); bmp.UnlockBits(data);
            for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) alpha[y * bmp.Width + x] = buf[y * data.Stride + x * 4 + 3];
        }

        static void GaussianBlur(byte[] a, int w, int h, double sigma)
        {
            int n = 3; double wIdeal = Math.Sqrt(12 * sigma * sigma / n + 1); int wl = (int)Math.Floor(wIdeal); if (wl % 2 == 0) wl--; int wu = wl + 2;
            double mIdeal = (12 * sigma * sigma - n * wl * wl - 4 * n * wl - 3 * n) / (-4 * wl - 4); int m = (int)Math.Round(mIdeal);
            var tmp = new double[a.Length]; var src = new double[a.Length];
            for (int i = 0; i < a.Length; i++) src[i] = a[i];
            for (int i = 0; i < n; i++) { int r = ((i < m ? wl : wu) - 1) / 2; BoxH(src, tmp, w, h, r); BoxV(tmp, src, w, h, r); }
            for (int i = 0; i < a.Length; i++) a[i] = (byte)Math.Max(0, Math.Min(255, Math.Round(src[i])));
        }
        static void BoxH(double[] s, double[] t, int w, int h, int r)
        {
            double iarr = 1.0 / (r + r + 1);
            for (int y = 0; y < h; y++)
            {
                int row = y * w; double acc = 0;
                for (int x = -r - 1; x < r; x++) acc += x >= 0 && x < w ? s[row + x] : 0;
                for (int x = 0; x < w; x++)
                {
                    int add = x + r, rem = x - r - 1;
                    acc += add < w ? s[row + add] : 0; acc -= rem >= 0 ? s[row + rem] : 0;
                    t[row + x] = acc * iarr;
                }
            }
        }
        static void BoxV(double[] s, double[] t, int w, int h, int r)
        {
            double iarr = 1.0 / (r + r + 1);
            for (int x = 0; x < w; x++)
            {
                double acc = 0;
                for (int y = -r - 1; y < r; y++) acc += y >= 0 && y < h ? s[y * w + x] : 0;
                for (int y = 0; y < h; y++)
                {
                    int add = y + r, rem = y - r - 1;
                    acc += add < h ? s[add * w + x] : 0; acc -= rem >= 0 ? s[rem * w + x] : 0;
                    t[y * w + x] = acc * iarr;
                }
            }
        }

        /// <summary>Renders an IMAGE paint into a w x h PNG honoring scaleMode and corner radii.</summary>
        public static string ImageFill(string source, string file, double w, double h, double[] radii, bool ellipse, Dictionary<string, object> paint)
        {
            int W = Math.Max(1, (int)Math.Round(w)), H = Math.Max(1, (int)Math.Round(h));
            using (var img = Image.FromFile(source))
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                using (var path = RoundedPath(new RectangleF(0, 0, W, H), radii, ellipse)) g.SetClip(path);
                string mode = J.Str(paint, "scaleMode", "FILL");
                float opacity = (float)J.Num(paint, "opacity", 1);
                var ia = new ImageAttributes();
                float[][] m = FilterMatrix(J.Obj(paint, "filters"), opacity);
                if (m != null) ia.SetColorMatrix(new ColorMatrix(m));
                object[] tr = J.Arr(paint, "imageTransform");
                if (mode == "STRETCH" && tr.Length == 2 && J.AsArray(tr[0]).Length >= 3 && J.AsArray(tr[1]).Length >= 3)
                {
                    // Figma crop: imageTransform maps node-normalised (u,v,1) to image-normalised coordinates
                    object[] r0 = J.AsArray(tr[0]), r1 = J.AsArray(tr[1]);
                    double a = D(r0[0]), b = D(r0[1]), c = D(r0[2]), d = D(r1[0]), e = D(r1[1]), f = D(r1[2]);
                    double det = a * e - b * d;
                    if (Math.Abs(det) > 1e-9)
                    {
                        Func<double, double, PointF> toNode = (u2, v2) =>
                        {
                            double uu = u2 - c, vv = v2 - f;
                            return new PointF((float)((e * uu - b * vv) / det * W), (float)((-d * uu + a * vv) / det * H));
                        };
                        g.DrawImage(img, new[] { toNode(0, 0), toNode(1, 0), toNode(0, 1) }, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, ia);
                        bmp.Save(file, ImageFormat.Png);
                        return file;
                    }
                }
                if (mode == "TILE")
                {
                    double sf = J.Num(paint, "scalingFactor", 1); int tw = Math.Max(1, (int)(img.Width * sf)), th = Math.Max(1, (int)(img.Height * sf));
                    for (int y = 0; y < H; y += th) for (int x = 0; x < W; x += tw) g.DrawImage(img, new Rectangle(x, y, tw, th), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                }
                else
                {
                    double sx = W / (double)img.Width, sy = H / (double)img.Height;
                    double s = mode == "FIT" ? Math.Min(sx, sy) : Math.Max(sx, sy);
                    double dw = img.Width * s, dh = img.Height * s;
                    var dest = mode == "STRETCH" ? new Rectangle(0, 0, W, H) : new Rectangle((int)Math.Round((W - dw) / 2), (int)Math.Round((H - dh) / 2), (int)Math.Round(dw), (int)Math.Round(dh));
                    g.DrawImage(img, dest, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                }
                bmp.Save(file, ImageFormat.Png);
            }
            return file;
        }

        /// <summary>Renders a frame's complete fill stack (solid, gradients, images in Figma order) into one anti-aliased PNG.</summary>
        public static string PaintStack(List<Dictionary<string, object>> fills, Dictionary<string, string> imageFiles, string file, double w, double h, double[] radii, bool ellipse)
        {
            int W = Math.Max(1, (int)Math.Round(w)), H = Math.Max(1, (int)Math.Round(h));
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                using (var path = RoundedPath(new RectangleF(0, 0, W, H), radii, ellipse)) g.SetClip(path);
                foreach (var p in fills)
                {
                    string type = J.Str(p, "type", "");
                    double op = J.Num(p, "opacity", 1);
                    if (type == "SOLID")
                    {
                        Rgba col = Rgba.FromFigma(J.Obj(p, "color"), op);
                        using (var br = new SolidBrush(col.ToColor())) g.FillRectangle(br, -1, -1, W + 2, H + 2);
                    }
                    else if (type == "GRADIENT_LINEAR") FillLinear(g, p, W, H, op);
                    else if (type.StartsWith("GRADIENT_", StringComparison.Ordinal)) FillRadial(g, p, W, H, op);
                    else if (type == "IMAGE")
                    {
                        string src; string imageRef = J.Str(p, "imageRef", "");
                        if (imageFiles != null && imageFiles.TryGetValue(imageRef, out src) && src != null)
                            using (var img = Image.FromFile(src)) DrawImagePaint(g, img, W, H, p);
                    }
                }
                bmp.Save(file, ImageFormat.Png);
            }
            return file;
        }

        static void Stops(Dictionary<string, object> p, double op, out float[] pos, out Color[] cols)
        {
            var list = J.Arr(p, "gradientStops").Select(J.Obj).Where(s => s != null).OrderBy(s => J.Num(s, "position", 0)).ToList();
            if (list.Count == 0) { pos = new float[] { 0, 1 }; cols = new[] { Color.Transparent, Color.Transparent }; return; }
            var pl = new List<float>(); var cl = new List<Color>();
            foreach (var s in list) { pl.Add((float)Math.Max(0, Math.Min(1, J.Num(s, "position", 0)))); cl.Add(Rgba.FromFigma(J.Obj(s, "color"), op).ToColor()); }
            if (pl[0] > 0) { pl.Insert(0, 0); cl.Insert(0, cl[0]); }
            if (pl[pl.Count - 1] < 1) { pl.Add(1); cl.Add(cl[cl.Count - 1]); }
            pos = pl.ToArray(); cols = cl.ToArray();
        }

        static PointF Handle(Dictionary<string, object> p, int i, int W, int H)
        {
            object[] hp = J.Arr(p, "gradientHandlePositions");
            var d = J.Obj(hp[Math.Min(i, hp.Length - 1)]);
            return new PointF((float)(J.Num(d, "x", 0) * W), (float)(J.Num(d, "y", 0) * H));
        }

        static void FillLinear(Graphics g, Dictionary<string, object> p, int W, int H, double op)
        {
            if (J.Arr(p, "gradientHandlePositions").Length < 2) return;
            PointF a = Handle(p, 0, W, H), b = Handle(p, 1, W, H);
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            if (len2 < 1e-6) return;
            // clamp outside [0,1] like Figma: widen the brush line to cover the box and remap the stops
            double tmin = 0, tmax = 1;
            foreach (var c in new[] { new PointF(0, 0), new PointF(W, 0), new PointF(0, H), new PointF(W, H) })
            { double t = ((c.X - a.X) * dx + (c.Y - a.Y) * dy) / len2; tmin = Math.Min(tmin, t); tmax = Math.Max(tmax, t); }
            tmin -= 0.01; tmax += 0.01;
            float[] pos; Color[] cols; Stops(p, op, out pos, out cols);
            var np = new List<float> { 0 }; var nc = new List<Color> { cols[0] };
            for (int i = 0; i < pos.Length; i++) { np.Add((float)((pos[i] - tmin) / (tmax - tmin))); nc.Add(cols[i]); }
            np.Add(1); nc.Add(cols[cols.Length - 1]);
            var p0 = new PointF((float)(a.X + dx * tmin), (float)(a.Y + dy * tmin)); var p1 = new PointF((float)(a.X + dx * tmax), (float)(a.Y + dy * tmax));
            using (var br = new LinearGradientBrush(p0, p1, Color.Black, Color.White))
            {
                br.InterpolationColors = new ColorBlend { Positions = np.ToArray(), Colors = nc.ToArray() };
                g.FillRectangle(br, -1, -1, W + 2, H + 2);
            }
        }

        static void FillRadial(Graphics g, Dictionary<string, object> p, int W, int H, double op)
        {
            if (J.Arr(p, "gradientHandlePositions").Length < 2) return;
            PointF c0 = Handle(p, 0, W, H), c1 = Handle(p, 1, W, H), c2 = J.Arr(p, "gradientHandlePositions").Length > 2 ? Handle(p, 2, W, H) : new PointF(c0.X + (c1.Y - c0.Y), c0.Y - (c1.X - c0.X));
            float[] pos; Color[] cols; Stops(p, op, out pos, out cols);
            using (var outer = new SolidBrush(cols[cols.Length - 1])) g.FillRectangle(outer, -1, -1, W + 2, H + 2);
            double r1 = Math.Sqrt((c1.X - c0.X) * (c1.X - c0.X) + (c1.Y - c0.Y) * (c1.Y - c0.Y)), r2 = Math.Sqrt((c2.X - c0.X) * (c2.X - c0.X) + (c2.Y - c0.Y) * (c2.Y - c0.Y));
            if (r1 < 0.5 || r2 < 0.5) return;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(-1f, -1f, 2f, 2f);
                // unit circle -> ellipse spanned by the two handle vectors
                using (var m = new Matrix((float)((c2.X - c0.X)), (float)((c2.Y - c0.Y)), (float)((c1.X - c0.X)), (float)((c1.Y - c0.Y)), c0.X, c0.Y)) path.Transform(m);
                using (var br = new PathGradientBrush(path))
                {
                    br.CenterPoint = c0;
                    var rp = new float[pos.Length]; var rc = new Color[cols.Length];
                    for (int i = 0; i < pos.Length; i++) { rp[i] = 1 - pos[pos.Length - 1 - i]; rc[i] = cols[cols.Length - 1 - i]; }
                    br.InterpolationColors = new ColorBlend { Positions = rp, Colors = rc };
                    g.FillPath(br, path);
                }
            }
        }

        /// <summary>Draws an IMAGE paint (scale modes, crop transform, filters, opacity) into a W x H area.</summary>
        static void DrawImagePaint(Graphics g, Image img, int W, int H, Dictionary<string, object> paint)
        {
            string mode = J.Str(paint, "scaleMode", "FILL");
            var ia = new ImageAttributes();
            float[][] m = FilterMatrix(J.Obj(paint, "filters"), (float)J.Num(paint, "opacity", 1));
            if (m != null) ia.SetColorMatrix(new ColorMatrix(m));
            object[] tr = J.Arr(paint, "imageTransform");
            if (mode == "STRETCH" && tr.Length == 2 && J.AsArray(tr[0]).Length >= 3 && J.AsArray(tr[1]).Length >= 3)
            {
                object[] r0 = J.AsArray(tr[0]), r1 = J.AsArray(tr[1]);
                double a = D(r0[0]), b = D(r0[1]), c = D(r0[2]), d = D(r1[0]), e = D(r1[1]), f = D(r1[2]);
                double det = a * e - b * d;
                if (Math.Abs(det) > 1e-9)
                {
                    Func<double, double, PointF> toNode = (u2, v2) => { double uu = u2 - c, vv = v2 - f; return new PointF((float)((e * uu - b * vv) / det * W), (float)((-d * uu + a * vv) / det * H)); };
                    g.DrawImage(img, new[] { toNode(0, 0), toNode(1, 0), toNode(0, 1) }, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, ia);
                    return;
                }
            }
            if (mode == "TILE")
            {
                double sf = J.Num(paint, "scalingFactor", 1); int tw = Math.Max(1, (int)(img.Width * sf)), th = Math.Max(1, (int)(img.Height * sf));
                for (int y = 0; y < H; y += th) for (int x = 0; x < W; x += tw) g.DrawImage(img, new Rectangle(x, y, tw, th), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                return;
            }
            double sx = W / (double)img.Width, sy = H / (double)img.Height;
            double s = mode == "FIT" ? Math.Min(sx, sy) : Math.Max(sx, sy);
            double dw = img.Width * s, dh = img.Height * s;
            var dest = mode == "STRETCH" ? new Rectangle(0, 0, W, H) : new Rectangle((int)Math.Round((W - dw) / 2), (int)Math.Round((H - dh) / 2), (int)Math.Round(dw), (int)Math.Round(dh));
            g.DrawImage(img, dest, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
        }
        static double D(object v) { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }

        /// <summary>Approximation of Figma image filters (exposure, contrast, saturation) plus paint opacity as a GDI+ colour matrix.</summary>
        static float[][] FilterMatrix(Dictionary<string, object> filters, float opacity)
        {
            float[][] m = Identity();
            bool any = opacity < 0.999f;
            if (filters != null)
            {
                double ex = J.Num(filters, "exposure", 0), ct = J.Num(filters, "contrast", 0), sat = J.Num(filters, "saturation", 0);
                if (Math.Abs(ex) > 1e-4) { float k = (float)Math.Pow(2, ex); m = Mul(m, Diag(k, k, k)); any = true; }
                if (Math.Abs(ct) > 1e-4) { float k = (float)(1 + ct); var cm = Diag(k, k, k); cm[4][0] = cm[4][1] = cm[4][2] = (float)(-0.5 * ct); m = Mul(m, cm); any = true; }
                if (Math.Abs(sat) > 1e-4)
                {
                    float s = (float)(1 + sat); float[] lum = { 0.2126f, 0.7152f, 0.0722f };
                    var sm = Identity();
                    for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) sm[i][j] = (1 - s) * lum[i] + (i == j ? s : 0);
                    m = Mul(m, sm); any = true;
                }
            }
            if (opacity < 0.999f) m[3][3] *= opacity;
            return any ? m : null;
        }
        static float[][] Identity() { var m = new float[5][]; for (int i = 0; i < 5; i++) { m[i] = new float[5]; m[i][i] = 1; } return m; }
        static float[][] Diag(float r, float g, float b) { var m = Identity(); m[0][0] = r; m[1][1] = g; m[2][2] = b; return m; }
        static float[][] Mul(float[][] a, float[][] b)
        {
            var r = new float[5][];
            for (int i = 0; i < 5; i++) { r[i] = new float[5]; for (int j = 0; j < 5; j++) { float s = 0; for (int k = 0; k < 5; k++) s += a[i][k] * b[k][j]; r[i][j] = s; } }
            return r;
        }

        /// <summary>Applies an enclosing (rounded) clip to a raster placed at (x,y,w,h). Returns false if nothing remains.</summary>
        public static bool ApplyClip(string file, ref double x, ref double y, ref double w, ref double h, double[] clip)
        {
            double cx = clip[0], cy = clip[1], cw = clip[2], ch = clip[3], cr = clip[4];
            double ix0 = Math.Max(x, cx), iy0 = Math.Max(y, cy), ix1 = Math.Min(x + w, cx + cw), iy1 = Math.Min(y + h, cy + ch);
            if (ix1 - ix0 < 0.5 || iy1 - iy0 < 0.5) return false;
            bool inside = x >= cx - 0.01 && y >= cy - 0.01 && x + w <= cx + cw + 0.01 && y + h <= cy + ch + 0.01;
            if (inside && (cr <= 0 || (x >= cx + cr && x + w <= cx + cw - cr) || (y >= cy + cr && y + h <= cy + ch - cr))) return true;
            using (var src = (Bitmap)Image.FromFile(file))
            {
                double scale = src.Width / Math.Max(1, w);
                int nw = Math.Max(1, (int)Math.Round((ix1 - ix0) * scale)), nh = Math.Max(1, (int)Math.Round((iy1 - iy0) * scale));
                using (var bmp = new Bitmap(nw, nh, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                        using (var path = RoundedPath(new RectangleF((float)((cx - ix0) * scale), (float)((cy - iy0) * scale), (float)(cw * scale), (float)(ch * scale)), new[] { cr * scale, cr * scale, cr * scale, cr * scale }, false))
                            g.SetClip(path);
                        g.DrawImage(src, new RectangleF((float)((x - ix0) * scale), (float)((y - iy0) * scale), src.Width, src.Height));
                    }
                    src.Dispose();
                    bmp.Save(file, ImageFormat.Png);
                }
            }
            x = ix0; y = iy0; w = ix1 - ix0; h = iy1 - iy0;
            return true;
        }

        public static Size PngSize(string file) { using (var img = Image.FromFile(file)) return img.Size; }
    }
}