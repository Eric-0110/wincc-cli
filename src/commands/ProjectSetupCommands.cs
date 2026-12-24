using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CCTEXTASOLib;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Runtime start picture and window options (GraCS.ini), project languages (text ASO).</summary>
    public static class ProjectSetupCommands
    {
        static readonly string[] WindowKeys = { "Caption", "Border", "MaximizeBox", "MinimizeBox", "FullScreen", "Scrolling", "StatusBar", "FitPictureToView", "NoAltF4",
            "DisableResizing", "DisableMoving", "DisableMinimizing", "DisableMaximizing", "DisableClosing", "DisableDecluttering", "DisableAdvancedZooming", "KeyUp", "KeyDown", "KeyLeft", "KeyRight" };

        // Windows charset + a font that has the glyphs, for the languages that come up most
        static readonly Dictionary<int, string[]> Fonts = new Dictionary<int, string[]>
        {
            { 1033, new[] { "Arial", "0" } }, { 2052, new[] { "SimSun", "134" } }, { 1028, new[] { "PMingLiU", "136" } }, { 1041, new[] { "MS Gothic", "128" } },
            { 1042, new[] { "Gulim", "129" } }, { 1049, new[] { "Arial", "204" } }, { 1031, new[] { "Arial", "0" } }, { 1036, new[] { "Arial", "0" } }, { 1034, new[] { "Arial", "0" } },
            { 3082, new[] { "Arial", "0" } }, { 1040, new[] { "Arial", "0" } }, { 1046, new[] { "Arial", "0" } }, { 1055, new[] { "Arial", "162" } }, { 1054, new[] { "Tahoma", "222" } },
        };

        public static void Register(Registry r)
        {
            r.Add(new Command { Group = "project", Name = "start-picture", Usage = "[<picture.Pdl>]", Mutating = true,
                Summary = "Runtime start picture (GraCS.ini [General] BasePicture): show it, or set it (the picture must exist in GraCS)", Run = StartPicture });
            r.Add(new Command { Group = "project", Name = "window", Options = "set=", Mutating = true,
                Summary = "Runtime window options (GraCS.ini [MainWindow]): list them, or --set Caption=0,FullScreen=1 (keys: " + string.Join(" ", WindowKeys.Take(8)) + " ...)", Run = Window });
            r.Add(new Command { Group = "project", Name = "startup", Usage = "[<application> on|off]", Options = "reopen", Mutating = true,
                Summary = "Runtime start list (computer properties > Startup): list the applications, or switch one on / off (graphics, text, script = Global Script, alarm = Alarm Logging, taglog = Tag Logging, userarchive, report, or the exe name). WinCC reads it when the project is opened: --reopen closes and reopens the project", Run = Startup });            r.Add(new Command { Group = "project", Name = "languages", Summary = "Project languages (id, font, order) and the Runtime / configuration default", Run = Languages });
            r.Add(new Command { Group = "project", Name = "language-add", Usage = "<language id>", Options = "font=,charset=,order=,height=", Mutating = true,
                Summary = "Add a project language, e.g. 1028 (Traditional Chinese): text table gets a new column, font set per language (override with --font / --charset)", Run = LanguageAdd });
            r.Add(new Command { Group = "project", Name = "language-remove", Usage = "<language id>", Mutating = true,
                Summary = "Remove a project language and its texts (refuses the configuration / Runtime default language)", Run = LanguageRemove });
        }

        // ------------------------------------------------------------------ GraCS.ini
        static string GracsIni()
        {
            string pd = Backend.Settings.ProjectDir;
            string own = Path.Combine(pd, Environment.MachineName, @"GraCS\GraCS.ini");
            if (File.Exists(own)) return own;
            foreach (string dir in Directory.GetDirectories(pd))
            {
                string n = Path.GetFileName(dir);
                if (n.Equals("GraCS", StringComparison.OrdinalIgnoreCase) || n.StartsWith(".")) continue;
                string f = Path.Combine(dir, @"GraCS\GraCS.ini");
                if (File.Exists(f)) return f;
            }
            throw new CliException("GraCS.ini not found under " + pd + "\\<computer>\\GraCS (open the project in WinCC Explorer once)");
        }

        /// <summary>Sets the Runtime start picture; the picture file must exist.</summary>
        public static string SetStartPicture(string picture)
        {
            if (!picture.EndsWith(".pdl", StringComparison.OrdinalIgnoreCase)) picture += ".Pdl";
            string real = Directory.Exists(Backend.Settings.GracsDir) ? Directory.GetFiles(Backend.Settings.GracsDir, "*.pdl").Select(Path.GetFileName).FirstOrDefault(f => f.Equals(picture, StringComparison.OrdinalIgnoreCase)) : null;
            if (real == null) throw new CliException("picture not found in " + Backend.Settings.GracsDir + ": " + picture);
            Ini.Set(GracsIni(), "General", "BasePicture", real);
            return real;
        }

        static int StartPicture(Args a, Dictionary<string, object> data)
        {
            string ini = GracsIni();
            data["ini"] = ini;
            data["start_picture"] = Ini.Get(ini, "General", "BasePicture") ?? "";
            if (a.Pos(0) == null) return 0;
            string pic = a.Pos(0);
            if (!pic.EndsWith(".pdl", StringComparison.OrdinalIgnoreCase)) pic += ".Pdl";
            if (Program.DryRun) { data["would_set"] = pic; return 0; }
            data["previous"] = data["start_picture"];
            data["start_picture"] = SetStartPicture(pic);
            data["result"] = "set; the Runtime shows it after 'runtime restart' (or next start)";
            return 0;
        }

        static int Window(Args a, Dictionary<string, object> data)
        {
            string ini = GracsIni();
            data["ini"] = ini;
            if (a.Opt("set") != null)
            {
                var changes = new List<KeyValuePair<string, string>>();
                foreach (string pair in a.Opt("set").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = pair.IndexOf('=');
                    if (eq <= 0) throw new CliException("--set takes key=value pairs: " + pair);
                    string k = pair.Substring(0, eq).Trim(), v = pair.Substring(eq + 1).Trim();
                    string known = WindowKeys.FirstOrDefault(x => x.Equals(k, StringComparison.OrdinalIgnoreCase));
                    if (known == null) throw new CliException("unknown window option '" + k + "' (" + string.Join(", ", WindowKeys) + ")");
                    int dummy; if (!int.TryParse(v, out dummy)) throw new CliException(known + " takes a number (0 / 1), got '" + v + "'");
                    changes.Add(new KeyValuePair<string, string>(known, v));
                }
                data["changes"] = changes.Select(c => (object)(c.Key + "=" + c.Value)).ToList();
                if (!Program.DryRun) foreach (var c in changes) Ini.Set(ini, "MainWindow", c.Key, c.Value);
            }
            var d = new Dictionary<string, object>();
            foreach (var kv in Ini.Section(ini, "MainWindow")) d[kv.Key] = kv.Value;
            data["window"] = d;
            return 0;
        }

        // ------------------------------------------------------------------ Runtime start list
        static readonly Dictionary<string, string> StartAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "graphics", "pdlrt.exe" }, { "text", "textbirt.exe" }, { "script", "gscrt.exe" }, { "globalscript", "gscrt.exe" }, { "alarm", "msrt.exe" },
            { "taglog", "pdert.exe" }, { "tag-logging", "pdert.exe" }, { "userarchive", "CCUsrAcv.exe" }, { "report", "rptrt.exe" }, { "opcua", "OpcUaServerWinCC.exe" },
        };
        static readonly Dictionary<string, string> StartLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "pdlrt.exe", "Graphics Runtime" }, { "textbirt.exe", "Text Library Runtime" }, { "gscrt.exe", "Global Script Runtime" }, { "msrt.exe", "Alarm Logging Runtime" },
            { "pdert.exe", "Tag Logging Runtime" }, { "CCUsrAcv.exe", "User Archives Runtime" }, { "rptrt.exe", "Report Runtime" }, { "OpcUaServerWinCC.exe", "OPC UA Server" },
            { "GfxRTS_x64.exe", "Graphics Runtime service" }, { "CCAlgIAlarmDataCollector.exe", "Alarm data collector" },
        };

        static List<Dictionary<string, object>> StartRows()
        {
            return Backend.Query("SELECT STARTINDEX AS id, PATHANDNAME AS app, STARTPRIORITY AS selected FROM MCPTSTARTUNIT ORDER BY ACTIVATEPRIORITY DESC, STARTINDEX");
        }

        static int Startup(Args a, Dictionary<string, object> data)
        {
            if (a.Pos(0) != null) { string st = a.Need(1, "on|off").ToLowerInvariant(); if (st != "on" && st != "off") throw new CliException("second argument: on or off"); }
            var rows = StartRows();
            Func<object, string> label = x => { string l; return StartLabels.TryGetValue(Convert.ToString(x), out l) ? l : ""; };
            if (a.Pos(0) == null)
            {
                data["start_list"] = rows.Select(r => (object)new Dictionary<string, object> { { "application", r["app"] }, { "runtime_component", label(r["app"]) }, { "on", Convert.ToInt32(r["selected"]) > 0 } }).ToList();
                return 0;
            }
            string want = a.Pos(0), state = a.Need(1, "on|off").ToLowerInvariant();
            if (state != "on" && state != "off") throw new CliException("second argument: on or off");
            string exe; if (!StartAliases.TryGetValue(want, out exe)) exe = want;
            var hit = rows.FirstOrDefault(r => string.Equals(Convert.ToString(r["app"]), exe, StringComparison.OrdinalIgnoreCase) || string.Equals(Convert.ToString(r["app"]), exe + ".exe", StringComparison.OrdinalIgnoreCase));
            if (hit == null) throw new CliException("no start list entry '" + want + "' (project startup lists them)");
            int key = Convert.ToInt32(hit["id"]);
            data["application"] = hit["app"]; data["component"] = label(hit["app"]);
            int target = state == "on" ? 1 : 0;
            if (Convert.ToInt32(hit["selected"]) == target) { data["result"] = "already " + state; return 0; }
            if (Program.DryRun) { data["result"] = "would switch " + state; return 0; }
            var dm = (CCDMASOLib.ICCDmAso)Aso.Storage().GetAso("WinCC.CCDmRDPAso.1");
            var rw = dm.GetRwInterface(CCDMASOLib.ENUM_DMDATA.ENUM_DM_STARTLIST);
            object k = key, rec;
            rw.Read(ref k, 1, out rec);
            object[] row = Aso.Flat(rec);
            if (row.Length < 6) { try { rw.UnlockRecord(ref k); } catch (System.Runtime.InteropServices.COMException) { } throw new CliException("unsupported start list record"); }
            row[5] = target;
            object data2 = row, k2 = key;
            try { rw.Modify(ref k2, ref data2, 0, 1); }
            catch (System.Runtime.InteropServices.COMException ex) { try { object k3 = key; rw.UnlockRecord(ref k3); } catch (System.Runtime.InteropServices.COMException) { } throw Aso.Wrap("switch " + hit["app"], ex); }
            if (Convert.ToInt32(StartRows().First(r => Convert.ToInt32(r["id"]) == key)["selected"]) != target) throw new CliException("start list entry unchanged after Modify");
            data["on"] = target == 1;
            if (a.Flag("reopen"))
            {
                List<string> dirty = WinccControl.DesignerUnsaved(15);
                if (dirty != null && dirty.Count > 0) throw new CliException("the start list is switched, but the project was not reopened: unsaved pictures in the Graphics Designer: " + string.Join(", ", dirty) + " (save or close them, then run project close + project open)");
                data["closed"] = WinccControl.CloseGracefully(240).Cast<object>().ToList();
                data["opened"] = Backend.OpenProject(240);
                data["result"] = "switched " + state + "; project reopened, the Runtime starts it at the next activation";
            }
            else data["result"] = "switched " + state + "; WinCC reads the start list when the project is opened: run 'project close' + 'project open' (or add --reopen)";
            return 0;
        }
        // ------------------------------------------------------------------ languages
        static List<Dictionary<string, object>> LanguageRows()
        {
            return Backend.Query("SELECT LANGUAGEID AS id, LFFACENAME AS font, LFCHARSET AS charset, LANGUAGEORDER AS ord FROM TXTLanguages ORDER BY LANGUAGEORDER");
        }

        static int Languages(Args a, Dictionary<string, object> data)
        {
            var rows = LanguageRows();
            foreach (var r in rows) r["font"] = Convert.ToString(r["font"]).Trim();
            data["languages"] = rows.Cast<object>().ToList();
            var p = Backend.Query("SELECT CSLANGUAGE AS cs, RTLANGUAGE AS rt FROM MCPTPROJECT");
            if (p.Count > 0) { data["configuration_language"] = p[0]["cs"]; data["runtime_language"] = p[0]["rt"]; }
            return 0;
        }

        static int ParseId(string s)
        {
            int id;
            if (!int.TryParse(s, out id) || id < 1 || id > 65535) throw new CliException("language id: a Windows locale id such as 1033, 2052, 1028");
            return id;
        }

        static int LanguageAdd(Args a, Dictionary<string, object> data)
        {
            int id = ParseId(a.Need(0, "language id"));
            var rows = LanguageRows();
            data["language"] = id;
            if (rows.Any(r => Convert.ToInt32(r["id"]) == id)) { data["result"] = "exists"; return 0; }
            string[] font = Fonts.ContainsKey(id) ? Fonts[id] : new[] { "Arial", "0" };
            string face = a.Opt("font") ?? font[0];
            int charset = a.Opt("charset") != null ? a.Int("charset", 0) : int.Parse(font[1]);
            int order = a.Int("order", rows.Count == 0 ? 1 : rows.Max(r => Convert.ToInt32(r["ord"])) + 1);
            data["font"] = face; data["charset"] = charset; data["order"] = order;
            if (Program.DryRun) { data["result"] = "would add the language"; return 0; }
            int templateId = Convert.ToInt32(rows[0]["id"]);
            var aso = (ICCTxtAso)Aso.Storage().GetAso("WinCC.CCTextRDPAso.1");
            var rw = aso.GetRwInterface(ENUM_TXTDATA.ENUM_LANGUAGE);
            object key = new object[] { templateId }, rec, err;
            rw.Read(ref key, 0, out rec, out err);
            Aso.Check(err, "read language " + templateId);
            object[] row = Aso.Flat(rec);
            if (row.Length < 17) throw new CliException("unsupported language record (" + row.Length + " fields, expected 17)");
            row[0] = id; row[1] = a.Int("height", -13); row[9] = charset; row[14] = face; row[15] = order; row[16] = rows.Count + 1;
            object prm = row, e2, newId;
            rw.Create(ref prm, 0, 0, 0, out e2, out newId);
            Aso.Check(e2, "add language " + id);
            if (!LanguageRows().Any(r => Convert.ToInt32(r["id"]) == id)) throw new CliException("language " + id + " not found after add");
            data["result"] = "added; texts for it are empty until translated (text ASO / 'text' group)";
            return 0;
        }

        static int LanguageRemove(Args a, Dictionary<string, object> data)
        {
            int id = ParseId(a.Need(0, "language id"));
            var rows = LanguageRows();
            data["language"] = id;
            if (!rows.Any(r => Convert.ToInt32(r["id"]) == id)) { data["result"] = "not present"; return 0; }
            var p = Backend.Query("SELECT CSLANGUAGE AS cs, RTLANGUAGE AS rt FROM MCPTPROJECT");
            if (p.Count > 0 && (Convert.ToInt32(p[0]["cs"]) == id || Convert.ToInt32(p[0]["rt"]) == id))
                throw new CliException("language " + id + " is the configuration / Runtime default language of the project");
            if (rows.Count <= 1) throw new CliException("a project needs at least one language");
            if (Program.DryRun) { data["result"] = "would remove the language and its texts"; return 0; }
            var aso = (ICCTxtAso)Aso.Storage().GetAso("WinCC.CCTextRDPAso.1");
            var rw = aso.GetRwInterface(ENUM_TXTDATA.ENUM_LANGUAGE);
            object key = new object[] { id }, err;
            rw.Remove(ref key, 0, out err);
            Aso.Check(err, "remove language " + id);
            if (LanguageRows().Any(r => Convert.ToInt32(r["id"]) == id)) throw new CliException("language " + id + " still present after remove");
            data["result"] = "removed";
            return 0;
        }
    }
}