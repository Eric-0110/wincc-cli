using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>nav plan | apply | verify | dump | test for the three-level framework (configs\nav.json).</summary>
    public static class Tool
    {
        public static string ConfigPath, BackupDir, WorkDir, Root;
        public static Dictionary<string, object> Data = new Dictionary<string, object>();
        /// <summary>--full: check / write every picture, ignore the "unchanged since the last good run" state.</summary>
        public static bool Full;
        static StepState st;

        /// <summary>Everything apply writes into one framework picture, from the model alone.</summary>
        static string Signature(NavModel m, Pic p)
        {
            var s = new System.Text.StringBuilder();
            s.Append(p.Name).Append("|").Append(p.Role).Append("|").Append(p.W).Append("x").Append(p.H).Append("|").Append(p.Existing).Append("|").Append(p.OpenCode).Append("|").Append(p.Window)
             .Append("|tag ").Append(m.C.StateTag).Append("|lists ").Append(m.C.ListPrefix).Append(m.C.GracsSubdir).Append("\n");
            foreach (var o in p.Objects)
            {
                s.Append(o.Name).Append("|").Append(o.Kind).Append("|").Append(o.X).Append(",").Append(o.Y).Append(",").Append(o.W).Append(",").Append(o.H).Append("|").Append(o.Tag).Append("|").Append(o.List).Append("|").Append(o.Picture).Append("|").Append(o.OverTab)
                 .Append("|img ").Append(o.ImageSource == null ? "-" : string.Join(",", o.ImageSource));
                foreach (var kv in o.Props.OrderBy(k => k.Key, StringComparer.Ordinal)) s.Append("|").Append(kv.Key).Append("=").Append(Table.Fmt(kv.Value));
                foreach (var kv in o.Dyns.OrderBy(k => k.Key, StringComparer.Ordinal)) s.Append("|dyn ").Append(kv.Key).Append(": ").Append(kv.Value);
                foreach (var l in o.Links) s.Append("|link ").Append(l).Append(" tag ").Append(l.Tag);
                s.Append("\n");
            }
            return StepState.Hash(s.ToString());
        }

        /// <summary>Everything apply writes into one content page with jump areas.</summary>
        static string JumpSignature(NavModel m, Pic p)
        {
            var s = new System.Text.StringBuilder("jumps|" + p.Name + "|tag " + m.C.StateTag + "\n");
            foreach (var o in p.Objects) { s.Append(o.Name).Append("|").Append(o.X).Append(",").Append(o.Y).Append(",").Append(o.W).Append(",").Append(o.H); foreach (var l in o.Links) s.Append("|link ").Append(l); s.Append("\n"); }
            return StepState.Hash(s.ToString());
        }

        static List<string> Files(NavModel m, Pic p)
        {
            var l = StepState.Pictures(new[] { p.Name });
            if (p.Objects.Any(o => o.ImageSource != null)) l.Add(m.C.AbsPath(m.C.BackgroundImage));
            return l;
        }

        /// <summary>Pictures that changed (model or file) since their last good run; the others are reported and skipped.</summary>
        static List<Pic> Todo(NavModel m, IEnumerable<Pic> pics)
        {
            var l = new List<Pic>();
            foreach (var p in pics)
            {
                string when;
                if (st.Unchanged("pic:" + p.Name, Signature(m, p), Files(m, p), out when)) Console.WriteLine("unchanged " + p.Name + " (equal to the model since " + when + ")");
                else l.Add(p);
            }
            return l;
        }

        static void Mark(NavModel m, Pic p, int failures)
        {
            if (failures == 0) st.Record("pic:" + p.Name, Signature(m, p), Files(m, p)); else st.Forget("pic:" + p.Name);
        }

        /// <summary>Content pages whose jump areas changed (model or file) since their last good run.</summary>
        static List<Pic> TodoJumps(NavModel m)
        {
            var l = new List<Pic>();
            foreach (var p in m.JumpPics)
            {
                string when;
                if (st.Unchanged("jump:" + p.Name, JumpSignature(m, p), StepState.Pictures(new[] { p.Name }), out when)) Console.WriteLine("unchanged " + p.Name + " (jump areas equal the model since " + when + ")");
                else l.Add(p);
            }
            return l;
        }

        static void MarkJump(NavModel m, Pic p, int failures)
        {
            if (failures == 0) st.Record("jump:" + p.Name, JumpSignature(m, p), StepState.Pictures(new[] { p.Name })); else st.Forget("jump:" + p.Name);
        }

        [STAThread]
        public static int Run(string mode)
        {
            try
            {
                var cfg = NavConfig.Load(ConfigPath, Root);
                var bad = cfg.Validate();
                foreach (string b in bad) Console.WriteLine("ERROR " + b);
                if (bad.Count > 0) return 1;
                var m = NavModel.Build(cfg);
                st = new StepState("nav", Full);
                Data["pictures"] = m.All.Select(p => p.Name).ToList();
                Data["initial_code"] = cfg.InitialCode;
                switch (mode)
                {
                    case "test": return Test(m);
                    case "dump": Data["direct_connections"] = NavRules.Dump(m, Path.Combine(WorkDir, @"nav\nav-model.md")); return 0;
                    case "plan": return Plan(m);
                    case "verify": return Verify(m, null);
                    case "apply": return Apply(m);
                }
                Console.WriteLine("usage: nav plan | apply | verify | dump | test");
                return 2;
            }
            catch (Exception ex)
            {
                while (ex.InnerException != null) ex = ex.InnerException;
                Console.WriteLine("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINCC_CLI_TRACE"))) Console.WriteLine(ex.StackTrace);
                return 1;
            }
        }

        static int Test(NavModel m)
        {
            var bad = NavSim.Run(m, Data);
            foreach (string b in bad.Take(20)) Console.WriteLine("FAIL  " + b);
            Data["failures"] = bad.Count;
            Console.WriteLine(bad.Count == 0
                ? "offline click test OK: " + Data["steps"] + " clicks from " + Data["states"] + " states (" + Data["variants"] + " Runtime variants), " + Data["click_areas"] + " click areas, all " + Data["pages_reached"] + " pages reached; highlights always match what is shown"
                : "offline click test: " + bad.Count + " failure(s)");
            return bad.Count == 0 ? 0 : 1;
        }

        static int Plan(NavModel m)
        {
            NavRules.Print(m);
            var b = new FrameBuilder(m, Backend.Designer(), WorkDir);
            var bad = b.Check();
            foreach (string x in bad) Console.WriteLine("ERROR " + x);
            Console.WriteLine(bad.Count == 0 ? "plan OK - run 'nav apply'" : "plan has errors");
            return bad.Count == 0 ? 0 : 1;
        }

        static int Apply(NavModel m)
        {
            Application app = Backend.Designer();
            var b = new FrameBuilder(m, app, WorkDir);
            var bad = b.Check();
            foreach (string x in bad) Console.WriteLine("ERROR " + x);
            if (bad.Count > 0) { Console.WriteLine("aborted: fix the errors above first"); return 1; }
            var sim = NavSim.Run(m, new Dictionary<string, object>());
            if (sim.Count > 0) { foreach (string x in sim.Take(5)) Console.WriteLine("FAIL  " + x); Console.WriteLine("aborted: the offline click test fails"); return 1; }
            var todo = Todo(m, m.All);
            var jtodo = TodoJumps(m);
            if (todo.Count == 0 && jtodo.Count == 0)
            {
                var tb = NavRules.CheckTag(m.C);
                foreach (string x in tb) Console.WriteLine("FAIL  " + x);
                Console.WriteLine(tb.Count == 0 ? "apply OK: nothing changed, nothing written (--full writes everything again)" : "apply FAILED (" + tb.Count + ")");
                return tb.Count == 0 ? 0 : 1;
            }
            b.Backup(BackupDir, jtodo);
            NavRules.EnsureTag(m.C);
            foreach (var p in new[] { m.EmptyContent, m.EmptyL3 }.Concat(m.Frames3).Concat(m.Frames2).Where(todo.Contains)) { st.Forget("pic:" + p.Name); b.Write(p); }
            if (todo.Contains(m.Main)) { st.Forget("pic:" + m.Main.Name); b.Main(); }
            foreach (var p in jtodo) { st.Forget("jump:" + p.Name); b.Jumps(p); }
            return Verify(m, app, todo, jtodo);
        }

        static int Verify(NavModel m, Application app, List<Pic> todo = null, List<Pic> jtodo = null)
        {
            todo = todo ?? Todo(m, m.All);
            jtodo = jtodo ?? TodoJumps(m);
            if (todo.Count == 0 && jtodo.Count == 0)
            {
                var tb = NavRules.CheckTag(m.C);
                foreach (string x in tb) Console.WriteLine("FAIL  " + x);
                Data["failures"] = tb.Count;
                Console.WriteLine(tb.Count == 0 ? "verify OK: nothing changed, " + m.All.Count() + " pictures equal the model (no Graphics Designer needed; --full checks them again)" : "verify FAILED (" + tb.Count + ")");
                return tb.Count == 0 ? 0 : 1;
            }
            app = app ?? Backend.Designer();
            var bad = FrameVerify.Run(m, app, Data, todo, (p, n) => Mark(m, p, n));
            bad.AddRange(FrameVerify.RunJumps(m, app, jtodo, (p, n) => MarkJump(m, p, n), Data));
            bad.AddRange(NavRules.CheckTag(m.C));
            foreach (string b in bad) Console.WriteLine("FAIL  " + b);
            Data["failures"] = bad.Count;
            Console.WriteLine(bad.Count == 0
                ? "verify OK: " + todo.Count + " of " + m.All.Count() + " pictures checked (the others unchanged), " + Data["objects_checked"] + " objects, " + Data["direct_connections"] + " direct connections, " + Data["dynamic_dialogs"] + " dynamic dialogs equal the model" + (m.JumpPics.Count > 0 ? "; " + Data["jump_areas_checked"] + " jump area(s) in " + jtodo.Count + " of " + m.JumpPics.Count + " content page(s) checked" : "") + "; tag " + m.C.StateTag + " start " + m.C.InitialCode
                : "verify FAILED (" + bad.Count + ")");
            return bad.Count == 0 ? 0 : 1;
        }
    }
}
