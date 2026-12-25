using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Modules.Nav;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Buttons
{
    /// <summary>button plan | apply | verify | test (configs\button.json).</summary>
    public static class ButtonTool
    {
        /// <summary>Files a picture's generated model depends on: the PDL, and in the main picture the embedded model images.</summary>
        static List<string> Files(ButtonConfig c, string pic)
        {
            var l = StepState.Pictures(new[] { pic });
            if (ButtonConfig.Same(pic, c.Picture)) l.AddRange(c.Model.Where(m => m.Image != null).Select(m => c.AbsPath(m.Image.Png)));
            return l;
        }

        public static int Run(string mode, string configPath, string backupDir, string workDir, string root, Dictionary<string, object> data, string only = null, bool full = false)
        {
            try
            {
                var c = ButtonConfig.Load(configPath, root);
                c.Offline = mode == "test";
                var bad = c.Validate();
                foreach (string b in bad) Console.WriteLine("ERROR " + b);
                if (bad.Count > 0) return 1;
                data["picture"] = c.Picture; data["groups"] = c.Groups.Count; data["buttons"] = c.AllButtons.Count(); data["anims"] = c.Anims.Count();
                if (mode == "test") return Test(c, data);
                if (mode == "live")
                {
                    var live = Live.Check(c, data);
                    foreach (string x in live) Console.WriteLine("FAIL  " + x);
                    data["failures"] = live.Count;
                    Console.WriteLine(live.Count == 0 ? "live OK: " + data["compared"] + " Runtime properties of " + string.Join(", ", ((List<object>)data["checked_pictures"]).Cast<string>()) + " equal the model at the current tag values" + (((List<object>)data["not_open"]).Count > 0 ? " (not open, not checked: " + string.Join(", ", ((List<object>)data["not_open"]).Cast<string>()) + ")" : "") : "live check FAILED (" + live.Count + ")");
                    return live.Count == 0 ? 0 : 1;
                }
                var st = new StepState("button", full, "buttons");
                string cfgHash = StepState.Hash(File.ReadAllText(configPath, System.Text.Encoding.UTF8));
                var pics = c.Pictures;
                if (only != null)
                {
                    pics = pics.Where(x => ButtonConfig.Same(x, only)).ToList();
                    if (pics.Count == 0) { Console.WriteLine("ERROR " + only + " is not a picture of this config (" + string.Join(", ", c.Pictures) + ")"); return 1; }
                }
                // unchanged config + CLI build + picture file since the last good apply / verify: that picture equals the model, skip it
                var skipped = new List<string>();
                if (mode != "plan")
                    foreach (string pic in pics)
                    {
                        string when;
                        if (st.Unchanged("ok:" + pic, cfgHash, Files(c, pic), out when)) { skipped.Add(pic); Console.WriteLine("unchanged " + pic + " (equal to the model since " + when + ")"); }
                    }
                pics = pics.Where(x => !skipped.Contains(x)).ToList();
                data["skipped_unchanged"] = skipped.Cast<object>().ToList();
                if (pics.Count == 0)
                {
                    var tagBad = ButtonBuilder.CheckTags(c);
                    foreach (string x in tagBad) Console.WriteLine("FAIL  " + x);
                    data["failures"] = tagBad.Count;
                    Console.WriteLine(tagBad.Count == 0 ? mode + " OK: nothing changed, " + skipped.Count + " picture(s) equal the model (no Graphics Designer needed; --full checks them again)" : mode + " FAILED (" + tagBad.Count + ")");
                    return tagBad.Count == 0 ? 0 : 1;
                }
                Application app = Backend.Designer();
                var docs = new List<KeyValuePair<Document, bool>>();
                var bs = new List<ButtonBuilder>();
                try
                {
                    // every picture to do: resolve all first, write nothing while any of them has errors
                    foreach (string pic in pics)
                    {
                        bool here;
                        Document doc = Backend.Open(app, pic, mode == "apply", out here);
                        docs.Add(new KeyValuePair<Document, bool>(doc, here));
                        if (mode == "apply" && doc.Modified) { Console.WriteLine("ERROR " + pic + " has unsaved changes in the Graphics Designer; save or close it first"); return 1; }
                        var bld = new ButtonBuilder(c, new Designer(app, doc), workDir, pic);
                        using (CliAnything.WinCC.Utils.Prof.Scope("button: Resolve (read design objects, build the model)")) bld.Resolve();
                        foreach (string e in bld.Errors) Console.WriteLine("ERROR " + pic + ": " + e);
                        bs.Add(bld);
                    }
                    if (mode == "plan") return Plan(c, bs);
                    if (mode == "verify")
                    {
                        // the config changed, but maybe not for this picture: same generated model as at its last good run, file unchanged since
                        var check = new List<ButtonBuilder>();
                        foreach (var b in bs)
                        {
                            string when;
                            if (b.Errors.Count == 0 && st.Unchanged("model:" + b.PictureName, b.Signature(), Files(c, b.PictureName), out when))
                            {
                                st.Record("ok:" + b.PictureName, cfgHash, Files(c, b.PictureName));
                                skipped.Add(b.PictureName);
                                Console.WriteLine("unchanged " + b.PictureName + " (the config change does not touch it; equal to the model since " + when + ")");
                            }
                            else check.Add(b);
                        }
                        if (check.Count == 0)
                        {
                            var tagBad = ButtonBuilder.CheckTags(c);
                            foreach (string x in tagBad) Console.WriteLine("FAIL  " + x);
                            data["failures"] = tagBad.Count;
                            Console.WriteLine(tagBad.Count == 0 ? "verify OK: " + skipped.Count + " picture(s) equal the model (generated model unchanged)" : "verify FAILED (" + tagBad.Count + ")");
                            return tagBad.Count == 0 ? 0 : 1;
                        }
                        return Verify(c, check, data, st, cfgHash);
                    }
                    if (bs.Any(b => b.Errors.Count > 0)) { Console.WriteLine("aborted: fix the errors above first"); return 1; }
                    // the config changed, but maybe not for this picture: same generated model as at its last good run, file unchanged since
                    var todo = new List<int>();
                    for (int k = 0; k < bs.Count; k++)
                    {
                        string when;
                        if (st.Unchanged("model:" + pics[k], bs[k].Signature(), Files(c, pics[k]), out when))
                        {
                            st.Record("ok:" + pics[k], cfgHash, Files(c, pics[k]));
                            Console.WriteLine("unchanged " + pics[k] + " (the config change does not touch it; equal to the model since " + when + ")");
                        }
                        else todo.Add(k);
                    }
                    if (todo.Count == 0)
                    {
                        var tagBad = ButtonBuilder.CheckTags(c);
                        foreach (string x in tagBad) Console.WriteLine("FAIL  " + x);
                        Console.WriteLine(tagBad.Count == 0 ? "apply OK: nothing to write" : "apply FAILED (" + tagBad.Count + ")");
                        return tagBad.Count == 0 ? 0 : 1;
                    }
                    var sim = Simulate(c, new Dictionary<string, object>());
                    if (sim.Count > 0) { foreach (string s in sim.Take(5)) Console.WriteLine("FAIL  " + s); Console.WriteLine("aborted: the offline click test fails"); return 1; }
                    Directory.CreateDirectory(backupDir);
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                    foreach (int k in todo)
                    {
                        string backup = Path.Combine(backupDir, Path.GetFileNameWithoutExtension(pics[k]) + "_" + stamp + ".Pdl");
                        File.Copy(Path.Combine(app.ApplicationDataPath, pics[k]), backup, false);
                        Console.WriteLine("backup " + backup);
                    }
                    ButtonBuilder.EnsureTags(c);
                    var saved = new List<string>();
                    foreach (int k in todo)
                    {
                        var bld = bs[k]; Document doc = docs[k].Key;
                        st.Forget("ok:" + pics[k]); st.Forget("model:" + pics[k]);
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        int removedN; using (CliAnything.WinCC.Utils.Prof.Scope("button: RemoveGenerated")) removedN = bld.RemoveGenerated();
                        Console.WriteLine("removed " + removedN + " object(s) of an earlier run from " + pics[k]);
                        int copies = 0;
                        try
                        {
                            using (CliAnything.WinCC.Utils.Prof.Scope("button: Write (all)")) bld.Write();
                            doc.Selection.DeselectAll();
                            using (CliAnything.WinCC.Utils.Prof.Scope("button: Save")) doc.Save();
                        }
                        catch (Exception)
                        {
                            Console.WriteLine("not saved: " + pics[k] + " keeps its previous version (the changes in the Designer are discarded)" + (saved.Count > 0 ? "; already saved: " + string.Join(", ", saved) : ""));
                            if (docs[k].Value) { try { doc.Close(); } catch (Exception) { } docs[k] = new KeyValuePair<Document, bool>(doc, false); }
                            throw;
                        }
                        finally { copies = bld.Cleanup(); }
                        saved.Add(pics[k]);
                        Console.WriteLine("saved " + pics[k] + ": " + bld.Gens.Count + " objects generated (" + bld.Gens.Count(x => x.Model) + " model), " + bld.Hide.Distinct().Count() + " design objects hidden" + (copies > 0 ? ", " + copies + " imported picture copies removed from GraCS (the picture embeds them)" : "") + " in " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s");
                    }
                    return Verify(c, todo.Select(k => bs[k]).ToList(), data, st, cfgHash);
                }
                finally { foreach (var kv in docs) if (kv.Value) { try { kv.Key.Close(); } catch (Exception) { } } }
            }            catch (Exception ex)
            {
                while (ex.InnerException != null) ex = ex.InnerException;
                Console.WriteLine("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        static string Rule(GroupSpec g)
        {
            switch (g.Kind)
            {
                case "pair": return g.Programs ? "pair with programs: selected while its program runs, then disabled and the other one available; both blocked while one runs" + (g.Anim != null ? "; follows the position of " + g.Anim : "")
                                               : "pair: held = selected look; after release this button is disabled (not clickable) and the other one available";
                case "momentary": return "momentary: selected look while held, normal after release";
                case "toggle": return "toggle: a click switches on / off (start: " + (g.Initial == 1 ? "on" : "off") + ")";
                case "cycle": return "cycle: selected while its program runs, normal when done; all blocked while one runs";
                default: return "select: the pressed button stays selected" + (g.Initial > 0 ? " (start: " + g.Buttons[g.Initial - 1].Key + ")" : " (start: none)");
            }
        }

        static string Prog(ButtonConfig c, BtnSpec b) { return b.Program.Count == 0 ? "" : "  program " + string.Join(" -> ", b.Program.Select(s => s.Anim + " " + s.Target)); }

        static int Plan(ButtonConfig c, List<ButtonBuilder> bs)
        {
            foreach (var g in c.Groups)
            {
                Console.WriteLine(g.Id + " " + g.Name + "  tag " + g.Tag + " (start " + g.Initial + ")  " + Rule(g) + (g.Picture != null ? "  [" + g.Picture + "]" : "") + (g.Conditional ? "  requires " + string.Join(", ", g.Requires.Select(x => x.Anim + " " + x.From + ".." + x.To)) + " (else blocked)" : ""));
                for (int i = 1; i <= g.N; i++)
                {
                    var x = g.Buttons[i - 1];
                    var links = Rules.Links(g, x, i);
                    Console.WriteLine("  " + x.Key.PadRight(16) + (x.List != null ? c.ListName(x.List) : "native").PadRight(22) + "at " + string.Join(",", x.Rect)
                        + "  " + (g.Kind == "toggle" ? "click " + g.Tag + " = 1 / 0 (two click areas)" : string.Join(", ", links.Select(l => (l.Event == "OnLButtonDown" ? "down " : l.Event == "OnLButtonUp" ? "up " : "click ") + l.Tag + "=" + l.Constant))) + Prog(c, x));
                }
            }
            foreach (var s in c.Statuses)
                foreach (var p in s.Props)
                {
                    string tag; List<int> codes; int initial; c.StatusSource(s, out tag, out codes, out initial);
                    Console.WriteLine("status " + s.Id + (s.Picture != null ? " [" + s.Picture + "]" : "") + ": " + (s.Copy ?? "new like " + s.Like) + "." + p.Property + " follows " + tag + ": " + Rules.Status(c, s, p));
                }
            Console.WriteLine();
            var mainB = bs[0];
            Console.WriteLine("model (drawing order, bottom first" + (c.StackAbove != null ? ", directly above " + c.StackAbove : "") + "):");
            foreach (var x in mainB.Gens.Where(x => x.Model))
                Console.WriteLine("  " + x.Name.PadRight(16) + x.Kind.PadRight(7) + string.Join(",", new[] { x.X, x.Y, x.W, x.H }) + (x.List != null ? "  " + c.ListName(x.List) : "") + (x.Png != null ? "  " + Path.GetFileName(x.Png) : "")
                    + string.Join("", x.Dyns.Select(kv => "  " + kv.Key + " follows " + kv.Value.Tag))
                    + (x.Name.StartsWith(ButtonBuilder.Prefix + "A_") && c.Anim(x.Name.Substring(5)).Assume.Count > 0 ? "  frames assume " + string.Join(", ", c.Anim(x.Name.Substring(5)).Assume.Select(kv => kv.Key + "=" + kv.Value)) : ""));
            if (c.NeedsClock) Console.WriteLine("clock " + c.ClockName + ": VBS 250 ms, " + Clock.ProgramRows(c).Count + " program rows, " + Clock.SyncRows(c).Count + " position-bound pair(s)" + (c.MotionTag != null ? ", motion tag " + c.MotionTag : ""));
            foreach (var b in bs)
            {
                Console.WriteLine();
                Console.WriteLine("design objects in " + b.PictureName + " (hidden and replaced by Tb_ objects):");
                foreach (string r in b.Report) Console.WriteLine("  " + r);
            }
            int errors = bs.Sum(b => b.Errors.Count);
            Console.WriteLine(errors == 0 ? "plan OK - " + bs.Sum(b => b.Gens.Count) + " objects to generate in " + bs.Count + " picture(s); run 'button apply'" : "plan has errors");
            return errors == 0 ? 0 : 1;
        }

        static int Verify(ButtonConfig c, List<ButtonBuilder> bs, Dictionary<string, object> data, StepState st, string cfgHash)
        {
            var bad = new List<string>();
            int gens = 0, links = 0, dialogs = 0, hidden = 0, model = 0;
            foreach (var b in bs)
            {
                var d = new Dictionary<string, object>();
                List<string> mine; using (CliAnything.WinCC.Utils.Prof.Scope("button: Verify (all)")) mine = b.Verify(d);
                bad.AddRange(mine.Select(x => b.PictureName + ": " + x));
                if (mine.Count == 0 && b.Errors.Count == 0)
                {
                    st.Record("ok:" + b.PictureName, cfgHash, Files(c, b.PictureName));
                    st.Record("model:" + b.PictureName, b.Signature(), Files(c, b.PictureName));
                }
                else { st.Forget("ok:" + b.PictureName); st.Forget("model:" + b.PictureName); }
                gens += (int)d["generated_objects"]; links += (int)d["direct_connections"]; dialogs += (int)d["dynamic_dialogs"]; hidden += (int)d["hidden_design_objects"]; model += (int)d["model_objects"];
            }
            data["pictures"] = bs.Select(b => (object)b.PictureName).ToList();
            data["generated_objects"] = gens; data["direct_connections"] = links; data["dynamic_dialogs"] = dialogs; data["hidden_design_objects"] = hidden; data["model_objects"] = model;
            bad.AddRange(ButtonBuilder.CheckTags(c));
            foreach (string x in bad) Console.WriteLine("FAIL  " + x);
            data["failures"] = bad.Count;
            Console.WriteLine(bad.Count == 0 ? "verify OK: " + bs.Count + " picture(s), " + gens + " objects (" + model + " model), " + links + " direct connections, " + dialogs + " dynamic dialogs" + (c.NeedsClock ? ", clock" : "") + " equal the model; " + ButtonBuilder.Fields(c).Count + " tags in " + c.TagGroup
                                             : "verify FAILED (" + bad.Count + ")");
            return bad.Count == 0 ? 0 : 1;
        }
        static int Test(ButtonConfig c, Dictionary<string, object> data)
        {
            var bad = Simulate(c, data);
            foreach (string b in bad.Take(20)) Console.WriteLine("FAIL  " + b);
            data["failures"] = bad.Count;
            Console.WriteLine(bad.Count == 0 ? "offline click test OK: " + data["clicks"] + " clicks in " + data["states"] + " states of " + c.Groups.Count(g => !g.Programs) + " plain groups; programs: " + data["program_states"] + " resting states, " + data["program_runs"] + " runs, " + data["random_actions"] + " random actions"
                                             : "offline click test: " + bad.Count + " failure(s)");
            return bad.Count == 0 ? 0 : 1;
        }

        /// <summary>
        /// Offline: (1) plain groups: every click in every reachable state against the rules; a disabled button is also clicked as if the
        /// Runtime ignored the disable. (2) programs: from every resting state every operable button runs to its end state; (3) random
        /// presses between clock ticks never leave a position range, never deadlock and always settle.
        /// </summary>
        public static List<string> Simulate(ButtonConfig c, Dictionary<string, object> data)
        {
            var bad = new List<string>();
            int states = 0, clicks = 0;
            foreach (var g in c.Groups.Where(x => !x.Programs))
            {
                Func<int, int, object> look = (i, code) => g.Native ? Rules.NativeBack(g, i).At(code) : Rules.Index(g, i).At(code);
                // looks: slice buttons show a graphic-list index (0 normal, 1 selected, 2 disabled), native buttons a back colour
                object on = g.Native ? (object)g.OnBack : 1, off = g.Native ? (object)g.OffBack : 0, dis = g.Native ? (object)g.DisBack : 2;
                // resting look of button i in a resting code: pair = disabled when done; select / toggle = selected / on; else normal
                Func<int, int, object> rest = (i, code) => g.Kind == "pair" ? (code == 2 * i || code == GroupSpec.Blocked ? dis : off) : (g.Kind == "select" || g.Kind == "toggle") && i == code ? on : off;
                Func<int, string> show = code => string.Join(" ", Enumerable.Range(1, g.N).Select(i => g.Buttons[i - 1].Key + "=" + Table.Fmt(look(i, code))));
                Action<string, bool> check = (what, ok) => { if (!ok) bad.Add(g.Id + ": " + what); };
                for (int i = 1; i <= g.N; i++) check("start: " + show(g.Initial), Table.Fmt(look(i, g.Initial)) == Table.Fmt(rest(i, g.Initial)));
                var seen = new HashSet<int> { g.Initial }; var queue = new Queue<int>(); queue.Enqueue(g.Initial);
                var reachedDisabled = new HashSet<int>();
                while (queue.Count > 0)
                {
                    int code = queue.Dequeue(); states++;
                    for (int i = 1; i <= g.N; i++)
                    {
                        var b = g.Buttons[i - 1];
                        if (g.Kind == "toggle")
                        {
                            // a click switches: the look follows, and a second click switches back
                            clicks++;
                            int flipped = 1 - code;
                            check("click " + b.Key + " in [" + show(code) + "]: after the click " + show(flipped), Table.Fmt(look(i, flipped)) == Table.Fmt(flipped == 1 ? on : off));
                            if (seen.Add(flipped)) queue.Enqueue(flipped);
                            continue;
                        }
                        bool enabled = !Rules.HasOperation(g) || (bool)Rules.Operation(g, i).At(code);
                        foreach (bool honoured in new[] { true, false })
                        {
                            if (!enabled && honoured) continue;
                            int held = g.Pressed(i), after = g.Released(i);
                            clicks++;
                            string at = "click " + b.Key + " in [" + show(code) + "]";
                            check(at + ": held look " + show(held), Table.Fmt(look(i, held)) == Table.Fmt(on));
                            if (g.Kind != "pair") for (int j = 1; j <= g.N; j++) if (j != i) check(at + ": " + g.Buttons[j - 1].Key + " not normal while held", Table.Fmt(look(j, held)) == Table.Fmt(off));
                            if (!enabled) { check(at + ": a disabled button changed the state", after == code); continue; }
                            if (g.Kind == "pair")
                            {
                                check(at + ": not disabled after release", Table.Fmt(look(i, after)) == Table.Fmt(dis) && !(bool)Rules.Operation(g, i).At(after));
                                for (int j = 1; j <= g.N; j++) if (j != i) check(at + ": partner not available after release", Table.Fmt(look(j, after)) == Table.Fmt(off) && (bool)Rules.Operation(g, j).At(after));
                                reachedDisabled.Add(i);
                            }
                            else for (int j = 1; j <= g.N; j++)
                                check(at + ": after release " + show(after), Table.Fmt(look(j, after)) == Table.Fmt(g.Kind == "select" && j == i ? on : off));
                            foreach (var s in c.Statuses.Where(s => s.Tag == g.Tag))
                                foreach (var p in s.Props)
                                {
                                    var w = p.When.FirstOrDefault(x => g.StateCode(x.Key) == after);
                                    object want = w.Key != null ? w.Value : p.Else;
                                    check(at + ": status " + s.Id + "." + p.Property + " shows " + Table.Fmt(Rules.Status(c, s, p).At(after)) + ", expected " + Table.Fmt(want), Table.Fmt(Rules.Status(c, s, p).At(after)) == Table.Fmt(want));
                                }
                            if (b.ClickTag != null)
                            {
                                var t = c.GroupOfTag(b.ClickTag); int v = int.Parse(b.ClickValue, CultureInfo.InvariantCulture);
                                for (int j = 1; j <= t.N; j++)
                                {
                                    object tl = t.Native ? Rules.NativeBack(t, j).At(v) : Rules.Index(t, j).At(v), toff = t.Native ? (object)t.OffBack : 0;
                                    check(at + ": " + t.Buttons[j - 1].Key + " not cleared by " + b.Key, v != 0 || Table.Fmt(tl) == Table.Fmt(toff));
                                }
                            }
                            if (!g.Codes.Contains(after)) bad.Add(g.Id + ": code " + after + " outside the group");
                            if (seen.Add(after)) queue.Enqueue(after);
                        }
                    }
                }
                if (g.Kind == "pair") check("a button never gets disabled", reachedDisabled.Count == g.N);
            }
            data["states"] = states; data["clicks"] = clicks;
            Programs(c, bad, data);
            return bad;
        }

        static void Check(ButtonConfig c, Machine m, string where, List<string> bad)
        {
            foreach (var a in c.Anims) { int p = m.T[c.AnimTag(a.Id)]; if (p < 0 || p >= a.Frames) bad.Add(where + ": " + a.Id + " at " + p + ", outside 0.." + (a.Frames - 1)); }
            foreach (var grp in c.Anims.Where(a => a.VisAnim != null).GroupBy(a => a.VisAnim))
            {
                int n = grp.Count(a => (bool)Rules.Visible(a).At(m.T[c.AnimTag(a.VisAnim)]));
                if (n != 1) bad.Add(where + ": " + n + " of " + string.Join("/", grp.Select(a => a.Id)) + " visible");
            }
            foreach (var g in c.Groups) if (!g.Codes.Contains(m.T[g.Tag])) bad.Add(where + ": " + g.Tag + " = " + m.T[g.Tag] + " outside the group");
            // frames are only right if the animations they show in the background are where the frames assume them
            foreach (var a in c.Anims.Where(x => x.Assume.Count > 0))
            {
                bool visible = a.VisAnim == null || (bool)Rules.Visible(a).At(m.T[c.AnimTag(a.VisAnim)]);
                if (!visible) continue;
                foreach (var kv in a.Assume)
                    if (m.T[c.AnimTag(kv.Key)] != kv.Value) bad.Add(where + ": " + a.Id + " frames are shown (" + a.Id + "=" + m.T[c.AnimTag(a.Id)] + ") but " + kv.Key + " is at " + m.T[c.AnimTag(kv.Key)] + ", the frames show it at " + kv.Value);
            }
        }

        static string Show(ButtonConfig c, Machine m)
        {
            return string.Join(" ", c.Groups.Where(g => g.Programs).Select(g => g.Id + "=" + m.T[g.Tag])) + " | " + string.Join(" ", c.Anims.Select(a => a.Id + "=" + m.T[c.AnimTag(a.Id)]));
        }

        /// <summary>Program groups on the clock model (Machine = the generated VBS).</summary>
        static void Programs(ButtonConfig c, List<string> bad, Dictionary<string, object> data)
        {
            var pg = c.Groups.Where(g => g.Programs).ToList();
            data["program_states"] = 0; data["program_runs"] = 0; data["random_actions"] = 0;
            if (pg.Count == 0) return;
            int runs = 0;
            var start = new Machine(c);
            start.Settle(5);
            Check(c, start, "start", bad);
            foreach (var g in pg.Where(x => x.Anim != null))
                if (start.T[g.Tag] != g.Initial) bad.Add(g.Id + ": start code " + g.Initial + " but the clock sets " + start.T[g.Tag] + " from " + g.Anim);
            // (2) resting-state graph over the groups that run or abort programs: press every operable button, check every tick until rest
            var relevant = c.Groups.Where(g => g.Programs || g.Buttons.Any(b => b.ClickTag != null && pg.Any(x => x.Tag == b.ClickTag))).ToList();
            var seen = new HashSet<string> { start.Key }; var queue = new Queue<Machine>(); queue.Enqueue(start);
            while (queue.Count > 0 && seen.Count < 20000 && bad.Count < 20)
            {
                var m0 = queue.Dequeue();
                foreach (var g in relevant)
                    for (int i = 1; i <= g.N; i++)
                    {
                        var m = m0.Clone();
                        string before = Show(c, m);
                        if (!m.Press(g, i)) continue;
                        string what = "press " + g.Buttons[i - 1].Key + " in [" + before + "]";
                        int ticks = 0; bool settled = false;
                        while (ticks < 400) { bool was = m.Running; m.Tick(); ticks++; Check(c, m, what + " tick " + ticks, bad); if (!was) { settled = true; break; } }
                        if (!settled) { bad.Add(what + ": still running after 400 ticks [" + Show(c, m) + "]"); continue; }
                        runs++;
                        var b = g.Buttons[i - 1];
                        if (g.Programs)
                        {
                            // the program's last move of each animation is where that animation ends up
                            foreach (var last in b.Program.GroupBy(s => s.Anim).Select(x => x.Last()))
                                if (m.T[c.AnimTag(last.Anim)] != last.Target) bad.Add(what + ": " + last.Anim + " ends at " + m.T[c.AnimTag(last.Anim)] + ", program target " + last.Target);
                            int want = g.Anim != null ? m.T[g.Tag] : g.Done(i);
                            if (m.T[g.Tag] != want) bad.Add(what + ": group code " + m.T[g.Tag] + ", expected done code " + want);
                            if (g.Kind == "pair" && (Convert.ToInt32(Rules.Index(g, i).At(m.T[g.Tag])) != 2 || m.Operable(g, i))) bad.Add(what + ": not disabled when done");
                            if (g.Kind == "cycle" && Convert.ToInt32(Rules.Index(g, i).At(m.T[g.Tag])) != 0) bad.Add(what + ": not normal again when done");
                        }
                        if (seen.Add(m.Key)) queue.Enqueue(m);
                    }
            }
            // while a program runs, its group must look busy: the pressed button selected, the group blocked
            foreach (var g in pg)
                for (int i = 1; i <= g.N; i++)
                {
                    var m = new Machine(c); m.Settle(5);
                    if (!m.Operable(g, i)) continue;
                    m.Press(g, i);
                    if (Convert.ToInt32(Rules.Index(g, i).At(m.T[g.Tag])) != 1) bad.Add(g.Id + ": " + g.Buttons[i - 1].Key + " not selected while its program runs");
                    for (int j = 1; j <= g.N; j++) if (m.Operable(g, j)) bad.Add(g.Id + ": " + g.Buttons[j - 1].Key + " clickable while " + g.Buttons[i - 1].Key + " runs");
                }
            // (3) random interleaving of presses and ticks
            var rnd = new Random(20261216);
            var all = c.Groups.SelectMany(g => Enumerable.Range(1, g.N).Select(i => new KeyValuePair<GroupSpec, int>(g, i))).ToList();
            int actions = 0;
            for (int run = 0; run < 40 && bad.Count < 20; run++)
            {
                var m = new Machine(c);
                for (int k = 0; k < 500; k++)
                {
                    actions++;
                    if (rnd.Next(4) == 0) { var p = all[rnd.Next(all.Count)]; m.Press(p.Key, p.Value); } else m.Tick();
                    Check(c, m, "random run " + run + " step " + k, bad);
                }
                if (!m.Settle(1000)) bad.Add("random run " + run + ": never settles [" + Show(c, m) + "]");
            }
            data["program_states"] = seen.Count; data["program_runs"] = runs; data["random_actions"] = actions;
        }
    }
}
