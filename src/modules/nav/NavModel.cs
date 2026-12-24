using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>Piecewise constant function of the state tag: inclusive integer bands -> value, Else elsewhere (a WinCC dynamic dialog table).</summary>
    public sealed class Table
    {
        public sealed class Band { public int Lo, Hi; public object Value; }
        public object Else;
        public readonly List<Band> Bands = new List<Band>();

        public Table(object otherwise) { Else = otherwise; }
        public Table Add(int lo, int hi, object value) { Bands.Add(new Band { Lo = lo, Hi = hi, Value = value }); Bands.Sort((a, b) => a.Lo.CompareTo(b.Lo)); return this; }

        public object At(double v)
        {
            foreach (var b in Bands) if (v > b.Lo - 0.5 && v <= b.Hi + 0.5) return b.Value;
            return Else;
        }

        /// <summary>Rows "up to RangeTo -> value" in ascending order; together with Else they reproduce At(). Every band gets an explicit lower row.</summary>
        public List<KeyValuePair<double, object>> Rows()
        {
            var rows = new List<KeyValuePair<double, object>>();
            double upper = double.NegativeInfinity;
            foreach (var b in Bands)
            {
                if (b.Lo - 0.5 > upper) rows.Add(new KeyValuePair<double, object>(b.Lo - 0.5, Else));
                rows.Add(new KeyValuePair<double, object>(b.Hi + 0.5, b.Value));
                upper = b.Hi + 0.5;
            }
            return rows;
        }

        /// <summary>Values worth probing when comparing with a table read back from WinCC.</summary>
        public IEnumerable<double> Probes()
        {
            yield return 0;
            foreach (var b in Bands) { yield return b.Lo - 1; yield return b.Lo; yield return b.Hi; yield return b.Hi + 1; }
        }

        public static string Fmt(object v)
        {
            if (v == null) return "null";
            if (v is bool) return (bool)v ? "True" : "False";
            if (v is string) return (string)v;
            double d;
            if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d.ToString("R", CultureInfo.InvariantCulture);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public override string ToString()
        {
            return string.Join("; ", Bands.Select(b => (b.Lo == b.Hi ? b.Lo.ToString(CultureInfo.InvariantCulture) : b.Lo + ".." + b.Hi) + "=>" + Fmt(b.Value))) + "; else=>" + Fmt(Else);
        }
    }

    /// <summary>Direct connection: constant -> PictureName of a picture window (Window) or -> a tag (Tag, or the caller's default tag when null).</summary>
    public sealed class Link
    {
        public string Event, Constant, Window, Tag;
        public bool ToTag { get { return Window == null; } }
        public override string ToString() { return Event + ": \"" + Constant + "\" -> " + (ToTag ? Tag ?? "tag" : Window + ".PictureName"); }
    }

    public sealed class Obj
    {
        public string Name, Kind;           // image | rect | text | status | picwin | hit | existing
        public int X, Y, W, H;               // frame coordinates
        public readonly Dictionary<string, object> Props = new Dictionary<string, object>();   // static values
        public readonly Dictionary<string, Table> Dyns = new Dictionary<string, Table>();      // property -> dynamic dialog on the state tag
        public readonly List<Link> Links = new List<Link>();
        public string Tag;                   // tag of the dialogs (null: the state tag)
        public int[] ImageSource;            // kind image: crop of the background image, screen rect
        public string List, Picture;         // status: graphic list (without prefix); picwin: default picture
        public int OverTab;                  // hit in Start created over Nav_TabBg_<tab> when missing
    }

    public sealed class Pic
    {
        public string Name, Role, Station, L2, Window;   // Window: the picture window inside (null for leaves)
        public int W, H;
        public bool Existing;                  // Start is changed in place, the others are generated whole
        public string OpenCode;                // OnOpen: constant -> state tag (null: none)
        public readonly List<Obj> Objects = new List<Obj>();
        public Obj Find(string name) { return Objects.FirstOrDefault(o => o.Name == name); }
        public Obj WindowObj { get { return Window == null ? null : Find(Window); } }
    }

    /// <summary>The whole framework compiled from nav.json: every picture, object, direct connection and dialog table.</summary>
    public sealed class NavModel
    {
        public const string Frame2 = "Nav_Frame2", Frame3 = "Nav_Frame3", Content = "Nav_Content";
        public NavConfig C;
        public Pic Main, EmptyL3, EmptyContent;
        public readonly List<Pic> Frames2 = new List<Pic>(), Frames3 = new List<Pic>();
        /// <summary>Content pages that carry jump areas (changed in place; not part of All: they are pages, not framework pictures).</summary>
        public readonly List<Pic> JumpPics = new List<Pic>();
        public IEnumerable<Pic> All { get { return new[] { Main }.Concat(Frames2).Concat(Frames3).Concat(new[] { EmptyL3, EmptyContent }); } }
        public IEnumerable<Pic> Generated { get { return All.Where(p => !p.Existing); } }
        public Pic Get(string name) { return All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)); }

        static string Str(int v) { return v.ToString(CultureInfo.InvariantCulture); }

        static Obj O(Pic p, string kind, string name, int[] abs, int[] origin)
        {
            var o = new Obj { Kind = kind, Name = name, X = abs[0] - origin[0], Y = abs[1] - origin[1], W = abs[2], H = abs[3] };
            p.Objects.Add(o);
            return o;
        }

        static int[] Intersect(int[] a, int[] b)
        {
            int x0 = Math.Max(a[0], b[0]), y0 = Math.Max(a[1], b[1]), x1 = Math.Min(a[0] + a[2], b[0] + b[2]), y1 = Math.Min(a[1] + a[3], b[1] + b[3]);
            return x1 > x0 && y1 > y0 ? new[] { x0, y0, x1 - x0, y1 - y0 } : null;
        }

        void Background(Pic p, int[] frame)
        {
            int[] cut = Intersect(C.BackgroundRect, frame);
            if (cut == null) return;
            O(p, "image", "Nav_Bg", cut, frame).ImageSource = cut;
        }

        Obj Text(Pic p, string name, int[] abs, int[] origin, string text, TextStyle st, int color)
        {
            var o = O(p, "text", name, abs, origin);
            o.Props["Text"] = text; o.Props["FontName"] = st.Font; o.Props["FontSize"] = st.Size; o.Props["FontBold"] = false;
            o.Props["AlignmentLeft"] = st.AlignH; o.Props["AlignmentTop"] = st.AlignV; o.Props["ForeColor"] = color;
            return o;
        }

        static int[] R(int x, int y, int w, int h) { return new[] { x, y, w, h }; }

        public const string DimName = "Nav_Dim";

        /// <summary>Popup overlay: the last (top-most) object of the picture, covering it whole, visible in the dim ranges of the popup tag.</summary>
        void AddDim(Pic p)
        {
            if (C.Dim == null) return;
            var o = new Obj { Kind = "rect", Name = DimName, X = 0, Y = 0, W = p.W, H = p.H, Tag = C.Dim.Tag };
            o.Props["BackColor"] = C.Dim.Color; o.Props["Transparency"] = C.Dim.Transparency; o.Props["Visible"] = false;
            var t = new Table(false);
            foreach (var r in C.Dim.Ranges) t.Add(r[0], r[1], true);
            o.Dyns["Visible"] = t;
            p.Objects.Add(o);
        }

        /// <summary>Values the overlay tag can take (for dialog probes).</summary>
        public IEnumerable<int> OverlayCodes { get { int max = C.Dim == null ? 0 : C.Dim.Ranges.Max(r => r[1]); return Enumerable.Range(0, max + 2); } }

        public static NavModel Build(NavConfig c)
        {
            var m = new NavModel { C = c };
            int[] screen = R(0, 0, c.ScreenW, c.ScreenH), w2 = c.L2Window, w3 = c.L3Window, wc = c.ContentWindow;
            string tagSuffix = c.EmptySuffix;

            // ---------- level 1: Start (changed in place)
            var main = m.Main = new Pic { Name = c.Framework, Role = "level 1 (station tabs)", Existing = true, Window = Frame2, W = c.ScreenW, H = c.ScreenH };
            var initial = c.St(c.Initial);
            var pw2 = O(main, "picwin", Frame2, w2, screen); pw2.Picture = initial.Frame;
            for (int t = 1; t <= c.TabCount; t++)
            {
                var s = c.Stations.FirstOrDefault(x => x.TabNo == t);
                var bg = new Obj { Kind = "existing", Name = "Nav_TabBg_" + t.ToString("00", CultureInfo.InvariantCulture) };
                var tx = new Obj { Kind = "existing", Name = "Nav_TabTxt_" + t.ToString("00", CultureInfo.InvariantCulture) };
                bool on = s == initial;
                bg.Props["BackColor"] = c.Color(on ? "tabBgOn" : "tabBgOff"); tx.Props["ForeColor"] = c.Color(on ? "tabTextOn" : "tabTextOff");
                if (s != null)
                {
                    bg.Dyns["BackColor"] = new Table(c.Color("tabBgOff")).Add(t * 10000, t * 10000 + 9999, c.Color("tabBgOn"));
                    tx.Dyns["ForeColor"] = new Table(c.Color("tabTextOff")).Add(t * 10000, t * 10000 + 9999, c.Color("tabTextOn"));
                }
                main.Objects.Add(bg); main.Objects.Add(tx);
            }
            foreach (var s in c.Stations)
            {
                var hit = new Obj { Kind = "hit", Name = s.Hit, OverTab = s.TabNo };
                hit.Links.Add(new Link { Event = "OnClick", Constant = s.Frame, Window = Frame2 });
                main.Objects.Add(hit);
            }

            // ---------- level 2: one frame per station
            foreach (var s in c.Stations)
            {
                var p = new Pic { Name = s.Frame, Role = "level 2 " + s.Id + " " + s.Name, Station = s.Id, Window = Frame3, W = w2[2], H = w2[3], OpenCode = Str(c.DefaultCode(s)) };
                m.Background(p, w2);
                var labels = new List<Obj>(); var hits = new List<Obj>();
                for (int i = 0; i < s.L2.Count; i++)
                {
                    var x = c.Item2(s.L2[i]);
                    int ax = c.L2First[0] + i * c.L2Pitch, ay = c.L2First[1];
                    int lo = NavConfig.Code(s, x, null);
                    bool on = x.Id == s.Default;
                    var sd = O(p, "status", "Nav2_" + x.Id, R(ax, ay, c.L2Size[0], c.L2Size[1]), w2);
                    sd.List = x.List; sd.Props["Index"] = on ? 1 : 0;
                    sd.Dyns["Index"] = new Table(0).Add(lo, lo + 99, 1);
                    var lb = m.Text(p, "Nav2_" + x.Id + "_Txt", R(ax + c.L2Label[0], ay + c.L2Label[1], c.L2Label[2], c.L2Label[3]), w2, x.Name, c.L2Text, c.Color(on ? "l2TextOn" : "l2TextOff"));
                    lb.Dyns["ForeColor"] = new Table(c.Color("l2TextOff")).Add(lo, lo + 99, c.Color("l2TextOn"));
                    var hit = new Obj { Kind = "hit", Name = "Nav_Hit_L2_" + x.Id, X = ax - w2[0], Y = ay - w2[1], W = c.L2Size[0], H = c.L2Size[1] };
                    var side = c.Side(s.Id, x.Id);
                    if (side == null) hit.Links.Add(new Link { Event = "OnLButtonUp", Constant = Str(lo) });   // the shared empty frame cannot tell which item it stands for
                    hit.Links.Add(new Link { Event = "OnClick", Constant = side != null ? side.Frame : c.EmptyL3, Window = Frame3 });
                    hits.Add(hit);
                }
                int lineX = c.L2First[0] + s.L2.Count * c.L2Pitch;
                if (c.L2LineTo - lineX >= 2)
                {
                    var line = O(p, "rect", "Nav2_Line", R(lineX, c.L2LineY, c.L2LineTo - lineX, c.L2LineH), w2);
                    line.Props["BackColor"] = c.Color("line");
                }
                p.Objects.AddRange(hits);                                    // click areas above icons and labels
                var def = c.Side(s.Id, s.Default);
                O(p, "picwin", Frame3, w3, w2).Picture = def != null ? def.Frame : c.EmptyL3;
                m.Frames2.Add(p);
            }

            // ---------- level 3: one frame per station + level-2 item with a sidebar
            foreach (var b in c.Sidebars)
            {
                var s = c.St(b.Station); var x = c.Item2(b.L2);
                var p = new Pic { Name = b.Frame, Role = "level 3 " + s.Id + "/" + x.Id + " " + s.Name + " " + x.Name, Station = s.Id, L2 = x.Id, Window = Content, W = w3[2], H = w3[3], OpenCode = Str(c.Code(s.Id, x.Id, b.Default)) };
                m.Background(p, w3);
                O(p, "rect", "Nav3_Divider", c.Divider, w3).Props["BackColor"] = c.Color("divider");
                foreach (var dc in b.Decors) O(p, "rect", dc.Name, dc.Rect, w3).Props["BackColor"] = dc.Color;
                var hits = new List<Obj>();
                for (int j = 0; j < b.Items.Count; j++)
                {
                    var z = c.Item3(b.Items[j]);
                    int ax = c.L3First[0], ay = c.L3First[1] + j * c.L3Pitch, code = NavConfig.Code(s, x, z);
                    var sd = O(p, "status", "Nav3_" + z.Id, R(ax, ay, c.L3Size[0], c.L3Size[1]), w3);
                    sd.List = z.List; sd.Props["Index"] = z.Id == b.Default ? 1 : 0;
                    sd.Dyns["Index"] = new Table(0).Add(code, code, 1);
                    m.Text(p, "Nav3_" + z.Id + "_Txt", R(ax + c.L3Label[0], ay + c.L3Label[1], c.L3Label[2], c.L3Label[3]), w3, z.Label, c.L3Text, c.L3Text.Color ?? c.Color("l2TextOff"));
                    var hit = new Obj { Kind = "hit", Name = "Nav_Hit_" + z.Id, X = ax + c.L3Hit[0] - w3[0], Y = ay + c.L3Hit[1] - w3[1], W = c.L3Hit[2], H = c.L3Hit[3] };
                    var page = c.FindPage(s.Id, x.Id, z.Id);
                    hit.Links.Add(new Link { Event = "OnLButtonUp", Constant = Str(code) });
                    hit.Links.Add(new Link { Event = "OnClick", Constant = page != null ? page.Picture : c.EmptyContent, Window = Content });
                    hits.Add(hit);
                }
                p.Objects.AddRange(hits);
                var dp = c.FindPage(s.Id, x.Id, b.Default);
                var cw = O(p, "picwin", Content, wc, w3);
                cw.Picture = dp != null ? dp.Picture : c.EmptyContent;
                if (c.ContentFollows)
                {
                    // the window shows what the state tag says: a page writes the code of a sibling into the tag to switch (other codes: the light "not configured" page)
                    var follow = new Table(c.EmptyContent);
                    foreach (string id in b.Items) { var pg = c.FindPage(s.Id, x.Id, id); int code = c.Code(s.Id, x.Id, id); follow.Add(code, code, pg != null ? pg.Picture : c.EmptyContent); }
                    cw.Dyns["PictureName"] = follow;
                }
                m.Frames3.Add(p);
            }

            // ---------- level-2 items without a sidebar: one shared frame, the text follows the tag
            var e3 = m.EmptyL3 = new Pic { Name = c.EmptyL3, Role = "level 3, level-2 item without pages", W = w3[2], H = w3[3] };
            m.Background(e3, w3);
            O(e3, "rect", "Nav3_Divider", c.Divider, w3).Props["BackColor"] = c.Color("divider");
            var t3 = new Table(c.EmptySuffix.Trim());
            foreach (var s in c.Stations)
                foreach (string id in s.L2.Where(id => c.Side(s.Id, id) == null)) { int code = c.Code(s.Id, id, null); t3.Add(code, code, c.Item2(id).Name + tagSuffix); }
            var et = m.Text(e3, "Nav_Empty", wc, w3, c.EmptySuffix.Trim(), c.EmptyText, c.Color("empty"));
            et.Dyns["Text"] = t3;

            // ---------- sidebar items without a page: one shared content picture
            var ec = m.EmptyContent = new Pic { Name = c.EmptyContent, Role = "content, sidebar item without a page", W = wc[2], H = wc[3] };
            m.Background(ec, wc);
            var tc = new Table(c.EmptySuffix.Trim());
            foreach (var b in c.Sidebars)
                foreach (string id in b.Items.Where(id => c.FindPage(b.Station, b.L2, id) == null)) { int code = c.Code(b.Station, b.L2, id); tc.Add(code, code, c.Item3(id).Title + tagSuffix); }
            var ct = m.Text(ec, "Nav_Empty", wc, wc, c.EmptySuffix.Trim(), c.EmptyText, c.Color("empty"));
            ct.Dyns["Text"] = tc;
            foreach (var p in m.All) m.AddDim(p);   // last object of every picture = top-most

            // ---------- jump areas in content pages (picture coordinates)
            foreach (var g in c.Jumps.GroupBy(j => j.Picture, StringComparer.OrdinalIgnoreCase))
            {
                var jp = new Pic { Name = g.Key, Role = "content page with jump areas", Existing = true, W = wc[2], H = wc[3] };
                foreach (var j in g)
                {
                    var o = new Obj { Kind = "jump", Name = j.Name, X = j.Rect[0], Y = j.Rect[1], W = j.Rect[2], H = j.Rect[3] };
                    o.Props["Transparency"] = 100;
                    o.Links.Add(new Link { Event = "OnClick", Constant = Str(c.Code(j.Station, j.L2, j.L3)) });
                    jp.Objects.Add(o);
                }
                m.JumpPics.Add(jp);
            }
            return m;
        }

        /// <summary>Every code the tag can take (for probes and the code table).</summary>
        public IEnumerable<KeyValuePair<int, string>> Codes()
        {
            foreach (var s in C.Stations)
                foreach (string id in s.L2)
                {
                    var b = C.Side(s.Id, id);
                    if (b == null) { yield return new KeyValuePair<int, string>(C.Code(s.Id, id, null), s.Name + " / " + C.Item2(id).Name + " (no pages)"); continue; }
                    foreach (string z in b.Items)
                    {
                        var pg = C.FindPage(s.Id, id, z);
                        yield return new KeyValuePair<int, string>(C.Code(s.Id, id, z), s.Name + " / " + C.Item2(id).Name + " / " + C.Item3(z).Title + " -> " + (pg != null ? pg.Picture : "(not configured)"));
                    }
                }
        }
    }
}
