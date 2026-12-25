using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CliAnything.WinCC.Cli;
using GRAFEXELib;

namespace CliAnything.WinCC.Utils
{
    /// <summary>
    /// One WinCC project and its CLI data. The CLI itself holds no project data: everything project-specific lives in
    /// &lt;project folder&gt;\.wincc\ (project.json, configs\, assets\, backups\, work\), so one installed CLI serves every project.
    /// </summary>
    public sealed class ProjectSettings
    {
        public string Mcp, SqlInstance = @".\WINCC", WinccBin, Figma2Pdl, BackupDir, WorkDir, DataDir, How;
        public int ScreenW = 1920, ScreenH = 1080;
        public Dictionary<string, object> Json = new Dictionary<string, object>();
        string dsn;
        public string Name { get { return Path.GetFileNameWithoutExtension(Mcp); } }
        public string ProjectDir { get { return Path.GetDirectoryName(Mcp); } }
        public string GracsDir { get { return Path.Combine(ProjectDir, "GraCS"); } }
        public string ConfigsDir { get { return Path.Combine(DataDir, "configs"); } }
        /// <summary>Configuration database: project.json "dsn", else the SQL database whose data file is &lt;project&gt;\&lt;name&gt;.mdf (attached while the project is open).</summary>
        public string Dsn
        {
            get
            {
                if (dsn != null) return dsn;
                string mdf = Path.Combine(ProjectDir, Name + ".mdf");
                try
                {
                    var b = new SqlConnectionStringBuilder { DataSource = SqlInstance, InitialCatalog = "master", IntegratedSecurity = true, ConnectTimeout = 5 };
                    using (var cn = new SqlConnection(b.ConnectionString))
                    using (var cmd = cn.CreateCommand())
                    {
                        cn.Open();
                        cmd.CommandText = "select d.name from sys.databases d join sys.master_files f on f.database_id = d.database_id and f.type = 0 where f.physical_name = @p0";
                        cmd.Parameters.AddWithValue("@p0", mdf);
                        object v = cmd.ExecuteScalar();
                        if (v != null) return dsn = Convert.ToString(v);
                    }
                }
                catch (SqlException ex) { throw new CliException("cannot find the configuration database of " + Mcp + " on " + SqlInstance + ": " + ex.Message + " (open the project in WinCC Explorer, or set \"dsn\" in " + Path.Combine(DataDir, "project.json") + ")"); }
                throw new CliException("no SQL database uses " + mdf + " on " + SqlInstance + ": open the project in WinCC Explorer (it attaches the database), or set \"dsn\" in " + Path.Combine(DataDir, "project.json"));
            }
            set { dsn = value; }
        }
    }

    /// <summary>The real WinCC is the backend: WinCC Explorer (project), Graphics Designer (pictures), configuration DB (read-only SQL).</summary>
    public static class Backend
    {
        public const string DataFolder = ".wincc";
        static ProjectSettings settings;

        /// <summary>--project / WINCC_PROJECT value (a project folder, its .mcp file, or its .wincc folder).</summary>
        public static string ProjectArg;

        /// <summary>
        /// The project to work on: --project, else WINCC_PROJECT, else the current folder (or a parent) holding a .mcp or .wincc\,
        /// else the project open in WinCC Explorer. Its data folder &lt;project&gt;\.wincc\ is created on first use.
        /// </summary>
        public static ProjectSettings Settings
        {
            get
            {
                if (settings != null) return settings;
                string how = null, mcp = null;
                string arg = ProjectArg ?? Environment.GetEnvironmentVariable("WINCC_PROJECT");
                if (!string.IsNullOrEmpty(arg))
                {
                    mcp = McpOf(arg);
                    if (mcp == null) throw new CliException("no WinCC project (.mcp) at " + arg);
                    how = ProjectArg != null ? "--project" : "WINCC_PROJECT";
                }
                if (mcp == null) { mcp = FromFolder(Environment.CurrentDirectory); if (mcp != null) how = "current folder"; }
                if (mcp == null) { mcp = FromExplorer(); if (mcp != null) how = "open in WinCC Explorer"; }
                if (mcp == null)
                    throw new CliException("which WinCC project? Pass --project <project folder | .mcp>, set WINCC_PROJECT, run inside the project folder, or open the project in WinCC Explorer");
                settings = Load(mcp);
                settings.How = how;
                return settings;
            }
        }

        static ProjectSettings Load(string mcp)
        {
            var s = new ProjectSettings { Mcp = Path.GetFullPath(mcp) };
            s.DataDir = Path.Combine(s.ProjectDir, DataFolder);
            string json = Path.Combine(s.DataDir, "project.json");
            if (File.Exists(json))
            {
                try { s.Json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(json)) ?? s.Json; }
                catch (ArgumentException ex) { throw new CliException(json + ": " + ex.Message); }
            }
            Func<string, string> str = k => s.Json.ContainsKey(k) && s.Json[k] != null ? Convert.ToString(s.Json[k]) : null;
            Func<string, string> abs = p => Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(s.DataDir, p));
            if (str("dsn") != null) s.Dsn = str("dsn");
            s.SqlInstance = str("sqlInstance") ?? s.SqlInstance;
            s.WinccBin = str("winccBin") ?? WinccInstallBin();
            s.Figma2Pdl = str("figma2pdl") != null ? Expand(str("figma2pdl"), s) : Path.Combine(Program.Root, "figma2pdl");
            s.BackupDir = abs(str("backupDir") ?? "backups");
            s.WorkDir = abs(str("workDir") ?? "work");
            object scr;
            if (s.Json.TryGetValue("screen", out scr) && scr is System.Collections.IList && ((System.Collections.IList)scr).Count == 2)
            {
                s.ScreenW = Convert.ToInt32(((System.Collections.IList)scr)[0]); s.ScreenH = Convert.ToInt32(((System.Collections.IList)scr)[1]);
            }
            return s;
        }

        /// <summary>A .mcp file, a project folder (one .mcp in it), or a .wincc folder -> the .mcp; null if none.</summary>
        public static string McpOf(string path)
        {
            path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim('"')));
            if (File.Exists(path)) return path.EndsWith(".mcp", StringComparison.OrdinalIgnoreCase) ? path : null;
            if (!Directory.Exists(path)) return null;
            if (string.Equals(Path.GetFileName(path.TrimEnd('\\')), DataFolder, StringComparison.OrdinalIgnoreCase)) path = Path.GetDirectoryName(path.TrimEnd('\\'));
            var mcps = Directory.GetFiles(path, "*.mcp");
            if (mcps.Length == 1) return mcps[0];
            if (mcps.Length > 1) throw new CliException(path + " holds several .mcp files: pass the .mcp file");
            return null;
        }

        static string FromFolder(string dir)
        {
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
            {
                string m = null;
                try { m = McpOf(d.FullName); } catch (CliException) { }
                if (m != null) return m;
            }
            return null;
        }

        /// <summary>WinCC Explorer shows the open project in its title: "WinCC ... - C:\...\Name.mcp [ ... ]".</summary>
        static string FromExplorer()
        {
            Process p = Explorer();
            if (p == null) return null;
            var m = System.Text.RegularExpressions.Regex.Match(p.MainWindowTitle ?? "", @"([A-Za-z]:\\[^\[\]]*?\.mcp)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success && File.Exists(m.Groups[1].Value.Trim()) && !string.Equals(Environment.GetEnvironmentVariable("WINCC_CLI_DETECT"), "manager", StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value.Trim();
            // the title can be empty, shortened or in another form (UNC path, other language): ask the project manager, which knows the project
            return WinccControl.ManagerProjectPath(10);
        }

        /// <summary>The Graphics Designer process died or the connection to it broke (RPC_S_CALL_FAILED, RPC_E_SERVERFAULT, RPC_E_DISCONNECTED, RPC_S_SERVER_UNAVAILABLE).</summary>
        public static bool IsDesignerGone(Exception ex)
        {
            var c = ex as System.Runtime.InteropServices.COMException;
            if (c == null) return false;
            uint hr = (uint)c.ErrorCode;
            return hr == 0x800706BEu || hr == 0x80010105u || hr == 0x80010108u || hr == 0x800706BAu || hr == 0x80080005u;   // the last one: a new Designer cannot start while the old one is still being torn down
        }

        /// <summary>WinCC install folder from the registry (HKLM\SOFTWARE\WOW6432Node\Siemens\WinCC\Setup Inst_Path) + \bin.</summary>
        public static string WinccInstallBin()
        {
            foreach (string key in new[] { @"SOFTWARE\WOW6432Node\Siemens\WinCC\Setup", @"SOFTWARE\Siemens\WinCC\Setup" })
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key))
                {
                    string v = k == null ? null : k.GetValue("Inst_Path") as string;
                    if (v != null && Directory.Exists(Path.Combine(v, "bin")) && File.Exists(Path.Combine(v, @"bin\WinCCExplorer.exe"))) return Path.Combine(v, "bin");
                }
            }
            return @"C:\Program Files (x86)\Siemens\WinCC\bin";
        }

        public static string WinccVersion()
        {
            using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Siemens\WinCC\Setup"))
                return k == null ? null : k.GetValue("Version") as string;
        }

        /// <summary>
        /// Placeholders in config paths: {data} = &lt;project&gt;\.wincc, {project} = project folder, {gracs} = GraCS, {tool} = the CLI folder.
        /// Relative paths in configs are relative to {data}.
        /// </summary>
        public static string Expand(string path) { return Expand(path, Settings); }

        static string Expand(string path, ProjectSettings s)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('{') < 0) return path;
            Func<string, string, string, string> rep = (x, k, v) => System.Text.RegularExpressions.Regex.Replace(x, System.Text.RegularExpressions.Regex.Escape(k), v.Replace("$", "$$"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            path = rep(path, "{data}", s.DataDir); path = rep(path, "{project}", s.ProjectDir); path = rep(path, "{gracs}", s.GracsDir); path = rep(path, "{tool}", Program.Root);
            return path;
        }

        /// <summary>A config path: {placeholders} expanded, relative paths taken from the project data folder.</summary>
        public static string DataPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            path = Expand(path);
            return Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(Settings.DataDir, path));
        }

        /// <summary>
        /// --config value of any module: relative to &lt;project&gt;\.wincc\ (e.g. configs\button-b.json, placeholders allowed); when that file does
        /// not exist, a path relative to configs\ is accepted too (e.g. button-b.json).
        /// </summary>
        public static string ConfigOption(string opt)
        {
            string p = DataPath(opt);
            if (File.Exists(p) || Path.IsPathRooted(Expand(opt))) return p;
            string q = Path.GetFullPath(Path.Combine(Settings.ConfigsDir, Expand(opt)));
            return File.Exists(q) ? q : p;
        }

        /// <summary>Module config: --config override, else &lt;project&gt;\.wincc\configs\&lt;module&gt;.json.</summary>
        public static string ConfigPath(string module, Args a)
        {
            string p = a.Opt("config") != null ? ConfigOption(a.Opt("config")) : Path.Combine(Settings.ConfigsDir, module + ".json");
            if (!File.Exists(p)) throw new CliException("config not found: " + p + (a.Opt("config") == null ? " (create it, or copy templates\\configs\\" + module + ".json from the CLI; 'project init' sets up .wincc)" : ""));
            return p;
        }
        public static string BackupDir(string module)
        {
            string d = Path.Combine(Settings.BackupDir, module);
            Directory.CreateDirectory(d);
            return d;
        }

        public static Process Explorer()
        {
            return Process.GetProcesses().FirstOrDefault(p => p.ProcessName.Equals("WinCCExplorer", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("WINCCE", StringComparison.OrdinalIgnoreCase));
        }

        public static bool Running(string name) { return Process.GetProcessesByName(name).Length > 0; }

        /// <summary>Fails fast (instead of the 50 s COM timeout) when WinCC Explorer does not have the project open.</summary>
        public static void RequireExplorer()
        {
            Process p = Explorer();
            string file = Path.GetFileNameWithoutExtension(Settings.Mcp);
            if (p == null) throw new CliException("WinCC Explorer is not running. Run: cli-anything-wincc project open");
            if (p.MainWindowTitle.Length > 0 && p.MainWindowTitle.IndexOf(file, StringComparison.OrdinalIgnoreCase) < 0)
                throw new CliException("WinCC Explorer shows '" + p.MainWindowTitle + "', expected project " + Settings.Mcp);
        }

        /// <summary>Starts WinCC Explorer with the project (no Runtime activation) and waits for it.</summary>
        public static string OpenProject(int timeoutSeconds)
        {
            Process p = Explorer();
            if (p != null) { RequireExplorer(); return "already open: " + p.MainWindowTitle; }
            if (!File.Exists(Settings.Mcp)) throw new CliException("project file not found: " + Settings.Mcp);
            try { if (WinccControl.ReleaseStaleProject()) Console.WriteLine("released a project the project manager still held without WinCC Explorer"); } catch (CliException ex) { Console.WriteLine("note: " + ex.Message); }
            Process.Start(Path.Combine(Settings.WinccBin, "WinCCExplorer.exe"), "\"" + Settings.Mcp + "\"");
            string file = Path.GetFileNameWithoutExtension(Settings.Mcp);
            DateTime end = DateTime.Now.AddSeconds(timeoutSeconds);
            while (DateTime.Now < end)
            {
                Thread.Sleep(3000);
                p = Explorer();
                if (p != null) { p.Refresh(); if (p.MainWindowTitle.IndexOf(file, StringComparison.OrdinalIgnoreCase) >= 0) { Thread.Sleep(5000); return "opened: " + p.MainWindowTitle; } }
            }
            throw new CliException("WinCC Explorer did not open " + Settings.Mcp + " within " + timeoutSeconds + " s");
        }

        public static Application Designer()
        {
            if (IntPtr.Size != 4) throw new CliException("must run as a 32-bit process");
            using (Prof.Scope("designer: require explorer")) RequireExplorer();
            Application app;
            using (Prof.Scope("designer: connect (CreateInstance)")) app = (Application)Activator.CreateInstance(Type.GetTypeFromProgID("Grafexe.Application", true));
            if (!app.IsConnectedToProject) throw new CliException("Graphics Designer is not connected to a project");
            if (!string.Equals(Path.GetFullPath(app.ProjectName), Path.GetFullPath(Settings.Mcp), StringComparison.OrdinalIgnoreCase))
                throw new CliException("Graphics Designer project is " + app.ProjectName + ", expected " + Settings.Mcp);
            return app;
        }

        /// <summary>Returns the open document or opens it (visible when it will be modified: invisible documents reject AddHMIObject).</summary>
        public static Document Open(Application app, string picture, bool forWrite, out bool openedHere)
        {
            foreach (Document d in app.Documents)
                if (string.Equals(d.Name, picture, StringComparison.OrdinalIgnoreCase)) { openedHere = false; return d; }
            string path = Path.Combine(Settings.GracsDir, picture);
            if (!File.Exists(path)) throw new CliException("picture not found: " + path);
            openedHere = true;
            using (Prof.Scope("designer: open picture " + (forWrite ? "(visible)" : "(invisible)")))
                return app.Documents.Open(path, forWrite ? HMIOpenDocumentType.hmiOpenDocumentTypeVisible : HMIOpenDocumentType.hmiOpenDocumentTypeInvisible);
        }

        /// <summary>Read-only query on the configuration database.</summary>
        public static List<Dictionary<string, object>> Query(string sql, params object[] args)
        {
            var rows = new List<Dictionary<string, object>>();
            var b = new SqlConnectionStringBuilder { DataSource = Settings.SqlInstance, InitialCatalog = Settings.Dsn, IntegratedSecurity = true, ConnectTimeout = 5 };
            using (var cn = new SqlConnection(b.ConnectionString))
            using (var cmd = cn.CreateCommand())
            {
                cn.Open();
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("@p" + i, args[i]);
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        var row = new Dictionary<string, object>();
                        for (int i = 0; i < r.FieldCount; i++) { object v = r.GetValue(i); row[r.GetName(i)] = v is DBNull ? null : (v is string ? ((string)v).Trim() : v); }
                        rows.Add(row);
                    }
            }
            return rows;
        }
    }
}
