using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CliAnything.WinCC.Modules.GraphicLists
{
    /// <summary>Settings from config.json.</summary>
    public sealed class ImportConfig
    {
        public string SourceRoot;
        public string ProjectDir;
        public string Dsn;
        public string SqlInstance = @".\WINCC";
        public string GracsSubdir = "";
        public string ListPrefix = "";
        public List<string> ExcludeFolders = new List<string>();
        public List<string> StateOrder = new List<string>();
        /// <summary>Source folder name -> ASCII key used for list and file names.</summary>
        public Dictionary<string, string> Folders = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Explicit lists: key -> ordered file names relative to FileListRoot; index = position.</summary>
        public string FileListRoot;
        public Dictionary<string, List<string>> FileLists = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        public string GracsDir { get { return Path.Combine(ProjectDir, "GraCS"); } }

        public static ImportConfig Load(string path)
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            var c = new ImportConfig();
            // paths: {data} {project} {gracs} {tool} placeholders; relative = relative to <project>\.wincc
            var s = CliAnything.WinCC.Utils.Backend.Settings;
            c.SourceRoot = CliAnything.WinCC.Utils.Backend.DataPath(Text(root, "sourceRoot", true));
            c.ProjectDir = (Text(root, "projectDir", false) ?? s.ProjectDir).TrimEnd('\\');
            c.Dsn = Text(root, "dsn", false) ?? s.Dsn;
            c.SqlInstance = Text(root, "sqlInstance", false) ?? s.SqlInstance;
            c.GracsSubdir = (Text(root, "gracsSubdir", false) ?? "").Trim('\\', '/');
            c.ListPrefix = Text(root, "listPrefix", false) ?? "";
            c.ExcludeFolders = Strings(root, "excludeFolders");
            c.StateOrder = Strings(root, "stateOrder");
            object folders;
            if (root.TryGetValue("folders", out folders) && folders is IDictionary<string, object>)
                foreach (var kv in (IDictionary<string, object>)folders)
                    c.Folders[kv.Key] = Convert.ToString(kv.Value);
            c.FileListRoot = Text(root, "fileListRoot", false) == null ? null : CliAnything.WinCC.Utils.Backend.DataPath(Text(root, "fileListRoot", false));
            object fileLists;
            if (root.TryGetValue("fileLists", out fileLists) && fileLists is Dictionary<string, object>)
            {
                var fl = (Dictionary<string, object>)fileLists;
                foreach (var kv in fl) c.FileLists[kv.Key] = Strings(fl, kv.Key).Select(CliAnything.WinCC.Utils.Backend.Expand).ToList();   // relative entries stay relative to fileListRoot
            }
            return c;
        }

        static string Text(Dictionary<string, object> d, string key, bool required)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null && Convert.ToString(v).Length > 0) return Convert.ToString(v);
            if (required) throw new InvalidDataException("config.json: missing \"" + key + "\"");
            return null;
        }

        static List<string> Strings(Dictionary<string, object> d, string key)
        {
            var list = new List<string>();
            object v;
            if (d.TryGetValue(key, out v) && v is IEnumerable && !(v is string))
                foreach (object o in (IEnumerable)v) list.Add(Convert.ToString(o));
            return list;
        }
    }

    /// <summary>One image of a graphic list.</summary>
    public sealed class FramePlan
    {
        public int Index;            // Index tag value that shows this image
        public string SourcePath;    // absolute source PNG
        public string FileName;      // file name in GraCS
        public string RelativePath;  // path relative to GraCS, stored in the text library
        public string TargetPath;    // absolute destination path
        public int Width, Height;
        public string Sha256;
        public bool TargetExists;    // identical file already present in GraCS
        public bool Replaces;        // update mode: GraCS has an older picture under this name
    }

    /// <summary>One graphic list built from one source folder.</summary>
    public sealed class ListPlan
    {
        public string Folder;
        public string Key;
        public string ListName;
        public string Ordering;      // numeric | state | name
        public List<FramePlan> Frames = new List<FramePlan>();

        public int DefaultIndex
        {
            get { int m = int.MaxValue; foreach (var f in Frames) m = Math.Min(m, f.Index); return m; }
        }
    }

    /// <summary>Errors block apply; warnings are only reported.</summary>
    public sealed class Issues
    {
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public void Error(string s) { Errors.Add(s); }
        public void Warn(string s) { Warnings.Add(s); }
        public void Print()
        {
            foreach (var w in Warnings) Console.WriteLine("  WARN  " + w);
            foreach (var e in Errors) Console.WriteLine("  ERROR " + e);
        }
    }
}
