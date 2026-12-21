using System;
using System.Drawing;

namespace CliAnything.WinCC.Core
{
    /// <summary>
    /// Finds where a candidate render sits inside a reference render (same object, other crop / scale) by comparing
    /// alpha masks coarse-to-fine. Result: candidate scaled by Scale, top-left at (X, Y) in reference pixels.
    /// </summary>
    public static class ImageAlign
    {
        public sealed class Result { public double Scale, X, Y, Score; }

        sealed class Mask { public int W, H; public float[] A; public float Sum; }

        static Mask Load(string png, double factor, Size full)
        {
            int w = Math.Max(1, (int)Math.Round(full.Width * factor)), h = Math.Max(1, (int)Math.Round(full.Height * factor));
            var p = Pixels.Place(png, new RectangleF(0, 0, w, h), w, h);
            float s = 0; foreach (float a in p.A) s += a;
            return new Mask { W = w, H = h, A = p.A, Sum = s };
        }

        /// <summary>0 = identical silhouettes, 1 = no overlap.</summary>
        static double Score(Mask a, Mask b, int dx, int dy)
        {
            double diff = 0, inside = 0;
            for (int y = 0; y < a.H; y++)
            {
                int by = y - dy;
                bool rowIn = by >= 0 && by < b.H;
                for (int x = 0; x < a.W; x++)
                {
                    int bx = x - dx;
                    float bv = rowIn && bx >= 0 && bx < b.W ? b.A[by * b.W + bx] : 0f;
                    inside += bv;
                    diff += Math.Abs(a.A[y * a.W + x] - bv);
                }
            }
            return (diff + (b.Sum - inside)) / Math.Max(1e-6, a.Sum + b.Sum);
        }

        public static Result Find(string reference, string candidate, double minScale, double maxScale)
        {
            Size ra, cb;
            using (var i = Image.FromFile(reference)) ra = i.Size;
            using (var i = Image.FromFile(candidate)) cb = i.Size;
            var best = new Result { Score = double.MaxValue };
            // level 1: 1/16 resolution, full offset range, scale step 0.01
            const double f1 = 1.0 / 16;
            Mask a1 = Load(reference, f1, ra);
            for (double s = minScale; s <= maxScale + 1e-9; s += 0.01)
            {
                Mask b = Load(candidate, s * f1, cb);
                for (int dy = -b.H / 2; dy <= a1.H - b.H / 2; dy++)
                    for (int dx = -b.W / 2; dx <= a1.W - b.W / 2; dx++)
                    {
                        double sc = Score(a1, b, dx, dy);
                        if (sc < best.Score) best = new Result { Score = sc, Scale = s, X = dx / f1, Y = dy / f1 };
                    }
            }
            best = Refine(reference, candidate, ra, cb, best, 0.25, 0.01, 0.0025, 14);
            best = Refine(reference, candidate, ra, cb, best, 1.0, 0.0025, 0.0005, 4);
            return best;
        }

        static Result Refine(string reference, string candidate, Size ra, Size cb, Result start, double f, double span, double step, int radius)
        {
            Mask a = Load(reference, f, ra);
            var best = new Result { Score = double.MaxValue };
            int cx = (int)Math.Round(start.X * f), cy = (int)Math.Round(start.Y * f);
            for (double s = start.Scale - span; s <= start.Scale + span + 1e-9; s += step)
            {
                Mask b = Load(candidate, s * f, cb);
                for (int dy = cy - radius; dy <= cy + radius; dy++)
                    for (int dx = cx - radius; dx <= cx + radius; dx++)
                    {
                        double sc = Score(a, b, dx, dy);
                        if (sc < best.Score) best = new Result { Score = sc, Scale = s, X = dx / f, Y = dy / f };
                    }
            }
            return best;
        }
    }
}
