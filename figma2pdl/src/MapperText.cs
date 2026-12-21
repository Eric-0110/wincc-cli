using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Figma2Pdl
{
    public sealed partial class Mapper
    {
        sealed class TextRun
        {
            public string Text, Family, Font, Key; public double Weight, LineHeight; public int Size; public bool Bold, Italic, Underline; public Rgba Color;
        }

        // hhea ascender/descender (em) of common Figma fonts: Figma centres this content area in the line box
        static readonly Dictionary<string, double[]> FigmaMetrics = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Inter", new[] { 0.96875, 0.2421875 } }, { "Roboto", new[] { 0.927734375, 0.244140625 } }, { "Arial", new[] { 0.905273, 0.211914 } },
            { "Segoe UI", new[] { 1.079102, 0.250977 } }, { "Microsoft YaHei", new[] { 1.058105, 0.261719 } }, { "PingFang SC", new[] { 1.06, 0.34 } },
            { "Noto Sans SC", new[] { 1.16, 0.288 } }, { "Source Han Sans CN", new[] { 1.16, 0.288 } }, { "Source Han Sans SC", new[] { 1.16, 0.288 } }
        };

        /// <summary>Top of the WinCC text object (AlignmentTop = top) so that its GDI baseline matches Figma's baseline.</summary>
        static double TopForBaseline(double lineTop, double lineHeight, string figmaFamily, int size, Font f)
        {
            int[] gm = TextMeasure.Metrics(f);
            double[] fm; double asc, content;
            if (FigmaMetrics.TryGetValue(figmaFamily ?? "", out fm)) { asc = fm[0] * size; content = (fm[0] + fm[1]) * size; }
            else { asc = gm[0]; content = gm[2]; }
            double baseline = lineTop + (lineHeight - content) / 2 + asc;
            return baseline - gm[0];
        }

        List<TextRun> BuildRuns(Dictionary<string, object> n, string chars, Dictionary<string, object> baseStyle, List<Dictionary<string, object>> baseFills, double opacityCtx, out bool mixedSource)
        {
            object[] ov = J.Arr(n, "characterStyleOverrides");
            var table = J.Obj(n, "styleOverrideTable");
            var raw = new List<KeyValuePair<string, string>>();
            string cur = null; var sb = new StringBuilder();
            for (int i = 0; i < chars.Length; i++)
            {
                string id = i < ov.Length ? Convert.ToString(ov[i], CultureInfo.InvariantCulture) : "0";
                if (table == null || !table.ContainsKey(id)) id = "0";
                if (cur != null && id != cur) { raw.Add(new KeyValuePair<string, string>(cur, sb.ToString())); sb.Clear(); }
                cur = id; sb.Append(chars[i]);
            }
            if (sb.Length > 0) raw.Add(new KeyValuePair<string, string>(cur, sb.ToString()));
            mixedSource = raw.Count > 1;
            bool cjkNode = TextMeasure.HasCjk(chars);
            var runs = new List<TextRun>();
            foreach (var kv in raw)
            {
                var st = new Dictionary<string, object>(baseStyle);
                var fills = baseFills;
                var o = kv.Key == "0" ? null : J.Obj(table, kv.Key);
                if (o != null)
                {
                    foreach (var p in o) if (p.Key != "fills" && p.Value != null && !(p.Value is string && (string)p.Value == "")) st[p.Key] = p.Value;
                    var of = J.Arr(o, "fills"); if (of.Length > 0) fills = of.Select(J.Obj).Where(x => x != null && J.Bool(x, "visible", true)).ToList();
                }
                var run = new TextRun { Text = kv.Value, Family = J.Str(st, "fontFamily", "Segoe UI"), Weight = J.Num(st, "fontWeight", 400), Size = Math.Max(1, (int)Math.Round(J.Num(st, "fontSize", 14))), Italic = J.Bool(st, "italic", false), LineHeight = J.Num(st, "lineHeightPx", 0) };
                string tcase = J.Str(st, "textCase", "ORIGINAL");
                if (tcase == "UPPER") run.Text = run.Text.ToUpperInvariant(); else if (tcase == "LOWER") run.Text = run.Text.ToLowerInvariant();
                run.Underline = J.Str(st, "textDecoration", "NONE") == "UNDERLINE";
                bool bold; string note;
                run.Font = fonts.Resolve(run.Family, run.Weight, cjkNode ? "\u4E2D" + run.Text : run.Text, out bold, out note);
                if (note != null) plan.Warn("Font " + note);
                run.Bold = bold;
                run.Color = fills.Count > 0 ? Composite(fills, 1) : new Rgba(0, 0, 0, 1);
                run.Key = run.Font + "|" + run.Size + "|" + run.Bold + "|" + run.Italic + "|" + run.Underline + "|" + run.Color.Hex + "|" + Math.Round(run.Color.A, 2);
                if (runs.Count > 0 && runs[runs.Count - 1].Key == run.Key) runs[runs.Count - 1].Text += run.Text;
                else runs.Add(run);
            }
            return runs;
        }

        List<PlanItem> MapText(Dictionary<string, object> n, double[] box, Ctx ctx)
        {
            var list = new List<PlanItem>();
            string name = J.Str(n, "name", "");
            string chars = J.Str(n, "characters", "");
            if (chars.Trim().Length == 0) return list;
            double rot = Rotation(n);
            double rotNorm = ((Math.Round(rot) % 360) + 360) % 360;
            if (Math.Abs(rot) > 0.5 && Math.Abs(rotNorm % 90) > 0.5) return Raster(n, ctx, "rotated-text");
            var baseFills = Paints(n, "fills");
            if (baseFills.Any(p => J.Str(p, "type", "") != "SOLID")) return Raster(n, ctx, "gradient-text");
            var style = J.Obj(n, "style") ?? new Dictionary<string, object>();
            double nodeOpacity = ctx.Opacity * J.Num(n, "opacity", 1);
            bool mixedSource;
            var runs = BuildRuns(n, chars, style, baseFills, nodeOpacity, out mixedSource);
            // control characters (e.g. a stray CR from pasted text): Figma ignores them for line breaking but gives each ~1 em of
            // invisible advance; WinCC would treat a lone CR as a line break and push the text out of its box
            string norm = chars.Replace("\r\n", "\n");
            int leadCtl = 0; while (leadCtl < norm.Length && IsControl(norm[leadCtl])) leadCtl++;
            bool hadCtl = false;
            foreach (var r in runs) { string cl = CleanControl(r.Text); if (cl != r.Text) { hadCtl = true; r.Text = cl; } }
            runs.RemoveAll(r => r.Text.Length == 0);
            if (runs.Count == 0 || string.Concat(runs.Select(r => r.Text)).Trim().Length == 0) return list;
            if (hadCtl) plan.Warn("Text '" + Short(name) + "' contains control characters (removed)");
            double leadAdvance = leadCtl * runs[0].Size;
            string auto = J.Str(style, "textAutoResize", "NONE");
            double lh = J.Num(style, "lineHeightPx", runs[0].Size * 1.2);
            double paraSp = J.Num(style, "paragraphSpacing", 0);
            string ah = J.Str(style, "textAlignHorizontal", "LEFT"), av = J.Str(style, "textAlignVertical", "TOP");
            int alignH = ah == "CENTER" ? 1 : ah == "RIGHT" ? 2 : 0;
            string deco = J.Str(style, "textDecoration", "NONE");
            if (deco == "STRIKETHROUGH") plan.Warn("Strikethrough on '" + Short(name) + "' is not supported by static text");
            if (Math.Abs(J.Num(style, "letterSpacing", 0)) >= 0.6) plan.Warn("Letter spacing on '" + Short(name) + "' is not supported (" + J.Num(style, "letterSpacing", 0).ToString("0.#", CultureInfo.InvariantCulture) + " px)");
            bool rotated90 = Math.Abs(rotNorm - 90) < 0.5 || Math.Abs(rotNorm - 270) < 0.5;
            bool rotated = rotated90 || Math.Abs(rotNorm - 180) < 0.5;
            string text = string.Concat(runs.Select(r => r.Text));
            bool singleFigmaLine = text.IndexOf('\n') < 0 && text.IndexOf('\u2028') < 0 && (auto == "WIDTH_AND_HEIGHT" || box[3] < 1.6 * Math.Max(1, lh));
            bool gaps = Regex.IsMatch(text.Trim(), @"[ \t]{2,}|\t");
            if (!rotated && singleFigmaLine && (runs.Count > 1 || gaps)) return MapInline(n, box, runs, lh, alignH, av, auto, nodeOpacity, leadAdvance);

            // one visual style for the whole text
            TextRun main = runs.OrderByDescending(r => r.Text.Trim().Length).First();
            if (runs.Count > 1) plan.Warn("Text '" + Short(name) + "' has mixed character styles on several lines; the dominant style is used");
            Font f = TextMeasure.Get(main.Font, main.Size, main.Bold, main.Italic);
            int natural = TextMeasure.LineHeight(f);
            double bw = rotated90 ? box[3] : box[2], bh = rotated90 ? box[2] : box[3];
            string[] paras = text.Replace("\r\n", "\n").Split('\n', '\u2028', '\u2029');
            int maxW = auto == "WIDTH_AND_HEIGHT" ? int.MaxValue : (int)Math.Floor(bw + 1);
            var lines = Layout(paras, f, maxW);
            if (auto == "HEIGHT" || auto == "NONE")
            {
                int figmaLines = (int)Math.Round((bh - paraSp * (paras.Length - 1)) / Math.Max(1, lh));
                for (int extra = 1; lines.Count > figmaLines && figmaLines >= paras.Length && extra <= 8; extra++)
                    lines = Layout(paras, f, (int)Math.Floor(bw * (1 + extra * 0.01) + 1));
            }
            int maxLines = (int)J.Num(style, "maxLines", 0);
            if ((J.Str(style, "textTruncation", "DISABLED") == "ENDING" || auto == "TRUNCATE") && maxLines > 0 && lines.Count > maxLines)
            {
                lines = lines.Take(maxLines).ToList();
                string s = lines[lines.Count - 1].Key;
                while (s.Length > 0 && TextMeasure.Width(s + "\u2026", f) > bw) s = s.Substring(0, s.Length - 1);
                lines[lines.Count - 1] = new KeyValuePair<string, bool>(s + "\u2026", true);
            }
            int breaks = lines.Take(Math.Max(0, lines.Count - 1)).Count(l => l.Value);
            double contentH = lines.Count * lh + breaks * paraSp;
            double y0 = box[1];
            if (!rotated90 && auto != "WIDTH_AND_HEIGHT" && auto != "HEIGHT")
            {
                if (av == "CENTER") y0 += (bh - contentH) / 2; else if (av == "BOTTOM") y0 += bh - contentH;
            }
            int widest = lines.Count == 0 ? 0 : lines.Max(l => TextMeasure.Width(l.Key, f));
            double x = box[0] + leadAdvance, w = Math.Max(1, bw - leadAdvance);
            if (widest + 2 > w)
            {
                double extra = widest + 4 - w;
                if (alignH == 1) x -= extra / 2; else if (alignH == 2) x -= extra;
                w += extra;
            }
            var proto = new PlanItem { Kind = "text", Id = Id(n), FigmaType = "TEXT", Font = main.Font, FontSize = main.Size, Bold = main.Bold, Italic = main.Italic, Underline = main.Underline || deco == "UNDERLINE", AlignH = alignH, AlignV = 0, Color = main.Color.Hex, Opacity = nodeOpacity * main.Color.A };
            int[] gm = TextMeasure.Metrics(f);
            if (rotated)
            {
                double h = Math.Max(contentH, lines.Count * natural);
                var it = Clone(proto); it.Name = "Txt_" + name; it.Text = string.Join("\r\n", lines.Select(l => l.Key)); it.W = w; it.H = h; it.AlignV = 1; it.AlignH = 1;
                it.Rotation = rotNorm;
                double cxAbs = box[0] + box[2] / 2, cyAbs = box[1] + box[3] / 2;
                double a = rotNorm * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
                double hx = w / 2 * cos - h / 2 * sin, hy = w / 2 * sin + h / 2 * cos;
                it.X = cxAbs - hx; it.Y = cyAbs - hy;
                plan.Count("native-text"); list.Add(it); return list;
            }
            if (lines.Count == 1)
            {
                var it = Clone(proto); it.Name = "Txt_" + name; it.Text = lines[0].Key; it.X = x; it.W = w;
                it.Y = TopForBaseline(y0, lh, main.Family, main.Size, f); it.H = gm[2] + 1;
                plan.Count("native-text"); list.Add(it); return list;
            }
            bool single = !o.TextPerLine || (Math.Abs(lh - natural) <= 1.5 && paraSp < 0.5);
            if (single)
            {
                double h = Math.Max(contentH, lines.Count * natural);
                var it = Clone(proto); it.Name = "Txt_" + name; it.Text = string.Join("\r\n", lines.Select(l => l.Key)); it.X = x; it.W = w; it.H = h; it.AlignV = 1;
                it.Y = y0 + contentH / 2 - h / 2;
                plan.Count("native-text"); list.Add(it); return list;
            }
            var group = new List<PlanItem>(); double cursor = y0;
            for (int i = 0; i < lines.Count; i++)
            {
                var it = Clone(proto); it.Name = "Txt_" + name + "_L" + (i + 1); it.Text = lines[i].Key; it.X = x; it.W = w;
                it.Y = TopForBaseline(cursor, lh, main.Family, main.Size, f); it.H = gm[2] + 1;
                if (it.Text.Length > 0) { group.Add(it); plan.Count("native-text"); }
                cursor += lh + (lines[i].Value ? paraSp : 0);
            }
            if (o.Groups && group.Count >= 2) { plan.Count("group"); list.Add(new PlanItem { Kind = "group", Id = Id(n), Name = "Grp_Txt_" + name, FigmaType = "TEXT", Children = group }); }
            else list.AddRange(group);
            return list;
        }

        /// <summary>Single Figma line with several styles and/or space-separated columns: one native text per piece, common baseline.</summary>
        static bool IsControl(char ch) { return (ch < 0x20 && ch != '\n' && ch != '\t') || ch == 0x7F || (ch >= 0x80 && ch < 0xA0); }
        static string CleanControl(string s)
        {
            s = s.Replace("\r\n", "\n");
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s) if (!IsControl(ch)) sb.Append(ch);
            return sb.ToString();
        }

        List<PlanItem> MapInline(Dictionary<string, object> n, double[] box, List<TextRun> runs, double lh, int alignH, string av, string auto, double opacity, double leadAdvance)
        {
            string name = J.Str(n, "name", "");
            var pieces = new List<PlanItem>(); var starts = new List<double>(); var widths = new List<double>(); var fontsOf = new List<Font>(); var families = new List<string>();
            double cursor = leadAdvance; bool gap = false;
            TextRun largest = runs.OrderByDescending(r => r.Size).First();
            foreach (var run in runs)
            {
                Font rf = TextMeasure.Get(run.Font, run.Size, run.Bold, run.Italic);
                foreach (string part in Regex.Split(run.Text, @"([ \t]{2,}|\t)"))
                {
                    if (part.Length == 0) continue;
                    if (Regex.IsMatch(part, @"^([ \t]{2,}|\t)$")) { cursor += TextMeasure.Width(part.Replace("\t", "    "), rf); gap = true; continue; }
                    string trimmed = part.Trim(' ');
                    if (trimmed.Length == 0) { cursor += TextMeasure.Width(part, rf); continue; }
                    // each piece gets the font Figma would actually use for its characters (CJK fallback vs Latin family)
                    bool pb; string note;
                    string pfont = fonts.Resolve(run.Family, run.Weight, trimmed, out pb, out note);
                    if (note != null) plan.Warn("Font " + note);
                    Font pf = TextMeasure.Get(pfont, run.Size, pb, run.Italic);
                    double lead = TextMeasure.Width(part.Substring(0, part.Length - part.TrimStart(' ').Length), rf);
                    double tw = TextMeasure.Width(trimmed, pf);
                    double trail = TextMeasure.Width(part.Substring(part.TrimEnd(' ').Length), rf);
                    pieces.Add(new PlanItem { Kind = "text", Id = Id(n), FigmaType = "TEXT", Name = "Txt_" + name + "_" + (pieces.Count + 1), Text = trimmed, Font = pfont, FontSize = run.Size, Bold = pb, Italic = run.Italic, Underline = run.Underline, Color = run.Color.Hex, Opacity = opacity * run.Color.A, AlignH = 0, AlignV = 0 });
                    starts.Add(cursor + lead); widths.Add(tw); fontsOf.Add(pf); families.Add(run.Family);
                    cursor += lead + tw + trail;
                }
            }
            if (pieces.Count == 0) return pieces;
            double total = cursor;
            double baseX = alignH == 1 ? box[0] + (box[2] - total) / 2 : alignH == 2 ? box[0] + box[2] - total : box[0];
            bool anchorRight = gap && alignH == 0 && pieces.Count >= 2 && (auto == "WIDTH_AND_HEIGHT" || total >= 0.85 * box[2]);
            double lineTop = box[1];
            if (auto != "WIDTH_AND_HEIGHT" && auto != "HEIGHT") { if (av == "CENTER") lineTop += (box[3] - lh) / 2; else if (av == "BOTTOM") lineTop += box[3] - lh; }
            double lineH = auto == "WIDTH_AND_HEIGHT" || auto == "HEIGHT" ? box[3] : Math.Max(lh, largest.LineHeight);
            // common baseline from the largest run (Figma's line box is driven by it)
            Font lf = TextMeasure.Get(largest.Font, largest.Size, largest.Bold, largest.Italic);
            double baseline = TopForBaseline(lineTop, lineH, largest.Family, largest.Size, lf) + TextMeasure.Metrics(lf)[0];
            int last = pieces.Count - 1;
            for (int i = 0; i < pieces.Count; i++)
            {
                var it = pieces[i]; int[] gm = TextMeasure.Metrics(fontsOf[i]);
                double x = baseX + starts[i];
                if (anchorRight && i > 0)
                {
                    double right = box[0] + box[2];
                    double span = starts[last] > 0 ? (right - widths[last] - box[0]) / starts[last] : 1;
                    x = i == last ? right - widths[last] : box[0] + starts[i] * span;
                }
                it.X = x - (i == last && anchorRight ? 4 : 0); it.W = widths[i] + 4; it.AlignH = i == last && anchorRight ? 2 : 0;
                it.Y = baseline - gm[0]; it.H = gm[2] + 1;
                plan.Count("native-text");
            }
            if (pieces.Count == 1) { pieces[0].Name = "Txt_" + name; return pieces; }
            if (!o.Groups) return pieces;
            plan.Count("group");
            return new List<PlanItem> { new PlanItem { Kind = "group", Id = Id(n), Name = "Grp_Txt_" + name, FigmaType = "TEXT", Children = pieces } };
        }

        static List<KeyValuePair<string, bool>> Layout(string[] paras, Font f, int maxW)
        {
            var lines = new List<KeyValuePair<string, bool>>();
            foreach (string p in paras)
            {
                var wrapped = TextMeasure.Wrap(p, f, maxW);
                for (int i = 0; i < wrapped.Count; i++) lines.Add(new KeyValuePair<string, bool>(wrapped[i], i == wrapped.Count - 1));
            }
            return lines;
        }
    }
}