using System;
using System.Collections.Generic;
using System.IO;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.SeqButton
{
    public static class Tool
    {
        public static string ConfigPath, BackupDir;

        [STAThread]
        public static int Run(string[] args)
        {
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "plan";
            try
            {
                Spec.Load(ConfigPath);
                var d = new Designer(Spec.Document);
                Console.WriteLine("picture " + d.Doc.Name + " (unsaved changes: " + d.Doc.Modified + "), GraCS " + d.GraCS);
                List<string> problems = Builder.Check(d);
                foreach (string p in problems) Console.WriteLine("  ERROR " + p);
                if (mode == "plan") return Plan(problems);
                if (mode == "verify") return Verify(d);
                if (mode != "apply") { Console.WriteLine("usage: ButtonSeq.exe plan|apply|verify"); return 2; }
                if (problems.Count > 0) { Console.WriteLine("aborted: fix the errors above first"); return 1; }
                return Apply(d);
            }
            catch (Exception ex)
            {
                while (ex.InnerException != null) ex = ex.InnerException;
                Console.WriteLine("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        static int Plan(List<string> problems)
        {
            foreach (var b in Spec.Buttons)
                Console.WriteLine(b.Group + " -> " + b.Name + " [" + b.List + "]  " + (b.Step ? "plays " : "sets Index " + b.Target + " on ")
                                  + string.Join(", ", b.Show) + "  partner " + b.Partner);
            Console.WriteLine();
            Console.WriteLine("--- OnLButtonDown of " + Spec.Buttons[0].Name + " ---");
            Console.Write(Scripts.Press(Spec.Buttons[0]));
            Console.WriteLine("--- " + Spec.ClockName + " Text dynamic (250 ms) ---");
            Console.Write(Scripts.Clock());
            Console.WriteLine(problems.Count == 0 ? "plan OK - run 'apply'" : "plan has errors");
            return problems.Count == 0 ? 0 : 1;
        }

        static int Apply(Designer d)
        {
            string backup = Builder.Backup(d, BackupDir);
            Console.WriteLine("backup of saved file: " + Path.GetFullPath(backup));
            Console.WriteLine("removed " + (Builder.RemoveGenerated(d) + Status.Remove(d)) + " object(s) from an earlier run");
            int w = Convert.ToInt32(d.Doc.Properties["Width"].value), h = Convert.ToInt32(d.Doc.Properties["Height"].value);
            Builder.CreateSequences(d);
            Builder.CreateButtons(d);
            Builder.CreateClock(d, w, h);
            Layout.CreateImages(d);
            Layout.Stack(d);
            Status.Create(d);   // after the stack: callouts stay above the sequences
            d.Doc.Selection.DeselectAll();
            d.Doc.Save();
            Console.WriteLine("saved " + d.Doc.Name + " (unsaved changes now: " + d.Doc.Modified + ")");
            Console.WriteLine();
            return Verify(d);
        }

        /// <summary>Read-only: every generated object exists with the expected list and its scripts compile.</summary>
        static int Verify(Designer d)
        {
            var bad = new List<string>();
            foreach (var s in Spec.Sequences)
            {
                HMIObject o = d.Find(s.Name);
                if (o == null) { bad.Add(s.Name + " missing"); continue; }
                if (Convert.ToString(Designer.Value(o, "GraphicList")) != s.List) bad.Add(s.Name + " GraphicList != " + s.List);
            }
            foreach (var b in Spec.Buttons)
            {
                HMIObject o = d.Find(b.Name), t = d.Find(b.TextName), g = d.Find(b.Group);
                if (o == null || t == null) { bad.Add(b.Name + " or its text missing"); continue; }
                if (Convert.ToString(Designer.Value(o, "GraphicList")) != b.List) bad.Add(b.Name + " GraphicList != " + b.List);
                if (CompiledPressScripts(o) != 1 || CompiledPressScripts(t) != 1) bad.Add(b.Name + " press script missing or not compiled");
                if (b.SubObj != null) { HMIObject s = d.Find(b.SubName); if (s == null || CompiledPressScripts(s) != 1) bad.Add(b.SubName + " missing or its press script not compiled"); }
                if (g != null && Convert.ToBoolean(Designer.Value(g, "Visible"))) bad.Add(b.Group + " still visible");
            }
            HMIObject c = d.Find(Spec.ClockName);
            if (c == null) bad.Add(Spec.ClockName + " missing");
            else
            {
                var si = Designer.Prop(c, "Text").Dynamic as IHMIScriptInfo;
                if (si == null || !si.Compiled) bad.Add(Spec.ClockName + " dynamic missing or not compiled");
                else if (si.Trigger.CycleType != HMICycleType.hmiCycleType_250ms) bad.Add(Spec.ClockName + " cycle is " + si.Trigger.CycleType);
            }
            bad.AddRange(Layout.Check(d));
            bad.AddRange(Status.Check(d));
            foreach (string s in bad) Console.WriteLine("FAIL  " + s);
            Console.WriteLine(bad.Count == 0 ? "verify: " + Spec.Buttons.Count + " buttons, " + Spec.Sequences.Count + " displays, " + Spec.Images.Count + " image(s), clock" + (Spec.StackAbove == null ? "" : ", draw order") + " OK" : "verify FAILED");
            return bad.Count == 0 ? 0 : 1;
        }

        /// <summary>Number of compiled VBS actions on OnLButtonDown.</summary>
        static int CompiledPressScripts(HMIObject o)
        {
            int n = 0;
            foreach (HMIEvent e in o.Events)
            {
                if (e.EventName != "OnLButtonDown" || e.Actions == null) continue;
                foreach (HMIActionDynamic a in e.Actions) { var si = a as IHMIScriptInfo; if (si != null && si.Compiled) n++; }
            }
            return n;
        }
    }
}
