using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.SeqButton
{
    public static class Builder
    {
        static readonly string[] TextProps = { "Text", "FontName", "FontSize", "FontBold", "FontItalic", "AlignmentLeft", "AlignmentTop" };

        static string Picture(string folder, string list, int index)
        {
            string file = list + "_" + index.ToString("00", CultureInfo.InvariantCulture) + ".png";
            return folder.Contains("\\") ? Path.Combine(folder, file) : Path.Combine(Spec.GracsSubdir, folder, file);   // "PlantA\\GateUp" = shared, GraCS-relative
        }

        static readonly string[] Geometry = { "Left", "Top", "Width", "Height" };
        /// <summary>Geometry / text of generated objects captured before a rebuild, so layout edits made in the Designer survive a re-run.</summary>
        static readonly Dictionary<string, Dictionary<string, object>> Kept = new Dictionary<string, Dictionary<string, object>>();

        static void Keep(Designer d, string name, IEnumerable<string> props)
        {
            HMIObject o = d.Find(name);
            if (o == null) return;
            var p = new Dictionary<string, object>();
            foreach (string k in props) { try { p[k] = Designer.Value(o, k); } catch (MissingMemberException) { } }
            Kept[name] = p;
        }

        /// <summary>Position kept from the previous run (null under --relayout or when there was none).</summary>
        internal static int[] KeptRect(string name) { return Spec.RelayoutFor(name) || !Kept.ContainsKey(name) ? null : Rect(name, null); }

        static int[] Rect(string name, HMIObject fallback)
        {
            Dictionary<string, object> k;
            if (Kept.TryGetValue(name, out k)) return Geometry.Select(g => Convert.ToInt32(k[g], CultureInfo.InvariantCulture)).ToArray();
            if (fallback == null) throw new InvalidOperationException("no geometry for " + name);
            return Geometry.Select(g => Designer.Int(fallback, g)).ToArray();
        }
        /// <summary>Read-only checks: source objects exist, every referenced picture is in GraCS.</summary>
        public static List<string> Check(Designer d)
        {
            var problems = Frames.Resolve();   // frame counts from the graphic lists
            foreach (var b in Spec.Buttons)
            {
                if (d.Find(b.Group) == null && d.Find(b.Name) == null) problems.Add("group missing: " + b.Group + " (and no " + b.Name + ")");
                if (d.Find(b.TextObj) == null && d.Find(b.TextName) == null) problems.Add("text missing: " + b.TextObj + " (and no " + b.TextName + ")");
                if (b.SubObj != null && d.Find(b.SubObj) == null && d.Find(b.SubName) == null) problems.Add("subtitle missing: " + b.SubObj);
                if (Spec.Button(b.Partner) == null) problems.Add(b.Key + ": unknown partner " + b.Partner);
                foreach (string s in b.Show) if (Spec.Seq(s) == null) problems.Add(b.Key + ": unknown display " + s);
                for (int i = 0; i <= 2; i++)
                    if (!File.Exists(Path.Combine(d.GraCS, Picture(b.Folder, b.List, i)))) problems.Add("missing " + Picture(b.Folder, b.List, i));
            }
            foreach (var s in Spec.Sequences)
            {
                if (s.Existing && d.Find(s.Name) == null) problems.Add("existing display missing: " + s.Name);
                if (s.SameRectAs != null && d.Find(s.SameRectAs) == null) problems.Add("geometry source missing: " + s.SameRectAs);
                for (int i = 0; i <= s.Last; i++)
                    if (!File.Exists(Path.Combine(d.GraCS, Picture(s.Folder, s.List, i)))) problems.Add("missing " + Picture(s.Folder, s.List, i));
            }
            return problems;
        }

        public static string Backup(Designer d, string backupDir)
        {
            string src = Path.Combine(d.GraCS, Spec.Document);
            Directory.CreateDirectory(backupDir);
            string dst = Path.Combine(backupDir, Path.GetFileNameWithoutExtension(Spec.Document) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".Pdl");
            File.Copy(src, dst, false);
            return dst;
        }

        /// <summary>Removes objects created by an earlier run (only our own names).</summary>
        public static int RemoveGenerated(Designer d)
        {
            int n = 0;
            Kept.Clear();
            foreach (var b in Spec.Buttons) { Keep(d, b.Name, Geometry); Keep(d, b.TextName, Geometry.Concat(TextProps)); if (d.Delete(b.TextName)) n++; if (d.Delete(b.Name)) n++; Keep(d, b.SubName, Geometry.Concat(TextProps)); if (d.Delete(b.SubName)) n++; }
            foreach (var s in Spec.Sequences) { if (s.Existing) continue; Keep(d, s.Name, Geometry); if (d.Delete(s.Name)) n++; }
            foreach (var im in Spec.Images) { Keep(d, im.Name, Geometry); if (d.Delete(im.Name)) n++; }
            if (d.Delete(Spec.ClockName)) n++;
            return n;
        }

        static void StatusDisplay(HMIObject o, string list, string firstPicture, bool visible)
        {
            Designer.Set(o, "GraphicList", list);
            Designer.Set(o, "BasePicture", firstPicture);
            Designer.Set(o, "BasePicReferenced", true);
            Designer.Set(o, "Index", 0);
            Designer.TrySet(o, "BorderWidth", 0);
            Designer.TrySet(o, "GlobalShadow", false);
            Designer.Set(o, "Visible", visible);
        }

        public static void CreateSequences(Designer d)
        {
            foreach (var s in Spec.Sequences)
            {
                if (s.Existing)
                {
                    HMIObject e = d.Get(s.Name);
                    if (Spec.RelayoutFor(s.Name) && s.HasRect)
                    {
                        Designer.Set(e, "Left", s.X); Designer.Set(e, "Top", s.Y); Designer.Set(e, "Width", s.W); Designer.Set(e, "Height", s.H);
                        Console.WriteLine("  display " + s.Name + " (existing) moved to " + s.X + "," + s.Y + " " + s.W + "x" + s.H);
                    }
                    Designer.Set(e, "Index", s.Index);
                    Designer.Set(e, "Visible", s.Visible);
                    continue;
                }
                int x = s.X, y = s.Y, w = s.W, h = s.H;
                bool kept = !Spec.RelayoutFor(s.Name) && Kept.ContainsKey(s.Name);
                if (kept) { int[] k = Rect(s.Name, null); x = k[0]; y = k[1]; w = k[2]; h = k[3]; }
                else if (s.SameRectAs != null)
                {
                    HMIObject r = d.Get(s.SameRectAs);
                    x = Designer.Int(r, "Left"); y = Designer.Int(r, "Top"); w = Designer.Int(r, "Width"); h = Designer.Int(r, "Height");
                }
                HMIObject o = d.Add("HMIStatusDisplay", s.Name, x, y, w, h);
                StatusDisplay(o, s.List, Picture(s.Folder, s.List, 0), s.Visible);
                Designer.Set(o, "Index", s.Index);
                Console.WriteLine("  display " + s.Name + " (" + s.List + ") at " + x + "," + y + " " + w + "x" + h + (s.Visible ? "" : " hidden") + (kept ? " (position kept)" : ""));
            }
        }

        public static void CreateButtons(Designer d)
        {
            foreach (var b in Spec.Buttons)
            {
                HMIObject g = d.Find(b.Group), t = d.Find(b.TextObj);
                int[] r = Rect(b.Name, g);
                HMIObject o = d.Add("HMIStatusDisplay", b.Name, r[0], r[1], r[2], r[3]);
                StatusDisplay(o, b.List, Picture(b.Folder, b.List, 0), true);

                HMIObject txt = CopyText(d, b.TextName, t, Spec.NormalColor);
                HMIObject sub = b.SubObj == null ? null : CopyText(d, b.SubName, d.Find(b.SubObj), Spec.SubNormalColor);

                string press = Scripts.Press(b);
                Designer.EventScript(o, "OnLButtonDown", press);
                Designer.EventScript(txt, "OnLButtonDown", press);
                if (sub != null) Designer.EventScript(sub, "OnLButtonDown", press);
                if (g != null) Designer.Set(g, "Visible", false);
                Console.WriteLine("  button " + b.Name + " at " + r[0] + "," + r[1] + " (" + Designer.Value(txt, "Text") + "), partner Btn_" + b.Partner + (Kept.ContainsKey(b.Name) ? " (position kept)" : ""));
            }
        }

        /// <summary>Text on top of a button display: copy of the design text (or the kept copy of an earlier run), recoloured by the scripts.</summary>
        static HMIObject CopyText(Designer d, string name, HMIObject source, int color)
        {
            int[] tr = Rect(name, source);
            HMIObject txt = d.Add("HMIStaticText", name, tr[0], tr[1], tr[2], tr[3]);
            Dictionary<string, object> kt;
            Kept.TryGetValue(name, out kt);
            foreach (string p in TextProps) Designer.TrySet(txt, p, kt != null && kt.ContainsKey(p) ? kt[p] : Designer.Value(source, p));
            foreach (var kv in new Dictionary<string, object> { { "BorderWidth", 0 }, { "FillStyle", 65536 }, { "GlobalShadow", false }, { "GlobalColorScheme", false }, { "Transparency", 0 } })
                Designer.TrySet(txt, kv.Key, kv.Value);
            Designer.Set(txt, "ForeColor", color);
            return txt;
        }

        public static void CreateClock(Designer d, int pictureWidth, int pictureHeight)
        {
            HMIObject c = d.Add("HMIStaticText", Spec.ClockName, pictureWidth - 1, pictureHeight - 1, 1, 1);
            Designer.TrySet(c, "Text", "");
            Designer.TrySet(c, "BorderWidth", 0);
            Designer.TrySet(c, "FillStyle", 65536);
            Designer.TrySet(c, "GlobalShadow", false);
            Designer.CyclicDynamic(c, "Text", Scripts.Clock(), HMICycleType.hmiCycleType_250ms);
            Console.WriteLine("  clock " + Spec.ClockName + " (Text dynamic, 250 ms)");
        }
    }
}
