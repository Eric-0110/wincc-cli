using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using CliAnything.WinCC.Modules.Nav;
using CliAnything.WinCC.Utils;
using GRAFEXELib;
using IO = CliAnything.WinCC.Modules.IoFields;

namespace CliAnything.WinCC.Modules.Popups
{
    /// <summary>popup plan | apply | verify | test | live (configs\popup.json).</summary>
    public static class PopupTool
    {
        /// <summary>Everything apply writes into one picture (objects, geometry, static values, dialog tables, direct connections, close link).</summary>
        static string Signature(PPic p)
        {
            var s = new System.Text.StringBuilder();
            s.Append(p.Name).Append("|").Append(p.Role).Append("|close ").Append(p.CloseLink == null ? "-" : p.CloseLink + " tag " + p.CloseLink.Tag).Append("\n");
            foreach (var o in p.Objects)
            {
                s.Append(o.Name).Append("|").Append(o.Kind).Append("|").Append(o.Source).Append("|").Append(o.X).Append(",").Append(o.Y).Append(",").Append(o.W).Append(",").Append(o.H);
                foreach (var kv in o.Props.OrderBy(k => k.Key, StringComparer.Ordinal)) s.Append("|").Append(kv.Key).Append("=").Append(Table.Fmt(kv.Value));
                foreach (var kv in o.Dyns.OrderBy(k => k.Key, StringComparer.Ordinal)) s.Append("|dyn ").Append(kv.Key).Append(" on ").Append(kv.Value.Tag).Append(": ").Append(kv.Value.Table);
                foreach (var l in o.Links) s.Append("|link ").Append(l).Append(" tag ").Append(l.Tag);
                s.Append("\n");
            }
            return StepState.Hash(s.ToString());
        }

        public static int Run(string mode, string configPath, string backupDir, string root, Dictionary<string, object> data, bool full = false)
        {
            try
            {
                var c = PopupConfig.Load(configPath, root);
                var bad = c.Validate();
                bad.AddRange(NavMatch(c));
                foreach (string b in bad) Console.WriteLine("ERROR " + b);
                if (bad.Count > 0) return 1;
                var pics = PopupModel.Build(c);
                data["tag"] = c.Tag; data["windows"] = c.Windows.Count; data["codes"] = c.Codes.Count(); data["pictures"] = pics.Select(p => p.Name).ToList();
                if (mode == "test") return Test(c, pics, data);
                if (mode == "live") return Live(c, pics, data);
                if (mode == "plan") Plan(c, pics);
                var st = new StepState("popup", full);
                if (mode != "plan")
                {
                    // pictures whose model and file are unchanged since their last good apply / verify equal the model: skip them
                    var same = new List<PPic>();
                    foreach (var p in pics)
                    {
                        string when;
                        if (st.Unchanged("pic:" + p.Name, Signature(p), StepState.Pictures(new[] { p.Name }), out when)) { same.Add(p); Console.WriteLine("unchanged " + p.Name + " (equal to the model since " + when + ")"); }
                    }
                    pics = pics.Where(p => !same.Contains(p)).ToList();
                    data["skipped_unchanged"] = same.Select(p => (object)p.Name).ToList();
                    if (pics.Count == 0)
                    {
                        var tagBad = CheckTag(c);
                        foreach (string b in tagBad) Console.WriteLine("FAIL  " + b);
                        data["failures"] = tagBad.Count;
                        Console.WriteLine(tagBad.Count == 0 ? mode + " OK: nothing changed, " + same.Count + " pictures equal the model (no Graphics Designer needed; --full checks them again)" : mode + " FAILED (" + tagBad.Count + ")");
                        return tagBad.Count == 0 ? 0 : 1;
                    }
                }
                Application app = Backend.Designer();
                var wr = new PopupWriter(c, app);
                var pre = wr.Check(pics);
                foreach (string b in pre) Console.WriteLine("ERROR " + b);
                if (mode == "plan") { Console.WriteLine(pre.Count == 0 ? "plan OK - run 'popup apply'" : "plan has errors"); return pre.Count == 0 ? 0 : 1; }
                if (mode == "verify") return Verify(c, pics, app, wr, data, st);
                if (pre.Count > 0) { Console.WriteLine("aborted: fix the errors above first"); return 1; }
                var sim = Simulate(c, pics, new Dictionary<string, object>());
                if (sim.Count > 0) { foreach (string s in sim.Take(5)) Console.WriteLine("FAIL  " + s); Console.WriteLine("aborted: the offline click test fails"); return 1; }
                EnsureTag(c);
                Directory.CreateDirectory(backupDir);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                foreach (var p in pics)
                {
                    string backup = Path.Combine(backupDir, Path.GetFileNameWithoutExtension(p.Name) + "_" + stamp + ".Pdl");
                    File.Copy(Path.Combine(app.ApplicationDataPath, p.Name), backup, true);
                    bool here; Document doc = Backend.Open(app, p.Name, true, out here);
                    try
                    {
                        var d = new Designer(app, doc);
                        int removed = 0;
                        try
                        {
                            using (Prof.Scope("popup: write " + p.Name)) { if (!(VbaHost.Enabled && wr.WriteInDesigner(d, p, out removed))) { removed = wr.RemoveGenerated(d); wr.Write(d, p); } }
                            doc.Selection.DeselectAll(); doc.Save();
                        }
                        catch (Exception)
                        {
                            Console.WriteLine("not saved: " + p.Name + " keeps its previous version");
                            if (here) { try { doc.Close(); } catch (Exception) { } here = false; }
                            throw;
                        }
                        Console.WriteLine("saved " + p.Name + " (" + p.Role + "): " + p.Objects.Count + " objects" + (removed > 0 ? " (replacing " + removed + ")" : "") + (p.Objects.Any(o => o.Kind == "copy") ? ", " + p.Objects.Count(o => o.Kind == "copy") + " of them live copies of design objects" : "") + "; backup " + Path.GetFileName(backup));
                    }
                    finally { if (here) doc.Close(); }
                }
                return Verify(c, pics, app, wr, data, st);
            }
            catch (Exception ex)
            {
                while (ex.InnerException != null) ex = ex.InnerException;
                Console.WriteLine("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        /// <summary>nav.json must dim exactly the codes of the windows marked dim, on the same tag.</summary>
        static List<string> NavMatch(PopupConfig c)
        {
            var e = new List<string>();
            if (!File.Exists(c.NavConfigPath)) return e;
            var nav = NavConfig.Load(c.NavConfigPath, c.Root);
            if (nav.Dim == null) { if (c.DimCodes.Any()) e.Add("nav.json has no overlay: the frames would not dim behind the popups (add \"overlay\" with tag " + c.Tag + ")"); return e; }
            if (nav.Dim.Tag != c.Tag) e.Add("nav.json overlay tag " + nav.Dim.Tag + " differs from " + c.Tag);
            var navCodes = new HashSet<int>(nav.Dim.Ranges.SelectMany(r => Enumerable.Range(r[0], r[1] - r[0] + 1)));
            var want = new HashSet<int>(c.DimCodes);
            if (!navCodes.SetEquals(want)) e.Add("nav.json overlay dims " + string.Join(",", navCodes.OrderBy(x => x)) + ", popup.json windows with dim: " + string.Join(",", want.OrderBy(x => x)));
            if (nav.Dim.Color != c.DimColor || nav.Dim.Transparency != c.DimTransparency) e.Add("nav.json overlay colour/transparency differ from popup.json dim");
            return e;
        }

        static IO.ImportConfig TagConfig(PopupConfig c, IO.FieldSpec f)
        {
            var s = Backend.Settings;
            var cfg = new IO.ImportConfig { ProjectDir = s.ProjectDir, Dsn = s.Dsn, SqlInstance = s.SqlInstance, TagGroup = c.TagGroup };
            cfg.Fields.Add(f);
            return cfg;
        }

        static IO.FieldSpec Field(PopupConfig c)
        {
            return new IO.FieldSpec { Tag = c.Tag, Start = 0, Format = "99", Comment = "弹窗（popup apply 生成）：0 = 无；其余编号见 configs\\popup.json；点击时由直接连接写入" };
        }

        static void EnsureTag(PopupConfig c)
        {
            var f = Field(c);
            using (var tags = new IO.Tags(TagConfig(c, f)))
            {
                if (tags.Exists(f.Tag)) { if (tags.EnsureStartValue(f)) Console.WriteLine("  " + f.Tag + ": start value 0 now applied at Runtime start"); return; }
                tags.Create(f, tags.EnsureGroup());
                Console.WriteLine("  created internal tag " + f.Tag + " (group " + c.TagGroup + ", start 0)");
            }
        }

        static List<string> CheckTag(PopupConfig c)
        {
            var f = Field(c);
            using (var tags = new IO.Tags(TagConfig(c, f)))
            {
                int? g = tags.GroupId();
                if (g == null) return new List<string> { "tag group " + c.TagGroup + " missing" };
                return tags.Check(f, g.Value).Where(x => !x.Contains("comment")).ToList();
            }
        }

        static string Code(PopupConfig c, int code)
        {
            if (code == 0) return "0 (closed)";
            var w = c.WindowOf(code); var p = c.PageOf(code);
            return code + " " + w.Name + (p.Label != null ? " " + p.Label : "") + " -> " + p.Picture + (w.Dim ? " (dimmed)" : "");
        }

        static void Plan(PopupConfig c, List<PPic> pics)
        {
            Console.WriteLine("popup tag " + c.Tag + " (group " + c.TagGroup + ", start 0); host " + c.Host);
            foreach (int code in new[] { 0 }.Concat(c.Codes)) Console.WriteLine("  " + Code(c, code));
            foreach (var p in pics)
            {
                Console.WriteLine();
                Console.WriteLine(p.Name + "  [" + p.Role + "]" + (p.CloseLink != null ? "  picture close: " + p.CloseLink.Tag + " = " + p.CloseLink.Constant : ""));
                foreach (var o in p.Objects)
                    Console.WriteLine("  " + o.Name.PadRight(22) + o.Kind.PadRight(7) + (o.Kind == "copy" ? "of " + o.Source + "  " : o.Kind == "dim" ? "whole picture  " : string.Join(",", new[] { o.X, o.Y, o.W, o.H }) + "  ")
                        + string.Join(", ", o.Links.Select(l => (l.Event == "OnLButtonDown" ? "down " : l.Event == "OnLButtonUp" ? "up " : "click ") + l.Tag + "=" + l.Constant))
                        + string.Join("", o.Dyns.Select(kv => "  " + kv.Key + " follows " + kv.Value.Tag + ": " + kv.Value.Table)));
            }
        }

        static int Verify(PopupConfig c, List<PPic> pics, Application app, PopupWriter wr, Dictionary<string, object> data, StepState st)
        {
            var bad = new List<string>();
            var counts = new Dictionary<string, int> { { "objects", 0 }, { "dialogs", 0 }, { "links", 0 } };
            foreach (var p in pics)
            {
                bool here; Document doc = Backend.Open(app, p.Name, false, out here);
                try
                {
                    var dz = new Designer(app, doc);
                    List<string> mine; using (Prof.Scope("popup: verify " + p.Name)) mine = (VbaHost.Enabled ? wr.VerifyFast(dz, p, counts) : null) ?? wr.Verify(dz, p, counts);
                    bad.AddRange(mine);
                    if (mine.Count == 0) st.Record("pic:" + p.Name, Signature(p), StepState.Pictures(new[] { p.Name })); else st.Forget("pic:" + p.Name);
                }
                finally { if (here) doc.Close(); }
            }
            bad.AddRange(CheckTag(c));
            foreach (string b in bad) Console.WriteLine("FAIL  " + b);
            data["objects_checked"] = counts["objects"]; data["dynamic_dialogs"] = counts["dialogs"]; data["direct_connections"] = counts["links"]; data["failures"] = bad.Count;
            Console.WriteLine(bad.Count == 0 ? "verify OK: " + pics.Count + " pictures, " + counts["objects"] + " objects, " + counts["links"] + " direct connections, " + counts["dialogs"] + " dynamic dialogs equal the model; tag " + c.Tag : "verify FAILED (" + bad.Count + ")");
            return bad.Count == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- offline test

        sealed class St
        {
            public int Code; public Dictionary<string, int> Tags = new Dictionary<string, int>();
            public St Clone() { var s = new St { Code = Code }; foreach (var kv in Tags) s.Tags[kv.Key] = kv.Value; return s; }
            public string Key { get { return Code + "|" + string.Join(",", Tags.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value)); } }
        }

        static bool Shown(PDyn d, St s, bool deflt)
        {
            if (d == null) return deflt;
            double v = d.Tag == null ? s.Code : s.Tags.ContainsKey(d.Tag) ? s.Tags[d.Tag] : -999;
            return Convert.ToBoolean(d.Table.At(v));
        }

        static PDyn Dyn(PObj o, string p) { PDyn d; return o.Dyns.TryGetValue(p, out d) ? d : null; }

        /// <summary>Clickable areas in a state, top-most picture layer first: the open popup, then (when nothing dims them) the content triggers.</summary>
        static List<KeyValuePair<PPic, PObj>> Clickable(PopupConfig c, List<PPic> pics, St s)
        {
            var list = new List<KeyValuePair<PPic, PObj>>();
            Func<PObj, bool> ok = o => Shown(Fix(c, Dyn(o, "Visible")), s, !o.Props.ContainsKey("Visible") || Convert.ToBoolean(o.Props["Visible"])) && Shown(Fix(c, Dyn(o, "Operation")), s, true);
            var w = c.WindowOf(s.Code);
            if (w != null)
            {
                var pg = c.PageOf(s.Code);
                var pp = pics.First(p => string.Equals(p.Name, pg.Picture, StringComparison.OrdinalIgnoreCase));
                list.AddRange(pp.Objects.Where(o => o.Kind == "hit" && ok(o)).Select(o => new KeyValuePair<PPic, PObj>(pp, o)));
            }
            // content triggers are physically blocked only by a shown dim in their own picture (the frames' dims do not cover them)
            foreach (var p in pics.Where(p => p.Objects.Any(o => o.Name.StartsWith(PopupModel.Prefix + "Hit_", StringComparison.Ordinal))))
            {
                bool covered = p.Objects.Any(o => o.Kind == "dim" && Shown(Fix(c, Dyn(o, "Visible")), s, false));
                if (!covered) list.AddRange(p.Objects.Where(o => o.Kind == "hit" && ok(o)).Select(o => new KeyValuePair<PPic, PObj>(p, o)));
            }
            return list;
        }

        /// <summary>The model's dialogs on the popup tag read the code; others read their own tag.</summary>
        static PDyn Fix(PopupConfig c, PDyn d) { if (d == null) return null; return d.Tag == c.Tag ? new PDyn { Tag = null, Table = d.Table, Codes = d.Codes } : d; }

        static St Press(PopupConfig c, St s, PObj o)
        {
            var n = s.Clone();
            foreach (var l in o.Links.OrderBy(l => l.Event == "OnLButtonDown" ? 0 : l.Event == "OnLButtonUp" ? 1 : 2))
            {
                int v = int.Parse(l.Constant, CultureInfo.InvariantCulture);
                if (l.Tag == c.Tag) n.Code = v; else n.Tags[l.Tag] = v;
            }
            return n;
        }

        /// <summary>
        /// Offline: from every reachable state (popup code x states of the referenced buttons) every clickable area is clicked.
        /// Checks: one window per open code showing that code's picture, none when closed; dims exactly for the dimmed windows; nothing
        /// under a dim is clickable; tabs and close do what they say; every page is reachable; confirm buttons press their button exactly once.
        /// </summary>
        public static List<string> Simulate(PopupConfig c, List<PPic> pics, Dictionary<string, object> data)
        {
            var bad = new List<string>();
            var host = pics.First(p => string.Equals(p.Name, c.Host, StringComparison.OrdinalIgnoreCase));
            var btnGroups = pics.SelectMany(p => p.Objects).SelectMany(o => o.Dyns.Values).Select(d => d.Tag).Where(t => t != c.Tag).Distinct().ToList();
            var groupOf = btnGroups.ToDictionary(t => t, t => c.Buttons.Groups.FirstOrDefault(g => g.Tag == t));
            var starts = new List<St>();
            // every resting combination of the referenced button groups (only ones with operator-control rules matter here)
            var combos = new List<Dictionary<string, int>> { new Dictionary<string, int>() };
            foreach (string t in btnGroups)
            {
                var g = groupOf[t];
                var vals = g != null ? g.Codes.ToList() : new List<int> { 0 };
                combos = combos.SelectMany(cb => vals.Select(v => { var x = new Dictionary<string, int>(cb); x[t] = v; return x; })).ToList();
            }
            foreach (var cb in combos) starts.Add(new St { Code = 0, Tags = cb });
            var seen = new HashSet<string>(); var queue = new Queue<St>();
            foreach (var s in starts) if (seen.Add(s.Key)) queue.Enqueue(s);
            var reached = new HashSet<int>(); int clicks = 0, states = 0;
            Action<St, string> check = (s, where) =>
            {
                var shown = host.Objects.Where(o => o.Kind == "picwin" && Shown(Fix(c, Dyn(o, "Visible")), s, false)).ToList();
                var w = c.WindowOf(s.Code);
                if (s.Code == 0 && shown.Count > 0) bad.Add(where + ": closed but " + string.Join(",", shown.Select(o => o.Name)) + " shown");
                if (s.Code != 0)
                {
                    if (w == null) { bad.Add(where + ": unknown code " + s.Code); return; }
                    if (shown.Count != 1 || shown[0].Name != w.Name) bad.Add(where + ": code " + s.Code + " shows " + string.Join(",", shown.Select(o => o.Name)) + ", expected " + w.Name);
                    var win = host.Objects.First(o => o.Name == w.Name);
                    var pn = Dyn(win, "PictureName");
                    string pic = pn != null ? Convert.ToString(pn.Table.At(s.Code)) : Convert.ToString(win.Props["PictureName"]);
                    if (!string.Equals(pic, c.PageOf(s.Code).Picture, StringComparison.OrdinalIgnoreCase)) bad.Add(where + ": " + w.Name + " shows " + pic + ", expected " + c.PageOf(s.Code).Picture);
                }
                bool dim = c.DimCodes.Contains(s.Code);
                foreach (var p in pics) foreach (var o in p.Objects.Where(x => x.Kind == "dim"))
                    if (Shown(Fix(c, Dyn(o, "Visible")), s, false) != dim) bad.Add(where + ": " + p.Name + " " + o.Name + (dim ? " not shown" : " shown"));
            };
            while (queue.Count > 0 && bad.Count < 20)
            {
                var s = queue.Dequeue(); states++;
                reached.Add(s.Code);
                check(s, "state " + s.Key);
                foreach (var kv in Clickable(c, pics, s))
                {
                    clicks++;
                    var n = Press(c, s, kv.Value);
                    string at = "click " + kv.Value.Name + " in " + kv.Key.Name + " at " + s.Key;
                    check(n, at);
                    var o = kv.Value;
                    if (o.Name == PopupModel.Prefix + "Close" && n.Code != 0) bad.Add(at + ": close left code " + n.Code);
                    if (o.Name.StartsWith(PopupModel.Prefix + "Tab_", StringComparison.Ordinal) && n.Code.ToString(CultureInfo.InvariantCulture) != o.Name.Substring(8)) bad.Add(at + ": tab led to " + n.Code);
                    foreach (var l in o.Links.Where(l => l.Tag != c.Tag))
                    {
                        var g = groupOf[l.Tag];
                        var op = o.Dyns.ContainsKey("Operation") ? o.Dyns["Operation"].Table : null;
                        if (op != null && !Convert.ToBoolean(op.At(s.Tags[l.Tag]))) bad.Add(at + ": pressed " + l.Tag + " while its button is disabled");
                    }
                    if (seen.Add(n.Key)) queue.Enqueue(n);
                }
                // nothing below a dim can be clicked
                if (c.DimCodes.Contains(s.Code) && Clickable(c, pics, s).Any(kv => !c.PopupPictures.Contains(kv.Key.Name, StringComparer.OrdinalIgnoreCase))) bad.Add("state " + s.Key + ": a content trigger is clickable under the dim");
            }
            foreach (int code in c.Codes) if (!reached.Contains(code)) bad.Add("code " + code + " (" + c.PageOf(code).Picture + ") can never be opened");
            // click areas standing for a button (trigger over it, confirm in a popup) are operable exactly when that button is
            foreach (var t in c.Triggers.Where(x => x.Button != null).Select(x => new { Name = PopupModel.Prefix + "Hit_" + x.Name, x.Button }).Concat(c.Clicks.Where(x => x.Button != null).Select(x => new { Name = PopupModel.Prefix + x.Name, x.Button })))
            {
                var b = c.Btn(t.Button); var o = pics.SelectMany(p => p.Objects).First(x => x.Name == t.Name);
                foreach (int v in b.Group.Codes)
                    if (Table.Fmt(o.Dyns["Operation"].Table.At(v)) != Table.Fmt(b.Operation.At(v))) bad.Add(t.Name + ": operable " + o.Dyns["Operation"].Table.At(v) + " at " + b.Tag + " = " + v + ", button " + t.Button + " " + b.Operation.At(v));
            }
            data["states"] = states; data["clicks"] = clicks; data["codes_reached"] = reached.Count;
            return bad;
        }

        static int Test(PopupConfig c, List<PPic> pics, Dictionary<string, object> data)
        {
            var bad = Simulate(c, pics, data);
            foreach (string b in bad.Take(20)) Console.WriteLine("FAIL  " + b);
            data["failures"] = bad.Count;
            Console.WriteLine(bad.Count == 0 ? "offline popup test OK: " + data["clicks"] + " clicks in " + data["states"] + " states, all " + c.Codes.Count() + " popup pages reached, one window per page, dims only behind dimmed popups" : "offline popup test: " + bad.Count + " failure(s)");
            return bad.Count == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- Runtime (read-only)

        static object Get(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, a); }
        static object Call(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }

        static int Live(PopupConfig c, List<PPic> pics, Dictionary<string, object> data)
        {
            var bad = new List<string>();
            object rt = Activator.CreateInstance(Type.GetTypeFromProgID("CCHMIRuntime.HMIRuntime", true));
            object tags = Get(rt, "Tags");
            Func<string, double> read = n => { object t = Get(tags, "Item", n); Call(t, "Read"); return Convert.ToDouble(Get(t, "Value"), CultureInfo.InvariantCulture); };
            var screens = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (object s in (IEnumerable)Get(rt, "Screens")) screens[Convert.ToString(Get(s, "ObjectName"))] = s;
            int code = (int)Math.Round(read(c.Tag));
            data["code"] = code; data["screens"] = screens.Keys.OrderBy(x => x).ToList();
            int compared = 0;
            foreach (var p in pics)
            {
                object scr;
                if (!screens.TryGetValue(Path.GetFileNameWithoutExtension(p.Name), out scr)) continue;
                var items = new Dictionary<string, object>();
                foreach (object it in (IEnumerable)Get(scr, "ScreenItems")) items[Convert.ToString(Get(it, "ObjectName"))] = it;
                foreach (var o in p.Objects)
                {
                    object it;
                    if (!items.TryGetValue(o.Name, out it)) { bad.Add(p.Name + ": " + o.Name + " not in the Runtime picture (old version loaded? switch the page away and back)"); continue; }
                    foreach (var kv in o.Dyns)
                    {
                        double v = kv.Value.Tag == c.Tag ? code : read(kv.Value.Tag);
                        string want = Table.Fmt(kv.Value.Table.At(v)), got = Table.Fmt(Get(it, kv.Key));
                        compared++;
                        if (!string.Equals(got, want, StringComparison.OrdinalIgnoreCase)) bad.Add(p.Name + ": " + o.Name + "." + kv.Key + " shows '" + got + "', expected '" + want + "' (" + kv.Value.Tag + " = " + v + ")");
                    }
                }
            }
            // the frames' dims (nav apply)
            foreach (var kv in screens)
            {
                object dim = null;
                foreach (object it in (IEnumerable)Get(kv.Value, "ScreenItems")) if (Convert.ToString(Get(it, "ObjectName")) == NavModel.DimName) dim = it;
                if (dim == null) continue;
                compared++;
                bool want = c.DimCodes.Contains(code), got = Convert.ToBoolean(Get(dim, "Visible"));
                if (got != want) bad.Add(kv.Key + ": " + NavModel.DimName + ".Visible " + got + ", expected " + want + " (" + c.Tag + " = " + code + ")");
            }
            foreach (string b in bad) Console.WriteLine("FAIL  " + b);
            data["compared"] = compared; data["failures"] = bad.Count;
            Console.WriteLine(bad.Count == 0 ? "live OK: " + c.Tag + " = " + code + " (" + Code(c, code) + "); " + compared + " Runtime properties of the shown pictures equal the model" : "live check FAILED (" + bad.Count + ")");
            return bad.Count == 0 ? 0 : 1;
        }
    }
}