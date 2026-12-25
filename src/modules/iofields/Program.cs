using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.IoFields
{
    public static class Tool
    {
        static ImportConfig cfg;
        public static string ConfigPath, BackupDir;
        /// <summary>--full: check / write every picture, ignore the "unchanged since the last good run" state.</summary>
        public static bool Full;
        static StepState st;

        /// <summary>Everything the picture step writes into one picture, from the config alone (no Designer needed).</summary>
        static string Signature(string pic)
        {
            var s = new System.Text.StringBuilder();
            s.Append(pic).Append("|fit=").Append(cfg.InputFit).Append("|extra=").Append(cfg.InputExtraWidth).Append("\n");
            foreach (var f in FieldsOf(pic))
                s.Append(f.Text).Append("|").Append(f.Tag).Append("|").Append(f.Start.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("|").Append(f.Format).Append("|")
                 .Append(f.Input).Append("|").Append(f.Enable).Append("|").Append(f.SimAmplitude.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("|").Append(f.SimPeriod.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("\n");
            if (string.Equals(pic, cfg.Framework, StringComparison.OrdinalIgnoreCase)) s.Append("sim=").Append(Simulation.Script(cfg.Fields));
            return StepState.Hash(s.ToString());
        }

        static bool Skip(string pic)
        {
            string when;
            if (!st.Unchanged("pic:" + pic, Signature(pic), StepState.Pictures(new[] { pic }), out when)) return false;
            Console.WriteLine("unchanged " + pic + " (equal to the model since " + when + ")");
            return true;
        }

        static void Mark(string pic, bool ok)
        {
            if (ok) st.Record("pic:" + pic, Signature(pic), StepState.Pictures(new[] { pic }));
            else st.Forget("pic:" + pic);
        }

        [STAThread]
        public static int Run(string[] args)
        {
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "plan";
            string only = args.Length > 1 ? args[1] : null;   // tags: one tag name; pictures: one picture file
            try
            {
                cfg = ImportConfig.Load(ConfigPath);
                st = new StepState("iofield", Full, "iofields");
                List<string> bad = cfg.Validate();
                foreach (string b in bad) Console.WriteLine("ERROR " + b);
                if (bad.Count > 0) return 1;
                switch (mode)
                {
                    case "plan": return Report(Plan());
                    case "tags": return Report(ApplyTags(only));
                    case "pictures": return Report(ApplyPictures(only));
                    case "verify": return Report(Verify());
                    default: Console.WriteLine("usage: IoFields.exe plan | tags [tag] | pictures [picture.Pdl] | verify"); return 2;
                }
            }
            catch (Exception ex)
            {
                while (ex.InnerException != null) ex = ex.InnerException;
                Console.WriteLine("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        static int Report(List<string> bad)
        {
            foreach (string b in bad) Console.WriteLine("FAIL  " + b);
            Console.WriteLine(bad.Count == 0 ? "OK" : bad.Count + " problem(s)");
            return bad.Count == 0 ? 0 : 1;
        }

        static Application Designer()
        {
            if (IntPtr.Size != 4) throw new InvalidOperationException("must run as a 32-bit process");
            var app = (Application)Activator.CreateInstance(Type.GetTypeFromProgID("Grafexe.Application", true));
            if (!app.IsConnectedToProject) throw new InvalidOperationException("Graphics Designer is not connected to a project");
            string prj = Path.GetDirectoryName(Path.GetFullPath(app.ProjectName)).TrimEnd('\\');
            if (!string.Equals(prj, Path.GetFullPath(cfg.ProjectDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Graphics Designer project is " + app.ProjectName);
            return app;
        }

        static Document Open(Application app, string file, bool forWrite, out bool openedHere)
        {
            foreach (Document d in app.Documents)
                if (string.Equals(d.Name, file, StringComparison.OrdinalIgnoreCase)) { openedHere = false; return d; }
            openedHere = true;
            var type = forWrite ? HMIOpenDocumentType.hmiOpenDocumentTypeVisible : HMIOpenDocumentType.hmiOpenDocumentTypeInvisible;
            return app.Documents.Open(Path.Combine(cfg.GracsDir, file), type);
        }

        static IEnumerable<FieldSpec> FieldsOf(string picture) { return cfg.Fields.Where(f => string.Equals(f.Picture, picture, StringComparison.OrdinalIgnoreCase)); }

        static List<string> Plan()
        {
            var bad = new List<string>();
            using (var tags = new Tags(cfg))
            {
                int? g = tags.GroupId();
                Console.WriteLine("tag group " + cfg.TagGroup + (g == null ? " (will be created)" : " exists (id " + g + ")"));
                var distinct = cfg.Fields.Select(f => f.Tag).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                Console.WriteLine(distinct.Count(t => !tags.Exists(t)) + " of " + distinct.Count + " tags to create (32-bit float, internal); " + cfg.Fields.Count + " I/O fields" +
                    (cfg.Fields.Count > distinct.Count ? ", " + (cfg.Fields.Count - distinct.Count) + " of them show a tag that another field shows too" : ""));
                int inactive = distinct.Count(t => tags.Exists(t) && !tags.StartValueActive(t));
                if (inactive > 0) Console.WriteLine(inactive + " existing tag(s) have a start value that Runtime ignores (DM_HAS_STARTUP_VALUE missing, they start at 0): 'iofield tags' activates it");
            }
            Application app = Designer();
            foreach (string pic in cfg.Pictures)
            {
                bool here; Document d = Open(app, pic, false, out here);
                try
                {
                    Dictionary<string, string> parents = Pictures.Parents(d);
                    bad.AddRange(Pictures.Check(d, FieldsOf(pic)));
                    foreach (var f in FieldsOf(pic))
                    {
                        string grp; parents.TryGetValue(f.Text, out grp);
                        Console.WriteLine(pic + "  " + f.Text + " -> " + f.FieldName + "  " + f.Tag + " = " + f.Start + "  [" + (f.Input ? "I/O" : "output") + ", " + f.Format + "]" + (grp == null ? "" : "  in " + grp));
                    }
                }
                finally { if (here) d.Close(); }
            }
            Console.WriteLine("--- " + Simulation.ClockName + " in " + cfg.Framework + " (1 s) ---");
            Console.Write(Simulation.Script(cfg.Fields));
            return bad;
        }

        static List<string> ApplyTags(string only)
        {
            var bad = new List<string>();
            using (var tags = new Tags(cfg))
            {
                int group = tags.EnsureGroup();
                foreach (var f in cfg.Fields.Where(x => only == null || x.Tag == only))
                {
                    if (tags.Exists(f.Tag)) Console.WriteLine(tags.EnsureStartValue(f) ? "updated " + f.Tag + ": start value " + f.Start + " now applied at Runtime start" : "exists  " + f.Tag);
                    else { tags.Create(f, group); Console.WriteLine("created " + f.Tag + " = " + f.Start); }
                    bad.AddRange(tags.Check(f, group));
                }
            }
            return bad;
        }

        static List<string> ApplyPictures(string only)
        {
            var bad = new List<string>();
            Application app = Designer();
            string backupDir = BackupDir;
            Directory.CreateDirectory(backupDir);
            var targets = cfg.Pictures.Concat(new[] { cfg.Framework }).Distinct(StringComparer.OrdinalIgnoreCase)
                             .Where(p => only == null || string.Equals(p, only, StringComparison.OrdinalIgnoreCase)).ToList();
            targets = targets.Where(p => !Skip(p)).ToList();
            if (targets.Count == 0) { Console.WriteLine("nothing to write"); return bad; }
            foreach (string pic in targets)
            {
                string backup = Path.Combine(backupDir, Path.GetFileNameWithoutExtension(pic) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".Pdl");
                File.Copy(Path.Combine(cfg.GracsDir, pic), backup, false);
                bool here; Document d; using (CliAnything.WinCC.Utils.Prof.Scope("iofield: open picture")) d = Open(app, pic, true, out here);
                try
                {
                    if (!here && d.Modified) Console.WriteLine(pic + ": had unsaved edits in the Designer; they are saved too");
                    List<string> pre; using (CliAnything.WinCC.Utils.Prof.Scope("iofield: check")) pre = Pictures.Check(d, FieldsOf(pic));
                    if (pre.Count > 0) { bad.AddRange(pre); continue; }
                    bool framework = string.Equals(pic, cfg.Framework, StringComparison.OrdinalIgnoreCase);
                    var notes = new List<string>(); bool inDesigner;
                    using (CliAnything.WinCC.Utils.Prof.Scope("iofield: apply in the Designer")) inDesigner = VbaHost.Enabled && IoOps.Apply(app, d, pic, FieldsOf(pic).ToList(), cfg, framework, notes);
                    foreach (string n in notes) Console.WriteLine("  note: " + n);
                    if (!inDesigner)   // no helper: the COM way, object by object
                    {
                        using (CliAnything.WinCC.Utils.Prof.Scope("iofield: Pictures.Apply")) foreach (string n in Pictures.Apply(d, FieldsOf(pic), cfg.InputExtraWidth)) Console.WriteLine("  note: " + n);
                        if (cfg.InputFit == "box") using (CliAnything.WinCC.Utils.Prof.Scope("iofield: InputBox.Apply")) InputBox.Apply(d, FieldsOf(pic));
                        if (framework) using (CliAnything.WinCC.Utils.Prof.Scope("iofield: Simulation.Apply")) Simulation.Apply(d, cfg.Fields);
                        using (CliAnything.WinCC.Utils.Prof.Scope("iofield: KeepOnTop")) CliAnything.WinCC.Modules.Popups.PopupModel.KeepOnTop(d);   // popup triggers and the dim stay above new fields
                    }
                    d.Selection.DeselectAll();
                    using (CliAnything.WinCC.Utils.Prof.Scope("iofield: Save")) d.Save();
                    Console.WriteLine("saved " + pic + " (" + FieldsOf(pic).Count() + " I/O fields, backup " + Path.GetFileName(backup) + ")");
                    List<string> mine; using (CliAnything.WinCC.Utils.Prof.Scope("iofield: verify")) mine = VerifyPicture(app, d, pic);
                    bad.AddRange(mine);
                    Mark(pic, mine.Count == 0);
                }
                finally { if (here) d.Close(); }
            }
            return bad;
        }

        /// <summary>The checks of one open picture: on a snapshot read inside the Designer, else object by object through COM.</summary>
        static List<string> VerifyPicture(Application app, Document d, string pic)
        {
            bool framework = string.Equals(pic, cfg.Framework, StringComparison.OrdinalIgnoreCase);
            if (VbaHost.Enabled) { var fast = IoOps.Verify(app, d, FieldsOf(pic).ToList(), cfg, framework); if (fast != null) return fast; }
            var mine = new List<string>();
            mine.AddRange(Pictures.Verify(d, FieldsOf(pic)));
            if (cfg.InputFit == "box") mine.AddRange(InputBox.Verify(d, FieldsOf(pic)));
            if (framework) mine.AddRange(Simulation.Verify(d));
            return mine;
        }

        static List<string> Verify()
        {
            var bad = new List<string>();
            using (var tags = new Tags(cfg))
            {
                int? g = tags.GroupId();
                if (g == null) bad.Add("tag group " + cfg.TagGroup + " missing");
                else foreach (var f in cfg.Fields) bad.AddRange(tags.Check(f, g.Value));
            }
            var pics = cfg.Pictures.Concat(new[] { cfg.Framework }).Distinct(StringComparer.OrdinalIgnoreCase).Where(p => !Skip(p)).ToList();
            Application app = pics.Count > 0 ? Designer() : null;
            foreach (string pic in pics)
            {
                bool here; Document d = Open(app, pic, false, out here);
                try
                {
                    var mine = VerifyPicture(app, d, pic);
                    bad.AddRange(mine);
                    Mark(pic, mine.Count == 0);
                }
                finally { if (here) d.Close(); }
            }
            Console.WriteLine("checked " + cfg.Fields.Count + " tags / I/O fields");
            return bad;
        }
    }
}
