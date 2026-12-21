using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Figma2Pdl
{
    /// <summary>Intermediate, WinCC-oriented description of one picture (all coordinates in picture pixels).</summary>
    public sealed class PlanItem
    {
        public string Kind;                 // rect | roundrect | ellipse | text | image | svg | line | group
        public string Id, Name, FigmaType, Source, File, Note;
        public double X, Y, W, H;
        public string Fill; public double FillAlpha = 1;
        public string Stroke; public double StrokeWidth; public string StrokeAlign = "INSIDE"; public int BorderStyle;
        public double Radius;
        public double Opacity = 1;          // whole-object alpha -> Transparency
        public double Rotation;             // clockwise degrees (WinCC RotationAngle)
        public string Text, Font, Color; public int FontSize; public bool Bold, Italic, Underline; public int AlignH, AlignV;
        public double[] Points;
        public List<PlanItem> Children;
        public double[] Clip;               // x,y,w,h,r of an enclosing clipping frame (raster post-processing)
        public double[] ExportBox;          // expected unclipped bounds of a Figma node export (effects/strokes included)
        public string FixedName;            // exact WinCC object name (scripted objects); otherwise derived from Name
        public string Script;               // VBS OnClick action body
        public string DynText;              // VBS dynamic for the Text property ($RESULT = ...), 1 s cycle
        public string PictureName;          // picture window content
        public bool Hidden;                 // Visible = False
    }

    public sealed class Plan
    {
        public int Version = 1;
        public string Name, PictureName, FileKey, NodeId, FileName, LastModified, FigmaVersion, Generated;
        public int Width, Height;
        public string Background = "#FFFFFF";
        public List<PlanItem> Items = new List<PlanItem>();
        public List<string> Warnings = new List<string>();
        public Dictionary<string, int> Stats = new Dictionary<string, int>();
        public void Count(string key) { int v; Stats.TryGetValue(key, out v); Stats[key] = v + 1; }
        public void Warn(string w) { if (!Warnings.Contains(w)) { Warnings.Add(w); Log.Warn(w); } }
        public IEnumerable<PlanItem> Flatten() { return Walk(Items); }
        static IEnumerable<PlanItem> Walk(List<PlanItem> list)
        {
            foreach (var i in list)
            {
                yield return i;
                if (i.Children != null) foreach (var c in Walk(i.Children)) yield return c;
            }
        }
    }

    /// <summary>GDI text metrics (same engine family WinCC uses: lfHeight = -FontSize, pixels).</summary>
    public static class TextMeasure
    {
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        static HashSet<string> installed;
        const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

        public static bool IsInstalled(string family)
        {
            if (installed == null)
            {
                installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var col = new InstalledFontCollection())
                    foreach (var f in col.Families) { installed.Add(f.Name); try { installed.Add(f.GetName(1033)); installed.Add(f.GetName(0)); } catch (ArgumentException) { } }
            }
            return installed.Contains(family ?? "");
        }
        public static Font Get(string family, int sizePx, bool bold, bool italic)
        {
            string key = family + "|" + sizePx + "|" + bold + "|" + italic;
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                FontStyle st = (bold ? FontStyle.Bold : FontStyle.Regular) | (italic ? FontStyle.Italic : FontStyle.Regular);
                try { f = new Font(family, Math.Max(1, sizePx), st, GraphicsUnit.Pixel); }
                catch (ArgumentException) { f = new Font("Arial", Math.Max(1, sizePx), st, GraphicsUnit.Pixel); }
                fonts[key] = f;
            }
            return f;
        }
        // ---- GDI metrics: the same calls a GDI renderer uses (lfHeight = -px), trailing spaces included
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TEXTMETRICW { public int tmHeight, tmAscent, tmDescent, tmInternalLeading, tmExternalLeading, tmAveCharWidth, tmMaxCharWidth, tmWeight, tmOverhang, tmDigitizedAspectX, tmDigitizedAspectY; public char tmFirstChar, tmLastChar, tmDefaultChar, tmBreakChar; public byte tmItalic, tmUnderlined, tmStruckOut, tmPitchAndFamily, tmCharSet; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextMetricsW(IntPtr hdc, out TEXTMETRICW tm);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextExtentPoint32W(IntPtr hdc, string s, int c, out SIZE size);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
        static IntPtr dc;
        static readonly Dictionary<Font, IntPtr> hfonts = new Dictionary<Font, IntPtr>();
        static readonly Dictionary<Font, int[]> metrics = new Dictionary<Font, int[]>();
        static IntPtr Select(Font f)
        {
            if (dc == IntPtr.Zero) dc = CreateCompatibleDC(IntPtr.Zero);
            IntPtr h;
            if (!hfonts.TryGetValue(f, out h)) { h = f.ToHfont(); hfonts[f] = h; }
            SelectObject(dc, h);
            return dc;
        }
        /// <summary>[ascent, descent, height, externalLeading] in pixels.</summary>
        public static int[] Metrics(Font f)
        {
            int[] m;
            if (metrics.TryGetValue(f, out m)) return m;
            TEXTMETRICW tm; GetTextMetricsW(Select(f), out tm);
            m = new[] { tm.tmAscent, tm.tmDescent, tm.tmHeight, tm.tmExternalLeading };
            metrics[f] = m;
            return m;
        }
        public static int Width(string text, Font f)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            SIZE sz; GetTextExtentPoint32W(Select(f), text, text.Length, out sz);
            return sz.cx;
        }
        public static int LineHeight(Font f) { return Metrics(f)[2]; }

        public static bool IsCjk(char c)
        {
            return (c >= 0x2E80 && c <= 0x9FFF) || (c >= 0xAC00 && c <= 0xD7AF) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFFEF) || (c >= 0x3000 && c <= 0x303F) || (c >= 0x2100 && c <= 0x214F);
        }
        public static bool HasCjk(string s) { foreach (char c in s ?? "") if (IsCjk(c)) return true; return false; }

        /// <summary>Greedy wrap: Latin breaks at spaces/hyphens, CJK between any characters.</summary>
        public static List<string> Wrap(string paragraph, Font f, int maxWidth)
        {
            var lines = new List<string>();
            if (paragraph.Length == 0 || Width(paragraph, f) <= maxWidth) { lines.Add(paragraph); return lines; }
            var tokens = new List<string>(); var sb = new StringBuilder();
            foreach (char c in paragraph)
            {
                if (IsCjk(c)) { if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); } tokens.Add(c.ToString()); }
                else if (c == ' ' || c == '-' || c == '/') { sb.Append(c); tokens.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            if (sb.Length > 0) tokens.Add(sb.ToString());
            string current = "";
            foreach (string t in tokens)
            {
                string candidate = current + t;
                if (current.Length > 0 && Width(candidate.TrimEnd(' '), f) > maxWidth) { lines.Add(current.TrimEnd(' ')); current = t.TrimStart(' '); }
                else current = candidate;
                while (current.Length > 1 && Width(current.TrimEnd(' '), f) > maxWidth && !current.Contains(" "))
                {
                    int cut = current.Length - 1;
                    while (cut > 1 && Width(current.Substring(0, cut), f) > maxWidth) cut--;
                    lines.Add(current.Substring(0, cut)); current = current.Substring(cut);
                }
            }
            if (current.Length > 0) lines.Add(current.TrimEnd(' '));
            return lines;
        }
    }

    /// <summary>Maps Figma font family/weight to an installed Windows family (+ bold flag).</summary>
    public sealed class FontResolver
    {
        readonly Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string DefaultLatin = "Segoe UI", DefaultCjk = "Microsoft YaHei";
        public FontResolver(Dictionary<string, object> config)
        {
            string[] cjk = { "PingFang SC", "PingFang TC", "PingFang HK", "Source Han Sans CN", "Source Han Sans SC", "Source Han Sans", "Noto Sans SC", "Noto Sans CJK SC", "Noto Sans TC", "HarmonyOS Sans SC", "HarmonyOS Sans", "Alibaba PuHuiTi", "Alibaba PuHuiTi 2.0", "AlibabaPuHuiTi", "Hiragino Sans GB", "MiSans", "OPPOSans", "Microsoft YaHei UI", "\u601D\u6E90\u9ED1\u4F53", "\u82F9\u65B9-\u7B80" };
            foreach (var f in cjk) map[f] = "Microsoft YaHei";
            string[] sans = { "Inter", "Roboto", "SF Pro", "SF Pro Display", "SF Pro Text", "Helvetica", "Helvetica Neue", "Open Sans", "Lato", "Poppins", "Montserrat", "Nunito", "Nunito Sans", "Source Sans Pro", "Source Sans 3", "Manrope", "IBM Plex Sans", "Noto Sans", "Work Sans", "DM Sans", "Plus Jakarta Sans", "Rubik", "Barlow", "Mulish" };
            foreach (var f in sans) map[f] = "Segoe UI";
            string[] mono = { "Roboto Mono", "SF Mono", "JetBrains Mono", "Fira Code", "Source Code Pro", "IBM Plex Mono", "Menlo", "Monaco" };
            foreach (var f in mono) map[f] = "Consolas";
            string[] din = { "DIN", "DIN Alternate", "DIN Pro", "D-DIN", "DIN Condensed", "Oswald", "Barlow Condensed", "Roboto Condensed" };
            foreach (var f in din) map[f] = "Bahnschrift";
            if (config != null)
            {
                foreach (var kv in config)
                {
                    if (kv.Key == "defaultLatin") DefaultLatin = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                    else if (kv.Key == "defaultCjk") DefaultCjk = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                    else map[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                }
            }
        }

        static readonly string[] CjkHints = { "YaHei", "JhengHei", "SimHei", "SimSun", "DengXian", "KaiTi", "FangSong", "MingLiU", "Gothic", "Meiryo", "Malgun", "Han Sans", "Han Serif", "CJK", "Noto Sans SC", "Noto Sans TC", "Noto Sans JP", "Noto Sans KR", "PingFang", "Hiragino", "\u5FAE\u8F6F\u96C5\u9ED1", "\u9ED1\u4F53", "\u5B8B\u4F53", "\u7B49\u7EBF" };
        public static bool IsCjkFont(string family) { foreach (var h in CjkHints) if ((family ?? "").IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) return true; return false; }

        public string Resolve(string figmaFamily, double weight, string sample, out bool bold, out string note)
        {
            note = null; bold = weight >= 650;
            string family = figmaFamily ?? "";
            string mapped;
            if (!TextMeasure.IsInstalled(family))
            {
                if (map.TryGetValue(family, out mapped) && TextMeasure.IsInstalled(mapped)) family = mapped;
                else family = TextMeasure.HasCjk(sample) ? DefaultCjk : DefaultLatin;
            }
            // Latin-only families (Inter, Roboto, Segoe UI...) have no CJK glyphs: Figma falls back to a CJK font, so do we
            if (TextMeasure.HasCjk(sample) && !IsCjkFont(family)) family = DefaultCjk;
            if (!string.Equals(family, figmaFamily, StringComparison.OrdinalIgnoreCase)) note = "'" + figmaFamily + "' -> '" + family + "'" + (TextMeasure.HasCjk(sample) ? " (CJK text)" : "");
            // weight-specific Windows families (Light/Semilight/Semibold/Black) when they exist
            if (weight <= 320 && TextMeasure.IsInstalled(family + " Light")) { bold = false; return family + " Light"; }
            if (weight > 320 && weight < 380 && TextMeasure.IsInstalled(family + " Semilight")) { bold = false; return family + " Semilight"; }
            if (weight >= 550 && weight < 650 && TextMeasure.IsInstalled(family + " Semibold")) { bold = false; return family + " Semibold"; }
            if (weight >= 550 && weight < 650) bold = true;
            if (weight >= 850 && TextMeasure.IsInstalled(family + " Black")) { bold = false; return family + " Black"; }
            return family;
        }
    }
}