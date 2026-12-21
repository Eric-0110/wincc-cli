using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using CliAnything.WinCC.Modules.Nav;

namespace CliAnything.WinCC.Modules.Buttons
{
    public sealed class Colors3 { public int Normal, Active, Disabled; }

    /// <summary>One step of a button program: move an animation frame by frame to Target.</summary>
    public sealed class Step { public string Anim; public int Target; }

    /// <summary>Interlock of a group: animation Anim must stand in From..To (both ends included) for the group to be usable.</summary>
    public sealed class Cond { public string Anim; public int From, To; }

    /// <summary>Moves of animation Anim in direction Dir (+1 = position up, -1 = down) into a position Lo..Hi: one band of motion codes.</summary>
    public sealed class MotionRef { public string Anim; public int Dir, Lo = -1, Hi = -1; }

    /// <summary>One button: slice button (graphic list + design texts) or native button (design rounded rectangle + text).</summary>
    public sealed class BtnSpec
    {
        public string Key, List;              // List: graphic list without prefix; null = native
        public int[] Rect;                    // x, y, w, h in picture coordinates (status display / click area)
        public Colors3 Text;                  // null = config default
        public string ClickTag, ClickValue;   // optional extra direct connection on Mouse click (e.g. 中断自动 clears the auto programs)
        public List<Step> Program = new List<Step>();
        public int[] TextRect;                // optional geometry of the label copy (e.g. the whole button)
        public int? TextAlign;                // optional label alignment (0 left, 1 centre, 2 right)
    }

    /// <summary>
    /// A set of buttons sharing one internal tag. Kinds:
    ///   pair       two buttons (Plant A rule): press = selected look; when done this button is disabled, the other one available again.
    ///              Without program: done on release. With programs: running until the clock finished the program; both buttons
    ///              are blocked while one runs. codes 0 = start, 2i-1 = button i held/running, 2i = button i done.
    ///              "anim": the two programs drive one animation to its two ends; the code then follows that animation's position.
    ///              "requires": interlock on animation positions (anim-bound pairs): while it does not hold the clock writes the
    ///              blocked code 9 (both buttons disabled), and a queued program whose interlock fails when it would start is dropped.
    ///   momentary  selected look while held, normal again after release (repeatable). codes 0 = idle, i = button i held.
    ///   select     one of n selected (stays selected), 0 = none. codes i = button i selected.
    ///   cycle      every button runs a program: selected while it runs, normal again when done; all blocked while one runs.
    ///   toggle     one button, a click switches 0 (off) / 1 (on): two click areas on top of each other, each visible in one state.
    /// "picture": the picture the buttons are in (default: the config's picture; e.g. a popup picture).
    /// </summary>
    public sealed class GroupSpec
    {
        /// <summary>Code of an interlocked group whose condition does not hold: both buttons look disabled and cannot be clicked.</summary>
        public const int Blocked = 9;
        public string Id, Name, Tag, Kind, Anim, Picture;
        public int Initial;
        public bool Native, NativeDisabled; public int OnBack, OnText, OffBack, OffText, DisBack, DisText;
        public List<BtnSpec> Buttons = new List<BtnSpec>();
        public List<Cond> Requires = new List<Cond>();
        public int N { get { return Buttons.Count; } }
        public bool Programs { get { return Buttons.Any(b => b.Program.Count > 0); } }
        public bool Conditional { get { return Requires.Count > 0; } }
        public string StepTag { get { return Tag + "_S"; } }
        public int Pressed(int i) { return Kind == "pair" ? 2 * i - 1 : i; }
        /// <summary>Code right after the release: done (pair without program), 0 (momentary), unchanged (select, cycle, pair with program).</summary>
        public int Released(int i) { return Kind == "pair" ? (Programs ? 2 * i - 1 : 2 * i) : Kind == "momentary" ? 0 : i; }
        /// <summary>Code the clock writes when the program of button i is finished.</summary>
        public int Done(int i) { return Kind == "pair" ? 2 * i : 0; }
        public int Max { get { return Kind == "pair" ? 2 * N : N; } }
        public IEnumerable<int> Codes { get { var c = Enumerable.Range(0, Max + 1); return Conditional ? c.Concat(new[] { Blocked }) : c; } }
        public IEnumerable<int> Resting
        {
            get
            {
                IEnumerable<int> r = Kind == "pair" ? new[] { 0 }.Concat(Enumerable.Range(1, N).Select(i => 2 * i)) : Kind == "select" || Kind == "toggle" ? Enumerable.Range(0, Max + 1) : new[] { 0 };
                return Conditional ? r.Concat(new[] { Blocked }) : r;
            }
        }
        public int Index(string key) { return Buttons.FindIndex(b => b.Key == key) + 1; }
        /// <summary>Code in which a status shows its "when" value: done (pair), selected (select), held (momentary), running (cycle), on (toggle).</summary>
        public int StateCode(string key) { int i = Index(key); return Kind == "pair" ? 2 * i : i; }
    }

    /// <summary>
    /// A design object copied to the top level whose properties follow a source. Sources (one of):
    ///   tag     a group's tag ("when" keys are button keys)          anim    an animation's position ("when" keys are positions)
    ///   anims   several animations (value = position1 * 10 + ...)    motion  moves of animations (motion tag; "on" value while one moves)
    ///   steps   the step of a button's program ("show": number or name; idle: "else")
    /// "copy": the design object is hidden and replaced (optional "rect" overrides its geometry, e.g. wider for longer texts).
    /// "like" + "rect": a new object styled like that design object (which stays), for indicators the design only has inside a picture.
    /// "picture": the picture the object is in (default: the config's picture).
    /// </summary>
    public sealed class StatusSpec
    {
        public string Id, Copy, Like, Tag, Anim, Picture;
        public int[] Rect;
        public int? Align;                    // text alignment of the copy (0 left, 1 centre, 2 right), e.g. right for values that get longer
        public string Source { get { return Copy ?? Like; } }
        public List<string> Anims;            // several animations: value = position1 * 10 + position2 ..., "when" keys are those numbers
        public List<MotionRef> Motion;        // moves of animations (the motion tag)
        public string Steps, Show;            // program of button Steps; Show = number (1, 2, ...) or name (StepNames)
        public List<string> StepNames;
        public List<StatusProp> Props = new List<StatusProp>();
        /// <summary>"sim": true — also shows its "on" values while its simulated 0/1 tag (sim tagPrefix + id) is 1; the sim clock of its picture sets that tag at random.</summary>
        public bool Sim;
        /// <summary>"sim" without tag/anim/anims/motion/steps: the status follows only its simulated tag (e.g. a spare valve).</summary>
        public bool SimOnly { get { return Sim && Tag == null && Anim == null && Anims == null && Motion == null && Steps == null; } }
    }

    public sealed class StatusProp
    {
        public string Property;
        public object Else, On;               // On: value while one of the motion bands is active (motion source)
        public List<KeyValuePair<string, object>> When = new List<KeyValuePair<string, object>>();   // button key, or position (anim)
    }

    /// <summary>Frame sequence: status display whose Index is the animation position (tag prefix + id), optionally visible only in a position range of an animation.</summary>
    public sealed class AnimSpec
    {
        public string Id, Name, List, VisAnim;
        public int Frames, Start, VisFrom, VisTo;
        public int[] Rect;
        /// <summary>While this display is visible its frames show these other animations at these positions (e.g. the gate frames show the water door open).</summary>
        public Dictionary<string, int> Assume = new Dictionary<string, int>();
    }

    /// <summary>Static picture embedded in a graphic object (model base, overlays that sit between moving parts).</summary>
    public sealed class ImageSpec { public string Id, Png; public int[] Rect; }

    /// <summary>Status display whose picture follows a group's tag (e.g. pump colours follow 泵站啟動/停止).</summary>
    public sealed class DisplaySpec
    {
        public string Id, List, Tag;
        public int[] Rect;
        public int Else;
        public List<KeyValuePair<string, int>> When = new List<KeyValuePair<string, int>>();
    }

    /// <summary>One entry of the model, in drawing order (first = bottom).</summary>
    public sealed class ModelItem { public ImageSpec Image; public AnimSpec Anim; public DisplaySpec Display; }
    public sealed class ButtonConfig
    {
        public string Picture, TagGroup, ListPrefix, GracsSubdir, AnimTagPrefix = "A_", ClockName = "Tb_Clock", StackAbove, MotionTag;
        public int[] ClockRect;
        /// <summary>Simulated status dots ("sim" at the top): tag prefix, share of time on, mean seconds a state holds, the 1 s clock object per picture.</summary>
        public string SimTagPrefix, SimClockName = "Tb_SimClock";
        public int[] SimClockRect = { 0, 0, 1, 1 };
        public double SimOn = 0.35, SimHold = 4;
        /// <summary>A status with "sim" follows its own expression + SimOffset * simulated tag: codes from SimOffset up mean "simulated on".</summary>
        public const int SimOffset = 100000;
        public Colors3 Text, Sub;
        public List<string> Hide = new List<string>();
        public List<GroupSpec> Groups = new List<GroupSpec>();
        public List<StatusSpec> Statuses = new List<StatusSpec>();
        public List<ModelItem> Model = new List<ModelItem>();
        public string Root;
        /// <summary>Offline click test: image files are not needed (only plan / apply / verify embed them).</summary>
        public bool Offline;

        public IEnumerable<AnimSpec> Anims { get { return Model.Where(m => m.Anim != null).Select(m => m.Anim); } }
        public AnimSpec Anim(string id) { return Anims.FirstOrDefault(a => a.Id == id); }
        public string AnimTag(string id) { return AnimTagPrefix + id; }
        public string SimTag(StatusSpec s) { return SimTagPrefix + s.Id; }
        public GroupSpec GroupOfTag(string tag) { return Groups.FirstOrDefault(g => g.Tag == tag); }
        public IEnumerable<KeyValuePair<GroupSpec, BtnSpec>> AllButtons { get { return Groups.SelectMany(g => g.Buttons.Select(b => new KeyValuePair<GroupSpec, BtnSpec>(g, b))); } }
        public string ListName(string list) { return ListPrefix + list; }
        public string ListPicture(string list, int index) { return Path.Combine(GracsSubdir, list, ListPrefix + list + "_" + index.ToString("00", CultureInfo.InvariantCulture) + ".png"); }
        public string AbsPath(string p) { p = CliAnything.WinCC.Utils.Backend.Expand(p); return Path.IsPathRooted(p) ? p : Path.Combine(Root, p); }

        public static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        public string PictureOf(GroupSpec g) { return g.Picture ?? Picture; }
        public string PictureOf(StatusSpec s) { return s.Picture ?? Picture; }
        /// <summary>Every picture the config writes to: the main picture (model, clock) first.</summary>
        public List<string> Pictures
        {
            get
            {
                var l = new List<string> { Picture };
                foreach (string p in Groups.Select(PictureOf).Concat(Statuses.Select(PictureOf))) if (!l.Any(x => Same(x, p))) l.Add(p);
                return l;
            }
        }

        /// <summary>1-based position of an animation in the model (its motion codes are index * 100 + ...); 0 = unknown.</summary>
        public int AnimIndex(string id) { int k = 0; foreach (var a in Anims) { k++; if (a.Id == id) return k; } return 0; }
        /// <summary>Motion code written by the clock for one frame step: animation index * 100 + position moved into, + 50 when moving down; 0 = nothing moves.</summary>
        public static int MotionCode(int index, int dir, int to) { return index * 100 + (dir > 0 ? 0 : 50) + to; }
        public int[] MotionBand(MotionRef m) { int idx = AnimIndex(m.Anim); return new[] { MotionCode(idx, m.Dir, m.Lo), MotionCode(idx, m.Dir, m.Hi) }; }
        public List<int> MotionCodes
        {
            get
            {
                var l = new List<int> { 0 }; int k = 0;
                foreach (var a in Anims) { k++; for (int to = 1; to < a.Frames; to++) l.Add(MotionCode(k, 1, to)); for (int to = 0; to < a.Frames - 1; to++) l.Add(MotionCode(k, -1, to)); }
                return l;
            }
        }

        public bool FindButton(string key, out GroupSpec group, out int index)
        {
            foreach (var g in Groups) { int i = g.Index(key); if (i > 0) { group = g; index = i; return true; } }
            group = null; index = 0; return false;
        }

        public static bool Holds(IEnumerable<Cond> conds, Func<string, int> position) { return conds.All(x => position(x.Anim) >= x.From && position(x.Anim) <= x.To); }
        /// <summary>Interlock in clock-table form: anim tag:from:to;... ("" = none).</summary>
        public string CondText(GroupSpec g) { return string.Join(";", g.Requires.Select(x => AnimTag(x.Anim) + ":" + x.From.ToString(CultureInfo.InvariantCulture) + ":" + x.To.ToString(CultureInfo.InvariantCulture))); }

        /// <summary>Dynamic dialog expression of a status over several animations: 'A'*10+'B'.</summary>
        public string ComboExpr(StatusSpec s)
        {
            int n = s.Anims.Count;
            return string.Join("+", s.Anims.Select((id, i) => "'" + AnimTag(id) + "'" + (n - 1 - i > 0 ? "*" + ((int)Math.Pow(10, n - 1 - i)).ToString(CultureInfo.InvariantCulture) : "")));
        }

        public List<int> ComboCodes(StatusSpec s)
        {
            var codes = new List<int> { 0 };
            foreach (string id in s.Anims) { var a = Anim(id); int f = a == null ? 1 : a.Frames; codes = codes.SelectMany(x => Enumerable.Range(0, f).Select(k => x * 10 + k)).ToList(); }
            return codes;
        }

        public int ComboValue(StatusSpec s, Func<string, int> position) { int v = 0; foreach (string id in s.Anims) v = v * 10 + position(id); return v; }
        public bool NeedsClock { get { return Groups.Any(g => g.Programs); } }

        /// <summary>
        /// Tag (or expression) a status follows, the codes it can take, and its value when the Runtime starts.
        /// "sim": the simulated 0/1 tag is added as SimOffset * tag (it starts at 0, so the start value is that of the status's own logic).
        /// </summary>
        public void StatusSource(StatusSpec s, out string tag, out List<int> codes, out int initial)
        {
            BaseSource(s, out tag, out codes, out initial);
            if (!s.Sim) return;
            tag = (s.SimOnly ? "" : Kit.Expr(tag) + "+") + "'" + SimTag(s) + "'*" + SimOffset.ToString(CultureInfo.InvariantCulture);
            codes = codes.Concat(codes.Select(x => x + SimOffset)).ToList();
        }

        /// <summary>Value of a status's expression from tag values (Runtime check).</summary>
        public double StatusValue(StatusSpec s, Func<string, double> read)
        {
            string tag; List<int> codes; int initial; BaseSource(s, out tag, out codes, out initial);
            double v = s.SimOnly ? 0 : s.Anims != null ? ComboValue(s, id => (int)Math.Round(read(AnimTag(id)))) : read(tag);
            return s.Sim ? v + SimOffset * Math.Round(read(SimTag(s))) : v;
        }

        /// <summary>Tags a status reads.</summary>
        public List<string> StatusTags(StatusSpec s)
        {
            string tag; List<int> codes; int initial; BaseSource(s, out tag, out codes, out initial);
            var l = s.SimOnly ? new List<string>() : s.Anims != null ? s.Anims.Select(AnimTag).ToList() : new List<string> { tag };
            if (s.Sim) l.Add(SimTag(s));
            return l;
        }

        /// <summary>
        /// Cyclic (1 s) script of the sim clock of one picture: every second each simulated tag of that picture is drawn anew with
        /// probability 1/hold (on with probability "on"); it is written only when it changes.
        /// </summary>
        public string SimVbs(string picture)
        {
            var tags = Statuses.Where(x => x.Sim && Same(PictureOf(x), picture)).Select(SimTag).ToList();
            Func<double, string> n = v => v.ToString("0.####", CultureInfo.InvariantCulture);
            var b = new StringBuilder();
            b.Append("' generated by button apply: simulated status dots of this picture, random 0/1 (replace by PLC tags later)\r\n");
            b.Append("Dim t, i, v\r\n");
            b.Append("On Error Resume Next\r\n");
            b.Append("Randomize\r\n");
            b.Append("t = Array(" + string.Join(", ", tags.Select(x => "\"" + x + "\"")) + ")\r\n");
            b.Append("For i = 0 To UBound(t)\r\n");
            b.Append("  If Rnd < " + n(1 / SimHold) + " Then\r\n");
            b.Append("    v = 0\r\n");
            b.Append("    If Rnd < " + n(SimOn) + " Then v = 1\r\n");
            b.Append("    If CLng(HMIRuntime.Tags(t(i)).Read) <> v Then HMIRuntime.Tags(t(i)).Write v\r\n");
            b.Append("  End If\r\n");
            b.Append("Next\r\n");
            b.Append("$RESULT = \"\"\r\n");
            return b.ToString();
        }

        /// <summary>Tag (or expression) of the status's own logic, without the simulation.</summary>
        public void BaseSource(StatusSpec s, out string tag, out List<int> codes, out int initial)
        {
            if (s.SimOnly) { tag = null; codes = new List<int> { 0 }; initial = 0; return; }
            if (s.Anims != null) { tag = ComboExpr(s); codes = ComboCodes(s); initial = ComboValue(s, id => Anim(id).Start); return; }
            if (s.Anim != null) { var a = Anim(s.Anim); tag = AnimTag(a.Id); codes = Enumerable.Range(0, a.Frames).ToList(); initial = a.Start; return; }
            if (s.Motion != null) { tag = MotionTag; codes = MotionCodes; initial = 0; return; }
            if (s.Steps != null)
            {
                GroupSpec g; int i; FindButton(s.Steps, out g, out i);
                int code = g.Pressed(i), n = g.Buttons[i - 1].Program.Count;
                tag = g.StepTag; codes = new List<int> { 0 }; codes.AddRange(Enumerable.Range(0, n + 1).Select(k => code * 100 + k)); initial = 0; return;
            }
            var grp = GroupOfTag(s.Tag); tag = grp.Tag; codes = grp.Codes.ToList(); initial = grp.Initial;
        }

        /// <summary>#RRGGBB -> WinCC colour (R + G*256 + B*65536).</summary>
        public static int Color(object v)
        {
            string s = Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
            if (!s.StartsWith("#") || s.Length != 7) throw new InvalidDataException("colour must be #RRGGBB: " + s);
            int rgb = int.Parse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return ((rgb >> 16) & 0xFF) + (((rgb >> 8) & 0xFF) << 8) + ((rgb & 0xFF) << 16);
        }

        static Colors3 C3(Dictionary<string, object> d) { return new Colors3 { Normal = Color(d["normal"]), Active = Color(d["active"]), Disabled = Color(d["disabled"]) }; }
        static int I(object v) { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
        static int[] Ints(object v) { return ((IEnumerable)v).Cast<object>().Select(I).ToArray(); }

        public static ButtonConfig Load(string path, string root)
        {
            var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            var c = new ButtonConfig { Picture = S(r, "picture"), TagGroup = S(r, "tagGroup"), ListPrefix = S(r, "listPrefix"), GracsSubdir = S(r, "gracsSubdir"), Root = root };
            c.Text = C3((Dictionary<string, object>)r["text"]); c.Sub = C3((Dictionary<string, object>)r["sub"]);
            if (r.ContainsKey("animTagPrefix")) c.AnimTagPrefix = S(r, "animTagPrefix");
            if (r.ContainsKey("stackAbove")) c.StackAbove = S(r, "stackAbove");
            if (r.ContainsKey("motionTag")) c.MotionTag = S(r, "motionTag");
            object o;
            if (r.TryGetValue("clock", out o)) { var k = (Dictionary<string, object>)o; c.ClockName = O(k, "name") ?? c.ClockName; c.ClockRect = Ints(k["rect"]); }
            if (r.TryGetValue("sim", out o))
            {
                var k = (Dictionary<string, object>)o;
                c.SimTagPrefix = S(k, "tagPrefix");
                if (k.ContainsKey("on")) c.SimOn = Convert.ToDouble(k["on"], CultureInfo.InvariantCulture);
                if (k.ContainsKey("hold")) c.SimHold = Convert.ToDouble(k["hold"], CultureInfo.InvariantCulture);
                object ck;
                if (k.TryGetValue("clock", out ck)) { var cd = (Dictionary<string, object>)ck; c.SimClockName = O(cd, "name") ?? c.SimClockName; if (cd.ContainsKey("rect")) c.SimClockRect = Ints(cd["rect"]); }
            }
            if (r.TryGetValue("hide", out o)) c.Hide.AddRange(((IEnumerable)o).Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)));
            foreach (var d in Rows(r, "groups"))
            {
                var g = new GroupSpec { Id = S(d, "id"), Name = O(d, "name") ?? S(d, "id"), Tag = S(d, "tag"), Kind = S(d, "kind"), Anim = O(d, "anim"), Picture = O(d, "picture"), Initial = d.ContainsKey("initial") ? I(d["initial"]) : 0 };
                object nat;
                if (d.TryGetValue("native", out nat))
                {
                    var n = (Dictionary<string, object>)nat; var on = (Dictionary<string, object>)n["on"]; var off = (Dictionary<string, object>)n["off"];
                    g.Native = true; g.OnBack = Color(on["back"]); g.OnText = Color(on["text"]); g.OffBack = Color(off["back"]); g.OffText = Color(off["text"]);
                    object dis;
                    if (n.TryGetValue("disabled", out dis)) { var dd = (Dictionary<string, object>)dis; g.NativeDisabled = true; g.DisBack = Color(dd["back"]); g.DisText = Color(dd["text"]); }
                }
                foreach (var q in Rows(d, "requires")) g.Requires.Add(new Cond { Anim = S(q, "anim"), From = I(q["from"]), To = I(q["to"]) });
                foreach (var b in Rows(d, "buttons"))
                {
                    var bs = new BtnSpec { Key = S(b, "key"), List = O(b, "list"), Rect = Ints(b["rect"]) };
                    object tx; if (b.TryGetValue("text", out tx)) bs.Text = C3((Dictionary<string, object>)tx);
                    if (b.ContainsKey("textRect")) bs.TextRect = Ints(b["textRect"]);
                    string ta = O(b, "textAlign"); if (ta != null) bs.TextAlign = ta == "right" ? 2 : ta == "center" ? 1 : 0;
                    object ck; if (b.TryGetValue("click", out ck)) { var k = (Dictionary<string, object>)ck; bs.ClickTag = S(k, "tag"); bs.ClickValue = Convert.ToString(k["value"], CultureInfo.InvariantCulture); }
                    object pg;
                    if (b.TryGetValue("program", out pg))
                        foreach (object st in (IEnumerable)pg)
                        {
                            var a = ((IEnumerable)st).Cast<object>().ToArray();
                            bs.Program.Add(new Step { Anim = Convert.ToString(a[0], CultureInfo.InvariantCulture), Target = I(a[1]) });
                        }
                    g.Buttons.Add(bs);
                }
                c.Groups.Add(g);
            }
            foreach (var d in Rows(r, "model"))
            {
                var m = new ModelItem();
                if (d.ContainsKey("image")) m.Image = new ImageSpec { Id = S(d, "image"), Png = S(d, "png"), Rect = Ints(d["rect"]) };
                else if (d.ContainsKey("anim"))
                {
                    var a = new AnimSpec { Id = S(d, "anim"), Name = O(d, "name"), List = S(d, "list"), Frames = I(d["frames"]), Start = d.ContainsKey("start") ? I(d["start"]) : 0, Rect = Ints(d["rect"]) };
                    object v;
                    if (d.TryGetValue("visible", out v)) { var vv = (Dictionary<string, object>)v; a.VisAnim = S(vv, "anim"); a.VisFrom = I(vv["from"]); a.VisTo = I(vv["to"]); }
                    object asm;
                    if (d.TryGetValue("assume", out asm)) foreach (var kv in (Dictionary<string, object>)asm) a.Assume[kv.Key] = I(kv.Value);
                    m.Anim = a;
                }
                else
                {
                    var p = new DisplaySpec { Id = S(d, "display"), List = S(d, "list"), Tag = S(d, "tag"), Rect = Ints(d["rect"]), Else = I(d["else"]) };
                    foreach (var kv in (Dictionary<string, object>)d["when"]) p.When.Add(new KeyValuePair<string, int>(kv.Key, I(kv.Value)));
                    m.Display = p;
                }
                c.Model.Add(m);
            }
            if (r.TryGetValue("statuses", out o))
                foreach (Dictionary<string, object> d in (IEnumerable)o)
                {
                    var s = new StatusSpec { Id = S(d, "id"), Copy = O(d, "copy"), Like = O(d, "like"), Tag = O(d, "tag"), Anim = O(d, "anim"), Picture = O(d, "picture") };
                    if (d.ContainsKey("rect")) s.Rect = Ints(d["rect"]);
                    s.Sim = d.ContainsKey("sim") && Convert.ToBoolean(d["sim"], CultureInfo.InvariantCulture);
                    string al = O(d, "align"); if (al != null) s.Align = al == "right" ? 2 : al == "center" ? 1 : 0;
                    object an; if (d.TryGetValue("anims", out an)) s.Anims = ((IEnumerable)an).Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToList();
                    object mo;
                    if (d.TryGetValue("motion", out mo))
                    {
                        s.Motion = new List<MotionRef>();
                        foreach (Dictionary<string, object> x in (IEnumerable)mo)
                        {
                            var mr = new MotionRef { Anim = S(x, "anim"), Dir = S(x, "dir") == "down" ? -1 : 1 };
                            object at; if (x.TryGetValue("at", out at)) { var ab = Ints(at); mr.Lo = ab[0]; mr.Hi = ab[1]; }
                            s.Motion.Add(mr);
                        }
                    }
                    if (d.ContainsKey("steps")) { s.Steps = S(d, "steps"); s.Show = O(d, "show") ?? "number"; object nm; if (d.TryGetValue("names", out nm)) s.StepNames = ((IEnumerable)nm).Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToList(); }
                    IEnumerable<Dictionary<string, object>> props = d.ContainsKey("props") ? ((IEnumerable)d["props"]).Cast<Dictionary<string, object>>() : new[] { d };
                    foreach (var pd in props)
                    {
                        var sp = new StatusProp { Property = S(pd, "property") };
                        Func<object, object> val = v => sp.Property == "Text" ? (object)Convert.ToString(v, CultureInfo.InvariantCulture) : Color(v);
                        sp.Else = val(pd["else"]);
                        object on; if (pd.TryGetValue("on", out on)) sp.On = val(on);
                        object wh; if (pd.TryGetValue("when", out wh)) foreach (var kv in (Dictionary<string, object>)wh) sp.When.Add(new KeyValuePair<string, object>(kv.Key, val(kv.Value)));
                        s.Props.Add(sp);
                    }
                    c.Statuses.Add(s);
                }
            // motion bands without "at": every position the animation can move into in that direction
            foreach (var mr in c.Statuses.Where(s => s.Motion != null).SelectMany(s => s.Motion))
            {
                var a = c.Anim(mr.Anim); if (a == null || mr.Lo >= 0) continue;
                if (mr.Dir > 0) { mr.Lo = 1; mr.Hi = a.Frames - 1; } else { mr.Lo = 0; mr.Hi = a.Frames - 2; }
            }
            // a pair bound to an animation starts in the state of that animation's start position (blocked when its interlock does not hold)
            foreach (var g in c.Groups.Where(x => x.Anim != null && x.Kind == "pair"))
            {
                var a = c.Anim(g.Anim);
                if (a == null) continue;
                int i = g.Buttons.FindIndex(b => b.Program.Count == 1 && b.Program[0].Target == a.Start) + 1;
                g.Initial = i > 0 ? 2 * i : 0;
                if (g.Conditional && g.Requires.All(x => c.Anim(x.Anim) != null) && !Holds(g.Requires, id => c.Anim(id).Start)) g.Initial = GroupSpec.Blocked;
            }
            return c;
        }
        public List<string> Validate()
        {
            var e = new List<string>();
            if (!Picture.EndsWith(".Pdl", StringComparison.OrdinalIgnoreCase)) e.Add("picture must end with .Pdl");
            foreach (string p in Pictures) if (!p.EndsWith(".Pdl", StringComparison.OrdinalIgnoreCase)) e.Add("picture " + p + " must end with .Pdl");
            foreach (var g in Groups.GroupBy(x => x.Tag).Where(x => x.Count() > 1)) e.Add("tag " + g.Key + " used by several groups");
            foreach (var k in AllButtons.GroupBy(x => x.Value.Key).Where(x => x.Count() > 1)) e.Add("duplicate button key " + k.Key);
            foreach (var k in Statuses.GroupBy(x => x.Id).Where(x => x.Count() > 1)) e.Add("duplicate status id " + k.Key);
            foreach (var k in Model.Select(m => m.Image != null ? m.Image.Id : m.Anim != null ? m.Anim.Id : m.Display.Id).GroupBy(x => x).Where(x => x.Count() > 1)) e.Add("duplicate model id " + k.Key);
            if (MotionTag != null && Groups.Any(g => g.Tag == MotionTag || g.StepTag == MotionTag)) e.Add("motionTag " + MotionTag + " is a group tag");
            if (SimTagPrefix != null)
            {
                if (!SimClockName.StartsWith("Tb_", StringComparison.Ordinal)) e.Add("sim clock name must start with Tb_ (button apply removes and rebuilds Tb_ objects)");
                if (SimOn <= 0 || SimOn >= 1) e.Add("sim on must be between 0 and 1 (share of time a simulated status is on)");
                if (SimHold < 1) e.Add("sim hold must be at least 1 (mean seconds a simulated status keeps its state)");
                if (SimClockRect == null || SimClockRect.Length != 4 || SimClockRect[2] <= 0 || SimClockRect[3] <= 0) e.Add("sim clock rect needs x, y, w, h");
                if (Groups.Any(g => g.Tag.StartsWith(SimTagPrefix, StringComparison.Ordinal))) e.Add("sim tagPrefix " + SimTagPrefix + " is the start of a group tag");
            }
            foreach (var a in Anims)
            {
                if (a.Frames < 2) e.Add("anim " + a.Id + ": at least 2 frames");
                if (a.Frames > 50) e.Add("anim " + a.Id + ": at most 50 frames (motion codes)");
                if (a.Start < 0 || a.Start >= a.Frames) e.Add("anim " + a.Id + ": start " + a.Start + " outside 0.." + (a.Frames - 1));
                if (a.Rect.Length != 4) e.Add("anim " + a.Id + ": rect needs x, y, w, h");
                if (a.VisAnim != null) { var v = Anim(a.VisAnim); if (v == null) e.Add("anim " + a.Id + ": visible follows unknown anim " + a.VisAnim); else if (a.VisFrom < 0 || a.VisTo >= v.Frames || a.VisFrom > a.VisTo) e.Add("anim " + a.Id + ": visible range " + a.VisFrom + ".." + a.VisTo + " outside " + v.Id); }
                foreach (var kv in a.Assume) { var o = Anim(kv.Key); if (o == null || o == a) e.Add("anim " + a.Id + ": assumes unknown anim " + kv.Key); else if (kv.Value < 0 || kv.Value >= o.Frames) e.Add("anim " + a.Id + ": assumes " + kv.Key + " at " + kv.Value + ", outside 0.." + (o.Frames - 1)); }
            }
            // animations sharing a place: for every position of the anim that decides, exactly one of them is visible
            foreach (var grp in Anims.Where(a => a.VisAnim != null).GroupBy(a => a.VisAnim))
            {
                var v = Anim(grp.Key); if (v == null) continue;
                for (int p = 0; p < v.Frames; p++) { int n = grp.Count(a => p >= a.VisFrom && p <= a.VisTo); if (n != 1) e.Add("anims following " + v.Id + ": " + n + " visible at position " + p + " (exactly one must be)"); }
            }
            foreach (var m in Model.Where(x => x.Image != null)) { if (!Offline && !File.Exists(AbsPath(m.Image.Png))) e.Add("image " + m.Image.Id + ": file missing " + AbsPath(m.Image.Png)); if (m.Image.Rect.Length != 4) e.Add("image " + m.Image.Id + ": rect needs x, y, w, h"); }
            foreach (var m in Model.Where(x => x.Display != null))
            {
                var g = GroupOfTag(m.Display.Tag);
                if (g == null) { e.Add("display " + m.Display.Id + ": tag " + m.Display.Tag + " belongs to no group"); continue; }
                foreach (var w in m.Display.When) if (g.Index(w.Key) == 0) e.Add("display " + m.Display.Id + ": " + w.Key + " is not a button of " + g.Id);
            }
            if (NeedsClock && (ClockRect == null || ClockRect.Length != 4)) e.Add("clock: rect missing (programs need the sequence clock)");
            foreach (var g in Groups)
            {
                if (g.Kind != "pair" && g.Kind != "momentary" && g.Kind != "select" && g.Kind != "cycle" && g.Kind != "toggle") e.Add(g.Id + ": kind must be pair, momentary, select, cycle or toggle");
                if (g.Kind == "pair" && g.N != 2) e.Add(g.Id + ": a pair has exactly 2 buttons");
                if (g.Kind == "toggle" && (g.N != 1 || g.Programs || g.Anim != null)) e.Add(g.Id + ": a toggle has exactly one button, no program and no anim");
                if (g.N == 0) e.Add(g.Id + ": no buttons");
                if (!g.Resting.Contains(g.Initial)) e.Add(g.Id + ": initial " + g.Initial + " is not a resting code");
                if (g.Native && g.Kind == "cycle") e.Add(g.Id + ": native buttons are pair, select, momentary or toggle");
                if (g.Native && g.Kind == "pair" && !g.NativeDisabled) e.Add(g.Id + ": a native pair needs native.disabled colours (done / blocked look)");
                if (g.Programs && (g.Kind == "pair" || g.Kind == "cycle") && g.Buttons.Any(b => b.Program.Count == 0)) e.Add(g.Id + ": every button of a " + g.Kind + " with programs needs a program");
                if (g.Kind == "cycle" && !g.Programs) e.Add(g.Id + ": a cycle group needs programs");
                if (g.Programs && g.Kind != "pair" && g.Kind != "cycle") e.Add(g.Id + ": programs are for pair or cycle groups");
                if (g.Anim != null)
                {
                    var a = Anim(g.Anim);
                    if (a == null || g.Kind != "pair") e.Add(g.Id + ": anim binding needs a pair and a known anim");
                    else if (g.Buttons.Any(b => b.Program.Count != 1 || b.Program[0].Anim != a.Id) || g.Buttons[0].Program[0].Target == g.Buttons[1].Program[0].Target)
                        e.Add(g.Id + ": an anim-bound pair needs one step per button on " + a.Id + " with two different targets");
                }
                if (g.Conditional)
                {
                    if (g.Anim == null) e.Add(g.Id + ": requires is for anim-bound pairs (the clock keeps their blocked state)");
                    foreach (var q in g.Requires) { var a = Anim(q.Anim); if (a == null) e.Add(g.Id + ": requires unknown anim " + q.Anim); else if (q.From < 0 || q.To >= a.Frames || q.From > q.To) e.Add(g.Id + ": requires " + q.Anim + " " + q.From + ".." + q.To + " outside 0.." + (a.Frames - 1)); }
                    if (GroupSpec.Blocked <= g.Max) e.Add(g.Id + ": blocked code " + GroupSpec.Blocked + " collides with the group's codes");
                }
                foreach (var b in g.Buttons)
                {
                    if (b.Rect == null || b.Rect.Length != 4 || b.Rect[2] <= 0 || b.Rect[3] <= 0) e.Add(b.Key + ": rect needs x, y, w, h");
                    if (b.TextRect != null && (b.TextRect.Length != 4 || b.TextRect[2] <= 0 || b.TextRect[3] <= 0)) e.Add(b.Key + ": textRect needs x, y, w, h");
                    if (!g.Native && string.IsNullOrEmpty(b.List)) e.Add(b.Key + ": list missing (or make the group native)");
                    foreach (var st in b.Program) { var a = Anim(st.Anim); if (a == null) e.Add(b.Key + ": program uses unknown anim " + st.Anim); else if (st.Target < 0 || st.Target >= a.Frames) e.Add(b.Key + ": target " + st.Target + " outside 0.." + (a.Frames - 1) + " of " + a.Id); }
                    if (b.ClickTag != null)
                    {
                        var t = GroupOfTag(b.ClickTag); int v;
                        if (t == null) e.Add(b.Key + ": click tag " + b.ClickTag + " belongs to no group");
                        else if (!int.TryParse(b.ClickValue, out v) || !t.Resting.Contains(v)) e.Add(b.Key + ": click value " + b.ClickValue + " is not a resting code of " + t.Id);
                        if (g.Kind != "momentary") e.Add(b.Key + ": click is only for momentary buttons (pair/select use their events)");
                    }
                }
            }
            foreach (var s in Statuses)
            {
                if ((s.Copy != null) == (s.Like != null)) e.Add("status " + s.Id + ": give one of copy, like");
                if (s.Like != null && (s.Rect == null || s.Rect.Length != 4 || s.Rect[2] <= 0 || s.Rect[3] <= 0)) e.Add("status " + s.Id + ": like needs rect [x, y, w, h]");
                if (s.Copy != null && s.Rect != null && (s.Rect.Length != 4 || s.Rect[2] <= 0 || s.Rect[3] <= 0)) e.Add("status " + s.Id + ": rect needs x, y, w, h");
                int sources = (s.Tag != null ? 1 : 0) + (s.Anim != null ? 1 : 0) + (s.Anims != null ? 1 : 0) + (s.Motion != null ? 1 : 0) + (s.Steps != null ? 1 : 0);
                if (sources != 1 && !(sources == 0 && s.Sim)) { e.Add("status " + s.Id + ": give one of tag, anim, anims, motion, steps (or only sim)"); continue; }
                foreach (var p in s.Props) if (p.Property != "Text" && p.Property != "BackColor" && p.Property != "ForeColor") e.Add("status " + s.Id + ": property must be Text, BackColor or ForeColor");
                if (s.Sim)
                {
                    if (SimTagPrefix == null) e.Add("status " + s.Id + ": sim needs \"sim\": { \"tagPrefix\": ... } at the top of the config");
                    else if (SimTag(s).Any(ch => !(ch < 128 && (char.IsLetterOrDigit(ch) || ch == '_')))) e.Add("status " + s.Id + ": simulated tag " + SimTag(s) + " must be ASCII letters, digits, _");
                    foreach (var p in s.Props) if (p.On == null) e.Add("status " + s.Id + ": sim needs \"on\" (" + p.Property + " while the simulated tag is 1)");
                    if (s.SimOnly) continue;
                }
                if (s.Motion != null)
                {
                    if (MotionTag == null) e.Add("status " + s.Id + ": motion needs \"motionTag\"");
                    foreach (var mr in s.Motion)
                    {
                        var a = Anim(mr.Anim);
                        if (a == null) { e.Add("status " + s.Id + ": unknown anim " + mr.Anim); continue; }
                        int lo = mr.Dir > 0 ? 1 : 0, hi = mr.Dir > 0 ? a.Frames - 1 : a.Frames - 2;
                        if (mr.Lo < lo || mr.Hi > hi || mr.Lo > mr.Hi) e.Add("status " + s.Id + ": " + mr.Anim + (mr.Dir > 0 ? " up" : " down") + " into " + mr.Lo + ".." + mr.Hi + ", possible " + lo + ".." + hi);
                    }
                    var bands = s.Motion.Where(m => Anim(m.Anim) != null).Select(MotionBand).OrderBy(b => b[0]).ToList();
                    for (int k = 1; k < bands.Count; k++) if (bands[k][0] <= bands[k - 1][1]) e.Add("status " + s.Id + ": motion bands overlap");
                    foreach (var p in s.Props) if (p.On == null) e.Add("status " + s.Id + ": motion needs \"on\" (value while it moves)");
                    continue;
                }
                if (s.Steps != null)
                {
                    GroupSpec g; int i;
                    if (!FindButton(s.Steps, out g, out i) || g.Buttons[i - 1].Program.Count == 0) { e.Add("status " + s.Id + ": steps of " + s.Steps + ", which is no button with a program"); continue; }
                    if (s.Show != "number" && s.Show != "name") e.Add("status " + s.Id + ": show must be number or name");
                    if (s.Show == "name" && (s.StepNames == null || s.StepNames.Count != g.Buttons[i - 1].Program.Count)) e.Add("status " + s.Id + ": " + g.Buttons[i - 1].Program.Count + " step names needed (one per program step of " + s.Steps + ")");
                    foreach (var p in s.Props) if (p.Property != "Text") e.Add("status " + s.Id + ": steps show a Text");
                    continue;
                }
                if (s.Anims != null)
                {
                    foreach (string id in s.Anims) { var x = Anim(id); if (x == null) e.Add("status " + s.Id + ": unknown anim " + id); else if (x.Frames > 10) e.Add("status " + s.Id + ": " + id + " has more than 10 frames (anims combine as digits)"); }
                    foreach (var p in s.Props) foreach (var w in p.When) { int v; if (!int.TryParse(w.Key, out v) || !ComboCodes(s).Contains(v)) e.Add("status " + s.Id + ": " + w.Key + " is no combination of " + string.Join("+", s.Anims)); }
                    continue;
                }
                var gg = s.Tag != null ? GroupOfTag(s.Tag) : null; var aa = s.Anim != null ? Anim(s.Anim) : null;
                if (s.Tag != null && gg == null) { e.Add("status " + s.Id + ": tag " + s.Tag + " belongs to no group"); continue; }
                if (s.Anim != null && aa == null) { e.Add("status " + s.Id + ": unknown anim " + s.Anim); continue; }
                foreach (var p in s.Props)
                    foreach (var w in p.When)
                    {
                        int pos;
                        if (gg != null && gg.Index(w.Key) == 0) e.Add("status " + s.Id + ": " + w.Key + " is not a button of " + gg.Id);
                        if (aa != null && (!int.TryParse(w.Key, out pos) || pos < 0 || pos >= aa.Frames)) e.Add("status " + s.Id + ": " + w.Key + " is not a position of " + aa.Id);
                    }
            }
            return e;
        }

        static IEnumerable<Dictionary<string, object>> Rows(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || !(v is IEnumerable)) yield break;
            foreach (object o in (IEnumerable)v) yield return (Dictionary<string, object>)o;
        }

        static string O(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null; }

        static string S(Dictionary<string, object> d, string key)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            throw new InvalidDataException("button config: missing \"" + key + "\"");
        }
    }
    /// <summary>Tables (tag value -> property value) and direct connections of every generated object.</summary>
    public static class Rules
    {
        public static Colors3 TextOf(ButtonConfig c, BtnSpec b) { return b.Text ?? c.Text; }

        /// <summary>Status display Index: 0 normal, 1 selected (held / running / selected), 2 disabled (pair: done; interlocked group: blocked).</summary>
        public static Table Index(GroupSpec g, int i)
        {
            var t = new Table(0).Add(g.Pressed(i), g.Pressed(i), 1);
            if (g.Kind == "pair") t.Add(2 * i, 2 * i, 2);
            if (g.Conditional) t.Add(GroupSpec.Blocked, GroupSpec.Blocked, 2);
            return t;
        }

        public static Table Colour(GroupSpec g, int i, Colors3 c)
        {
            var t = new Table(c.Normal).Add(g.Pressed(i), g.Pressed(i), c.Active);
            if (g.Kind == "pair") t.Add(2 * i, 2 * i, c.Disabled);
            if (g.Conditional) t.Add(GroupSpec.Blocked, GroupSpec.Blocked, c.Disabled);
            return t;
        }

        public static bool HasOperation(GroupSpec g) { return g.Kind == "pair" || g.Kind == "cycle"; }

        /// <summary>Operator control enable of the click area: a done pair button cannot be clicked; while a program runs the group is blocked.</summary>
        public static Table Operation(GroupSpec g, int i)
        {
            if (g.Kind == "cycle") return new Table(false).Add(0, 0, true);
            if (g.Programs) { int j = 3 - i; return new Table(false).Add(0, 0, true).Add(2 * j, 2 * j, true); }
            return new Table(true).Add(2 * i, 2 * i, false);
        }

        /// <summary>Native look: on while pressed / selected / switched on; pairs: disabled when done or blocked.</summary>
        public static Table NativeBack(GroupSpec g, int i)
        {
            var t = new Table(g.OffBack).Add(g.Pressed(i), g.Pressed(i), g.OnBack);
            if (g.Kind == "pair") t.Add(2 * i, 2 * i, g.DisBack);
            if (g.Conditional) t.Add(GroupSpec.Blocked, GroupSpec.Blocked, g.DisBack);
            return t;
        }

        public static Table NativeText(GroupSpec g, int i)
        {
            var t = new Table(g.OffText).Add(g.Pressed(i), g.Pressed(i), g.OnText);
            if (g.Kind == "pair") t.Add(2 * i, 2 * i, g.DisText);
            if (g.Conditional) t.Add(GroupSpec.Blocked, GroupSpec.Blocked, g.DisText);
            return t;
        }

        /// <summary>Toggle: the click area of state s (0 = off, 1 = on) is visible only in that state; its click writes the other state.</summary>
        public static Table ToggleVisible(int state) { return new Table(false).Add(state, state, true); }

        /// <summary>Status value by code; "sim": codes from SimOffset up (simulated tag 1) show the prop's "on" value.</summary>
        public static Table Status(ButtonConfig c, StatusSpec s, StatusProp p)
        {
            var t = BaseStatus(c, s, p);
            if (!s.Sim) return t;
            string tag; List<int> codes; int initial; c.BaseSource(s, out tag, out codes, out initial);
            return t.Add(ButtonConfig.SimOffset + codes.Min(), ButtonConfig.SimOffset + codes.Max(), p.On);
        }

        static Table BaseStatus(ButtonConfig c, StatusSpec s, StatusProp p)
        {
            var t = new Table(p.Else);
            if (s.SimOnly) return t;
            if (s.Motion != null) { foreach (var m in s.Motion) { var b = c.MotionBand(m); t.Add(b[0], b[1], p.On); } return t; }
            if (s.Steps != null)
            {
                GroupSpec g; int i; c.FindButton(s.Steps, out g, out i);
                int code = g.Pressed(i); var prog = g.Buttons[i - 1].Program;
                for (int n = 0; n < prog.Count; n++) t.Add(code * 100 + n, code * 100 + n, s.Show == "name" ? (object)s.StepNames[n] : (n + 1).ToString(CultureInfo.InvariantCulture));
                return t;
            }
            if (s.Anim != null || s.Anims != null) foreach (var w in p.When) { int pos = int.Parse(w.Key, CultureInfo.InvariantCulture); t.Add(pos, pos, w.Value); }
            else { var g = c.GroupOfTag(s.Tag); foreach (var w in p.When) { int code = g.StateCode(w.Key); t.Add(code, code, w.Value); } }
            return t;
        }

        public static Table Display(ButtonConfig c, DisplaySpec d)
        {
            var g = c.GroupOfTag(d.Tag);
            var t = new Table(d.Else);
            foreach (var w in d.When) { int code = g.StateCode(w.Key); t.Add(code, code, w.Value); }
            return t;
        }

        /// <summary>Frame index = animation position.</summary>
        public static Table Frames(AnimSpec a) { var t = new Table(a.Start); for (int k = 0; k < a.Frames; k++) t.Add(k, k, k); return t; }
        public static Table Visible(AnimSpec a) { return new Table(false).Add(a.VisFrom, a.VisTo, true); }

        /// <summary>Direct connections of a button's click area (a toggle's first click area: off -> on; its second one is built by the builder).</summary>
        public static List<Link> Links(GroupSpec g, BtnSpec b, int i)
        {
            Func<string, int, Link> L = (ev, v) => new Link { Event = ev, Constant = v.ToString(CultureInfo.InvariantCulture), Tag = g.Tag };
            if (g.Kind == "toggle") return new List<Link> { L("OnClick", 1) };
            var l = new List<Link> { L("OnLButtonDown", g.Pressed(i)) };
            if ((g.Kind == "pair" && !g.Programs) || g.Kind == "momentary") l.Add(L("OnLButtonUp", g.Released(i)));
            if (b.ClickTag != null) l.Add(new Link { Event = "OnClick", Constant = b.ClickValue, Tag = b.ClickTag });
            return l;
        }
    }
}