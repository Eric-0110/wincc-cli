using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CliAnything.WinCC.Modules.GraphicLists
{
    /// <summary>apply = copy pictures + create (or complete) graphic lists; verify = read back and compare.</summary>
    public static class Importer
    {
        public static int Apply(ImportConfig cfg, List<ListPlan> plans)
        {
            using (var db = new ProjectDb(cfg))
            using (var aso = new WinccAso(cfg))
            {
                Console.WriteLine("project " + aso.ProjectName + " @ " + aso.ProjectPath + ", languages " + string.Join("/", db.Languages));
                foreach (var plan in plans)
                {
                    CopyPictures(plan);
                    int? id = db.FindList(plan.ListName);
                    if (id == null)
                    {
                        aso.CreateList(db.NextListId(), plan.ListName);
                        id = db.FindList(plan.ListName);
                        if (id == null) throw new InvalidOperationException("list " + plan.ListName + " not found after create");
                        Console.WriteLine("  created list " + plan.ListName + " (id " + id + ")");
                    }
                    else Console.WriteLine("  list " + plan.ListName + " exists (id " + id + "), adding missing entries only");

                    var existing = db.Entries(id.Value);
                    int created = 0;
                    foreach (var f in plan.Frames)
                    {
                        if (existing.Any(e => e.From == f.Index && e.To == f.Index)) continue;
                        int textId = db.FindText(f.RelativePath) ?? aso.CreateText(f.RelativePath, db.Languages.Count);
                        aso.CreateEntry(db.NextListDataId(), id.Value, f.Index, f.Index == plan.DefaultIndex, textId);
                        created++;
                    }
                    Console.WriteLine("  " + created + " entries created, " + (plan.Frames.Count - created) + " already present");
                }
            }
            Console.WriteLine();
            return Verify(cfg, plans);
        }

        /// <summary>Where update mode keeps the pictures it replaces.</summary>
        public static string BackupDir;

        static void CopyPictures(ListPlan plan)
        {
            int copied = 0, replaced = 0;
            foreach (var f in plan.Frames)
            {
                if (File.Exists(f.TargetPath))
                {
                    if (Scanner.Hash(f.TargetPath) != f.Sha256)
                    {
                        if (!Scanner.Replace) throw new IOException(f.TargetPath + " exists with different content");
                        string bak = Path.Combine(BackupDir ?? Path.GetTempPath(), plan.ListName, DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                        Directory.CreateDirectory(bak);
                        File.Copy(f.TargetPath, Path.Combine(bak, f.FileName), true);
                        File.Copy(f.SourcePath, f.TargetPath, true);
                        File.SetLastWriteTime(f.TargetPath, DateTime.Now);   // copy keeps the source time; 'runtime status' compares with Runtime start
                        replaced++;
                    }
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(f.TargetPath));
                File.Copy(f.SourcePath, f.TargetPath, false);
                File.SetLastWriteTime(f.TargetPath, DateTime.Now);
                copied++;
            }
            Console.WriteLine(plan.ListName + " <- " + plan.Folder + ": " + copied + " picture(s) copied to GraCS" + (replaced > 0 ? ", " + replaced + " replaced (old ones backed up)" : ""));
        }

        public static int Verify(ImportConfig cfg, List<ListPlan> plans)
        {
            int failed = 0;
            using (var db = new ProjectDb(cfg))
            {
                foreach (var plan in plans)
                {
                    var problems = new List<string>();
                    int? id = db.FindList(plan.ListName);
                    if (id == null) problems.Add("list missing");
                    else CheckList(db, plan, id.Value, problems);

                    if (problems.Count == 0)
                        Console.WriteLine("OK    " + plan.ListName + " (id " + id + ", " + plan.Frames.Count + " pictures, index "
                                          + plan.Frames.Min(f => f.Index) + ".." + plan.Frames.Max(f => f.Index) + ")");
                    else
                    {
                        failed++;
                        Console.WriteLine("FAIL  " + plan.ListName + ": " + string.Join("; ", problems));
                    }
                }
            }
            Console.WriteLine(failed == 0 ? "verify: all " + plans.Count + " lists OK"
                                          : "verify: " + failed + " of " + plans.Count + " lists FAILED");
            return failed == 0 ? 0 : 1;
        }

        static void CheckList(ProjectDb db, ListPlan plan, int id, List<string> problems)
        {
            int[] types = db.ListTypes(id);
            if (types == null || types[0] != 0 || types[1] != 1)
                problems.Add("DATATYPE/RESOURCETYPE = " + (types == null ? "?" : types[0] + "/" + types[1]) + " (expected 0/1 = decimal graphic list)");

            var entries = db.Entries(id);
            foreach (var f in plan.Frames)
            {
                var e = entries.FirstOrDefault(x => x.From == f.Index && x.To == f.Index);
                if (e == null) { problems.Add("index " + f.Index + " missing"); continue; }
                foreach (var kv in e.Paths)
                    if (!string.Equals(kv.Value, f.RelativePath, StringComparison.OrdinalIgnoreCase))
                        problems.Add("index " + f.Index + " L" + kv.Key + " = \"" + kv.Value + "\"");
                if (e.IsDefault != (f.Index == plan.DefaultIndex))
                    problems.Add("index " + f.Index + " default flag = " + e.IsDefault);
                if (!File.Exists(f.TargetPath)) problems.Add(f.RelativePath + " missing in GraCS");
                else if (Scanner.Hash(f.TargetPath) != f.Sha256) problems.Add(f.RelativePath + " differs from source");
            }
            int extra = entries.Count(x => !plan.Frames.Any(f => x.From == f.Index && x.To == f.Index));
            if (extra > 0) problems.Add(extra + " extra range(s) not from source");
        }
    }
}
