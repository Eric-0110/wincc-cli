using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using CliAnything.WinCC.Cli;

namespace CliAnything.WinCC.Utils
{
    /// <summary>
    /// "Nothing changed, nothing to do": a step whose inputs (config, CLI build, picture files) hash the same as at its last
    /// successful run is skipped. Graphics Designer COM calls cost about a millisecond each and a picture needs thousands of them,
    /// so skipping unchanged pictures is the only way to make repeated apply / verify fast. State: work\.state\&lt;module&gt;.json.
    /// --full ignores the state (and refreshes it).
    /// </summary>
    public sealed class StepState
    {
        static readonly Dictionary<string, string> fileHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly string path, build;
        readonly Dictionary<string, object> entries;
        public readonly bool Full;

        /// <summary>
        /// Code version of one generator: hash of its own sources (src\modules\&lt;dir&gt;\*.cs), so a change in another module keeps this
        /// module's states. Shared helpers (nav Kit / Table, utils) are not part of it: after changing those, run apply / verify with --full.
        /// When a source is newer than the exe (edited, not built) or the sources are missing, the exact build is used instead.
        /// </summary>
        public static string CodeVersion(string dir) { return Code(dir); }

        static string Code(string dir)
        {
            string exe = typeof(StepState).Assembly.Location, id = typeof(StepState).Assembly.ManifestModule.ModuleVersionId.ToString("N");
            string folder = Path.Combine(Program.Root, @"src\modules\" + dir);
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.cs").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
            if (files.Count == 0 || files.Any(f => File.GetLastWriteTimeUtc(f) > File.GetLastWriteTimeUtc(exe))) return id;
            return Hash(files.Select(f => Path.GetFileName(f) + "=" + FileHash(f)).Cast<object>().ToArray());
        }

        /// <summary>module: state file name; codeDir: the generator's source folder under src\modules (its code version is part of every key).</summary>
        public StepState(string module, bool full, string codeDir = null)
        {
            Full = full;
            build = Code(codeDir ?? module);
            path = Path.Combine(Backend.Settings.WorkDir, @".state\" + module + ".json");
            entries = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(path))
            {
                try
                {
                    var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                    if (d != null) foreach (var kv in d) entries[kv.Key] = kv.Value;
                }
                catch (Exception) { }   // a broken state file only means: do everything once more
            }
        }

        public static string Hash(string s)
        {
            using (var h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s ?? ""))).Replace("-", "").ToLowerInvariant();
        }

        public static string Hash(params object[] parts) { return Hash(string.Join("\u001f", parts.Select(p => Convert.ToString(p, CultureInfo.InvariantCulture)))); }

        /// <summary>Content hash of a file ("-" when missing); read again every call (pictures change while the CLI runs).</summary>
        public static string FileHash(string file)
        {
            if (!File.Exists(file)) return "-";
            using (var h = SHA1.Create()) using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return BitConverter.ToString(h.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Hash of a picture in GraCS.</summary>
        public static string PictureHash(string picture) { return FileHash(Path.Combine(Backend.Settings.GracsDir, picture)); }

        /// <summary>Key of a step: what it did + its input hash + the hashes of the files it depends on.</summary>
        string Fingerprint(string input, IEnumerable<string> files)
        {
            return Hash(new object[] { build, input }.Concat(files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Select(f => f + "=" + FileHash(f))).ToArray());
        }

        /// <summary>True when the step ran successfully with this input and these files unchanged since (never with --full).</summary>
        public bool Unchanged(string step, string input, IEnumerable<string> files, out string when)
        {
            when = null;
            if (Full) return false;
            object o;
            if (!entries.TryGetValue(step, out o)) return false;
            var e = o as Dictionary<string, object>;
            if (e == null || Convert.ToString(e["key"]) != Fingerprint(input, files)) return false;
            when = Convert.ToString(e["when"]);
            return true;
        }

        /// <summary>Records a successful step (call after the files are written).</summary>
        public void Record(string step, string input, IEnumerable<string> files)
        {
            entries[step] = new Dictionary<string, object> { { "key", Fingerprint(input, files) }, { "when", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) } };
            Save();
        }

        public void Forget(string step) { if (entries.Remove(step)) Save(); }

        /// <summary>Forgets every step whose name starts with prefix (e.g. after a failed run).</summary>
        public void ForgetAll(string prefix)
        {
            var keys = entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var k in keys) entries.Remove(k);
            if (keys.Count > 0) Save();
        }

        void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(entries), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Paths of pictures in GraCS.</summary>
        public static List<string> Pictures(IEnumerable<string> names) { return names.Select(n => Path.Combine(Backend.Settings.GracsDir, n)).ToList(); }
    }
}