using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>Level 1: a station tab in Start; its level-2 frame picture holds the station's own level-2 bar.</summary>
    public sealed class Station
    {
        public string Id, Name, Tab, Hit, Frame, Default;
        public List<string> L2 = new List<string>();
        public int TabNo { get { return int.Parse(Tab, CultureInfo.InvariantCulture); } }
    }

    /// <summary>Level-2 item (global): graphic list with -0 normal / -1 selected (134 x 49, icon + underline), label drawn natively.</summary>
    public sealed class Level2
    {
        public string Id, Name, List;
        public int Code { get { return int.Parse(Id, CultureInfo.InvariantCulture); } }
    }

    /// <summary>Level-3 (sidebar) item (global): 54 x 54 graphic list -0/-1 and the label under it; Title names it on the "not configured" page.</summary>
    public sealed class Level3
    {
        public string Id, Label, Title, List;
        public int Code;
    }

    /// <summary>Native rectangle in a level-3 frame (screen coordinates), e.g. the separator under 總貌.</summary>
    public sealed class Decor { public string Name; public int[] Rect; public int Color; }

    /// <summary>Level-3 frame picture of one station + level-2 item: sidebar items and the content picture window.</summary>
    public sealed class Sidebar
    {
        public string Station, L2, Frame, Default;
        public List<string> Items = new List<string>();
        public List<Decor> Decors = new List<Decor>();
    }

    public sealed class Page { public string Station, L2, L3, Picture; }

    /// <summary>
    /// Click area inside a content page that shows another page of the same sidebar: a transparent rectangle (Rect, picture coordinates)
    /// whose OnClick writes the target's code into the state tag; the content window follows the tag (contentFollowsState).
    /// </summary>
    public sealed class Jump { public string Picture, Name, Station, L2, L3; public int[] Rect; }

    public sealed class TextStyle { public string Font = "Microsoft YaHei"; public int Size = 16, AlignH, AlignV; public int? Color; }

    /// <summary>
    /// Popup overlay: a half-transparent rectangle on top of every framework picture, visible while the popup tag is in one of the ranges.
    /// Picture windows are opaque, so a popup cannot dim what lies under it; every layer dims itself (the content pages get theirs from popup apply).
    /// </summary>
    public sealed class Overlay { public string Tag; public int Color, Transparency; public List<int[]> Ranges = new List<int[]>(); }

    /// <summary>
    /// Three-level framework: Start (level 1: station tabs + picture window Nav_Frame2) -> level-2 frame per station
    /// (level-2 bar + Nav_Frame3) -> level-3 frame per station + level-2 item (sidebar + Nav_Content) -> content picture.
    /// Every click is a direct connection: constant picture name -> PictureName of the picture window below it.
    /// Highlights follow one tag (Nav_Page = tab * 10000 + level-2 id * 100 + level-3 code) through dynamic dialogs;
    /// frames write their own code when they open, so the highlight always matches what is shown.
    /// Geometry is in screen coordinates (as in Figma) and converted to frame coordinates by the builder.
    /// </summary>
    public sealed class NavConfig
    {
        public int ScreenW = 1920, ScreenH = 1080;
        public string Framework, StateTag = "Nav_Page", TagGroup = CliAnything.WinCC.Utils.Backend.Settings.Name + "_Nav", GracsSubdir, ListPrefix, EmptySuffix, Initial;
        public string EmptyL3, EmptyContent, BackgroundImage;
        public int TabCount;
        public int[] BackgroundRect, L2Window, L3Window, ContentWindow;
        public int[] L2First, L2Size, L2Label; public int L2Pitch, L2LineTo, L2LineY, L2LineH;
        public int[] L3First, L3Size, L3Label, L3Hit, Divider; public int L3Pitch;
        public TextStyle L2Text = new TextStyle(), L3Text = new TextStyle(), EmptyText = new TextStyle();
        public Dictionary<string, int> Colors = new Dictionary<string, int>();
        public List<Station> Stations = new List<Station>();
        public List<Level2> L2 = new List<Level2>();
        public List<Level3> L3 = new List<Level3>();
        public List<Sidebar> Sidebars = new List<Sidebar>();
        public List<Page> Pages = new List<Page>();
        public List<Jump> Jumps = new List<Jump>();
        /// <summary>Content window PictureName follows the state tag (dynamic dialog), so a page can switch to a sibling page by writing the tag.</summary>
        public bool ContentFollows;
        public Overlay Dim;   // optional: dims of the popup overlay (Nav_Dim)
        public string Root;   // folder that relative paths (background image) refer to

        public int Color(string key) { return Colors[key]; }
        public Station St(string id) { return Stations.First(s => s.Id == id); }
        public Level2 Item2(string id) { return L2.First(x => x.Id == id); }
        public Level3 Item3(string id) { return L3.First(x => x.Id == id); }
        public Sidebar Side(string station, string l2) { return Sidebars.FirstOrDefault(b => b.Station == station && b.L2 == l2); }
        public Page FindPage(string station, string l2, string l3) { return Pages.FirstOrDefault(p => p.Station == station && p.L2 == l2 && p.L3 == l3); }

        /// <summary>Nav_Page code: tab * 10000 + level-2 id * 100 + level-3 code (0 = level-2 item without sidebar).</summary>
        public static int Code(Station s, Level2 x, Level3 z) { return s.TabNo * 10000 + x.Code * 100 + (z == null ? 0 : z.Code); }
        public int Code(string station, string l2, string l3) { return Code(St(station), Item2(l2), l3 == null ? null : Item3(l3)); }

        /// <summary>Code a station shows right after its level-2 frame opened (default level-2 item, its default sidebar item).</summary>
        public int DefaultCode(Station s)
        {
            var side = Side(s.Id, s.Default);
            return Code(s.Id, s.Default, side == null ? null : side.Default);
        }

        public int InitialCode { get { return DefaultCode(St(Initial)); } }

        public string AbsPath(string p) { p = CliAnything.WinCC.Utils.Backend.Expand(p); return Path.IsPathRooted(p) ? p : Path.Combine(Root, p); }

        public static NavConfig Load(string path, string root)
        {
            var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            var c = new NavConfig { Root = root };
            if (!r.ContainsKey("sidebars")) throw new InvalidDataException(path + " uses the old single-frame layout; see docs\\使用手册.md 6.4 for the three-level frame format");
            c.Framework = S(r, "framework"); c.GracsSubdir = S(r, "gracsSubdir"); c.ListPrefix = S(r, "listPrefix");
            // size of the framework (start) picture: nav.json "screen", else project.json "screen", else 1920x1080
            var ps = CliAnything.WinCC.Utils.Backend.Settings; c.ScreenW = ps.ScreenW; c.ScreenH = ps.ScreenH;
            if (r.ContainsKey("screen")) { var sc = A(r, "screen", 2); c.ScreenW = sc[0]; c.ScreenH = sc[1]; }
            c.EmptySuffix = S(r, "emptySuffix"); c.Initial = S(r, "initial");
            if (r.ContainsKey("stateTag")) c.StateTag = S(r, "stateTag");
            if (r.ContainsKey("tagGroup")) c.TagGroup = S(r, "tagGroup");
            c.TabCount = I(r["tabCount"]);
            foreach (var kv in (Dictionary<string, object>)r["colors"]) c.Colors[kv.Key] = I(kv.Value);
            var pics = D(r, "pictures"); c.EmptyL3 = S(pics, "emptyLevel3"); c.EmptyContent = S(pics, "emptyContent");
            var bg = D(r, "background"); c.BackgroundImage = S(bg, "image"); c.BackgroundRect = A(bg, "rect", 4);
            var lay = D(r, "layout");
            c.L2Window = A(lay, "level2Window", 4); c.L3Window = A(lay, "level3Window", 4); c.ContentWindow = A(lay, "contentWindow", 4);
            var l2 = D(lay, "level2Item");
            c.L2First = A(l2, "first", 2); c.L2Size = A(l2, "size", 2); c.L2Pitch = I(l2["pitch"]); c.L2Label = A(l2, "label", 4);
            c.L2LineTo = I(l2["lineTo"]); c.L2LineY = I(l2["lineY"]); c.L2LineH = I(l2["lineH"]);
            var l3 = D(lay, "level3Item");
            c.L3First = A(l3, "first", 2); c.L3Size = A(l3, "size", 2); c.L3Pitch = I(l3["pitch"]); c.L3Label = A(l3, "label", 4); c.L3Hit = A(l3, "hit", 4);
            c.Divider = A(lay, "divider", 4);
            var tx = D(r, "text");
            c.L2Text = Style(D(tx, "level2")); c.L3Text = Style(D(tx, "level3")); c.EmptyText = Style(D(tx, "empty"));
            foreach (var d in Rows(r, "stations"))
            {
                var s = new Station { Id = S(d, "id"), Name = S(d, "name"), Tab = S(d, "tab"), Hit = S(d, "hit"), Frame = S(d, "frame"), Default = S(d, "default") };
                s.L2.AddRange(((IEnumerable)d["level2"]).Cast<object>().Select(o => Convert.ToString(o, CultureInfo.InvariantCulture)));
                c.Stations.Add(s);
            }
            foreach (var d in Rows(r, "level2")) c.L2.Add(new Level2 { Id = S(d, "id"), Name = S(d, "name"), List = S(d, "list") });
            int code = 0;
            foreach (var d in Rows(r, "level3")) { string label = S(d, "label"); c.L3.Add(new Level3 { Id = S(d, "id"), Label = label, Title = O(d, "title") ?? label, List = S(d, "list"), Code = ++code }); }
            foreach (var d in Rows(r, "sidebars"))
            {
                var b = new Sidebar { Station = S(d, "station"), L2 = S(d, "l2"), Frame = S(d, "frame") };
                b.Items.AddRange(((IEnumerable)d["items"]).Cast<object>().Select(o => Convert.ToString(o, CultureInfo.InvariantCulture)));
                b.Default = O(d, "default") ?? b.Items.FirstOrDefault();
                object dec;
                if (d.TryGetValue("decor", out dec) && dec is IEnumerable)
                    foreach (object o in (IEnumerable)dec)
                    {
                        var e = (Dictionary<string, object>)o;
                        b.Decors.Add(new Decor { Name = S(e, "name"), Rect = ((IEnumerable)e["rect"]).Cast<object>().Select(I).ToArray(), Color = I(e["color"]) });
                    }
                c.Sidebars.Add(b);
            }
            foreach (var d in Rows(r, "pages")) c.Pages.Add(new Page { Station = S(d, "station"), L2 = S(d, "l2"), L3 = S(d, "l3"), Picture = S(d, "picture") });
            if (r.ContainsKey("contentFollowsState")) c.ContentFollows = Convert.ToBoolean(r["contentFollowsState"], CultureInfo.InvariantCulture);
            object jl;
            if (r.TryGetValue("jumps", out jl) && jl is IEnumerable)
                foreach (object o in (IEnumerable)jl)
                {
                    var d = (Dictionary<string, object>)o;
                    c.Jumps.Add(new Jump { Picture = S(d, "picture"), Name = S(d, "name"), Rect = A(d, "rect", 4), Station = S(d, "station"), L2 = S(d, "l2"), L3 = S(d, "l3") });
                }
            if (r.ContainsKey("overlay"))
            {
                var ov = D(r, "overlay");
                c.Dim = new Overlay { Tag = S(ov, "tag"), Color = I(ov["color"]), Transparency = I(ov["transparency"]) };
                foreach (object x in (IEnumerable)ov["dim"]) c.Dim.Ranges.Add(((IEnumerable)x).Cast<object>().Select(I).ToArray());
            }
            return c;
        }

        static TextStyle Style(Dictionary<string, object> d)
        {
            var t = new TextStyle { Font = O(d, "font") ?? "Microsoft YaHei", Size = I(d["size"]), AlignH = d.ContainsKey("alignH") ? I(d["alignH"]) : 0, AlignV = d.ContainsKey("alignV") ? I(d["alignV"]) : 0 };
            if (d.ContainsKey("color")) t.Color = I(d["color"]);
            return t;
        }

        static bool Inside(int[] inner, int[] outer)
        {
            return inner[0] >= outer[0] && inner[1] >= outer[1] && inner[0] + inner[2] <= outer[0] + outer[2] && inner[1] + inner[3] <= outer[1] + outer[3];
        }

        /// <summary>Configuration errors (empty = OK).</summary>
        public List<string> Validate()
        {
            var e = new List<string>();
            foreach (string k in new[] { "l2TextOn", "l2TextOff", "tabBgOn", "tabTextOn", "tabBgOff", "tabTextOff", "empty", "background", "line", "divider" })
                if (!Colors.ContainsKey(k)) e.Add("colors." + k + " missing");
            Dup(e, "station", Stations.Select(s => s.Id)); Dup(e, "station tab", Stations.Select(s => s.Tab)); Dup(e, "level2", L2.Select(x => x.Id)); Dup(e, "level3", L3.Select(x => x.Id));
            Dup(e, "sidebar", Sidebars.Select(b => b.Station + "/" + b.L2)); Dup(e, "page", Pages.Select(p => p.Station + "/" + p.L2 + "/" + p.L3));
            var pictures = Stations.Select(s => s.Frame).Concat(Sidebars.Select(b => b.Frame)).Concat(new[] { EmptyL3, EmptyContent, Framework }).ToList();
            Dup(e, "frame picture", pictures.Select(p => p.ToLowerInvariant()));
            foreach (string p in pictures) if (!p.EndsWith(".Pdl", StringComparison.OrdinalIgnoreCase)) e.Add("picture " + p + ": name must end with .Pdl");
            foreach (var p in Pages) if (pictures.Any(f => string.Equals(f, p.Picture, StringComparison.OrdinalIgnoreCase))) e.Add("page " + p.Picture + " is a frame picture");
            foreach (var x in L2) { int n; if (!int.TryParse(x.Id, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1 || n > 99) e.Add("level2 " + x.Id + ": id must be a number 01..99"); }
            if (L3.Count > 99) e.Add("at most 99 level-3 items");
            foreach (var s in Stations)
            {
                int t;
                if (!int.TryParse(s.Tab, out t) || t < 1 || t > TabCount) e.Add("station " + s.Id + ": tab " + s.Tab + " outside 1.." + TabCount);
                foreach (string id in s.L2) if (!L2.Any(x => x.Id == id)) e.Add("station " + s.Id + ": unknown level2 " + id);
                Dup(e, "level2 of " + s.Id, s.L2);
                if (!s.L2.Contains(s.Default)) e.Add("station " + s.Id + ": default level2 " + s.Default + " is not in its level2 list");
                if (s.L2.Count > 0 && L2First[0] + (s.L2.Count - 1) * L2Pitch + L2Size[0] > L2Window[0] + L2Window[2]) e.Add("station " + s.Id + ": " + s.L2.Count + " level-2 items do not fit the bar");
            }
            foreach (var b in Sidebars)
            {
                var s = Stations.FirstOrDefault(x => x.Id == b.Station);
                if (s == null) { e.Add("sidebar " + b.Frame + ": unknown station " + b.Station); continue; }
                if (!s.L2.Contains(b.L2)) e.Add("sidebar " + b.Frame + ": level2 " + b.L2 + " is not in the bar of " + b.Station);
                if (b.Items.Count == 0) e.Add("sidebar " + b.Frame + ": no items");
                foreach (string id in b.Items) if (!L3.Any(z => z.Id == id)) e.Add("sidebar " + b.Frame + ": unknown level3 " + id);
                Dup(e, "item of sidebar " + b.Frame, b.Items);
                if (b.Default != null && !b.Items.Contains(b.Default)) e.Add("sidebar " + b.Frame + ": default " + b.Default + " is not one of its items");
                if (L3First[1] + (b.Items.Count - 1) * L3Pitch + L3Hit[1] + L3Hit[3] > L3Window[1] + L3Window[3]) e.Add("sidebar " + b.Frame + ": " + b.Items.Count + " items do not fit");
                foreach (var dc in b.Decors) if (dc.Rect.Length != 4 || !Inside(dc.Rect, L3Window)) e.Add("sidebar " + b.Frame + ": decor " + dc.Name + " needs x,y,w,h inside the level-3 window");
            }
            foreach (var p in Pages)
            {
                var b = Side(p.Station, p.L2);
                if (b == null) e.Add("page " + p.Picture + ": no sidebar for " + p.Station + "/" + p.L2 + " (add it to \"sidebars\")");
                else if (!b.Items.Contains(p.L3)) e.Add("page " + p.Picture + ": " + p.L3 + " is not an item of " + b.Frame);
            }
            if (Jumps.Count > 0 && !ContentFollows) e.Add("jumps need \"contentFollowsState\": true (the content window must follow the state tag)");
            foreach (var j in Jumps)
            {
                string w = "jump " + j.Picture + ":" + j.Name;
                var b = Side(j.Station, j.L2);
                if (!j.Picture.EndsWith(".Pdl", StringComparison.OrdinalIgnoreCase)) e.Add(w + ": picture name must end with .Pdl");
                if (string.IsNullOrWhiteSpace(j.Name)) e.Add(w + ": name is empty");
                if (j.Rect[2] <= 0 || j.Rect[3] <= 0 || j.Rect[0] < 0 || j.Rect[1] < 0) e.Add(w + ": rect needs x,y >= 0 and w,h > 0");
                if (b == null) { e.Add(w + ": no sidebar for " + j.Station + "/" + j.L2); continue; }
                if (!b.Items.Contains(j.L3)) e.Add(w + ": target " + j.L3 + " is not an item of " + b.Frame);
                if (!Pages.Any(p => p.Station == j.Station && p.L2 == j.L2 && string.Equals(p.Picture, j.Picture, StringComparison.OrdinalIgnoreCase)))
                    e.Add(w + ": " + j.Picture + " is not a page of " + b.Frame + " (a jump only changes the page inside its own sidebar)");
            }
            Dup(e, "jump", Jumps.Select(j => j.Picture.ToLowerInvariant() + ":" + j.Name));
            if (!Stations.Any(s => s.Id == Initial)) e.Add("initial station " + Initial + " unknown");
            if (!Inside(L3Window, L2Window)) e.Add("layout: level3Window must lie inside level2Window");
            if (!Inside(ContentWindow, L3Window)) e.Add("layout: contentWindow must lie inside level3Window");
            if (!Inside(Divider, L3Window)) e.Add("layout: divider must lie inside level3Window");
            Dup(e, "object", Sidebars.SelectMany(b => b.Decors.Select(d => b.Frame + ":" + d.Name)));
            if (Dim != null)
            {
                if (string.IsNullOrEmpty(Dim.Tag) || Dim.Tag == StateTag) e.Add("overlay: tag must be its own tag (not " + StateTag + ")");
                if (Dim.Transparency < 0 || Dim.Transparency > 100) e.Add("overlay: transparency 0..100");
                if (Dim.Ranges.Count == 0) e.Add("overlay: no dim ranges");
                foreach (var a in Dim.Ranges) if (a.Length != 2 || a[0] > a[1] || a[0] <= 0) e.Add("overlay: dim range needs [from, to] with 0 < from <= to (0 = no popup)");
            }
            return e;
        }

        static void Dup(List<string> e, string what, IEnumerable<string> ids)
        {
            foreach (var g in ids.GroupBy(x => x).Where(g => g.Count() > 1)) e.Add("duplicate " + what + " " + g.Key);
        }

        static IEnumerable<Dictionary<string, object>> Rows(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || !(v is IEnumerable)) throw new InvalidDataException("nav.json: missing \"" + key + "\"");
            foreach (object o in (IEnumerable)v) yield return (Dictionary<string, object>)o;
        }

        static Dictionary<string, object> D(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || !(v is Dictionary<string, object>)) throw new InvalidDataException("nav.json: missing object \"" + key + "\"");
            return (Dictionary<string, object>)v;
        }

        static int[] A(Dictionary<string, object> d, string key, int n)
        {
            object v;
            if (!d.TryGetValue(key, out v) || !(v is IEnumerable)) throw new InvalidDataException("nav.json: missing \"" + key + "\"");
            var a = ((IEnumerable)v).Cast<object>().Select(I).ToArray();
            if (a.Length != n) throw new InvalidDataException("nav.json: \"" + key + "\" needs " + n + " numbers");
            return a;
        }

        static int I(object v) { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }

        static string O(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        }

        static string S(Dictionary<string, object> d, string key)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            throw new InvalidDataException("nav.json: missing \"" + key + "\"");
        }
    }
}
