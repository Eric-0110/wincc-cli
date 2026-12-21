using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace CliAnything.WinCC.Modules.GraphicLists
{
    /// <summary>Turns the source folders into graphic list plans. Read-only.</summary>
    public static class Scanner
    {
        public static List<ListPlan> Build(ImportConfig cfg, Issues issues)
        {
            var plans = new List<ListPlan>();
            if (!Directory.Exists(cfg.SourceRoot)) { issues.Error("source folder not found: " + cfg.SourceRoot); return plans; }

            foreach (string dir in Directory.GetDirectories(cfg.SourceRoot).OrderBy(d => d, StringComparer.Ordinal))
            {
                string folder = Path.GetFileName(dir);
                if (cfg.ExcludeFolders.Any(x => string.Equals(x, folder, StringComparison.OrdinalIgnoreCase))) continue;

                string key;
                if (!cfg.Folders.TryGetValue(folder, out key)) { issues.Error("folder \"" + folder + "\" has no key in config.json \"folders\""); continue; }
                if (!IsAsciiKey(key)) { issues.Error("key \"" + key + "\" of \"" + folder + "\" must use only A-Z a-z 0-9 _"); continue; }

                // pictures may sit one level deeper (folder\folder\0001.png): descend while there is a single sub folder and no PNG
                string pictures = dir;
                while (Directory.GetFiles(pictures, "*.png").Length == 0 && Directory.GetDirectories(pictures).Length == 1) pictures = Directory.GetDirectories(pictures)[0];
                string[] all = Directory.GetFiles(pictures);
                string[] files = all.Where(f => string.Equals(Path.GetExtension(f), ".png", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (all.Length > files.Length) issues.Warn(folder + ": " + (all.Length - files.Length) + " non-PNG file(s) ignored");
                if (files.Length == 0) { issues.Error(folder + ": no PNG files"); continue; }

                var plan = new ListPlan { Folder = folder, Key = key, ListName = cfg.ListPrefix + key };
                List<KeyValuePair<int, string>> ordered = Order(files, cfg.StateOrder, out plan.Ordering);
                foreach (var item in ordered) plan.Frames.Add(Frame(cfg, plan, item.Key, item.Value, issues));
                if (plan.Frames.Select(f => f.Width + "x" + f.Height).Distinct().Count() > 1)
                    issues.Warn(folder + ": images have different sizes");
                plans.Add(plan);
            }

            // explicit lists (e.g. button states): index = position in the configured file list
            foreach (var kv in cfg.FileLists)
            {
                string key = kv.Key;
                if (string.IsNullOrEmpty(cfg.FileListRoot)) { issues.Error("fileLists needs \"fileListRoot\""); break; }
                if (!IsAsciiKey(key)) { issues.Error("fileLists key \"" + key + "\" must use only A-Z a-z 0-9 _"); continue; }
                if (kv.Value.Count == 0) { issues.Error("fileLists " + key + ": no files"); continue; }
                var plan = new ListPlan { Folder = "fileLists/" + key, Key = key, ListName = cfg.ListPrefix + key, Ordering = "explicit" };
                bool ok = true;
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    string src = Path.Combine(cfg.FileListRoot, kv.Value[i]);
                    if (!File.Exists(src)) { issues.Error(plan.Folder + ": file not found " + src); ok = false; continue; }
                    plan.Frames.Add(Frame(cfg, plan, i, src, issues));
                }
                if (ok) plans.Add(plan);
            }
            foreach (var g in plans.GroupBy(p => p.ListName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                issues.Error("duplicate list name " + g.Key);
            foreach (string folder in cfg.Folders.Keys)
                if (!Directory.Exists(Path.Combine(cfg.SourceRoot, folder))) issues.Warn("config folder \"" + folder + "\" does not exist in source");
            return plans;
        }

        /// <summary>
        /// Numeric file names (0001.png ...) -> index 0..n-1 in numeric order.
        /// Names containing exactly one stateOrder word (灰/绿/黄/红) -> index = position of that word.
        /// Anything else -> index 0..n-1 in ordinal name order.
        /// </summary>
        static List<KeyValuePair<int, string>> Order(string[] files, List<string> stateOrder, out string ordering)
        {
            long n;
            if (files.All(f => long.TryParse(Path.GetFileNameWithoutExtension(f), out n)))
            {
                ordering = "numeric";
                return files.OrderBy(f => long.Parse(Path.GetFileNameWithoutExtension(f)))
                            .Select((f, i) => new KeyValuePair<int, string>(i, f)).ToList();
            }
            if (stateOrder.Count > 0)
            {
                var ranked = files.Select(f => new KeyValuePair<int, string>(StateRank(Path.GetFileNameWithoutExtension(f), stateOrder), f)).ToList();
                if (ranked.All(r => r.Key >= 0) && ranked.Select(r => r.Key).Distinct().Count() == ranked.Count)
                {
                    ordering = "state";
                    return ranked.OrderBy(r => r.Key).ToList();
                }
            }
            ordering = "name";
            return files.OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
                        .Select((f, i) => new KeyValuePair<int, string>(i, f)).ToList();
        }

        static int StateRank(string name, List<string> order)
        {
            int found = -1;
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i].Length == 0 || name.IndexOf(order[i], StringComparison.Ordinal) < 0) continue;
                if (found >= 0) return -1;   // ambiguous: more than one state word
                found = i;
            }
            return found;
        }

        static FramePlan Frame(ImportConfig cfg, ListPlan plan, int index, string source, Issues issues)
        {
            var f = new FramePlan { Index = index, SourcePath = source };
            f.FileName = plan.ListName + "_" + index.ToString("00") + ".png";
            f.RelativePath = cfg.GracsSubdir.Length == 0 ? f.FileName : Path.Combine(cfg.GracsSubdir, plan.Key, f.FileName);
            f.TargetPath = Path.Combine(cfg.GracsDir, f.RelativePath);
            try
            {
                using (var fs = File.OpenRead(source))
                using (var img = Image.FromStream(fs, false, false)) { f.Width = img.Width; f.Height = img.Height; }
            }
            catch (Exception ex)
            {
                issues.Error(plan.Folder + "\\" + Path.GetFileName(source) + ": not a readable image (" + ex.Message + ")");
            }
            f.Sha256 = Hash(source);
            if (File.Exists(f.TargetPath))
            {
                if (Hash(f.TargetPath) == f.Sha256) f.TargetExists = true;
                else if (Replace) { f.Replaces = true; issues.Warn(f.RelativePath + " will be replaced (picture changed)"); }
                else issues.Error(f.RelativePath + " already exists in GraCS with different content (use update)");
            }
            return f;
        }

        /// <summary>update mode: changed pictures replace the GraCS copies (old ones are backed up).</summary>
        public static bool Replace;

        public static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }

        static bool IsAsciiKey(string key)
        {
            return key.Length > 0 && key.All(ch => (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_');
        }
    }
}
