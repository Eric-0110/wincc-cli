using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;

namespace Figma2Pdl
{
    public sealed class EmfText { public string Text, Face; public int Height, Weight, X, Y, Italic; public int[] Bounds; public string Source; public float EmSize; public int Unit; public float[] Layout; }
    public sealed class EmfShape { public string Kind; public int[] Box; public int[] Corner; public int PenWidth = -1; public int PenColor = -1; public int BrushColor = -1; public int PenStyle; public int BrushStyle; public string Extra; }

    /// <summary>Renders and traces EMF files exported by the Graphics Designer (GDI records and embedded EMF+ records).</summary>
    public sealed class EmfTrace
    {
        public int[] Bounds = new int[4], Frame = new int[4], Device = new int[2], Millimeters = new int[2];
        public readonly List<EmfText> Texts = new List<EmfText>();
        public readonly List<EmfShape> Shapes = new List<EmfShape>();
        public readonly StringBuilder Log = new StringBuilder();
        public int EmfPlusRecords;
        public readonly Dictionary<string, int> RecordCounts = new Dictionary<string, int>();

        sealed class Logfont { public int Height, Weight, Italic; public string Face; }
        sealed class Pen { public int Width, Color, Style; }
        sealed class Brush { public int Color, Style; }

        public static void RenderPng(string emfPath, string pngPath, int width, int height, Color background)
        {
            using (var meta = new Metafile(emfPath))
            using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(background);
                g.DrawImage(meta, new Rectangle(0, 0, width, height));
                bmp.Save(pngPath, ImageFormat.Png);
            }
        }

        public static EmfTrace Parse(string path)
        {
            var t = new EmfTrace();
            byte[] b = File.ReadAllBytes(path);
            var fonts = new Dictionary<int, Logfont>(); var pens = new Dictionary<int, Pen>(); var brushes = new Dictionary<int, Brush>();
            Logfont font = null; Pen pen = null; Brush brush = null; int textColor = 0;
            int pos = 0;
            while (pos + 8 <= b.Length)
            {
                int type = BitConverter.ToInt32(b, pos), size = BitConverter.ToInt32(b, pos + 4);
                if (size < 8 || pos + size > b.Length) break;
                t.Count("EMR_" + type);
                switch (type)
                {
                    case 1:
                        for (int i = 0; i < 4; i++) { t.Bounds[i] = I(b, pos + 8 + 4 * i); t.Frame[i] = I(b, pos + 24 + 4 * i); }
                        t.Device[0] = I(b, pos + 72); t.Device[1] = I(b, pos + 76); t.Millimeters[0] = I(b, pos + 80); t.Millimeters[1] = I(b, pos + 84);
                        t.Log.AppendFormat("HEADER bounds={0} frame(0.01mm)={1} device={2}x{3}px {4}x{5}mm\n", Box(t.Bounds), Box(t.Frame), t.Device[0], t.Device[1], t.Millimeters[0], t.Millimeters[1]);
                        break;
                    case 82:
                    {
                        int ih = I(b, pos + 8);
                        var lf = new Logfont { Height = I(b, pos + 12), Weight = I(b, pos + 28), Italic = b[pos + 32], Face = Encoding.Unicode.GetString(b, pos + 40, 64).TrimEnd('\0') };
                        int z = lf.Face.IndexOf('\0'); if (z >= 0) lf.Face = lf.Face.Substring(0, z);
                        fonts[ih] = lf;
                        t.Log.AppendFormat("FONT #{0} face='{1}' lfHeight={2} weight={3} italic={4}\n", ih, lf.Face, lf.Height, lf.Weight, lf.Italic);
                        break;
                    }
                    case 38: { int ih = I(b, pos + 8); pens[ih] = new Pen { Style = I(b, pos + 12), Width = I(b, pos + 16), Color = I(b, pos + 24) }; break; }
                    case 95: { int ih = I(b, pos + 8); pens[ih] = new Pen { Style = I(b, pos + 28), Width = I(b, pos + 32), Color = I(b, pos + 40) }; break; }
                    case 39: { int ih = I(b, pos + 8); brushes[ih] = new Brush { Style = I(b, pos + 12), Color = I(b, pos + 16) }; break; }
                    case 37:
                    {
                        int ih = I(b, pos + 8);
                        if (fonts.ContainsKey(ih)) font = fonts[ih];
                        else if (pens.ContainsKey(ih)) pen = pens[ih];
                        else if (brushes.ContainsKey(ih)) brush = brushes[ih];
                        else if (ih < 0)
                        {
                            int stock = ih & 0x7FFFFFFF;
                            if (stock == 5) brush = new Brush { Style = 1, Color = -1 };
                            if (stock == 8) pen = new Pen { Style = 5, Width = 0, Color = -1 };
                        }
                        break;
                    }
                    case 24: textColor = I(b, pos + 8); break;
                    case 84:
                    {
                        int x = I(b, pos + 36), y = I(b, pos + 40), n = I(b, pos + 44), off = I(b, pos + 48);
                        string s = n > 0 && off > 0 && pos + off + 2 * n <= pos + size ? Encoding.Unicode.GetString(b, pos + off, 2 * n) : "";
                        var tx = new EmfText { Text = s, X = x, Y = y, Bounds = new[] { I(b, pos + 8), I(b, pos + 12), I(b, pos + 16), I(b, pos + 20) }, Source = "GDI" };
                        if (font != null) { tx.Face = font.Face; tx.Height = font.Height; tx.Weight = font.Weight; tx.Italic = font.Italic; }
                        t.Texts.Add(tx);
                        t.Log.AppendFormat("TEXT '{0}' ref=({1},{2}) bounds={3} font='{4}' h={5} w={6} color={7:X6}\n", s, x, y, Box(tx.Bounds), tx.Face, tx.Height, tx.Weight, textColor);
                        break;
                    }
                    case 42: case 43: case 44:
                    {
                        var sh = new EmfShape { Kind = type == 42 ? "ELLIPSE" : type == 43 ? "RECTANGLE" : "ROUNDRECT", Box = new[] { I(b, pos + 8), I(b, pos + 12), I(b, pos + 16), I(b, pos + 20) } };
                        if (type == 44) sh.Corner = new[] { I(b, pos + 24), I(b, pos + 28) };
                        if (pen != null) { sh.PenWidth = pen.Width; sh.PenColor = pen.Color; sh.PenStyle = pen.Style; }
                        if (brush != null) { sh.BrushColor = brush.Color; sh.BrushStyle = brush.Style; }
                        t.Shapes.Add(sh);
                        t.Log.AppendFormat("{0} box={1}{2} pen(w={3},c={4:X6},s={5}) brush(c={6:X6},s={7})\n", sh.Kind, Box(sh.Box), sh.Corner != null ? " corner=" + sh.Corner[0] + "x" + sh.Corner[1] : "", sh.PenWidth, sh.PenColor, sh.PenStyle, sh.BrushColor, sh.BrushStyle);
                        break;
                    }
                    case 86: case 87: case 85:
                    {
                        int n = I(b, pos + 24); var sb = new StringBuilder();
                        for (int i = 0; i < n && i < 12; i++) sb.AppendFormat("({0},{1})", BitConverter.ToInt16(b, pos + 28 + 4 * i), BitConverter.ToInt16(b, pos + 30 + 4 * i));
                        t.Shapes.Add(new EmfShape { Kind = type == 86 ? "POLYGON" : type == 87 ? "POLYLINE" : "BEZIER", Box = new[] { I(b, pos + 8), I(b, pos + 12), I(b, pos + 16), I(b, pos + 20) }, PenWidth = pen != null ? pen.Width : -1, PenColor = pen != null ? pen.Color : -1, BrushColor = brush != null ? brush.Color : -1, Extra = sb.ToString() });
                        t.Log.AppendFormat("POLY{0} n={1} pts={2} pen(w={3})\n", type, n, sb, pen != null ? pen.Width : -1);
                        break;
                    }
                    case 81: t.Log.AppendFormat("STRETCHDIBITS dest=({0},{1}) {2}x{3} src={4}x{5} rop={6:X}\n", I(b, pos + 24), I(b, pos + 28), I(b, pos + 76), I(b, pos + 80), I(b, pos + 40), I(b, pos + 44), I(b, pos + 72)); break;
                    case 114: t.Log.AppendFormat("ALPHABLEND dest=({0},{1}) {2}x{3} blend={4:X8}\n", I(b, pos + 24), I(b, pos + 28), I(b, pos + 32), I(b, pos + 36), I(b, pos + 40)); break;
                    case 76: t.Log.AppendFormat("BITBLT dest=({0},{1}) {2}x{3} rop={4:X}\n", I(b, pos + 24), I(b, pos + 28), I(b, pos + 32), I(b, pos + 36), I(b, pos + 40)); break;
                    case 9: case 10: case 11: case 12: t.Log.AppendFormat("{0} ({1},{2})\n", type == 9 ? "WINDOWEXT" : type == 10 ? "WINDOWORG" : type == 11 ? "VIEWPORTEXT" : "VIEWPORTORG", I(b, pos + 8), I(b, pos + 12)); break;
                    case 17: t.Log.AppendFormat("MAPMODE {0}\n", I(b, pos + 8)); break;
                    case 35: case 36: t.Log.AppendFormat("{0} [{1} {2} {3} {4} {5} {6}]{7}\n", type == 35 ? "SETWORLDTRANSFORM" : "MODIFYWORLDTRANSFORM", F(b, pos + 8), F(b, pos + 12), F(b, pos + 16), F(b, pos + 20), F(b, pos + 24), F(b, pos + 28), type == 36 ? " mode=" + I(b, pos + 32) : ""); break;
                    case 70:
                    {
                        int dataSize = I(b, pos + 8);
                        if (dataSize >= 4 && I(b, pos + 12) == 0x2B464D45) t.ParsePlus(b, pos + 16, dataSize - 4);
                        break;
                    }
                }
                pos += size;
                if (type == 14) break;
            }
            return t;
        }

        void Count(string k) { int v; RecordCounts.TryGetValue(k, out v); RecordCounts[k] = v + 1; }

        void ParsePlus(byte[] b, int start, int length)
        {
            int p = start, end = start + length;
            var fontsPlus = new Dictionary<int, float[]>(); var fontNames = new Dictionary<int, string>();
            while (p + 12 <= end)
            {
                int type = BitConverter.ToUInt16(b, p), flags = BitConverter.ToUInt16(b, p + 2), size = I(b, p + 4), dsize = I(b, p + 8);
                if (size < 12 || p + size > end) break;
                EmfPlusRecords++; Count("EMFPLUS_" + type.ToString("X4"));
                int d = p + 12;
                switch (type)
                {
                    case 0x4008:
                    {
                        int objType = (flags >> 8) & 0x7F, id = flags & 0xFF;
                        if (objType == 6 && dsize >= 24)
                        {
                            float em = BitConverter.ToSingle(b, d + 4); int unit = I(b, d + 8), style = I(b, d + 12), len = I(b, d + 20);
                            string name = len > 0 && d + 24 + 2 * len <= p + size ? Encoding.Unicode.GetString(b, d + 24, 2 * len) : "";
                            Log.AppendFormat("  EMF+ FONT #{0} '{1}' em={2} unit={3} style={4}\n", id, name, em.ToString(CultureInfo.InvariantCulture), unit, style);
                        }
                        else Log.AppendFormat("  EMF+ OBJECT type={0} id={1} size={2}\n", objType, id, dsize);
                        break;
                    }
                    case 0x401C:
                    {
                        int len = I(b, d + 8);
                        float x = BitConverter.ToSingle(b, d + 12), y = BitConverter.ToSingle(b, d + 16), w = BitConverter.ToSingle(b, d + 20), h = BitConverter.ToSingle(b, d + 24);
                        string s = len > 0 && d + 28 + 2 * len <= p + size ? Encoding.Unicode.GetString(b, d + 28, 2 * len) : "";
                        Texts.Add(new EmfText { Text = s, Source = "EMF+", Layout = new[] { x, y, w, h }, X = (int)x, Y = (int)y });
                        Log.AppendFormat("  EMF+ DRAWSTRING font#{0} '{1}' layout=({2},{3},{4},{5})\n", flags & 0xFF, s, x, y, w, h);
                        break;
                    }
                    case 0x402A: Log.AppendFormat("  EMF+ SETWORLD [{0} {1} {2} {3} {4} {5}]\n", F(b, d), F(b, d + 4), F(b, d + 8), F(b, d + 12), F(b, d + 16), F(b, d + 20)); break;
                    case 0x4030: Log.AppendFormat("  EMF+ PAGETRANSFORM unit={0} scale={1}\n", flags & 0xFF, F(b, d)); break;
                    case 0x400A: case 0x400B: case 0x400E: case 0x400F: case 0x4014: case 0x4015: case 0x400C: case 0x400D: case 0x401A: case 0x401B: case 0x4036:
                        Log.AppendFormat("  EMF+ {0} flags={1:X4} size={2}\n", PlusName(type), flags, dsize); break;
                }
                p += size;
            }
        }

        static string PlusName(int t)
        {
            switch (t)
            {
                case 0x400A: return "FILLRECTS"; case 0x400B: return "DRAWRECTS"; case 0x400C: return "FILLPOLYGON"; case 0x400D: return "DRAWLINES";
                case 0x400E: return "FILLELLIPSE"; case 0x400F: return "DRAWELLIPSE"; case 0x4014: return "FILLPATH"; case 0x4015: return "DRAWPATH";
                case 0x401A: return "DRAWIMAGE"; case 0x401B: return "DRAWIMAGEPOINTS"; case 0x4036: return "DRAWDRIVERSTRING";
            }
            return t.ToString("X4");
        }
        static int I(byte[] b, int p) { return BitConverter.ToInt32(b, p); }
        static string F(byte[] b, int p) { return BitConverter.ToSingle(b, p).ToString("0.###", CultureInfo.InvariantCulture); }
        static string Box(int[] r) { return "(" + r[0] + "," + r[1] + ")-(" + r[2] + "," + r[3] + ")"; }
    }
}