using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using GRAFEXELib;

namespace Figma2Pdl
{
    /// <summary>Builds a throw-away picture through the same native calls as the converter, exports EMF and closes it unsaved.</summary>
    public static class Calibrate
    {
        public static string Run(string outDir)
        {
            Directory.CreateDirectory(outDir);
            string png = Path.Combine(outDir, "alpha.png"), svg = Path.Combine(outDir, "test.svg");
            using (var bmp = new Bitmap(120, 80, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                g.FillEllipse(new SolidBrush(Color.FromArgb(128, 255, 0, 0)), 10, 10, 60, 60);
                g.FillRectangle(new SolidBrush(Color.FromArgb(255, 0, 128, 255)), 70, 20, 40, 40);
                bmp.Save(png, ImageFormat.Png);
            }
            File.WriteAllText(svg, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120\" height=\"80\" viewBox=\"0 0 120 80\"><defs><linearGradient id=\"g\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"0\"><stop offset=\"0\" stop-color=\"#00A492\"/><stop offset=\"1\" stop-color=\"#3474F4\"/></linearGradient></defs><rect x=\"2\" y=\"2\" width=\"116\" height=\"76\" rx=\"12\" fill=\"url(#g)\"/><circle cx=\"60\" cy=\"40\" r=\"20\" fill=\"#fff\" fill-opacity=\"0.6\"/></svg>", new UTF8Encoding(false));

            var report = new StringBuilder();
            string emf = Path.Combine(outDir, "calib.emf");
            using (var s = new WinccSession(null, true))
            {
                report.AppendLine("Designer " + s.Version + " project=" + s.ProjectFile + " lang=" + s.DataLanguage);
                var c = new PdlCanvas(s);
                Document d = c.Doc;
                try
                {
                    Props.Set(d, "Width", 1000); Props.Set(d, "Height", 900); Props.Set(d, "BackColor", 0xFFFFFF);
                    report.AppendLine("doc GlobalColorScheme set: " + Props.TrySet(d, "GlobalColorScheme", false) + " -> " + Props.Get(d, "GlobalColorScheme"));
                    string[] fonts = { "Arial", "Microsoft YaHei", "Segoe UI" };
                    int[] sizes = { 12, 16, 24, 100 };
                    int y = 10;
                    for (int fi = 0; fi < fonts.Length; fi++)
                    {
                        int x = 10;
                        foreach (int sz in sizes)
                        {
                            int w = sz * 4, h = (int)(sz * 1.6) + 4;
                            Text(c, "F" + fi + "_" + sz, "Hg" + sz + "F" + fi, fonts[fi], sz, x, y, w, h, 0, 0, false);
                            x += w + 10;
                        }
                        y += 170;
                    }
                    // alignment grid: 3x3 boxes 160x60, Arial 20
                    for (int ax = 0; ax < 3; ax++) for (int ay = 0; ay < 3; ay++)
                        Text(c, "A" + ax + ay, "Hg" + ax + ay, "Arial", 20, 10 + ax * 170, 520 + ay * 70, 160, 60, ax, ay, true);
                    Text(c, "Wrap", "The quick brown fox jumps over the lazy dog 1234567890", "Arial", 16, 530, 520, 150, 100, 0, 0, true);
                    Text(c, "CRLF", "Line1\r\nLine2", "Arial", 20, 700, 520, 140, 80, 0, 0, true);
                    var bold = Text(c, "Bold", "BoldHg", "Arial", 20, 850, 520, 140, 40, 0, 0, false); Props.Set(bold, "FontBold", true);
                    var rot = Text(c, "Rot", "Rot90", "Arial", 20, 850, 580, 140, 40, 1, 1, false); report.AppendLine("Rot RotationAngle set: " + Props.TrySet(rot, "RotationAngle", 90));

                    HMIObject o;
                    o = c.Add("HMIRectangle", "RIn", 530, 640, 120, 60); Props.Set(o, "BackColor", 0xFF0000); Props.Set(o, "BorderColor", 0x0000FF); Props.Set(o, "BorderWidth", 10); Props.Set(o, "DrawInsideFrame", true);
                    o = c.Add("HMIRectangle", "ROut", 670, 640, 120, 60); Props.Set(o, "BackColor", 0xFF0000); Props.Set(o, "BorderColor", 0x0000FF); Props.Set(o, "BorderWidth", 10); Props.Set(o, "DrawInsideFrame", false);
                    o = c.Add("HMIRoundRectangle", "RRTrue", 530, 720, 120, 60); Props.Set(o, "BackColor", 0x808080); Props.Set(o, "BorderWidth", 0); Props.Set(o, "CornerRadiusMode", true); Props.Set(o, "RoundCornerHeight", 20); Props.Set(o, "RoundCornerWidth", 20);
                    o = c.Add("HMIRoundRectangle", "RRFalse", 670, 720, 120, 60); Props.Set(o, "BackColor", 0x808080); Props.Set(o, "BorderWidth", 0); Props.Set(o, "CornerRadiusMode", false); Props.Set(o, "RoundCornerHeight", 20); Props.Set(o, "RoundCornerWidth", 20);
                    o = c.Add("HMIRectangle", "RTr50", 810, 640, 80, 60); Props.Set(o, "BackColor", 0x0000FF); Props.Set(o, "BorderWidth", 0); Props.Set(o, "Transparency", 50);
                    o = c.Add("HMIEllipse", "Ell", 900, 640, 90, 60); Props.Set(o, "BackColor", 0x00FF00); Props.Set(o, "BorderWidth", 0);
                    o = c.Add("HMIRectangle", "NoBorder", 810, 720, 80, 60); Props.Set(o, "BackColor", 0x00FFFF); Props.Set(o, "BorderWidth", 0); Props.Set(o, "FillStyle", 0);

                    o = c.Doc.HMIObjects.AddHMIObject("Line", "HMILine"); Props.TrySet(o, "GlobalColorScheme", false); Props.TrySet(o, "GlobalShadow", false);
                    Props.Set(o, "BorderWidth", 4); Props.Set(o, "BorderColor", 0);
                    Props.Set(o, "Index", 1); Props.Set(o, "ActualPointLeft", 10); Props.Set(o, "ActualPointTop", 800);
                    Props.Set(o, "Index", 2); Props.Set(o, "ActualPointLeft", 200); Props.Set(o, "ActualPointTop", 880);
                    report.AppendLine("Line after points: " + Geo(o));

                    o = c.Doc.HMIObjects.AddHMIObject("Poly", "HMIPolygon"); Props.TrySet(o, "GlobalColorScheme", false); Props.TrySet(o, "GlobalShadow", false);
                    Props.Set(o, "BorderWidth", 0); Props.Set(o, "BackColor", 0x00A5FF);
                    Props.Set(o, "PointCount", 4);
                    int[,] pts = { { 220, 800 }, { 320, 800 }, { 300, 880 }, { 240, 870 } };
                    for (int i = 0; i < 4; i++) { Props.Set(o, "Index", i + 1); Props.Set(o, "ActualPointLeft", pts[i, 0]); Props.Set(o, "ActualPointTop", pts[i, 1]); }
                    report.AppendLine("Polygon after points: " + Geo(o));

                    o = c.Add("HMIRectangle", "Yellow", 340, 790, 640, 100); Props.Set(o, "BackColor", 0x00FFFF); Props.Set(o, "BorderWidth", 0);
                    o = c.Add("HMIGraphicObject", "PngEmbedded", 350, 800, 120, 80); Props.Set(o, "PicReferenced", false); Props.Set(o, "PictureName", png);
                    report.AppendLine("PngEmbedded PictureName=" + Props.Get(o, "PictureName") + " PicReferenced=" + Props.Get(o, "PicReferenced"));
                    o = c.Add("HMISVGObject", "SvgEmbedded", 490, 800, 120, 80); Props.Set(o, "PictureReferenced", false); Props.Set(o, "PictureName", svg);
                    report.AppendLine("SvgEmbedded PictureName=" + Props.Get(o, "PictureName") + " Referenced=" + Props.Get(o, "PictureReferenced"));
                    o = c.Add("HMIGraphicObject", "PngScaled", 630, 800, 60, 40); Props.Set(o, "PicReferenced", false); Props.Set(o, "PictureName", png);
                    o = c.Add("HMIGraphicObject", "PngTransColor", 710, 800, 120, 80); Props.Set(o, "PicReferenced", false); Props.Set(o, "PictureName", png); Props.Set(o, "PicUseTransColor", true); Props.Set(o, "PicTransColor", 0);

                    d.Selection.DeselectAll();
                    d.Export(HMIImportExportType.hmiImportExportTypeEMF, emf);
                    report.AppendLine("objects=" + d.HMIObjects.Count);
                }
                finally { d.Close(); }
            }
            var trace = EmfTrace.Parse(emf);
            EmfTrace.RenderPng(emf, Path.Combine(outDir, "calib.png"), 1000, 900, Color.White);
            report.AppendLine("EMF+ records: " + trace.EmfPlusRecords);
            foreach (var kv in trace.RecordCounts) report.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            report.AppendLine();
            report.Append(trace.Log);
            File.WriteAllText(Path.Combine(outDir, "calib-trace.txt"), report.ToString(), new UTF8Encoding(false));
            return report.ToString();
        }

        /// <summary>Shows the Designer briefly at 100 % zoom, captures the real rendering and measures radius/alpha/transparency.</summary>
        public static string Visual(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var report = new StringBuilder();
            report.AppendLine("DPI awareness: " + ScreenCapture.EnsureDpiAware());
            string png = Path.Combine(outDir, "alpha.png"), svg = Path.Combine(outDir, "test.svg");
            if (!File.Exists(png) || !File.Exists(svg)) throw new FileNotFoundException("Run Calibrate.Run first to create alpha.png/test.svg");
            const int W = 720, H = 320;
            using (var s = new WinccSession(null, false))
            {
                bool wasVisible = s.App.Visible;
                var c = new PdlCanvas(s);
                Document d = c.Doc;
                try
                {
                    Props.Set(d, "Width", W); Props.Set(d, "Height", H); Props.Set(d, "BackColor", 0xFFFFFF); Props.TrySet(d, "GlobalColorScheme", false);
                    Props.TrySet(d, "Grid", false);
                    HMIObject o;
                    o = c.Add("HMIRectangle", "MarkTL", 0, 0, 12, 12); Props.Set(o, "BackColor", 0xFF00FF); Props.Set(o, "BorderWidth", 0);
                    o = c.Add("HMIRectangle", "MarkBR", W - 12, H - 12, 12, 12); Props.Set(o, "BackColor", 0xFF00FF); Props.Set(o, "BorderWidth", 0);
                    o = c.Add("HMIRoundRectangle", "RRFix20", 20, 20, 120, 60); Props.Set(o, "BackColor", 0x808080); Props.Set(o, "BorderWidth", 0); Props.Set(o, "CornerRadiusMode", true); Props.Set(o, "RoundCornerHeight", 20); Props.Set(o, "RoundCornerWidth", 20);
                    o = c.Add("HMIRoundRectangle", "RRFix40", 160, 20, 120, 80); Props.Set(o, "BackColor", 0x808080); Props.Set(o, "BorderWidth", 0); Props.Set(o, "CornerRadiusMode", true); Props.Set(o, "RoundCornerHeight", 40); Props.Set(o, "RoundCornerWidth", 40);
                    o = c.Add("HMIRoundRectangle", "RRRel20", 300, 20, 120, 60); Props.Set(o, "BackColor", 0x808080); Props.Set(o, "BorderWidth", 0); Props.Set(o, "CornerRadiusMode", false); Props.Set(o, "RoundCornerHeight", 20); Props.Set(o, "RoundCornerWidth", 20);
                    o = c.Add("HMIRoundRectangle", "RRBorder", 440, 20, 120, 60); Props.Set(o, "BackColor", 0xFFFFFF); Props.Set(o, "BorderWidth", 4); Props.Set(o, "BorderColor", 0x000000); Props.Set(o, "CornerRadiusMode", true); Props.Set(o, "RoundCornerHeight", 20); Props.Set(o, "RoundCornerWidth", 20);
                    o = c.Add("HMIRectangle", "Red", 20, 130, 100, 60); Props.Set(o, "BackColor", 0x0000FF); Props.Set(o, "BorderWidth", 0);
                    o = c.Add("HMIRectangle", "Blue50", 60, 150, 100, 60); Props.Set(o, "BackColor", 0xFF0000); Props.Set(o, "BorderWidth", 0); Props.Set(o, "Transparency", 50);
                    o = c.Add("HMIRectangle", "Yellow", 190, 110, 330, 110); Props.Set(o, "BackColor", 0x00FFFF); Props.Set(o, "BorderWidth", 0);
                    o = c.Add("HMIGraphicObject", "Png", 200, 120, 120, 80); Props.Set(o, "PicReferenced", false); Props.Set(o, "PictureName", png);
                    o = c.Add("HMISVGObject", "Svg", 360, 120, 120, 80); Props.Set(o, "PictureReferenced", false); Props.Set(o, "PictureName", svg);
                    o = c.Add("HMIStaticText", "Txt", 20, 240, 300, 40); Props.Set(o, "Text", "Hg Ag \u4E2D\u6587"); Props.Set(o, "FontName", "Microsoft YaHei"); Props.Set(o, "FontSize", 24); Props.Set(o, "ForeColor", 0); Props.Set(o, "FillStyle", 65536); Props.Set(o, "BorderWidth", 0);
                    o = c.Add("HMIStaticText", "Txt50", 340, 240, 200, 40); Props.Set(o, "Text", "Alpha50"); Props.Set(o, "FontName", "Arial"); Props.Set(o, "FontSize", 24); Props.Set(o, "ForeColor", 0); Props.Set(o, "FillStyle", 65536); Props.Set(o, "BorderWidth", 0); Props.Set(o, "Transparency", 50);
                    d.Selection.DeselectAll();

                    s.App.Visible = true;
                    try { s.App.WindowState = HMIWindowState.hmiWindowStateMaximized; } catch (Exception) { }
                    HMIView view = null; foreach (HMIView v in d.Views) { view = v; break; }
                    if (view != null)
                    {
                        view.Activate();
                        report.AppendLine("view zoom before: " + view.Zoom);
                        view.Zoom = 100; view.ScrollPosX = 0; view.ScrollPosY = 0;
                    }
                    System.Threading.Thread.Sleep(2500);
                    IntPtr hwnd = ScreenCapture.DesignerWindow();
                    if (hwnd == IntPtr.Zero) throw new InvalidOperationException("Designer window not found");
                    using (var shot = ScreenCapture.CaptureWindow(hwnd))
                    {
                        shot.Save(Path.Combine(outDir, "designer-window.png"), ImageFormat.Png);
                        int count; Rectangle m = ScreenCapture.FindMarkers(shot, out count);
                        report.AppendLine("window capture " + shot.Width + "x" + shot.Height + " magenta pixels=" + count + " marker box=" + m);
                        if (count > 0)
                        {
                            double scale = m.Width / (double)W;
                            report.AppendLine("scale (screen px per picture px) = " + scale.ToString("0.###", CultureInfo.InvariantCulture) + " (y: " + (m.Height / (double)H).ToString("0.###", CultureInfo.InvariantCulture) + ")");
                            using (var crop = shot.Clone(m, PixelFormat.Format32bppArgb))
                            {
                                crop.Save(Path.Combine(outDir, "designer-picture.png"), ImageFormat.Png);
                                Func<int, int, Color> px = (x, y) => crop.GetPixel(Math.Min(crop.Width - 1, (int)Math.Round(x * scale)), Math.Min(crop.Height - 1, (int)Math.Round(y * scale)));
                                report.AppendLine("RRFix20 diag: " + Diagonal(crop, 20, 20, scale) + " px (picture), radius ~ diag/0.293");
                                report.AppendLine("RRFix40 diag: " + Diagonal(crop, 160, 20, scale));
                                report.AppendLine("RRRel20 diag: " + Diagonal(crop, 300, 20, scale));
                                report.AppendLine("Overlap red/blue50 (90,170): " + px(90, 170) + "  blue-only (140,200): " + px(140, 200));
                                report.AppendLine("PNG transparent corner (205,125): " + px(205, 125) + "  PNG 50% red circle (240,160): " + px(240, 160) + "  PNG opaque blue (300,160): " + px(300, 160));
                                report.AppendLine("SVG corner outside radius (361,121): " + px(361, 121) + "  SVG left (366,160): " + px(366, 160) + "  SVG circle (420,160): " + px(420, 160));
                                report.AppendLine("Text50 sample row: " + DarkCount(crop, 340, 245, 200, 30, scale) + " dark px");
                            }
                        }
                    }
                }
                finally
                {
                    try { d.Close(); } catch (Exception) { }
                    try { s.App.Visible = wasVisible; } catch (Exception) { }
                }
            }
            File.WriteAllText(Path.Combine(outDir, "visual-calib.txt"), report.ToString(), new UTF8Encoding(false));
            return report.ToString();
        }

        /// <summary>Measures where the Designer draws static text relative to the object box, versus plain GDI output.</summary>
        public static string TextPadding(string outDir)
        {
            Directory.CreateDirectory(outDir);
            ScreenCapture.EnsureDpiAware();
            var report = new StringBuilder();
            var cases = new List<object[]>();   // name, font, bold, size, alignH, x, y, w, h, text
            string[] fontsList = { "Microsoft YaHei", "Segoe UI", "Arial" };
            int[] sizes = { 12, 16, 20, 24, 34, 48 };
            int y = 20;
            foreach (string fn in fontsList)
            {
                foreach (bool bold in new[] { false, true })
                {
                    int x = 20;
                    foreach (int sz in sizes)
                    {
                        Font f = TextMeasure.Get(fn, sz, bold, false);
                        int w = TextMeasure.Width("HIH", f) + 30, h = TextMeasure.LineHeight(f) + 8;
                        cases.Add(new object[] { fn + (bold ? " B " : " ") + sz, fn, bold, sz, 0, x, y, w, h, "HIH" });
                        x += w + 12;
                    }
                    y += 80;
                }
            }
            foreach (int al in new[] { 0, 1, 2 })
                foreach (int sz in new[] { 16, 34 })
                    cases.Add(new object[] { "YaHei align" + al + " " + sz, "Microsoft YaHei", false, sz, al, 20 + al * 330 + (sz == 34 ? 0 : 0), y + (sz == 34 ? 60 : 0), 300, TextMeasure.LineHeight(TextMeasure.Get("Microsoft YaHei", sz, false, false)) + 8, "HIH" });
            int W = 1400, H = y + 140;
            using (var s = new WinccSession(null, false))
            {
                bool wasVisible = s.App.Visible;
                var c = new PdlCanvas(s);
                Document d = c.Doc;
                try
                {
                    Props.Set(d, "Width", W); Props.Set(d, "Height", H); Props.Set(d, "BackColor", 0xFFFFFF); Props.TrySet(d, "GlobalColorScheme", false); Props.TrySet(d, "Grid", false);
                    HMIObject m1 = c.Add("HMIRectangle", "MarkTL", 0, 0, 4, 4), m2 = c.Add("HMIRectangle", "MarkBR", W - 4, H - 4, 4, 4);
                    foreach (var m in new[] { m1, m2 }) { Props.Set(m, "BackColor", 0xFF00FF); Props.Set(m, "BorderWidth", 0); }
                    int i = 0;
                    foreach (var cs in cases)
                    {
                        HMIObject o = c.Add("HMIStaticText", "T" + (i++), (int)cs[5], (int)cs[6], (int)cs[7], (int)cs[8]);
                        Props.Set(o, "Text", (string)cs[9]); Props.Set(o, "FontName", (string)cs[1]); Props.Set(o, "FontSize", (int)cs[3]); Props.Set(o, "FontBold", (bool)cs[2]);
                        Props.Set(o, "ForeColor", 0); Props.Set(o, "AlignmentLeft", (int)cs[4]); Props.Set(o, "AlignmentTop", 0);
                        Props.Set(o, "FillStyle", 65536); Props.Set(o, "BorderWidth", 0);
                    }
                    d.Selection.DeselectAll();
                    s.App.Visible = true;
                    try { s.App.WindowState = HMIWindowState.hmiWindowStateMaximized; } catch (Exception) { }
                    foreach (HMIView v in d.Views) { v.Activate(); v.Zoom = 100; v.ScrollPosX = 0; v.ScrollPosY = 0; break; }
                    System.Threading.Thread.Sleep(2500);
                    using (var shot = ScreenCapture.CaptureWindow(ScreenCapture.DesignerWindow()))
                    {
                        int count; Rectangle mk = ScreenCapture.FindMarkers(shot, out count);
                        if (count == 0 || Math.Abs(mk.Width - W) > 2) throw new InvalidOperationException("markers not found at 100 % (" + mk + ")");
                        using (var crop = shot.Clone(mk, PixelFormat.Format32bppArgb))
                        {
                            crop.Save(Path.Combine(outDir, "text-padding.png"), ImageFormat.Png);
                            report.AppendLine("case                         | WinCC ink L,T,R,B rel. box | GDI ink L,T,R,B | dL dT dR dB");
                            foreach (var cs in cases)
                            {
                                int bx = (int)cs[5], by = (int)cs[6], bw = (int)cs[7], bh = (int)cs[8], al = (int)cs[4];
                                int[] wi = InkBox(crop, bx, by, bw, bh);
                                int[] gi;
                                using (var g = new Bitmap(bw, bh, PixelFormat.Format32bppArgb))
                                {
                                    using (var gg = Graphics.FromImage(g))
                                    {
                                        gg.Clear(Color.White);
                                        var flags = System.Windows.Forms.TextFormatFlags.NoPadding | System.Windows.Forms.TextFormatFlags.SingleLine | System.Windows.Forms.TextFormatFlags.NoPrefix | System.Windows.Forms.TextFormatFlags.Top |
                                            (al == 1 ? System.Windows.Forms.TextFormatFlags.HorizontalCenter : al == 2 ? System.Windows.Forms.TextFormatFlags.Right : System.Windows.Forms.TextFormatFlags.Left);
                                        System.Windows.Forms.TextRenderer.DrawText(gg, (string)cs[9], TextMeasure.Get((string)cs[1], (int)cs[3], (bool)cs[2], false), new Rectangle(0, 0, bw, bh), Color.Black, Color.White, flags);
                                    }
                                    gi = InkBox(g, 0, 0, bw, bh);
                                }
                                report.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,-28} | {1,4},{2,3},{3,4},{4,3} | {5,4},{6,3},{7,4},{8,3} | {9,3} {10,3} {11,3} {12,3}",
                                    cs[0], wi[0], wi[1], wi[2], wi[3], gi[0], gi[1], gi[2], gi[3], wi[0] - gi[0], wi[1] - gi[1], wi[2] - gi[2], wi[3] - gi[3]));
                            }
                        }
                    }
                }
                finally { try { d.Close(); } catch (Exception) { } try { s.App.Visible = wasVisible; } catch (Exception) { } }
            }
            File.WriteAllText(Path.Combine(outDir, "text-padding.txt"), report.ToString(), new UTF8Encoding(false));
            return report.ToString();
        }

        static int[] InkBox(Bitmap b, int x0, int y0, int w, int h)
        {
            int minx = int.MaxValue, miny = int.MaxValue, maxx = -1, maxy = -1;
            for (int yy = y0; yy < Math.Min(b.Height, y0 + h); yy++)
                for (int xx = x0; xx < Math.Min(b.Width, x0 + w); xx++)
                {
                    Color px = b.GetPixel(xx, yy);
                    if ((px.R + px.G + px.B) / 3 < 140) { if (xx < minx) minx = xx; if (yy < miny) miny = yy; if (xx > maxx) maxx = xx; if (yy > maxy) maxy = yy; }
                }
            if (maxx < 0) return new[] { -1, -1, -1, -1 };
            return new[] { minx - x0, miny - y0, maxx - x0, maxy - y0 };
        }
        static int Diagonal(Bitmap crop, int x0, int y0, double scale)
        {
            for (int i = 0; i < 40; i++)
            {
                Color c = crop.GetPixel((int)Math.Round((x0 + i) * scale), (int)Math.Round((y0 + i) * scale));
                if (c.R < 200 && Math.Abs(c.R - c.B) < 30) return i;
            }
            return -1;
        }
        static int DarkCount(Bitmap crop, int x0, int y0, int w, int h, double scale)
        {
            int n = 0;
            for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++)
            {
                Color c = crop.GetPixel((int)Math.Round(x * scale), (int)Math.Round(y * scale));
                if (c.R < 128) n++;
            }
            return n;
        }
        static HMIObject Text(PdlCanvas c, string name, string text, string font, int size, int x, int y, int w, int h, int alignX, int alignY, bool border)
        {
            HMIObject o = c.Add("HMIStaticText", name, x, y, w, h);
            Props.Set(o, "Text", text); Props.Set(o, "FontName", font); Props.Set(o, "FontSize", size);
            Props.Set(o, "ForeColor", 0); Props.Set(o, "AlignmentLeft", alignX); Props.Set(o, "AlignmentTop", alignY);
            if (border) { Props.Set(o, "FillStyle", 0); Props.Set(o, "BackColor", 0xF0F0F0); Props.Set(o, "BorderWidth", 1); Props.Set(o, "BorderColor", 0xC0C0C0); }
            else { Props.Set(o, "FillStyle", 65536); Props.Set(o, "BorderWidth", 0); }
            return o;
        }
        static string Geo(HMIObject o) { return "L=" + o.Left.value + " T=" + o.Top.value + " W=" + o.Width.value + " H=" + o.Height.value; }
    }
}