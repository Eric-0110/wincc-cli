using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Figma2Pdl
{
    /// <summary>Pixel comparison between the Figma reference render and the captured WinCC rendering.</summary>
    public static class Compare
    {
        public sealed class Result { public int Width, Height; public double MeanAbsDiff, MismatchPercent, Similarity; public string Diff, SideBySide; }

        public static Result Run(string expectedPng, string actualPng, string diffPng, string sidePng)
        {
            using (var actual = Load(actualPng, -1, -1))
            using (var expected = Load(expectedPng, actual.Width, actual.Height))
            {
                int w = actual.Width, h = actual.Height;
                byte[] e = Bytes(expected), a = Bytes(actual);
                var diff = new byte[w * h * 4];
                double sum = 0; long mismatch = 0, counted = 0;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    bool marker = x < 4 || y < 4 || x >= w - 4 || y >= h - 4;   // markers + Graphics Designer page frame (editor only)
                    int db = Math.Abs(e[i] - a[i]), dg = Math.Abs(e[i + 1] - a[i + 1]), dr = Math.Abs(e[i + 2] - a[i + 2]);
                    int d = Math.Max(dr, Math.Max(dg, db));
                    if (!marker) { sum += (dr + dg + db) / 3.0; counted++; if (d > 48) mismatch++; }
                    int gray = (e[i] * 11 + e[i + 1] * 59 + e[i + 2] * 30) / 100;
                    int baseV = 150 + gray * 105 / 255;
                    double t = marker ? 0 : Math.Min(1, d / 96.0);
                    diff[i] = (byte)(baseV * (1 - t)); diff[i + 1] = (byte)(baseV * (1 - t)); diff[i + 2] = (byte)(baseV * (1 - t) + 255 * t); diff[i + 3] = 255;
                }
                var res = new Result { Width = w, Height = h, MeanAbsDiff = Math.Round(sum / Math.Max(1, counted), 2), MismatchPercent = Math.Round(100.0 * mismatch / Math.Max(1, counted), 2) };
                res.Similarity = Math.Round(100 - res.MismatchPercent, 2);
                using (var dbmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    var data = dbmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    for (int y = 0; y < h; y++) Marshal.Copy(diff, y * w * 4, new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), w * 4);
                    dbmp.UnlockBits(data);
                    dbmp.Save(diffPng, ImageFormat.Png);
                    res.Diff = diffPng;
                    SideBySide(new[] { expected, actual, dbmp }, new[] { "Figma", "WinCC Graphics Designer", "Diff (red = different)" }, sidePng);
                    res.SideBySide = sidePng;
                }
                return res;
            }
        }

        static Bitmap Load(string file, int w, int h)
        {
            using (var img = Image.FromFile(file))
            {
                int tw = w > 0 ? w : img.Width, th = h > 0 ? h : img.Height;
                var bmp = new Bitmap(tw, th, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(img, new Rectangle(0, 0, tw, th));
                }
                return bmp;
            }
        }

        static byte[] Bytes(Bitmap b)
        {
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var buf = new byte[b.Width * b.Height * 4];
            for (int y = 0; y < b.Height; y++) Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), buf, y * b.Width * 4, b.Width * 4);
            b.UnlockBits(data);
            return buf;
        }

        public static void SideBySide(Bitmap[] panels, string[] labels, string file)
        {
            int panelW = Math.Min(1200, panels[0].Width);
            double s = panelW / (double)panels[0].Width;
            int panelH = (int)Math.Round(panels[0].Height * s), gap = 16, head = 36;
            using (var outBmp = new Bitmap(panels.Length * panelW + (panels.Length + 1) * gap, panelH + head + gap, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(outBmp))
            using (var font = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.Clear(Color.FromArgb(32, 36, 44));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                for (int i = 0; i < panels.Length; i++)
                {
                    int x = gap + i * (panelW + gap);
                    g.DrawString(labels[i], font, Brushes.White, x, 9);
                    g.DrawImage(panels[i], new Rectangle(x, head, panelW, panelH));
                }
                outBmp.Save(file, ImageFormat.Png);
            }
        }
    }
}