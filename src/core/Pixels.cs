using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CliAnything.WinCC.Core
{
    /// <summary>RGBA image as premultiplied floats 0..1 (index = y * W + x).</summary>
    public sealed class Pixels
    {
        public readonly int W, H;
        public readonly float[] R, G, B, A;

        public Pixels(int w, int h) { W = w; H = h; R = new float[w * h]; G = new float[w * h]; B = new float[w * h]; A = new float[w * h]; }

        public static Pixels Load(string path) { using (var b = new Bitmap(path)) return From(b); }

        public static Pixels From(Bitmap src)
        {
            var p = new Pixels(src.Width, src.Height);
            var data = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var raw = new byte[data.Stride * src.Height];
            Marshal.Copy(data.Scan0, raw, 0, raw.Length);
            src.UnlockBits(data);
            for (int y = 0; y < src.Height; y++)
                for (int x = 0; x < src.Width; x++)
                {
                    int o = y * data.Stride + x * 4, i = y * src.Width + x;
                    float a = raw[o + 3] / 255f;
                    p.A[i] = a; p.R[i] = raw[o + 2] / 255f * a; p.G[i] = raw[o + 1] / 255f * a; p.B[i] = raw[o] / 255f * a;
                }
            return p;
        }

        public Bitmap ToBitmap()
        {
            var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var raw = new byte[data.Stride * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int o = y * data.Stride + x * 4, i = y * W + x;
                    float a = Math.Max(0f, Math.Min(1f, A[i]));
                    raw[o + 3] = (byte)Math.Round(a * 255);
                    if (a <= 0) continue;
                    raw[o + 2] = Byte(R[i] / a); raw[o + 1] = Byte(G[i] / a); raw[o] = Byte(B[i] / a);
                }
            Marshal.Copy(raw, 0, data.Scan0, raw.Length);
            bmp.UnlockBits(data);
            return bmp;
        }

        static byte Byte(float v) { return (byte)Math.Round(Math.Max(0f, Math.Min(1f, v)) * 255); }

        public void Save(string path) { using (var b = ToBitmap()) b.Save(path, ImageFormat.Png); }

        /// <summary>Draws an image file into a transparent w x h canvas at a fractional rectangle (high-quality resampling).</summary>
        public static Pixels Place(string png, RectangleF rect, int w, int h)
        {
            using (var canvas = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            using (var img = Image.FromFile(png))
            {
                using (var g = Graphics.FromImage(canvas))
                using (var attr = new ImageAttributes())
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    attr.SetWrapMode(WrapMode.TileFlipXY);   // no dark fringe at the image border
                    var pts = new[] { rect.Location, new PointF(rect.Right, rect.Top), new PointF(rect.Left, rect.Bottom) };
                    g.DrawImage(img, pts, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, attr);
                }
                using (var straight = new Bitmap(canvas)) return From(straight);
            }
        }

        /// <summary>src over this (both premultiplied).</summary>
        public void Over(Pixels src)
        {
            for (int i = 0; i < A.Length; i++)
            {
                float k = 1 - src.A[i];
                R[i] = src.R[i] + R[i] * k; G[i] = src.G[i] + G[i] * k; B[i] = src.B[i] + B[i] * k; A[i] = src.A[i] + A[i] * k;
            }
        }

        /// <summary>Largest channel difference (0..255) of the two pixels composited over white.</summary>
        public static int Diff(Pixels p, int i, Pixels q, int j)
        {
            float d = Math.Abs((p.R[i] + 1 - p.A[i]) - (q.R[j] + 1 - q.A[j]));
            d = Math.Max(d, Math.Abs((p.G[i] + 1 - p.A[i]) - (q.G[j] + 1 - q.A[j])));
            d = Math.Max(d, Math.Abs((p.B[i] + 1 - p.A[i]) - (q.B[j] + 1 - q.A[j])));
            return (int)Math.Round(d * 255);
        }
    }
}
