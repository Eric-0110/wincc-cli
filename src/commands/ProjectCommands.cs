using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    public static class ProjectCommands
    {
        public static void Register(Registry r)
        {
            r.Group("project", "WinCC project: status, open in WinCC Explorer");
            r.Add(new Command { Group = "project", Name = "status", Summary = "Explorer / activation / Designer / Runtime state, languages, counts (read-only, cheap)", Run = Status });
            r.Add(new Command { Group = "project", Name = "vba-check", Options = "hang=",
                Summary = "Check the VBA helper that runs inside the Graphics Designer (round trip time, state). --hang <s> keeps the macro busy that long to test the watchdog, which resets it after WINCC_CLI_VBA_TIMEOUT s (default 60)", Run = VbaCheck });
            r.Add(new Command { Group = "project", Name = "restart-designer", Options = "force", Mutating = true, Summary = "Close the Graphics Designer (refuses with unsaved pictures unless --force, which discards them); needed after new GraCS folders / graphic lists", Run = RestartDesigner });
            r.Add(new Command { Group = "project", Name = "close", Options = "timeout=,force", Mutating = true,
                Summary = "Close WinCC completely like bin\\Reset_WinCC.vbs (CCCleaner -terminate): Runtime, Designer, Explorer; refuses with unsaved pictures", Run = Close });
            r.Add(new Command { Group = "project", Name = "open", Summary = "Open the project in WinCC Explorer (no Runtime activation) and wait", Options = "timeout=", Run = Open });
            r.Add(new Command { Group = "project", Name = "create", Usage = "<folder>", Options = "name=,screen=,picture=,open,templates,close-current,timeout=", Mutating = true,
                Summary = "Create a new empty single-user project in <folder> (name = --name, default the folder name), set up its .wincc\\ data (--screen WxH, default 1920x1080; --templates). --open opens it in WinCC Explorer, --picture <name> also creates the first picture (opens the project)", Run = Create });            r.Add(new Command { Group = "project", Name = "init", Options = "screen=,start=,templates,force", Mutating = true,
                Summary = "Set up <project>\\.wincc\\ for this CLI: project.json (screen size from --screen WxH, --start <picture>, or the running Runtime), configs\\ (--templates: copy the template configs), assets\\, .gitignore, AGENTS.md", Run = Init });
        }

        static int VbaCheck(Args a, Dictionary<string, object> data)
        {
            var app = Backend.Designer();
            int hang = a.Int("hang", 0);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var lines = VbaHost.Run(app, hang > 0 ? new[] { "op=sleep", "props=" + hang } : new[] { "op=ping" });
            data["milliseconds"] = sw.ElapsedMilliseconds;
            data["helper"] = VbaHost.Status();
            if (lines == null) { data["result"] = "not available: " + (VbaHost.LastError ?? "disabled"); return 1; }
            data["result"] = "ok";
            return 0;
        }

        static int Create(Args a, Dictionary<string, object> data)
        {
            string folder = Path.GetFullPath(Environment.ExpandEnvironmentVariables(a.Need(0, "folder").Trim('"'))).TrimEnd('\\');
            string name = a.Opt("name") ?? Path.GetFileName(folder);
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$"))
                throw new CliException("project name '" + name + "': use letters, digits and _ only, not starting with a digit (pass --name, the default is the folder name)");
            string screen = a.Opt("screen", "1920x1080").ToLowerInvariant();
            int w, h; var sp = screen.Split('x');
            if (sp.Length != 2 || !int.TryParse(sp[0], out w) || !int.TryParse(sp[1], out h) || w < 100 || h < 100) throw new CliException("--screen needs WxH, e.g. 1920x1080");
            string mcp = Path.Combine(folder, name + ".mcp");
            data["project"] = mcp;
            if (File.Exists(mcp)) throw new CliException("project already exists: " + mcp);
            if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length > 0) throw new CliException("folder is not empty: " + folder + " (a new project needs an empty folder)");
            string picture = a.Opt("picture");
            if (picture != null)
            {
                if (picture.IndexOfAny(new[] { '\\', '/', ':' }) >= 0) throw new CliException("--picture takes a picture name, not a path");
                if (!picture.EndsWith(".pdl", StringComparison.OrdinalIgnoreCase)) picture += ".Pdl";
            }
            bool open = a.Flag("open") || picture != null;
            var exp = Backend.Explorer();
            if (exp != null)
            {
                data["open_project"] = exp.MainWindowTitle;
                if (!a.Flag("close-current"))
                    throw new CliException("WinCC Explorer has a project open (" + exp.MainWindowTitle + "): WinCC holds one project at a time. Run 'project close' first, or add --close-current");
            }
            if (Program.DryRun)
            {
                data["would_create"] = mcp; data["screen"] = w + "x" + h; data["would_open"] = open;
                if (picture != null) data["would_create_picture"] = picture;
                if (exp != null) data["would_close"] = exp.MainWindowTitle;
                return 0;
            }
            int timeout = a.Int("timeout", 240);
            if (exp != null)
            {
                RuntimeCommands.EnsureNothingUnsaved(false);
                data["closed_before"] = WinccControl.CloseGracefully(timeout).Cast<object>().ToList();
            }
            Directory.CreateDirectory(folder);
            WinccControl.CreateProject(mcp, Math.Min(timeout, 180));
            data["created"] = true;
            Backend.ProjectArg = mcp;
            if (open)
            {
                data["opened"] = Backend.OpenProject(timeout);
                if (picture != null) { PictureEditCommands.CreatePicture(picture, w, h); data["picture"] = picture; data["start_picture"] = ProjectSetupCommands.SetStartPicture(picture); }
            }
            var initOpts = new List<string> { picture != null ? "--start" : "--screen", picture ?? (w + "x" + h) };
            if (a.Flag("templates")) initOpts.Add("--templates");
            var initData = new Dictionary<string, object>();
            Init(Args.Parse(initOpts, "screen=,start=,templates,force"), initData);
            foreach (string k in new[] { "data_dir", "screen", "templates_copied" }) if (initData.ContainsKey(k)) data[k] = initData[k];
            data["result"] = "created " + mcp + (open ? " (open in WinCC Explorer)" : "; open it with: project open --project \"" + folder + "\"");
            return 0;
        }
        static int Init(Args a, Dictionary<string, object> data)
        {
            ProjectSettings s = Backend.Settings;
            data["project"] = s.Mcp; data["found_by"] = s.How; data["data_dir"] = s.DataDir;
            string json = Path.Combine(s.DataDir, "project.json");
            bool exists = File.Exists(json);
            var d = new Dictionary<string, object>(s.Json);
            // screen size of the start picture: --screen, else --start <picture> (Graphics Designer), else the picture the Runtime shows, else keep / 1920x1080
            int w = 0, h = 0;
            if (a.Opt("screen") != null)
            {
                var p = a.Opt("screen").ToLowerInvariant().Split('x');
                if (p.Length != 2 || !int.TryParse(p[0], out w) || !int.TryParse(p[1], out h)) throw new CliException("--screen needs WxH, e.g. 1920x1080");
                data["screen_from"] = "--screen";
            }
            else
            {
                string start = a.Opt("start");
                if (start == null && Backend.Running("PdlRt"))
                {
                    try
                    {
                        object rt = Activator.CreateInstance(Type.GetTypeFromProgID("CCHMIRuntime.HMIRuntime", true));
                        start = Convert.ToString(rt.GetType().InvokeMember("BaseScreenName", System.Reflection.BindingFlags.GetProperty, null, rt, null));
                        data["screen_from"] = "Runtime start picture " + start;
                    }
                    catch (Exception) { start = null; }
                }
                else if (start != null) data["screen_from"] = "--start " + start;
                if (!string.IsNullOrEmpty(start))
                {
                    if (!start.EndsWith(".pdl", StringComparison.OrdinalIgnoreCase)) start += ".Pdl";
                    var app = Backend.Designer();
                    bool here; var doc = Backend.Open(app, start, false, out here);
                    try { w = Convert.ToInt32(doc.Properties["Width"].value); h = Convert.ToInt32(doc.Properties["Height"].value); }
                    finally { if (here) doc.Close(); }
                    d["startPicture"] = start;
                }
            }
            if (w > 0 && h > 0) d["screen"] = new object[] { w, h };
            else if (!d.ContainsKey("screen")) { d["screen"] = new object[] { 1920, 1080 }; data["screen_from"] = "default (pass --screen WxH or --start <picture> to set it)"; }
            d["winccVersion"] = Backend.WinccVersion() ?? "";
            data["screen"] = d["screen"];
            if (Program.DryRun) { data["would_write"] = json; return 0; }
            foreach (string sub in new[] { "", "configs", "assets", "backups", "work" }) Directory.CreateDirectory(Path.Combine(s.DataDir, sub));
            File.WriteAllText(json, Pretty(d), new System.Text.UTF8Encoding(false));
            string ign = Path.Combine(s.DataDir, ".gitignore");
            if (!File.Exists(ign)) File.WriteAllText(ign, "# CLI output: backups of pictures and scratch files\r\nbackups/\r\nwork/\r\n", new System.Text.UTF8Encoding(false));
            string notes = Path.Combine(s.DataDir, "AGENTS.md");
            if (!File.Exists(notes))
                File.WriteAllText(notes, "# " + s.Name + " - project notes for cli-anything-wincc\r\n\r\nGeneral use: AGENTS.md in the CLI folder. Here: what is special about this project\r\n(stations, pictures, tag conventions, which configs exist, what was done when).\r\n\r\n- configs\\\\: module configs (button, popup, nav, iofields, graphiclists, ...)\r\n- assets\\\\: images the configs refer to (relative paths in configs are relative to this folder)\r\n", new System.Text.UTF8Encoding(true));
            var copied = new List<object>();
            if (a.Flag("templates"))
            {
                string tdir = Path.Combine(Program.Root, @"templates\configs");
                if (!Directory.Exists(tdir)) throw new CliException("no templates in " + tdir);
                foreach (string t in Directory.GetFiles(tdir, "*.json"))
                {
                    string to = Path.Combine(s.ConfigsDir, Path.GetFileName(t));
                    if (File.Exists(to) && !a.Flag("force")) continue;
                    File.Copy(t, to, true); copied.Add(Path.GetFileName(t));
                }
            }
            data["templates_copied"] = copied;
            data["result"] = (exists ? "updated " : "created ") + json;
            return 0;
        }

        /// <summary>Small JSON writer with indentation (JavaScriptSerializer writes one line).</summary>
        static string Pretty(Dictionary<string, object> d)
        {
            var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
            var lines = d.Select(kv => "  " + ser.Serialize(kv.Key) + ": " + ser.Serialize(kv.Value));
            return "{\r\n" + string.Join(",\r\n", lines) + "\r\n}\r\n";
        }

        static int Status(Args a, Dictionary<string, object> data)
        {
            ProjectSettings s = Backend.Settings;
            data["mcp"] = s.Mcp;
            data["found_by"] = s.How;
            data["data_dir"] = s.DataDir + (Directory.Exists(s.DataDir) ? "" : " (missing: run 'project init')");
            data["configs"] = Directory.Exists(s.ConfigsDir) ? Directory.GetFiles(s.ConfigsDir, "*.json").Select(f => (object)Path.GetFileName(f)).ToList() : new List<object>();
            data["screen"] = s.ScreenW + "x" + s.ScreenH;
            data["wincc"] = (Backend.WinccVersion() ?? "?") + " " + s.WinccBin;
            try { data["dsn"] = s.Dsn; } catch (CliException ex) { data["dsn"] = "unknown: " + ex.Message; }
            data["gracs"] = s.GracsDir;
            var exp = Backend.Explorer();
            string title = exp == null ? "" : exp.MainWindowTitle;
            data["explorer_running"] = exp != null;
            data["explorer_title"] = title;
            data["project_open"] = exp != null && title.IndexOf(Path.GetFileNameWithoutExtension(s.Mcp), StringComparison.OrdinalIgnoreCase) >= 0;
            data["activated"] = title.Contains("激活") || title.IndexOf("activated", StringComparison.OrdinalIgnoreCase) >= 0;
            data["graphics_runtime_running"] = Backend.Running("PdlRt");
            data["designer_running"] = Backend.Running("Grafexe");
            data["pictures"] = Directory.Exists(s.GracsDir) ? Directory.GetFiles(s.GracsDir, "*.pdl").Length : 0;
            data["vba_helper"] = VbaHost.Status();
            try
            {
                data["languages"] = Backend.Query("SELECT LANGUAGEID FROM TXTLanguages ORDER BY LANGUAGEORDER").Select(x => x["LANGUAGEID"]).ToList();
                data["graphic_lists"] = Backend.Query("SELECT COUNT(*) AS n FROM ResourceList")[0]["n"];
                data["user_tags"] = Backend.Query("SELECT COUNT(*) AS n FROM MCPTVARIABLEDESC WHERE VARIABLENAME NOT LIKE '@%'")[0]["n"];
                data["database"] = "ok";
            }
            catch (Exception ex) { data["database"] = "error: " + ex.Message; }
            return 0;
        }

        /// <summary>
        /// A running Graphics Designer caches GraCS folders and graphic lists: images imported after it started show as broken.
        /// Automation has no Quit; close the main window, then end the windowless leftover process.
        /// </summary>
        static int RestartDesigner(Args a, Dictionary<string, object> data)
        {
            var procs = System.Diagnostics.Process.GetProcessesByName("Grafexe");
            data["was_running"] = procs.Length > 0;
            if (procs.Length == 0) { data["result"] = "not running (starts on next picture command)"; return 0; }
            var app = (GRAFEXELib.Application)Activator.CreateInstance(Type.GetTypeFromProgID("Grafexe.Application", true));
            var open = new List<object>();
            var dirty = new List<string>();
            foreach (GRAFEXELib.Document d in app.Documents)
            {
                open.Add(d.Name + (d.Modified ? " (unsaved)" : ""));
                if (d.Modified && !d.Name.EndsWith(".PDT", StringComparison.OrdinalIgnoreCase)) dirty.Add(d.Name);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(d);
            }
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(app);
            data["documents"] = open;
            if (dirty.Count > 0 && !a.Flag("force")) throw new CliException("unsaved pictures in the Graphics Designer: " + string.Join(", ", dirty) + " (save or close them first, or add --force to discard them)");
            if (dirty.Count > 0) data["discarded"] = dirty.Cast<object>().ToList();
            if (Program.DryRun) { data["result"] = "would close the Graphics Designer"; return 0; }
            data["ended"] = WinccControl.QuitDesigner(20, a.Flag("force"));   // windowless (COM-started) Designer: ended at once; with a window: close request
            data["result"] = System.Diagnostics.Process.GetProcessesByName("Grafexe").Length == 0 ? "closed (starts again on next picture command)" : "still running";
            return System.Diagnostics.Process.GetProcessesByName("Grafexe").Length == 0 ? 0 : 1;
        }
        static int Close(Args a, Dictionary<string, object> data)
        {
            if (Program.DryRun)
            {
                List<string> dirty = WinccControl.DesignerUnsaved(15);
                data["unsaved_pictures"] = dirty == null ? (object)"Designer does not answer" : dirty.Cast<object>().ToList();
                data["result"] = "would run CCCleaner -terminate";
                return 0;
            }
            RuntimeCommands.EnsureNothingUnsaved(a.Flag("force"));
            try { data["closed"] = WinccControl.Terminate(a.Int("timeout", 120)).Cast<object>().ToList(); data["method"] = "CCCleaner -terminate"; }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode != 740) throw;   // ERROR_ELEVATION_REQUIRED: CCCleaner wants administrator rights
                data["closed"] = WinccControl.CloseGracefully(a.Int("timeout", 120)).Cast<object>().ToList();
                data["method"] = "graceful (deactivate, close Designer and Explorer); CCCleaner needs administrator rights";
            }
            data["result"] = "WinCC closed; reopen with 'project open' (an activated project re-activates by itself)";
            return 0;
        }
        static int Open(Args a, Dictionary<string, object> data)
        {
            if (Program.DryRun) { data["would_open"] = Backend.Settings.Mcp; return 0; }
            data["result"] = Backend.OpenProject(a.Int("timeout", 240));
            return 0;
        }
    }
}
