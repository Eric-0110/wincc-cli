using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;

namespace CliAnything.WinCC.Core
{
    /// <summary>
    /// Recolours a flat two-colour design image (background + icon/foreground, white highlights allowed), keeping
    /// anti-aliased edges: each pixel is projected onto bg->fg and bg->white and re-mixed with the new colours.
    /// Used to derive pressed / disabled button states from a render of the normal state.
    /// </summary>
    public static class Recolor
    {
        public static Color Parse(string hex)
        {
            string s = hex.Trim().TrimStart('#');
            if (s.Length != 6) throw new FormatException("colour must be #RRGGBB: " + hex);
            return Color.FromArgb(255, int.Parse(s.Substring(0, 2), NumberStyles.HexNumber), int.Parse(s.Substring(2, 2), NumberStyles.HexNumber), int.Parse(s.Substring(4, 2), NumberStyles.HexNumber));
        }

        static double[] V(Color c) { return new double[] { c.R, c.G, c.B }; }
        static double Dot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        static int L(double a, double b, double t) { return (int)Math.Round(Math.Max(0, Math.Min(255, a + (b - a) * t))); }

        public static void Run(string src, string dst, Color bg, Color fg, Color toBg, Color toFg)
        {
            double[] b = V(bg), f = V(fg), w = { 255, 255, 255 };
            double[] bf = { f[0] - b[0], f[1] - b[1], f[2] - b[2] }, bw = { w[0] - b[0], w[1] - b[1], w[2] - b[2] };
            double nbf = Math.Max(1, Dot(bf, bf)), nbw = Math.Max(1, Dot(bw, bw));
            using (var img = new Bitmap(src))
            using (var outp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb))
            {
                for (int y = 0; y < img.Height; y++)
                    for (int x = 0; x < img.Width; x++)
                    {
                        Color c = img.GetPixel(x, y);
                        double[] d = { c.R - b[0], c.G - b[1], c.B - b[2] };
                        double tf = Math.Max(0, Math.Min(1, Dot(d, bf) / nbf)), tw = Math.Max(0, Math.Min(1, Dot(d, bw) / nbw));
                        Color to = tw > tf ? Color.White : toFg;
                        double t = Math.Max(tf, tw);
                        outp.SetPixel(x, y, Color.FromArgb(c.A, L(toBg.R, to.R, t), L(toBg.G, to.G, t), L(toBg.B, to.B, t)));
                    }
                outp.Save(dst, ImageFormat.Png);
            }
        }
    }
}
