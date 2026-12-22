using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>
    /// Global Script VBS: project modules (ScriptLib\*.bmo + *.json) and actions (ScriptAct\*.bac) as files, syntax check and execution through
    /// WinCC's VBScript host. Global Script C (Library\*.fct) is a compressed binary format: listed only.
    /// File layout (decoded from files the editor wrote): 24-byte header (4, 0, text bytes, 0, 0, 0), UTF-16 text + NUL, 52-byte trailer
    /// (two Unix timestamps, 1, 0, 0, three empty strings, 0), then for actions a trigger list (count + records).
    /// </summary>
    public static class ScriptCommands
    {
        // Trigger part of an action the editor saved with one standard-cycle trigger (2 s): count, then record. Used when --trigger-from is not given.
        const string CycleTriggerHex = "01 00 00 00 02 00 00 00 04 00 00 00 32 00 20 00 D2 79 00 00 6C 00 00 00 02 00 00 00 01 00 00 00 04 00 00 00 18 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 02 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00";

        public static void Register(Registry r)
        {
            r.Group("script", "Global Script: VBS modules / actions (files), syntax check, run through WinCC's VBScript host; C project functions (list)");
            r.Add(new Command { Group = "script", Name = "list", Summary = "VBS project modules and actions, standard modules, C project functions", Run = List });
            r.Add(new Command { Group = "script", Name = "vbs-read", Usage = "<name>", Options = "kind=", Summary = "Code of a VBS module or action", Run = Read });
            r.Add(new Command { Group = "script", Name = "vbs-write", Usage = "<name>", Options = "kind=,file=,code=,trigger-from=,no-check", Mutating = true,
                Summary = "Create / overwrite a VBS module (default) or action (--kind action) from --file or --code. Code is compiled first (--no-check skips). Actions get the trigger of --trigger-from <editor-made .bac> (none = no trigger; default: standard cycle 2 s, experimental). The Global Script VBS editor must not have the file open", Run = Write });
            r.Add(new Command { Group = "script", Name = "vbs-delete", Usage = "<name>", Options = "kind=", Mutating = true, Summary = "Delete a VBS module / action (backed up first)", Run = Delete });
            r.Add(new Command { Group = "script", Name = "vbs-check", Usage = "[<name>]", Options = "kind=,file=,code=", Summary = "Compile VBS code with WinCC's VBScript host; exit 1 with the compiler message on errors", Run = Check });
            r.Add(new Command { Group = "script", Name = "vbs-run", Usage = "[<name>]", Options = "kind=,file=,code=,call=,run=,timeout=",
                Summary = "Run VBS code offline: --call \"Fn(1, 2)\" evaluates a function and prints the result, --run \"Sub1 3\" runs a statement. Plain VBScript only (no HMIRuntime)", Run = Run });
        }

        // ------------------------------------------------------------------ files
        static string Lib { get { return Path.Combine(Backend.Settings.ProjectDir, "ScriptLib"); } }
        static string Act { get { return Path.Combine(Backend.Settings.ProjectDir, "ScriptAct"); } }

        static byte[] ReadShared(string file)
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { var b = new byte[fs.Length]; int n = 0; while (n < b.Length) { int k = fs.Read(b, n, b.Length - n); if (k <= 0) break; n += k; } return b; }
        }

        static string CodeOf(byte[] b)
        {
            if (b.Length < 24 || BitConverter.ToInt32(b, 0) != 4) throw new CliException("not a Global Script VBS file (header)");
            int len = BitConverter.ToInt32(b, 8);
            if (len < 2 || 24 + len > b.Length) throw new CliException("damaged Global Script VBS file (text length)");
            return Encoding.Unicode.GetString(b, 24, len - 2);
        }

        static byte[] Trailer()
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            uint t = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            for (int i = 0; i < 2; i++) { w.Write(new byte[] { 0x0A, 0, 0, 0x80 }); w.Write(t); w.Write(0); }
            w.Write(1); w.Write(0); w.Write(0);
            for (int i = 0; i < 3; i++) w.Write(new byte[] { 0xFF, 0xFE, 0xFF, 0x00 });
            w.Write(0);
            w.Flush(); return ms.ToArray();
        }

        static byte[] Container(string code, byte[] triggerPart)
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            byte[] text = Encoding.Unicode.GetBytes(code).Concat(new byte[] { 0, 0 }).ToArray();
            w.Write(4); w.Write(0); w.Write(text.Length); w.Write(0); w.Write(0); w.Write(0);
            w.Write(text); w.Write(Trailer());
            if (triggerPart != null) w.Write(triggerPart);
            w.Flush(); return ms.ToArray();
        }

        static byte[] Hex(string h) { return h.Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray(); }

        static int TriggerCount(byte[] b)
        {
            int off = 24 + BitConverter.ToInt32(b, 8) + 52;
            return b.Length >= off + 4 ? BitConverter.ToInt32(b, off) : 0;
        }

        // ---- module JSON (the editor's second file): procedures with Base64 UTF-16 code
        static readonly Regex Proc = new Regex(@"^[ \t]*(?:(?:Public|Private)[ \t]+)?(Function|Sub)[ \t]+([A-Za-z_][A-Za-z0-9_]*)[ \t]*(\([^)\r\n]*\))?", RegexOptions.Multiline | RegexOptions.IgnoreCase);

        static List<KeyValuePair<string, string>> Procedures(string code)
        {
            var r = new List<KeyValuePair<string, string>>();
            var ms = Proc.Matches(code);
            for (int i = 0; i < ms.Count; i++)
            {
                var m = ms[i];
                var end = new Regex(@"^[ \t]*End[ \t]+" + m.Groups[1].Value + @"\b[^\r\n]*", RegexOptions.Multiline | RegexOptions.IgnoreCase).Match(code, m.Index);
                int stop = end.Success ? end.Index + end.Length : code.Length;
                string sig = (m.Groups[2].Value + (m.Groups[3].Success ? m.Groups[3].Value : "")).Trim();
                if (sig.Length > 100) sig = sig.Substring(0, 100);
                r.Add(new KeyValuePair<string, string>(sig, code.Substring(m.Index, stop - m.Index)));
            }
            return r;
        }

        static string ModuleJson(string code)
        {
            var sb = new StringBuilder("{ \n\t\"scriptmodules\" :  [ \n\t\t{ \n\t\t\t\"objectID\" :  0, \n\t\t\t\"type\" :  \"VBScript\", \n\t\t\t\"name\" :  \"VBScriptEventModule\", \n\t\t\t\"globalSection\" :  \"globalSect\", \n\t\t\t\"scripts\" :  [ \n");
            var procs = Procedures(code);
            for (int i = 0; i < procs.Count; i++)
            {
                string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(procs[i].Value));
                sb.Append("\t\t\t\t{ \n\t\t\t\t\t\"name\" :  \"" + procs[i].Key.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\", \n\t\t\t\t\t\"elementID\" :  " + i + ", \n\t\t\t\t\t\"code\" :  \"" + b64 + "\" \n\t\t\t\t}" + (i < procs.Count - 1 ? "," : "") + " \n");
            }
            sb.Append("\t\t\t] \n\t\t} \n\t] \n} \n");
            return sb.ToString();
        }

        static List<string> ModuleProcedures(string jsonFile)
        {
            var r = new List<string>();
            try
            {
                var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(Encoding.Unicode.GetString(ReadShared(jsonFile)));
                foreach (Dictionary<string, object> m in (System.Collections.IEnumerable)d["scriptmodules"])
                    foreach (Dictionary<string, object> s in (System.Collections.IEnumerable)m["scripts"]) r.Add(Convert.ToString(s["name"]));
            }
            catch (Exception) { }
            return r;
        }

        // ---- names and kinds
        static string CheckName(string n)
        {
            n = Path.GetFileNameWithoutExtension(n);
            if (n.Length == 0 || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || n.Contains(" ")) throw new CliException("script name '" + n + "': letters, digits, _ (no spaces or path characters)");
            return n;
        }

        static string FileOf(string name, string kind)
        {
            return kind == "action" ? Path.Combine(Act, name + ".bac") : Path.Combine(Lib, name + ".bmo");
        }

        /// <summary>--kind module|action, else whichever exists.</summary>
        static string Resolve(string raw, string kind, out string resolvedKind)
        {
            string name = CheckName(raw);
            if (kind != null && kind != "module" && kind != "action") throw new CliException("--kind module|action");
            var found = new List<string>();
            if (kind != "action" && File.Exists(FileOf(name, "module"))) found.Add("module");
            if (kind != "module" && File.Exists(FileOf(name, "action"))) found.Add("action");
            if (found.Count == 0) throw new CliException("no VBS " + (kind ?? "module or action") + " named '" + name + "' (script list)");
            if (found.Count > 1) throw new CliException("'" + name + "' is both a module and an action: pass --kind");
            resolvedKind = found[0];
            return name;
        }

        static void WriteUsedList()
        {
            Directory.CreateDirectory(Path.Combine(Backend.Settings.ProjectDir, "Config"));
            // the Runtime loads exactly the scripts listed here: project modules (so actions can call them) and actions
            string text = string.Concat(Directory.Exists(Lib) ? Directory.GetFiles(Lib, "*.bmo").OrderBy(f => f).Select(f => "scriptlib\\" + Path.GetFileName(f) + "\r\n").ToArray() : new string[0])
                        + string.Concat(Directory.Exists(Act) ? Directory.GetFiles(Act, "*.bac").OrderBy(f => f).Select(f => "scriptact\\" + Path.GetFileName(f) + "\r\n").ToArray() : new string[0]);
            File.WriteAllBytes(Path.Combine(Backend.Settings.ProjectDir, @"Config\UsedVBSModules.cvb"), new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(text)).ToArray());
        }

        static string Backup(string file)
        {
            if (!File.Exists(file)) return null;
            string dst = Path.Combine(Backend.BackupDir("script"), Path.GetFileNameWithoutExtension(file) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + Path.GetExtension(file));
            File.Copy(file, dst, false);
            if (File.Exists(Path.ChangeExtension(file, ".json"))) File.Copy(Path.ChangeExtension(file, ".json"), Path.ChangeExtension(dst, ".json"), true);
            return dst;
        }

        static string CodeFromArgs(Args a)
        {
            if (a.Opt("file") != null)
            {
                string f = Path.GetFullPath(a.Opt("file"));
                if (!File.Exists(f)) throw new CliException("file not found: " + f);
                return File.ReadAllText(f, Encoding.UTF8);
            }
            return a.Opt("code");
        }

        static string Normalize(string code) { return Regex.Replace(code, @"\r?\n", "\r\n"); }

        // ------------------------------------------------------------------ commands
        static int List(Args a, Dictionary<string, object> data)
        {
            var mods = new List<object>();
            if (Directory.Exists(Lib))
                foreach (string f in Directory.GetFiles(Lib, "*.bmo").OrderBy(x => x))
                    mods.Add(new Dictionary<string, object> { { "name", Path.GetFileNameWithoutExtension(f) }, { "procedures", string.Join(", ", ModuleProcedures(Path.ChangeExtension(f, ".json"))) }, { "bytes", new FileInfo(f).Length } });
            var acts = new List<object>();
            if (Directory.Exists(Act))
                foreach (string f in Directory.GetFiles(Act, "*.bac").OrderBy(x => x))
                {
                    int trig = 0; try { trig = TriggerCount(ReadShared(f)); } catch (Exception) { }
                    acts.Add(new Dictionary<string, object> { { "name", Path.GetFileNameWithoutExtension(f) }, { "triggers", trig }, { "bytes", new FileInfo(f).Length } });
                }
            data["vbs_modules"] = mods; data["vbs_actions"] = acts;
            string std = Path.Combine(Backend.Settings.WinccBin, @"..\aplib\ScriptLibStd");
            if (Directory.Exists(std)) data["vbs_standard_modules"] = Directory.GetFiles(std, "*.bmo", SearchOption.AllDirectories).Select(f => (object)Path.GetFileNameWithoutExtension(f)).ToList();
            var cf = new List<object>();
            string hdr = Path.Combine(Backend.Settings.ProjectDir, @"Library\AP_PBIB.H");
            if (File.Exists(hdr))
                foreach (string line in File.ReadAllLines(hdr, Encoding.Default))
                {
                    var m = Regex.Match(line, @"^(?<proto>[^/]+?);\s*//GSC_NAME:(?<name>\S+)");
                    if (m.Success) cf.Add(new Dictionary<string, object> { { "name", m.Groups["name"].Value }, { "prototype", m.Groups["proto"].Value.Trim() + ";" } });
                }
            data["c_functions"] = cf;
            return 0;
        }

        static int Read(Args a, Dictionary<string, object> data)
        {
            string kind; string name = Resolve(a.Need(0, "name"), a.Opt("kind"), out kind);
            string f = FileOf(name, kind);
            var b = ReadShared(f);
            data["name"] = name; data["kind"] = kind; data["file"] = f;
            if (kind == "action") data["triggers"] = TriggerCount(b);
            data["code"] = CodeOf(b);
            return 0;
        }

        static int Write(Args a, Dictionary<string, object> data)
        {
            string name = CheckName(a.Need(0, "name"));
            string kind = a.Opt("kind", "module");
            if (kind != "module" && kind != "action") throw new CliException("--kind module|action");
            string code = CodeFromArgs(a);
            if (code == null) throw new CliException("needs --file <code.vbs> or --code \"...\"");
            code = Normalize(code);
            if (kind == "action" && !Regex.IsMatch(code, @"^\s*Function\s+action\b", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                throw new CliException("an action must define 'Function action' ... 'End Function' (the editor's template)");
            if (kind == "module" && Procedures(code).Count == 0) throw new CliException("a module needs at least one Function / Sub");
            data["name"] = name; data["kind"] = kind;
            byte[] trig = null;
            if (kind == "action")
            {
                string from = a.Opt("trigger-from");
                if (from == null) { trig = Hex(CycleTriggerHex); data["trigger"] = "standard cycle 2 s (experimental)"; }
                else if (from == "none") { trig = new byte[4]; data["trigger"] = "none"; }
                else
                {
                    byte[] src = ReadShared(Path.GetFullPath(from));
                    int off = 24 + BitConverter.ToInt32(src, 8) + 52;
                    if (src.Length < off + 4) throw new CliException(from + ": no trigger section");
                    trig = src.Skip(off).ToArray(); data["trigger"] = "copied from " + from + " (" + BitConverter.ToInt32(src, off) + " trigger(s))";
                }
            }
            if (!a.Flag("no-check"))
            {
                string why;
                using (var h = VbsHost.TryCreate(out why))
                {
                    if (h == null) data["syntax"] = "not checked (" + why + ")";
                    else
                    {
                        string err = h.AddModule("check", code);
                        if (err != null) throw new CliException("VBS compile error:\r\n" + err);
                        data["syntax"] = "ok";
                    }
                }
            }
            string f = FileOf(name, kind);
            data["file"] = f;
            bool exists = File.Exists(f);
            if (Program.DryRun) { data["result"] = exists ? "would overwrite" : "would create"; return 0; }
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            if (exists) data["backup"] = Backup(f);
            try
            {
                File.WriteAllBytes(f, Container(code, kind == "action" ? trig : null));
                if (kind == "module") File.WriteAllBytes(Path.ChangeExtension(f, ".json"), Encoding.Unicode.GetBytes(ModuleJson(code)));
                WriteUsedList();
            }
            catch (IOException ex) { throw new CliException("cannot write " + f + ": " + ex.Message + " (close it in the Global Script VBS editor)"); }
            if (CodeOf(ReadShared(f)) != code) throw new CliException("read-back of " + f + " differs from the code written");
            data["result"] = (exists ? "overwritten" : "created") + "; Runtime loads it at the next activation";
            return 0;
        }

        static int Delete(Args a, Dictionary<string, object> data)
        {
            string kind; string name = Resolve(a.Need(0, "name"), a.Opt("kind"), out kind);
            string f = FileOf(name, kind);
            data["name"] = name; data["kind"] = kind;
            if (Program.DryRun) { data["result"] = "would delete " + f; return 0; }
            data["backup"] = Backup(f);
            try { File.Delete(f); if (kind == "module" && File.Exists(Path.ChangeExtension(f, ".json"))) File.Delete(Path.ChangeExtension(f, ".json")); }
            catch (IOException ex) { throw new CliException("cannot delete " + f + ": " + ex.Message + " (close it in the Global Script VBS editor)"); }
            WriteUsedList();
            data["result"] = "deleted";
            return 0;
        }

        static string CodeForRun(Args a, Dictionary<string, object> data, out string label)
        {
            string code = CodeFromArgs(a);
            label = "code";
            if (code != null) { if (a.Opt("file") != null) label = Path.GetFileName(a.Opt("file")); return Normalize(code); }
            if (a.Pos(0) == null) throw new CliException("give a script name, --file <code.vbs> or --code \"...\"");
            string kind; string name = Resolve(a.Pos(0), a.Opt("kind"), out kind);
            label = name;
            return CodeOf(ReadShared(FileOf(name, kind)));
        }

        static int Check(Args a, Dictionary<string, object> data)
        {
            string label; string code = CodeForRun(a, data, out label);
            data["checked"] = label;
            using (var h = new VbsHost())
            {
                string err = h.AddModule("check", code);
                if (err != null) throw new CliException("VBS compile error in " + label + ":\r\n" + err);
            }
            data["procedures"] = string.Join(", ", Procedures(code).Select(p => p.Key));
            data["result"] = "compiles";
            return 0;
        }

        static int Run(Args a, Dictionary<string, object> data)
        {
            string label; string code = CodeForRun(a, data, out label);
            string call = a.Opt("call"), stmt = a.Opt("run");
            if ((call == null) == (stmt == null)) throw new CliException("give exactly one of --call \"Function(args)\" or --run \"statement\"");
            string wrapper = call != null
                ? "\r\nFunction CliRunEntry()\r\n    CliRunEntry = " + call + "\r\nEnd Function\r\n"
                : "\r\nFunction CliRunEntry()\r\n    " + stmt + "\r\n    CliRunEntry = \"done\"\r\nEnd Function\r\n";
            data["script"] = label;
            using (var h = new VbsHost())
            {
                string err = h.AddModule("cli", code + wrapper);
                if (err != null) throw new CliException("VBS compile error in " + label + ":\r\n" + err);
                object res = h.Run("cli", "CliRunEntry", a.Int("timeout", 30) * 1000);
                data["result"] = res == null ? "(empty)" : Convert.ToString(res, System.Globalization.CultureInfo.InvariantCulture);
                if (res != null) data["type"] = res.GetType().Name;
                string tr = h.TraceText(); if (tr.Length > 0) data["trace"] = tr;
            }
            return 0;
        }
    }
}