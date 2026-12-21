using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CliAnything.WinCC.Modules.GraphicLists
{
    public static class Tool
    {
        [STAThread]
        public static int Run(string[] args)
        {
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "plan";
            string cfgPath = args.Length > 1 ? args[1] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\config.json");
            if (mode != "plan" && mode != "plan-update" && mode != "apply" && mode != "update" && mode != "verify")
            {
                Console.WriteLine("usage: graphiclist plan|apply|update|verify [config.json]");
                return 2;
            }
            try
            {
                var cfg = ImportConfig.Load(Path.GetFullPath(cfgPath));
                var issues = new Issues();
                Scanner.Replace = mode == "update" || mode == "plan-update";
                List<ListPlan> plans = Scanner.Build(cfg, issues);
                if (mode == "plan" || mode == "plan-update") return Plan(cfg, plans, issues);

                issues.Print();
                if (issues.Errors.Count > 0) { Console.WriteLine("aborted: fix the errors above first"); return 1; }
                return mode == "apply" || mode == "update" ? Importer.Apply(cfg, plans) : Importer.Verify(cfg, plans);
            }
            catch (Exception ex)
            {
                ex = Root(ex);
                Console.WriteLine("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        /// <summary>Read-only: shows what apply would do and checks database + ASO connectivity.</summary>
        static int Plan(ImportConfig cfg, List<ListPlan> plans, Issues issues)
        {
            Console.WriteLine("source   " + cfg.SourceRoot);
            Console.WriteLine("target   " + Path.Combine(cfg.GracsDir, cfg.GracsSubdir));
            try
            {
                using (var db = new ProjectDb(cfg))
                {
                    Console.WriteLine("database " + cfg.Dsn + ", languages " + string.Join("/", db.Languages) + ", next list id " + db.NextListId());
                    foreach (var p in plans)
                    {
                        int? id = db.FindList(p.ListName);
                        if (id != null) issues.Warn(p.ListName + " already exists (id " + id + "); apply only adds missing entries");
                    }
                }
            }
            catch (Exception ex) { issues.Error("database: " + Root(ex).Message); }
            try
            {
                using (var aso = new WinccAso(cfg))
                    Console.WriteLine("ASO      connected to " + aso.ProjectName + " @ " + aso.ProjectPath);
            }
            catch (Exception ex) { issues.Error("ASO: " + Root(ex).Message); }
            Console.WriteLine();

            foreach (var p in plans)
            {
                var f0 = p.Frames[0];
                Console.WriteLine(p.ListName + "  <-  " + p.Folder + "   [" + p.Ordering + ", " + p.Frames.Count + " pictures, "
                                  + f0.Width + "x" + f0.Height + ", default index " + p.DefaultIndex + "]");
                foreach (var f in p.Frames)
                    Console.WriteLine("    " + f.Index.ToString().PadLeft(2) + "  " + Path.GetFileName(f.SourcePath) + "  ->  " + f.RelativePath
                                      + (f.TargetExists ? "  (already in GraCS)" : ""));
            }
            Console.WriteLine();
            Console.WriteLine(plans.Count + " lists, " + plans.Sum(p => p.Frames.Count) + " pictures");
            issues.Print();
            Console.WriteLine(issues.Errors.Count == 0 ? "plan OK - run 'apply' to import" : "plan has errors");
            return issues.Errors.Count == 0 ? 0 : 1;
        }

        static Exception Root(Exception ex)
        {
            while (ex.InnerException != null) ex = ex.InnerException;
            return ex;
        }
    }
}
