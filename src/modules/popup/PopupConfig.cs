using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using CliAnything.WinCC.Modules.Nav;
using BT = CliAnything.WinCC.Modules.Buttons;

namespace CliAnything.WinCC.Modules.Popups
{
    /// <summary>One page of a popup window: shown while the popup tag has this code.</summary>
    public sealed class PopPage { public int Code; public string Picture, Label; public int[] Tab; }

    /// <summary>A picture window in the host (Start): shows the picture of its page while the tag has one of its codes; Dim = the framework dims behind it.</summary>
    public sealed class PopWindow
    {
        public string Name, Title;
        public int[] Rect, Close;
        public bool Dim;
        public List<PopPage> Pages = new List<PopPage>();
        public IEnumerable<int> Codes { get { return Pages.Select(p => p.Code); } }
    }

    /// <summary>Click area in a content page that opens a popup (rect, or over a button of button.json: then it is enabled exactly when that button is).</summary>
    public sealed class Trigger { public string Picture, Name, Button; public int[] Rect; public int Open; }

    /// <summary>Click area in a popup picture: writes Set to the tag; When = only visible at that code; Button = first writes that button's press (confirm dialogs).</summary>
    public sealed class Click { public string Picture, Name, Button; public int[] Rect; public int Set; public int? When; }

    /// <summary>A design object of a popup picture whose property follows a tag (default: the popup tag).</summary>
    public sealed class Follow { public string Picture, Object, Property, Tag; public object Else; public List<KeyValuePair<int, object>> When = new List<KeyValuePair<int, object>>(); }

    /// <summary>Button of button.json that a popup click area stands for.</summary>
    public sealed class BtnRef
    {
        public BT.GroupSpec Group; public BT.BtnSpec Button; public int Index;
        public string Tag { get { return Group.Tag; } }
        public int Pressed { get { return Group.Pressed(Index); } }
        public Table Operation { get { return BT.Rules.Operation(Group, Index); } }
    }

    /// <summary>
    /// Popups (configs\popup.json): picture windows in the host picture show popup pictures while one internal tag (Pop_Page) has their code.
    /// Clicks are direct connections that write the tag (0 = closed); the dim behind a popup is a half-transparent rectangle on top of every
    /// layer (Nav_Dim from nav apply in the frames, Pop_Dim from popup apply in the content pages), because picture windows are opaque.
    /// </summary>
    public sealed class PopupConfig
    {
        public string Tag = "Pop_Page", TagGroup = CliAnything.WinCC.Utils.Backend.Settings.Name + "_Nav", Host, ButtonConfigPath, NavConfigPath, Root;
        public int DimColor = 2824722, DimTransparency = 50;
        public List<PopWindow> Windows = new List<PopWindow>();
        public List<string> DimPictures = new List<string>();
        public List<Trigger> Triggers = new List<Trigger>();
        public List<Click> Clicks = new List<Click>();
        public List<Follow> Follows = new List<Follow>();
        BT.ButtonConfig buttons;

        public IEnumerable<PopPage> Pages { get { return Windows.SelectMany(w => w.Pages); } }
        public IEnumerable<int> Codes { get { return Pages.Select(p => p.Code); } }
        public IEnumerable<int> DimCodes { get { return Windows.Where(w => w.Dim).SelectMany(w => w.Codes); } }
        public PopWindow WindowOf(int code) { return Windows.FirstOrDefault(w => w.Codes.Contains(code)); }
        public PopPage PageOf(int code) { return Pages.FirstOrDefault(p => p.Code == code); }
        public IEnumerable<string> PopupPictures { get { return Pages.Select(p => p.Picture).Distinct(StringComparer.OrdinalIgnoreCase); } }
        public IEnumerable<string> ContentPictures { get { return DimPictures.Concat(Triggers.Select(t => t.Picture)).Distinct(StringComparer.OrdinalIgnoreCase); } }
        /// <summary>Values worth probing for dialogs on the popup tag.</summary>
        public IEnumerable<int> Probe { get { return Enumerable.Range(0, (Codes.Any() ? Codes.Max() : 0) + 2); } }

        public BT.ButtonConfig Buttons
        {
            get
            {
                if (buttons == null) buttons = BT.ButtonConfig.Load(ButtonConfigPath, Root);
                return buttons;
            }
        }

        public BtnRef Btn(string key)
        {
            foreach (var g in Buttons.Groups)
            {
                int i = g.Index(key);
                if (i > 0) return new BtnRef { Group = g, Button = g.Buttons[i - 1], Index = i };
            }
            return null;
        }

        public static int Color(object v) { return BT.ButtonConfig.Color(v); }
        static int I(object v) { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
        static int[] Ints(object v) { return ((IEnumerable)v).Cast<object>().Select(I).ToArray(); }
        static string O(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null; }
        static string S(Dictionary<string, object> d, string k) { string s = O(d, k); if (s == null) throw new InvalidDataException("popup.json: missing \"" + k + "\""); return s; }
        static IEnumerable<Dictionary<string, object>> Rows(Dictionary<string, object> d, string k)
        {
            object v; if (!d.TryGetValue(k, out v) || !(v is IEnumerable)) yield break;
            foreach (object o in (IEnumerable)v) yield return (Dictionary<string, object>)o;
        }

        public static PopupConfig Load(string path, string root)
        {
            var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            var c = new PopupConfig { Root = root };
            if (r.ContainsKey("tag")) c.Tag = S(r, "tag");
            if (r.ContainsKey("tagGroup")) c.TagGroup = S(r, "tagGroup");
            if (r.ContainsKey("host")) c.Host = S(r, "host");
            c.ButtonConfigPath = Path.Combine(root, O(r, "buttonConfig") ?? @"configs\button.json");
            c.NavConfigPath = Path.Combine(root, O(r, "navConfig") ?? @"configs\nav.json");
            if (c.Host == null && File.Exists(c.NavConfigPath)) c.Host = NavConfig.Load(c.NavConfigPath, root).Framework;   // default host: the framework picture of nav.json
            object dv;
            if (r.TryGetValue("dim", out dv)) { var d = (Dictionary<string, object>)dv; c.DimColor = Color(d["color"]); c.DimTransparency = I(d["transparency"]); }
            foreach (var w in Rows(r, "windows"))
            {
                var pw = new PopWindow { Name = S(w, "name"), Title = O(w, "title"), Rect = Ints(w["rect"]), Dim = w.ContainsKey("dim") && Convert.ToBoolean(w["dim"]) };
                if (w.ContainsKey("close")) pw.Close = Ints(w["close"]);
                foreach (var p in Rows(w, "pages"))
                    pw.Pages.Add(new PopPage { Code = I(p["code"]), Picture = S(p, "picture"), Label = O(p, "label"), Tab = p.ContainsKey("tab") ? Ints(p["tab"]) : null });
                c.Windows.Add(pw);
            }
            object dp;
            if (r.TryGetValue("dimPictures", out dp)) c.DimPictures.AddRange(((IEnumerable)dp).Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)));
            foreach (var t in Rows(r, "triggers"))
                c.Triggers.Add(new Trigger { Picture = S(t, "picture"), Name = S(t, "name"), Button = O(t, "button"), Rect = t.ContainsKey("rect") ? Ints(t["rect"]) : null, Open = I(t["open"]) });
            foreach (var k in Rows(r, "clicks"))
                c.Clicks.Add(new Click { Picture = S(k, "picture"), Name = S(k, "name"), Button = O(k, "button"), Rect = Ints(k["rect"]), Set = I(k["set"]), When = k.ContainsKey("when") ? (int?)I(k["when"]) : null });
            foreach (var f in Rows(r, "follow"))
            {
                var fo = new Follow { Picture = S(f, "picture"), Object = S(f, "object"), Property = S(f, "property"), Tag = O(f, "tag") };
                Func<object, object> val = v => fo.Property == "Text" ? (object)Convert.ToString(v, CultureInfo.InvariantCulture) : Color(v);
                fo.Else = val(f["else"]);
                foreach (var kv in (Dictionary<string, object>)f["when"]) fo.When.Add(new KeyValuePair<int, object>(int.Parse(kv.Key, CultureInfo.InvariantCulture), val(kv.Value)));
                c.Follows.Add(fo);
            }
            return c;
        }

        public List<string> Validate()
        {
            var e = new List<string>();
            if (string.IsNullOrEmpty(Tag)) e.Add("tag missing");
            if (string.IsNullOrEmpty(Host)) e.Add("host missing: the picture that holds the popup windows (\"host\", or a nav.json with a framework)");
            if (Windows.Count == 0) e.Add("no windows");
            foreach (var g in Codes.GroupBy(x => x).Where(g => g.Count() > 1)) e.Add("code " + g.Key + " used by several pages");
            foreach (int code in Codes) if (code <= 0) e.Add("code " + code + ": codes start at 1 (0 = no popup)");
            foreach (var g in Windows.GroupBy(w => w.Name).Where(g => g.Count() > 1)) e.Add("duplicate window " + g.Key);
            foreach (var w in Windows)
            {
                if (!w.Name.StartsWith("Pop_", StringComparison.Ordinal)) e.Add("window " + w.Name + ": name must start with Pop_");
                if (w.Rect.Length != 4 || w.Rect[2] <= 0 || w.Rect[3] <= 0) e.Add("window " + w.Name + ": rect needs x, y, w, h");
                if (w.Close != null && w.Close.Length != 4) e.Add("window " + w.Name + ": close needs x, y, w, h");
                if (w.Pages.Count == 0) e.Add("window " + w.Name + ": no pages");
                foreach (var p in w.Pages) if (p.Tab != null && p.Tab.Length != 4) e.Add("window " + w.Name + " page " + p.Code + ": tab needs x, y, w, h");
                if (w.Pages.Count(p => p.Tab != null) == 1) e.Add("window " + w.Name + ": a single tab makes no sense");
            }
            var pops = new HashSet<string>(PopupPictures, StringComparer.OrdinalIgnoreCase);
            foreach (var p in Windows.SelectMany(w => w.Pages.Select(pg => new { w, pg })).GroupBy(x => x.pg.Picture, StringComparer.OrdinalIgnoreCase))
                if (p.Select(x => x.w.Name).Distinct().Count() > 1) e.Add("picture " + p.Key + " is used by several windows");
            foreach (var g in Triggers.GroupBy(t => t.Picture + "/" + t.Name).Where(g => g.Count() > 1)) e.Add("duplicate trigger " + g.Key);
            foreach (var t in Triggers)
            {
                if (pops.Contains(t.Picture)) e.Add("trigger " + t.Name + ": " + t.Picture + " is a popup picture (use clicks)");
                if (!Codes.Contains(t.Open)) e.Add("trigger " + t.Name + ": opens unknown code " + t.Open);
                if ((t.Rect == null) == (t.Button == null)) e.Add("trigger " + t.Name + ": give rect or button");
                if (t.Rect != null && t.Rect.Length != 4) e.Add("trigger " + t.Name + ": rect needs x, y, w, h");
                if (t.Button != null) { var b = Btn(t.Button); if (b == null) e.Add("trigger " + t.Name + ": button " + t.Button + " not in " + ButtonConfigPath); else if (!BT.Rules.HasOperation(b.Group)) e.Add("trigger " + t.Name + ": " + t.Button + " has no operator-control rule (pair or cycle only)"); }
            }
            foreach (var g in Clicks.GroupBy(k => k.Picture + "/" + k.Name).Where(g => g.Count() > 1)) e.Add("duplicate click " + g.Key);
            foreach (var k in Clicks)
            {
                if (!pops.Contains(k.Picture)) { e.Add("click " + k.Name + ": " + k.Picture + " is no popup picture"); continue; }
                var w = Windows.First(x => x.Pages.Any(p => string.Equals(p.Picture, k.Picture, StringComparison.OrdinalIgnoreCase)));
                if (k.Set != 0 && !Codes.Contains(k.Set)) e.Add("click " + k.Name + ": sets unknown code " + k.Set);
                if (k.When != null && !w.Pages.Any(p => p.Code == k.When && string.Equals(p.Picture, k.Picture, StringComparison.OrdinalIgnoreCase))) e.Add("click " + k.Name + ": when " + k.When + " is not a code that shows " + k.Picture);
                if (k.When != null && k.Set == k.When && k.Button == null) e.Add("click " + k.Name + ": shown only at " + k.When + " and writes " + k.Set + " (no effect)");
                if (k.Rect.Length != 4) e.Add("click " + k.Name + ": rect needs x, y, w, h");
                if (k.Button != null) { var b = Btn(k.Button); if (b == null) e.Add("click " + k.Name + ": button " + k.Button + " not in " + ButtonConfigPath); else if (!BT.Rules.HasOperation(b.Group)) e.Add("click " + k.Name + ": " + k.Button + " has no operator-control rule"); }
            }
            foreach (var f in Follows)
            {
                if (!pops.Contains(f.Picture)) e.Add("follow " + f.Object + ": " + f.Picture + " is no popup picture");
                if (f.Property != "Text" && f.Property != "BackColor" && f.Property != "ForeColor") e.Add("follow " + f.Object + ": property must be Text, BackColor or ForeColor");
                if (f.When.Count == 0) e.Add("follow " + f.Object + ": no when");
                if (f.Object.StartsWith("Pop_", StringComparison.Ordinal)) e.Add("follow " + f.Object + ": design objects only (Pop_ objects are generated)");
            }
            foreach (var g in Follows.GroupBy(f => f.Picture + "/" + f.Object + "." + f.Property).Where(g => g.Count() > 1)) e.Add("duplicate follow " + g.Key);
            return e;
        }
    }
}