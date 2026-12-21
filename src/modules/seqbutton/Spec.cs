using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CliAnything.WinCC.Modules.SeqButton
{
    /// <summary>A sequence (or state) display driven by a button.</summary>
    public sealed class SeqSpec
    {
        public string Name;          // object name in the picture
        public string List;          // graphic list name
        public string Folder;        // GraCS sub folder (<gracsSubdir>\<Folder>)
        public int Last;             // last Index of the list
        public bool Existing;        // already in the picture (keep geometry)
        public string SameRectAs;    // copy geometry from this object
        public int X, Y, W, H;       // provisional geometry (user moves it later)
        public bool Visible;
        public int Index;            // initial Index (frame shown before any button is pressed)
        public bool HasRect;         // geometry given in the config
    }

    /// <summary>Static overlay picture (e.g. a translucent cover that must lie above a sequence).</summary>
    public sealed class ImageSpec { public string Name, Png; public int X, Y, W, H; }

    /// <summary>Status callout (text + dot + optional halo) switched when a button's sequence finishes.</summary>
    public sealed class StatusSpec
    {
        public string Id, Text, Dot, Halo;
        public Dictionary<string, string[]> States = new Dictionary<string, string[]>();   // state -> { text, text color, dot color }
        public string TextName { get { return "Sts_" + Id + "_Txt"; } }
        public string DotName { get { return "Sts_" + Id + "_Dot"; } }
        public string HaloName { get { return "Sts_" + Id + "_Halo"; } }
    }

    /// <summary>One manual-mode button replaced by a status display with state images (0 normal, 1 running, 2 done).</summary>
    public sealed class ButtonSpec
    {
        public string Key, Group, TextObj, Partner;
        public bool Step;            // true: play frames 0..Last; false: set every display to Target
        public int Target;
        public string[] Show, Hide;
        public Dictionary<string, string> OnDone = new Dictionary<string, string>();   // status id -> state when the sequence has finished
        public string Name { get { return "Btn_" + Key; } }
        public string TextName { get { return "Btn_" + Key + "_Txt"; } }
        public string ListOverride, FolderOverride, SubObj;   // optional: shared list/folder (e.g. another station's), subtitle text
        public string SubName { get { return "Btn_" + Key + "_Sub"; } }
        public string List { get { return ListOverride ?? Spec.ListPrefix + "Btn_" + Key; } }
        public string Folder { get { return FolderOverride ?? "Btn_" + Key; } }
    }

    /// <summary>Button / sequence definitions, loaded from configs\seqbutton.json.</summary>
    public static class Spec
    {
        public static string Document, GracsSubdir, ClockName, ListPrefix = "";
        public static int NormalColor, ActiveColor, DisabledColor, SubNormalColor, SubActiveColor, SubDisabledColor;
        public static List<SeqSpec> Sequences = new List<SeqSpec>();
        public static List<ButtonSpec> Buttons = new List<ButtonSpec>();
        public static List<ImageSpec> Images = new List<ImageSpec>();
        public static List<StatusSpec> Statuses = new List<StatusSpec>();
        public static string StackAbove;                        // draw order: StackOrder directly above this object
        public static List<string> StackOrder = new List<string>();
        public static bool Relayout;                            // --relayout: config geometry wins over positions kept from the picture
        public static HashSet<string> RelayoutOnly = new HashSet<string>();   // --relayout-only a,b: same, for these objects only
        public static bool RelayoutFor(string name) { return Relayout || RelayoutOnly.Contains(name); }

        public static SeqSpec Seq(string name) { return Sequences.Find(s => s.Name == name); }
        public static ButtonSpec Button(string key) { return Buttons.Find(b => b.Key == key); }

        public static void Load(string path)
        {
            var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            Document = S(r, "document"); GracsSubdir = S(r, "gracsSubdir"); ClockName = S(r, "clockName"); ListPrefix = r.ContainsKey("listPrefix") ? S(r, "listPrefix") : "";
            var c = (Dictionary<string, object>)r["colors"];
            NormalColor = I(c, "normal"); ActiveColor = I(c, "active"); DisabledColor = I(c, "disabled");
            SubNormalColor = c.ContainsKey("subNormal") ? I(c, "subNormal") : 10588295;      // #8790A1, design subtitle gray
            SubActiveColor = c.ContainsKey("subActive") ? I(c, "subActive") : 16638671;      // #CFE2FD on the blue pressed state
            SubDisabledColor = c.ContainsKey("subDisabled") ? I(c, "subDisabled") : 12893368; // #B8BCC4
            Sequences = Rows(r, "sequences").Select(d =>
            {
                var s = new SeqSpec { Name = S(d, "name"), List = S(d, "list"), Folder = S(d, "folder"), Last = d.ContainsKey("last") ? I(d, "last") : -1,
                    Existing = B(d, "existing"), Visible = B(d, "visible"), SameRectAs = d.ContainsKey("sameRectAs") ? S(d, "sameRectAs") : null,
                    Index = d.ContainsKey("index") ? I(d, "index") : 0, HasRect = d.ContainsKey("rect") };
                if (d.ContainsKey("rect")) { var a = ((ArrayList)d["rect"]).Cast<object>().Select(x => Convert.ToInt32(x, CultureInfo.InvariantCulture)).ToArray(); s.X = a[0]; s.Y = a[1]; s.W = a[2]; s.H = a[3]; }
                else if (!s.Existing && s.SameRectAs == null) throw new InvalidDataException("sequence " + s.Name + ": needs rect, sameRectAs or existing");
                return s;
            }).ToList();
            Buttons = Rows(r, "buttons").Select(d => new ButtonSpec {
                Key = S(d, "key"), Group = S(d, "group"), TextObj = S(d, "text"), Partner = S(d, "partner"), Step = B(d, "step"),
                Target = d.ContainsKey("target") ? I(d, "target") : 0, Show = Strs(d, "show"), Hide = Strs(d, "hide"),
                ListOverride = d.ContainsKey("list") ? S(d, "list") : null, FolderOverride = d.ContainsKey("folder") ? S(d, "folder") : null,
                SubObj = d.ContainsKey("subText") ? S(d, "subText") : null,
                OnDone = d.ContainsKey("onDone") ? ((Dictionary<string, object>)d["onDone"]).ToDictionary(kv => kv.Key, kv => Convert.ToString(kv.Value)) : new Dictionary<string, string>() }).ToList();
            Statuses = r.ContainsKey("statuses") ? Rows(r, "statuses").Select(d => new StatusSpec {
                Id = S(d, "id"), Text = S(d, "text"), Dot = S(d, "dot"), Halo = d.ContainsKey("halo") ? S(d, "halo") : null,
                States = ((Dictionary<string, object>)d["states"]).ToDictionary(kv => kv.Key, kv => { var st = (Dictionary<string, object>)kv.Value;
                    return new[] { S(st, "text"), Convert.ToString(I(st, "color")), Convert.ToString(I(st, "dot")) }; }) }).ToList() : new List<StatusSpec>();
            foreach (var b in Buttons)
                foreach (var kv in b.OnDone)
                {
                    var st = Statuses.Find(x => x.Id == kv.Key);
                    if (st == null || !st.States.ContainsKey(kv.Value)) throw new InvalidDataException("button " + b.Key + ": unknown status " + kv.Key + "/" + kv.Value);
                }
            Images = r.ContainsKey("images") ? Rows(r, "images").Select(d =>
            {
                var a = ((ArrayList)d["rect"]).Cast<object>().Select(x => Convert.ToInt32(x, CultureInfo.InvariantCulture)).ToArray();
                return new ImageSpec { Name = S(d, "name"), Png = S(d, "png"), X = a[0], Y = a[1], W = a[2], H = a[3] };
            }).ToList() : new List<ImageSpec>();
            StackAbove = null; StackOrder = new List<string>();
            if (r.ContainsKey("stack"))
            {
                var st = (Dictionary<string, object>)r["stack"];
                StackAbove = S(st, "above");
                StackOrder = ((ArrayList)st["order"]).Cast<object>().Select(x => x.ToString()).ToList();
                foreach (string n in StackOrder) if (Seq(n) == null && !Images.Any(i => i.Name == n)) throw new InvalidDataException("stack: unknown object " + n);
            }
            foreach (var im in Images) if (!File.Exists(im.Png)) throw new InvalidDataException("image " + im.Name + ": file not found " + im.Png);
            foreach (var b in Buttons)
            {
                if (Button(b.Partner) == null) throw new InvalidDataException("button " + b.Key + ": unknown partner " + b.Partner);
                foreach (string s in b.Show.Concat(b.Hide)) if (Seq(s) == null) throw new InvalidDataException("button " + b.Key + ": unknown display " + s);
                if (b.Step && b.Show.Length != 1) throw new InvalidDataException("button " + b.Key + ": step buttons play exactly one display");
            }
        }

        static IEnumerable<Dictionary<string, object>> Rows(Dictionary<string, object> d, string key)
        {
            if (!d.ContainsKey(key)) throw new InvalidDataException("seqbutton config: missing \"" + key + "\"");
            return ((ArrayList)d[key]).Cast<Dictionary<string, object>>();
        }

        static string S(Dictionary<string, object> d, string k)
        {
            if (!d.ContainsKey(k) || d[k] == null) throw new InvalidDataException("seqbutton config: missing \"" + k + "\"");
            return Convert.ToString(d[k], CultureInfo.InvariantCulture);
        }

        static int I(Dictionary<string, object> d, string k) { return Convert.ToInt32(d[k], CultureInfo.InvariantCulture); }
        static bool B(Dictionary<string, object> d, string k) { return d.ContainsKey(k) && Convert.ToBoolean(d[k]); }
        static string[] Strs(Dictionary<string, object> d, string k) { return d.ContainsKey(k) ? ((ArrayList)d[k]).Cast<object>().Select(x => x.ToString()).ToArray() : new string[0]; }
    }
}
