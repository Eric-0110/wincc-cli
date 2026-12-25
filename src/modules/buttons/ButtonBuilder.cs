using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Modules.Nav;
using CliAnything.WinCC.Utils;
using GRAFEXELib;
using IO = CliAnything.WinCC.Modules.IoFields;

namespace CliAnything.WinCC.Modules.Buttons
{
    /// <summary>A property that follows a tag through a dynamic dialog.</summary>
    public sealed class Dyn { public string Tag; public Table Table; public List<int> Codes; public object Initial; }

    /// <summary>One generated top-level object (prefix Tb_, model objects Tb_M_/Tb_A_/Tb_P_, the clock).</summary>
    public sealed class Gen
    {
        public string Name, Kind, Source, Type, List, Png;   // Kind: status | text | shape | hit | image | clock | simclock
        public int X, Y, W, H;
        public bool Model;
        public int? AlignH;                                   // text: alignment override (status copies with longer values)
        public object Operation;                              // hit: static Operation value
        public readonly Dictionary<string, Dyn> Dyns = new Dictionary<string, Dyn>();
        public readonly List<Link> Links = new List<Link>();
    }

    /// <summary>A design object; its COM handle is looked up only when needed (items may come from the cache).</summary>
    sealed class Item
    {
        public string Name, Type; public int X, Y, W, H; public bool Visible; public Designer D;
        HMIObject o;
        public HMIObject O { get { return o ?? (o = D.Get(Name)); } set { o = value; } }
    }

    /// <summary>Binds the config to the picture (design objects under each button), writes and verifies the generated objects.</summary>
    public sealed partial class ButtonBuilder
    {
        public const string Prefix = "Tb_";
        static readonly string[] TextProps = { "Text", "FontName", "FontSize", "FontBold", "FontItalic", "FontUnderline", "AlignmentLeft", "AlignmentTop" };
        static readonly string[] ShapeProps = { "BackColor", "BorderColor", "BorderBackColor", "BorderWidth", "BorderStyle", "FillStyle", "RoundCornerHeight", "RoundCornerWidth", "Transparency" };
        readonly ButtonConfig c;
        readonly Designer d;
        readonly string stageDir, pic;
        readonly List<string> staged = new List<string>();
        HashSet<string> gracsBefore;
        public readonly List<Gen> Gens = new List<Gen>();
        public readonly List<string> Hide = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Report = new List<string>();

        /// <summary>The picture this builder works on (the main picture holds the model and the clock).</summary>
        public string PictureName { get { return pic; } }

        public ButtonBuilder(ButtonConfig config, Designer designer, string workDir, string picture)
        {
            c = config; d = designer; pic = picture ?? config.Picture;
            stageDir = Path.Combine(workDir, @"button\stage");
            Directory.CreateDirectory(stageDir);
        }

        /// <summary>
        /// Design objects of the picture. Reading them costs ~6 COM calls per object (15 s for C-Unit1), and they only change with the
        /// PDL file: they are cached under work\.state\items by file hash (not when the open document has unsaved edits).
        /// </summary>
        List<Item> Items()
        {
            string file = Path.Combine(d.GraCS, pic), cache = null;
            if (!d.Doc.Modified && File.Exists(file))
            {
                cache = Path.Combine(Backend.Settings.WorkDir, @".state\items\" + StepState.Hash(StepState.CodeVersion("buttons"), StepState.FileHash(file)) + ".json");
                if (File.Exists(cache))
                {
                    try
                    {
                        var rows = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(cache, System.Text.Encoding.UTF8));
                        return rows.Select(r => new Item { Name = (string)r["n"], Type = (string)r["t"], X = Convert.ToInt32(r["x"]), Y = Convert.ToInt32(r["y"]), W = Convert.ToInt32(r["w"]), H = Convert.ToInt32(r["h"]), Visible = Convert.ToBoolean(r["v"]), D = d }).ToList();
                    }
                    catch (Exception) { }   // unreadable cache: read the picture
                }
            }
            var list = new List<Item>();
            var fast = Inspect.FastRows(d.Doc);
            if (fast != null)
                foreach (var r in fast)
                {
                    if (r.Type == "HMIGroup" || r.Name.StartsWith(Prefix, StringComparison.Ordinal) || r.Name.StartsWith(Popups.PopupModel.Prefix, StringComparison.Ordinal)) continue;
                    list.Add(new Item { Name = r.Name, Type = r.Type, X = r.X, Y = r.Y, W = r.W, H = r.H, Visible = r.Visible, D = d });
                }
            else
            foreach (HMIObject o in d.Doc.HMIObjects)
            {
                string name = Convert.ToString(o.ObjectName.value);
                if (o.Type == "HMIGroup" || name.StartsWith(Prefix, StringComparison.Ordinal) || name.StartsWith(Popups.PopupModel.Prefix, StringComparison.Ordinal)) continue;   // own and popup objects are no design objects
                list.Add(new Item { Name = name, Type = o.Type, X = Designer.Int(o, "Left"), Y = Designer.Int(o, "Top"), W = Designer.Int(o, "Width"), H = Designer.Int(o, "Height"), Visible = Convert.ToBoolean(Designer.Value(o, "Visible")), O = o, D = d });
            }
            if (cache != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cache));
                var rows = list.Select(i => new Dictionary<string, object> { { "n", i.Name }, { "t", i.Type }, { "x", i.X }, { "y", i.Y }, { "w", i.W }, { "h", i.H }, { "v", i.Visible } }).ToList();
                File.WriteAllText(cache, new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(rows), new System.Text.UTF8Encoding(false));
            }
            return list;
        }

        /// <summary>An object belongs to a button when its centre lies on the button and it is not bigger than the button (text boxes may stick out a little).</summary>
        static bool Inside(Item i, int[] r)
        {
            double cx = i.X + i.W / 2.0, cy = i.Y + i.H / 2.0;
            return cx >= r[0] && cx <= r[0] + r[2] && cy >= r[1] && cy <= r[1] + r[3] && i.W <= r[2] + 6 && i.H <= r[3] + 6;
        }

        static Dyn D(string tag, Table t, IEnumerable<int> codes, int initial) { return new Dyn { Tag = tag, Table = t, Codes = codes.ToList(), Initial = t.At(initial) }; }

        Gen Copy(string name, Item src, string tag, IEnumerable<int> codes, int initial)
        {
            return new Gen { Name = name, Kind = src.Type == "HMIStaticText" ? "text" : "shape", Source = src.Name, Type = src.Type, X = src.X, Y = src.Y, W = src.W, H = src.H };
        }

        /// <summary>Optional label geometry / alignment of a button (textRect, textAlign).</summary>
        static void Label(Gen tx, BtnSpec b)
        {
            if (b.TextRect != null) { tx.X = b.TextRect[0]; tx.Y = b.TextRect[1]; tx.W = b.TextRect[2]; tx.H = b.TextRect[3]; }
            if (b.TextAlign != null) tx.AlignH = b.TextAlign;
        }

        static Gen Box(string name, string kind, int[] r) { return new Gen { Name = name, Kind = kind, X = r[0], Y = r[1], W = r[2], H = r[3], Model = true }; }

        /// <summary>Read-only: finds the design objects of every button and status of this picture, builds the generated objects (model and clock: main picture).</summary>
        public void Resolve()
        {
            var items = Items();
            bool main = ButtonConfig.Same(pic, c.Picture);
            if (main)
            {
                // ---------- model (drawing order = config order, first = bottom)
                foreach (var m in c.Model)
                {
                    if (m.Image != null) { var x = Box(Prefix + "M_" + m.Image.Id, "image", m.Image.Rect); x.Png = c.AbsPath(m.Image.Png); Gens.Add(x); continue; }
                    if (m.Anim != null)
                    {
                        var a = m.Anim; var x = Box(Prefix + "A_" + a.Id, "status", a.Rect); x.List = a.List;
                        x.Dyns["Index"] = D(c.AnimTag(a.Id), Rules.Frames(a), Enumerable.Range(0, a.Frames), a.Start);
                        if (a.VisAnim != null) { var v = c.Anim(a.VisAnim); x.Dyns["Visible"] = D(c.AnimTag(v.Id), Rules.Visible(a), Enumerable.Range(0, v.Frames), v.Start); }
                        Gens.Add(x);
                        Report.Add("anim " + a.Id + (a.Name != null ? " " + a.Name : "") + ": " + c.ListName(a.List) + " (" + a.Frames + " frames, start " + a.Start + ") at " + string.Join(",", a.Rect) + (a.VisAnim != null ? ", visible while " + a.VisAnim + " is " + a.VisFrom + ".." + a.VisTo : ""));
                        continue;
                    }
                    var p = m.Display; var g = c.GroupOfTag(p.Tag); var y = Box(Prefix + "P_" + p.Id, "status", p.Rect); y.List = p.List;
                    y.Dyns["Index"] = D(p.Tag, Rules.Display(c, p), g.Codes, g.Initial);
                    Gens.Add(y);
                }
                foreach (string h in c.Hide) { if (items.Any(i => i.Name == h)) Hide.Add(h); else Errors.Add("hide: object " + h + " not found"); }
                if (c.StackAbove != null && !items.Any(i => i.Name == c.StackAbove)) Errors.Add("stackAbove: object " + c.StackAbove + " not found");
            }

            // ---------- buttons
            foreach (var g in c.Groups.Where(x => ButtonConfig.Same(c.PictureOf(x), pic)))
                for (int i = 1; i <= g.N; i++)
                {
                    var b = g.Buttons[i - 1];
                    var members = items.Where(m => Inside(m, b.Rect)).ToList();
                    var texts = members.Where(m => m.Type == "HMIStaticText").OrderBy(m => m.Y).ThenBy(m => m.X).ToList();
                    var shapes = members.Where(m => m.Type == "HMIRoundRectangle" || m.Type == "HMIRectangle").ToList();
                    var other = members.Except(texts).Except(shapes).Where(m => m.Type != "HMIGraphicObject" && m.Type != "HMISVGObject").ToList();
                    Report.Add(b.Key + " (" + g.Kind + " " + g.Tag + "): " + string.Join(", ", members.Select(m => m.Name + (m.Type == "HMIStaticText" ? " '" + Designer.Value(m.O, "Text") + "'" : ""))));
                    if (other.Count > 0) Errors.Add(b.Key + ": unexpected objects under the button: " + string.Join(", ", other.Select(m => m.Name + " " + m.Type)));
                    if (texts.Count == 0 || texts.Count > 2) Errors.Add(b.Key + ": expected 1-2 texts under the button, found " + texts.Count);
                    if (texts.Count == 0) continue;
                    Hide.AddRange(members.Select(m => m.Name));
                    Colors3 tc = Rules.TextOf(c, b);
                    if (g.Native)
                    {
                        // the background rectangle changes colour; an outline rectangle (*_Border) is copied unchanged on top of it
                        var backs = shapes.Where(m => !m.Name.EndsWith("_Border", StringComparison.Ordinal)).ToList();
                        var borders = shapes.Where(m => m.Name.EndsWith("_Border", StringComparison.Ordinal)).ToList();
                        if (backs.Count != 1 || borders.Count > 1) { Errors.Add(b.Key + ": a native button needs one rectangle under it (and at most one *_Border outline), found " + (shapes.Count == 0 ? "none" : string.Join(", ", shapes.Select(m => m.Name)))); continue; }
                        var bg = Copy(Prefix + b.Key + "_Bg", backs[0], g.Tag, g.Codes, g.Initial); bg.Dyns["BackColor"] = D(g.Tag, Rules.NativeBack(g, i), g.Codes, g.Initial); Gens.Add(bg);
                        if (borders.Count == 1) Gens.Add(Copy(Prefix + b.Key + "_Bd", borders[0], g.Tag, g.Codes, g.Initial));
                        var tx = Copy(Prefix + b.Key + "_Txt", texts[0], g.Tag, g.Codes, g.Initial); tx.Dyns["ForeColor"] = D(g.Tag, Rules.NativeText(g, i), g.Codes, g.Initial); Label(tx, b); Gens.Add(tx);
                    }
                    else
                    {
                        var s = new Gen { Name = Prefix + b.Key, Kind = "status", Type = "HMIStatusDisplay", List = b.List, X = b.Rect[0], Y = b.Rect[1], W = b.Rect[2], H = b.Rect[3] };
                        s.Dyns["Index"] = D(g.Tag, Rules.Index(g, i), g.Codes, g.Initial);
                        Gens.Add(s);
                        var tx = Copy(Prefix + b.Key + "_Txt", texts[0], g.Tag, g.Codes, g.Initial); tx.Dyns["ForeColor"] = D(g.Tag, Rules.Colour(g, i, tc), g.Codes, g.Initial); Label(tx, b); Gens.Add(tx);
                        if (texts.Count > 1) { var sb = Copy(Prefix + b.Key + "_Sub", texts[1], g.Tag, g.Codes, g.Initial); sb.Dyns["ForeColor"] = D(g.Tag, Rules.Colour(g, i, c.Sub), g.Codes, g.Initial); Gens.Add(sb); }
                    }
                    if (g.Kind == "toggle")
                    {
                        // two click areas on top of each other, each visible in one state: a click writes the other state
                        for (int state = 0; state <= 1; state++)
                        {
                            var th = new Gen { Name = Prefix + b.Key + (state == 0 ? "_Hit" : "_Hit2"), Kind = "hit", Type = "HMIRectangle", X = b.Rect[0], Y = b.Rect[1], W = b.Rect[2], H = b.Rect[3] };
                            th.Dyns["Visible"] = D(g.Tag, Rules.ToggleVisible(state), g.Codes, g.Initial);
                            th.Links.Add(new Link { Event = "OnClick", Constant = (1 - state).ToString(CultureInfo.InvariantCulture), Tag = g.Tag });
                            Gens.Add(th);
                        }
                        continue;
                    }
                    var hit = new Gen { Name = Prefix + b.Key + "_Hit", Kind = "hit", Type = "HMIRectangle", X = b.Rect[0], Y = b.Rect[1], W = b.Rect[2], H = b.Rect[3] };
                    if (Rules.HasOperation(g)) { hit.Dyns["Operation"] = D(g.Tag, Rules.Operation(g, i), g.Codes, g.Initial); hit.Operation = hit.Dyns["Operation"].Initial; }
                    hit.Links.AddRange(Rules.Links(g, b, i));
                    Gens.Add(hit);
                }
            // ---------- statuses
            foreach (var s in c.Statuses.Where(x => ButtonConfig.Same(c.PictureOf(x), pic)))
            {
                var src = items.FirstOrDefault(m => m.Name == s.Source);
                if (src == null) { Errors.Add("status " + s.Id + ": object " + s.Source + " not found in " + pic); continue; }
                if (s.Copy != null) Hide.Add(src.Name);
                string tag; List<int> codes; int initial;
                c.StatusSource(s, out tag, out codes, out initial);
                var x = Copy(Prefix + "Sts_" + s.Id, src, tag, codes, initial);
                if (s.Rect != null) { x.X = s.Rect[0]; x.Y = s.Rect[1]; x.W = s.Rect[2]; x.H = s.Rect[3]; }
                x.AlignH = s.Align;
                foreach (var p in s.Props)
                {
                    var t = Rules.Status(c, s, p);
                    string now = Table.Fmt(Designer.Value(src.O, p.Property));
                    var values = new[] { t.Else }.Concat(t.Bands.Select(bd => bd.Value)).Select(Table.Fmt).ToList();
                    // a copy must start from one of its values (catches wrong objects and colours); step texts in the design are only examples
                    if (s.Copy != null && s.Steps == null && !values.Contains(now)) Errors.Add("status " + s.Id + ": " + src.Name + "." + p.Property + " is '" + now + "' in the picture, none of the status values (" + string.Join(", ", values) + ")");
                    x.Dyns[p.Property] = D(tag, t, codes, initial);
                }
                Gens.Add(x);
                Report.Add("status " + s.Id + ": " + (s.Copy != null ? s.Copy : "new object like " + s.Like + " at " + string.Join(",", s.Rect)) + "." + string.Join("/", s.Props.Select(p => p.Property)) + " follows " + tag);
            }
            int simulated = c.Statuses.Count(s => s.Sim && ButtonConfig.Same(c.PictureOf(s), pic));
            if (simulated > 0)
            {
                var r = c.SimClockRect;
                Gens.Add(new Gen { Name = c.SimClockName, Kind = "simclock", X = r[0], Y = r[1], W = r[2], H = r[3] });
                Report.Add("sim clock " + c.SimClockName + ": every second redraws the " + simulated + " simulated status tag(s) of this picture (" + c.SimTagPrefix + "<status id>, on " + c.SimOn.ToString(CultureInfo.InvariantCulture) + ", hold ~" + c.SimHold.ToString(CultureInfo.InvariantCulture) + " s)");
            }
            if (main && c.NeedsClock) Gens.Add(new Gen { Name = c.ClockName, Kind = "clock", X = c.ClockRect[0], Y = c.ClockRect[1], W = c.ClockRect[2], H = c.ClockRect[3] });
            foreach (var dup in Hide.GroupBy(h => h).Where(h => h.Count() > 1)) Errors.Add(dup.Key + " lies under two buttons / statuses");
            foreach (var x in Gens.Where(x => x.Kind == "status"))
            {
                int pics = x.Dyns["Index"].Table.Bands.Max(b => Convert.ToInt32(b.Value));
                for (int k = 0; k <= pics; k++)
                    if (!File.Exists(Path.Combine(d.GraCS, c.ListPicture(x.List, k)))) Errors.Add(x.Name + ": graphic list picture missing " + c.ListPicture(x.List, k) + " (graphiclist apply --config ..., then project restart-designer)");
            }
        }
        /// <summary>
        /// Everything Write would put into this picture (objects, geometry, dialog tables, direct connections, scripts, embedded images,
        /// hidden design objects, drawing-order anchor), as one string. Equal signature + unchanged PDL since the last good run = nothing to write.
        /// </summary>
        public string Signature()
        {
            var s = new System.Text.StringBuilder();
            s.Append("pic=").Append(pic).Append("|stack=").Append(c.StackAbove).Append("\n");
            foreach (var x in Gens)
            {
                s.Append(x.Name).Append("|").Append(x.Kind).Append("|").Append(x.Source).Append("|").Append(x.Type).Append("|").Append(x.List).Append("|")
                 .Append(x.X).Append(",").Append(x.Y).Append(",").Append(x.W).Append(",").Append(x.H).Append("|").Append(x.Model).Append("|").Append(x.AlignH).Append("|").Append(Table.Fmt(x.Operation));
                if (x.Png != null) s.Append("|png=").Append(StepState.FileHash(x.Png));
                foreach (var kv in x.Dyns.OrderBy(k => k.Key, StringComparer.Ordinal))
                    s.Append("|dyn ").Append(kv.Key).Append(" on ").Append(kv.Value.Tag).Append(": ").Append(kv.Value.Table).Append(" init ").Append(Table.Fmt(kv.Value.Initial));
                foreach (var l in x.Links) s.Append("|link ").Append(l).Append(" tag ").Append(l.Tag);
                if (x.Kind == "clock") s.Append("|vbs ").Append(StepState.Hash(Clock.Vbs(c)));
                if (x.Kind == "simclock") s.Append("|vbs ").Append(StepState.Hash(c.SimVbs(pic)));
                s.Append("\n");
            }
            s.Append("hide=").Append(string.Join(",", Hide.Distinct().OrderBy(h => h, StringComparer.Ordinal)));
            return StepState.Hash(s.ToString());
        }

        public static void CopyLanguageTexts(HMIObject src, HMIObject dst)
        {
            object ls = null, ld = null;
            try { ls = src.GetType().InvokeMember("LDTexts", BindingFlags.GetProperty, null, src, null); ld = dst.GetType().InvokeMember("LDTexts", BindingFlags.GetProperty, null, dst, null); }
            catch (TargetInvocationException) { return; } catch (COMException) { return; } catch (MissingMethodException) { return; }
            var to = ld as HMILanguageTexts;
            if (ls == null || to == null) return;
            foreach (HMILanguageText t in (IEnumerable)ls)
            {
                HMILanguageText u = null;
                try { u = to.ItemByLCID[t.LanguageID]; } catch (COMException) { } catch (ArgumentException) { }
                StepLog.Write("    copy lang " + t.LanguageID + ": '" + t.DisplayName + "'" + (u != null ? " (exists)" : " (add)"));
                if (u != null) u.DisplayName = t.DisplayName; else to.Add(t.LanguageID, t.DisplayName);
            }
        }

        string Stage(string png)
        {
            if (gracsBefore == null) gracsBefore = new HashSet<string>(Directory.GetFiles(d.GraCS).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            string name = "tb_" + Guid.NewGuid().ToString("N").Substring(0, 8) + Path.GetExtension(png).ToLowerInvariant();
            string target = Path.Combine(stageDir, name);
            File.Copy(png, target, true);
            staged.Add(name);
            return target;
        }

        /// <summary>The Designer imports every PictureName source into GraCS; the picture embeds the data, so drop those copies after saving.</summary>
        public int Cleanup()
        {
            int n = 0;
            foreach (string s in staged)
            {
                string copy = Path.Combine(d.GraCS, s);
                if ((gracsBefore == null || !gracsBefore.Contains(s)) && File.Exists(copy)) { try { File.Delete(copy); n++; } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                try { File.Delete(Path.Combine(stageDir, s)); } catch (IOException) { }
            }
            return n;
        }

        HMIObject Create(Gen x)
        {
            switch (x.Kind)
            {
                case "status":
                {
                    HMIObject o = d.Add("HMIStatusDisplay", x.Name, x.X, x.Y, x.W, x.H);
                    Designer.Set(o, "GraphicList", c.ListName(x.List));
                    Designer.Set(o, "BasePicture", c.ListPicture(x.List, 0));
                    Designer.Set(o, "BasePicReferenced", true);
                    Designer.Set(o, "Index", x.Dyns["Index"].Initial);
                    Designer.TrySet(o, "BorderWidth", 0); Designer.TrySet(o, "GlobalShadow", false); Designer.TrySet(o, "GlobalColorScheme", false);
                    Dyn v; if (x.Dyns.TryGetValue("Visible", out v)) Designer.Set(o, "Visible", v.Initial);
                    return o;
                }
                case "image":
                {
                    HMIObject o = d.Add("HMIGraphicObject", x.Name, x.X, x.Y, x.W, x.H);
                    Designer.Set(o, "FillStyle", 65536); Designer.Set(o, "BorderWidth", 0); Designer.TrySet(o, "KeepAspectRatio", false);
                    Designer.TrySet(o, "GlobalShadow", false); Designer.TrySet(o, "GlobalColorScheme", false);
                    Designer.Set(o, "PicReferenced", false);
                    Designer.Set(o, "PictureName", Stage(x.Png));
                    return o;
                }
                case "text":
                {
                    HMIObject src = d.Get(x.Source);
                    StepLog.Write("  add HMIStaticText");
                    HMIObject o = d.Add("HMIStaticText", x.Name, x.X, x.Y, x.W, x.H);
                    foreach (string p in TextProps) { StepLog.Write("  copy " + p); Designer.TrySet(o, p, Designer.Value(src, p)); }
                    if (x.AlignH != null) Designer.TrySet(o, "AlignmentLeft", x.AlignH.Value);
                    StepLog.Write("  copy language texts");
                    CopyLanguageTexts(src, o);
                    StepLog.Write("  static props");
                    foreach (var kv in new Dictionary<string, object> { { "BorderWidth", 0 }, { "FillStyle", 65536 }, { "GlobalShadow", false }, { "GlobalColorScheme", false }, { "Transparency", 0 }, { "ForeColor", Designer.Value(src, "ForeColor") } })
                        Designer.TrySet(o, kv.Key, kv.Value);
                    foreach (var kv in x.Dyns) { StepLog.Write("  initial " + kv.Key + " = " + Table.Fmt(kv.Value.Initial)); Designer.Set(o, kv.Key, kv.Value.Initial); }
                    if (x.Dyns.ContainsKey("Text")) { StepLog.Write("  all languages"); var t = d.Find(x.Name); SetAllLanguages(t, Convert.ToString(x.Dyns["Text"].Initial, CultureInfo.InvariantCulture)); }
                    return o;
                }
                case "shape":
                {
                    HMIObject src = d.Get(x.Source);
                    HMIObject o = d.Add(x.Type, x.Name, x.X, x.Y, x.W, x.H);
                    foreach (string p in ShapeProps) { object v; try { v = Designer.Value(src, p); } catch (MissingMemberException) { continue; } Designer.TrySet(o, p, v); }
                    Designer.TrySet(o, "GlobalShadow", false); Designer.TrySet(o, "GlobalColorScheme", false);
                    foreach (var kv in x.Dyns) Designer.Set(o, kv.Key, kv.Value.Initial);
                    return o;
                }
                case "hit":
                {
                    HMIObject o = d.Add("HMIRectangle", x.Name, x.X, x.Y, x.W, x.H);
                    Designer.TrySet(o, "BorderWidth", 0); Designer.TrySet(o, "BackColor", 16777215); Designer.TrySet(o, "GlobalColorScheme", false); Designer.TrySet(o, "GlobalShadow", false);
                    Designer.Set(o, "Transparency", 100);
                    if (x.Operation != null) Designer.Set(o, "Operation", x.Operation);
                    Dyn hv; if (x.Dyns.TryGetValue("Visible", out hv)) Designer.Set(o, "Visible", hv.Initial);
                    return o;
                }
                case "clock":
                {
                    HMIObject o = d.Add("HMIStaticText", x.Name, x.X, x.Y, x.W, x.H);
                    Designer.TrySet(o, "Text", ""); Designer.TrySet(o, "BorderWidth", 0); Designer.TrySet(o, "FillStyle", 65536); Designer.TrySet(o, "GlobalShadow", false);
                    Designer.CyclicDynamic(o, "Text", Clock.Vbs(c), HMICycleType.hmiCycleType_250ms);
                    return o;
                }
                case "simclock":
                {
                    HMIObject o = d.Add("HMIStaticText", x.Name, x.X, x.Y, x.W, x.H);
                    Designer.TrySet(o, "Text", ""); Designer.TrySet(o, "BorderWidth", 0); Designer.TrySet(o, "FillStyle", 65536); Designer.TrySet(o, "GlobalShadow", false);
                    Designer.CyclicDynamic(o, "Text", c.SimVbs(pic), HMICycleType.hmiCycleType_1s);
                    return o;
                }
            }
            throw new InvalidOperationException("cannot create " + x.Kind);
        }

        /// <summary>
        /// The static Text of a status text in every configured language (a text dynamic replaces it at Runtime anyway).
        /// The languages are read first and written afterwards, and only where the text differs: changing a language text while
        /// enumerating that same collection made the Graphics Designer crash (access violation, 2026-12-16).
        /// </summary>
        static void SetAllLanguages(HMIObject o, string text)
        {
            object ld = null;
            try { ld = o.GetType().InvokeMember("LDTexts", BindingFlags.GetProperty, null, o, null); } catch (TargetInvocationException) { return; } catch (COMException) { return; }
            var texts = ld as HMILanguageTexts;
            if (texts == null) return;
            var current = new List<KeyValuePair<int, string>>();
            foreach (HMILanguageText t in (IEnumerable)texts) current.Add(new KeyValuePair<int, string>(t.LanguageID, t.DisplayName));
            foreach (var kv in current)
            {
                StepLog.Write("    lang " + kv.Key + ": '" + kv.Value + "' -> '" + text + "'" + (kv.Value == text ? " (unchanged)" : ""));
                if (kv.Value == text) continue;
                texts.ItemByLCID[kv.Key].DisplayName = text;
            }
        }

        /// <summary>
        /// Appended to the UserData of every design object this module hides (figma2pdl's "figma:&lt;id&gt;" stays in front of it). A later apply
        /// shows the marked objects that are no longer replaced by a button or status again (e.g. a status removed from the config).
        /// </summary>
        public const string HiddenMark = "#tb-hidden";

        static string UserData(HMIObject o) { try { return Convert.ToString(o.Properties["UserData"].value) ?? ""; } catch (Exception) { return ""; } }

        /// <summary>Marked design objects that the current model no longer hides (still hidden: an earlier apply hid them).</summary>
        List<HMIObject> Stale(HashSet<string> hide)
        {
            var r = new List<HMIObject>();
            foreach (HMIObject o in d.Doc.HMIObjects)
            {
                string n = Convert.ToString(o.ObjectName.value);
                if (!hide.Contains(n) && UserData(o).Contains(HiddenMark)) r.Add(o);
            }
            return r;
        }

        /// <summary>Hide the design objects of the model (marked), show again the ones an earlier apply hid but the model no longer replaces.</summary>
        void HideDesign()
        {
            var hide = new HashSet<string>(Hide, StringComparer.Ordinal);
            var stale = Stale(hide);
            foreach (HMIObject o in stale)
            {
                Designer.Set(o, "Visible", true);
                Designer.Set(o, "UserData", UserData(o).Replace(" " + HiddenMark, "").Replace(HiddenMark, ""));
            }
            if (stale.Count > 0) Console.WriteLine("  showed " + stale.Count + " design object(s) again that no button / status replaces any more: " + string.Join(", ", stale.Select(o => Convert.ToString(o.ObjectName.value))));
            foreach (string h in hide)
            {
                HMIObject o = d.Get(h);
                Designer.Set(o, "Visible", false);
                string u = UserData(o);
                if (!u.Contains(HiddenMark)) Designer.Set(o, "UserData", u.Length > 0 ? u + " " + HiddenMark : HiddenMark);
            }
        }

        public int RemoveGenerated()
        {
            var fastRows = Inspect.FastRows(d.Doc);
            if (fastRows != null)
            {
                var del = fastRows.Where(r => r.Name.StartsWith(Prefix, StringComparison.Ordinal) || r.Name == c.ClockName).Select(r => r.Name).ToList();
                if (del.Count == 0) return 0;
                var rm = new OpList();
                foreach (string n in del) rm.Delete(n);
                if (!rm.Run(d.App, d.Doc)) throw new InvalidOperationException("removing the objects of an earlier run: " + VbaHost.LastError);
                return del.Count;
            }
            var names = new List<string>();
            foreach (HMIObject o in d.Doc.HMIObjects) { string n = Convert.ToString(o.ObjectName.value); if (n.StartsWith(Prefix, StringComparison.Ordinal) || n == c.ClockName) names.Add(n); }
            return names.Count(n => d.Delete(n));
        }

        List<string> Order()
        {
            var rows = Inspect.FastRows(d.Doc);
            if (rows != null) return rows.Select(r => r.Name).ToList();
            var z = new List<string>();
            foreach (HMIObject o in d.Doc.HMIObjects) z.Add(Convert.ToString(o.ObjectName.value));
            return z;
        }

        /// <summary>Model objects go directly above StackAbove, in config order (SendToBack, then one level up per object below the anchor).</summary>
        void Stack(List<Gen> model)
        {
            if (c.StackAbove == null || model.Count == 0) return;
            foreach (HMIView v in d.Doc.Views) { v.Activate(); break; }
            int below = Order().IndexOf(c.StackAbove) + 1;            // objects at or below the anchor
            for (int k = model.Count - 1; k >= 0; k--)
            {
                HMIObject o = d.Get(model[k].Name);
                d.Doc.Selection.DeselectAll();
                o.Selected = true;
                d.Doc.Selection.SendToBack();
                if (Order().IndexOf(model[k].Name) != 0) throw new InvalidOperationException("draw order of " + model[k].Name + " did not change: activate " + c.Picture + " in the Graphics Designer");
                for (int s = 0; s < below; s++) d.Doc.Selection.ForwardOneLevel();
            }
            d.Doc.Selection.DeselectAll();
            Console.WriteLine("  stacked " + model.Count + " model object(s) directly above " + c.StackAbove);
        }

        public void Write()
        {
            if (VbaHost.Enabled && WriteInDesigner()) return;   // false: the helper is not available, the COM way below
            var model = new List<Gen>();
            foreach (var x in Gens)
            {
                string step = "create";
                try
                {
                    StepLog.Write("create " + x.Name + " (" + x.Kind + ")");
                    HMIObject o; using (Prof.Scope("button write: Create " + x.Kind)) o = Create(x);
                    using (Prof.Scope("button write: dynamic dialogs")) foreach (var kv in x.Dyns) { step = "dynamic dialog " + kv.Key + " on " + kv.Value.Tag; StepLog.Write("  " + step); Kit.Dialog(o, kv.Key, kv.Value.Tag, kv.Value.Table); }
                    if (x.Kind == "hit" || x.Links.Count > 0)
                    {
                        step = "clear click events";
                        using (Prof.Scope("button write: direct connections")) {
                        foreach (string ev in Kit.ClickEvents) Kit.Clear(Kit.Event(o, ev));
                        foreach (var l in x.Links) { step = "direct connection " + l; Kit.Connect(Kit.Event(o, l.Event), l, l.Tag); } }
                    }
                }
                catch (Exception ex)
                {
                    while (ex.InnerException != null) ex = ex.InnerException;
                    throw new InvalidOperationException(x.Name + " (" + x.Kind + "): " + step + ": " + ex.GetType().Name + ": " + ex.Message);
                }
                if (x.Model) model.Add(x);
            }
            try { using (Prof.Scope("button write: Stack (draw order)")) Stack(model); }
            catch (Exception ex)
            {
                while (ex.InnerException != null) ex = ex.InnerException;
                throw new InvalidOperationException("drawing order above " + c.StackAbove + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            using (Prof.Scope("button write: HideDesign")) HideDesign();
            int pop; using (Prof.Scope("button write: KeepOnTop")) pop = Popups.PopupModel.KeepOnTop(d.Doc);   // popup triggers and the dim stay above the new objects
            if (pop > 0) Console.WriteLine("  kept " + pop + " popup object(s) on top");
        }

        /// <summary>Read-only: generated objects, dialogs, direct connections, clock and drawing order equal the model; design objects hidden.</summary>
        public List<string> Verify(Dictionary<string, object> data)
        {
            if (VbaHost.Enabled) { var fast = VerifyFast(data); if (fast != null) return fast; }   // null: no helper, the COM way below
            return VerifyCom(data);
        }

        /// <summary>The same checks object by object through COM (the reference, and the way when the VBA helper is not available).</summary>
        List<string> VerifyCom(Dictionary<string, object> data)
        {
            var bad = new List<string>();
            int links = 0, dialogs = 0;
            foreach (var x in Gens)
            {
                HMIObject o = d.Find(x.Name);
                if (o == null) { bad.Add(x.Name + " missing (button apply)"); continue; }
                int[] r = { Designer.Int(o, "Left"), Designer.Int(o, "Top"), Designer.Int(o, "Width"), Designer.Int(o, "Height") };
                if (r[0] != x.X || r[1] != x.Y || r[2] != x.W || r[3] != x.H) bad.Add(x.Name + " at " + string.Join(",", r) + ", expected " + x.X + "," + x.Y + "," + x.W + "," + x.H);
                if (!x.Dyns.ContainsKey("Visible") && !Convert.ToBoolean(Designer.Value(o, "Visible"))) bad.Add(x.Name + " is hidden");
                if (x.Kind == "status" && Convert.ToString(Designer.Value(o, "GraphicList")) != c.ListName(x.List)) bad.Add(x.Name + " graphic list " + Designer.Value(o, "GraphicList"));
                if (x.Kind == "image" && Convert.ToBoolean(Designer.Value(o, "PicReferenced"))) bad.Add(x.Name + " picture is referenced, expected embedded");
                if (x.Kind == "text" && !x.Dyns.ContainsKey("Text") && Convert.ToString(Designer.Value(o, "Text")) != Convert.ToString(Designer.Value(d.Get(x.Source), "Text"))) bad.Add(x.Name + " text differs from " + x.Source);
                if (x.Kind == "hit" && Convert.ToInt32(Designer.Value(o, "Transparency")) != 100) bad.Add(x.Name + " is not transparent");
                if (x.Kind == "clock") { string e = CheckClock(o); if (e != null) bad.Add(x.Name + ": " + e); }
                if (x.Kind == "simclock") { string e = CheckScript(o, c.SimVbs(pic), HMICycleType.hmiCycleType_1s); if (e != null) bad.Add(x.Name + ": " + e); }
                foreach (var kv in x.Dyns) { dialogs++; string e = Kit.CheckDialog(o, kv.Key, kv.Value.Tag, kv.Value.Table, kv.Value.Codes); if (e != null) bad.Add(x.Name + "." + e); }
                foreach (string ev in (x.Kind == "hit" || x.Links.Count > 0) ? Kit.ClickEvents : new string[0])
                {
                    var l = x.Links.FirstOrDefault(k => k.Event == ev);
                    HMIEvent e = Kit.Event(o, ev);
                    if (l == null) { int n = Kit.Actions(e).Count; if (n > 0) bad.Add(x.Name + "." + ev + ": " + n + " unexpected action(s)"); continue; }
                    links++;
                    string err = Kit.CheckConnection(e, l, l.Tag);
                    if (err != null) bad.Add(x.Name + "." + err);
                }
            }
            foreach (string h in Hide) { HMIObject o = d.Find(h); if (o != null && Convert.ToBoolean(Designer.Value(o, "Visible"))) bad.Add(h + " (design object) still visible"); }
            foreach (HMIObject o in Stale(new HashSet<string>(Hide, StringComparer.Ordinal)))
                if (!Convert.ToBoolean(Designer.Value(o, "Visible"))) bad.Add(Convert.ToString(o.ObjectName.value) + " (design object) hidden by an earlier apply, no longer replaced: run button apply");
            if (c.StackAbove != null && ButtonConfig.Same(pic, c.Picture))
            {
                var z = Order(); int at = z.IndexOf(c.StackAbove);
                var model = Gens.Where(x => x.Model).Select(x => x.Name).ToList();
                var got = model.Select(n => z.IndexOf(n)).ToList();
                var want = Enumerable.Range(at + 1, model.Count).ToList();
                if (!got.SequenceEqual(want)) bad.Add("drawing order: model objects at " + string.Join(",", got) + ", expected " + string.Join(",", want) + " (directly above " + c.StackAbove + " at " + at + ")");
            }
            data["generated_objects"] = Gens.Count; data["direct_connections"] = links; data["dynamic_dialogs"] = dialogs; data["hidden_design_objects"] = Hide.Distinct().Count();
            data["model_objects"] = Gens.Count(x => x.Model);
            return bad;
        }

        /// <summary>Text dynamic of a generated clock: compiled, equal to the generated script, standard cycle.</summary>
        static string CheckScript(HMIObject o, string body, HMICycleType cycle)
        {
            object dyn = null;
            try { dyn = Designer.Prop(o, "Text").Dynamic; } catch (COMException) { }
            var si = dyn as IHMIScriptInfo;
            if (si == null) return "Text has no VBS dynamic";
            if (!si.Compiled) return "script does not compile";
            string proto = si.Prototype ?? "";
            int i = proto.IndexOf("Function ", StringComparison.OrdinalIgnoreCase);
            string fn = i < 0 ? "" : proto.Substring(i + 9).Split('(')[0].Trim();
            Func<string, string> norm = s => (s ?? "").Replace("\r", "").Trim();
            if (norm(si.SourceCode) != norm(body.Replace("$RESULT", fn))) return "script differs from the config (button apply)";
            if (si.Trigger.Type != HMITriggerType.hmiTriggerTypeStandardCycle || si.Trigger.CycleType != cycle) return "trigger is " + si.Trigger.Type + " " + si.Trigger.CycleType + ", expected standard cycle " + cycle;
            return null;
        }

        string CheckClock(HMIObject o)
        {
            object dyn = null;
            try { dyn = Designer.Prop(o, "Text").Dynamic; } catch (COMException) { }
            var si = dyn as IHMIScriptInfo;
            if (si == null) return "Text has no VBS dynamic";
            if (!si.Compiled) return "clock script does not compile";
            string proto = si.Prototype ?? "";
            int i = proto.IndexOf("Function ", StringComparison.OrdinalIgnoreCase);
            string fn = i < 0 ? "" : proto.Substring(i + 9).Split('(')[0].Trim();
            Func<string, string> norm = s => (s ?? "").Replace("\r", "").Trim();
            if (norm(si.SourceCode) != norm(Clock.Vbs(c).Replace("$RESULT", fn))) return "clock script differs from the configured programs (button apply)";
            var trig = si.Trigger;
            if (trig.Type != HMITriggerType.hmiTriggerTypeStandardCycle || trig.CycleType != HMICycleType.hmiCycleType_250ms) return "clock trigger is " + trig.Type + " " + trig.CycleType + ", expected standard cycle 250 ms";
            return null;
        }

        // ---------- tags
        static IO.ImportConfig TagConfig(ButtonConfig c, IO.FieldSpec f)
        {
            var s = Backend.Settings;
            var cfg = new IO.ImportConfig { ProjectDir = s.ProjectDir, Dsn = s.Dsn, SqlInstance = s.SqlInstance, TagGroup = c.TagGroup };
            cfg.Fields.Add(f);
            return cfg;
        }

        public static List<IO.FieldSpec> Fields(ButtonConfig c)
        {
            var f = new List<IO.FieldSpec>();
            foreach (var g in c.Groups)
            {
                f.Add(new IO.FieldSpec { Tag = g.Tag, Start = g.Initial, Format = "99", Comment = "按钮状态 " + g.Name + "（" + g.Kind + "，button apply 生成）" });
                if (g.Programs) f.Add(new IO.FieldSpec { Tag = g.StepTag, Start = 0, Format = "9999", Comment = "按钮程序步骤 " + g.Name + "：运行编号*100 + 步骤（序列时钟写）" });
            }
            foreach (var a in c.Anims) f.Add(new IO.FieldSpec { Tag = c.AnimTag(a.Id), Start = a.Start, Format = "99", Comment = "动画位置 " + (a.Name ?? a.Id) + "：帧号 0.." + (a.Frames - 1) + "（序列时钟写）" });
            foreach (var s in c.Statuses.Where(x => x.Sim)) f.Add(new IO.FieldSpec { Tag = c.SimTag(s), Start = 0, Format = "9", Comment = "模拟状态点 " + s.Id + "（随机 0/1，" + c.SimClockName + " 每秒写；以后换成 PLC 变量）" });
            if (c.MotionTag != null) f.Add(new IO.FieldSpec { Tag = c.MotionTag, Start = 0, Format = "999", Comment = "动作编码（序列时钟写）：动画序号*100 + 移入的帧号，下降再加 50；0 = 静止。阀门指示点跟随它" });
            return f;
        }

        public static void EnsureTags(ButtonConfig c)
        {
            foreach (var f in Fields(c))
                using (var tags = new IO.Tags(TagConfig(c, f)))
                {
                    if (tags.Exists(f.Tag)) { if (tags.EnsureStartValue(f)) Console.WriteLine("  " + f.Tag + ": start value " + f.Start + " now applied at Runtime start"); continue; }
                    tags.Create(f, tags.EnsureGroup());
                    Console.WriteLine("  created internal tag " + f.Tag + " (group " + c.TagGroup + ", start " + f.Start + ")");
                }
        }

        public static List<string> CheckTags(ButtonConfig c)
        {
            var bad = new List<string>();
            foreach (var f in Fields(c))
                using (var tags = new IO.Tags(TagConfig(c, f)))
                {
                    int? id = tags.GroupId();
                    if (id == null) { bad.Add("tag group " + c.TagGroup + " missing"); break; }
                    bad.AddRange(tags.Check(f, id.Value));
                }
            return bad;
        }
    }
}
