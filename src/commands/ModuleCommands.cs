using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Utils;
using GL = CliAnything.WinCC.Modules.GraphicLists;
using IO = CliAnything.WinCC.Modules.IoFields;
using NV = CliAnything.WinCC.Modules.Nav;
using SB = CliAnything.WinCC.Modules.SeqButton;
using BT = CliAnything.WinCC.Modules.Buttons;
using PU = CliAnything.WinCC.Modules.Popups;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Config-driven generators migrated from the standalone tools; each keeps plan (read-only) / apply / verify.</summary>
    public static class ModuleCommands
    {
        const string Cfg = "config=";

        static void Add(Registry r, string group, string name, string summary, bool writes, Handler h, string usage = "", string options = Cfg)
        {
            r.Add(new Command { Group = group, Name = name, Summary = summary, Mutating = writes, Run = h, Usage = usage, Options = options });
        }

        /// <summary>apply -> plan under --dry-run.</summary>
        static string Mode(string mode, bool writes) { return writes && Program.DryRun ? "plan" : mode; }

        public static void Register(Registry r)
        {
            r.Group("graphiclist", "Graphic lists from image folders / file lists (configs\\graphiclists.json)");
            foreach (var m in new[] { "plan", "apply", "update", "verify" })
            {
                string mode = m;
                bool w = mode == "apply" || mode == "update";
                Add(r, "graphiclist", mode, mode == "plan" ? "Show lists/pictures to import, check DB + ASO (read-only)" : mode == "apply" ? "Copy pictures to GraCS, create lists via ASO (add-only), then verify"
                    : mode == "update" ? "Like apply, but pictures that changed in the source replace the GraCS copies (old ones to backups\\graphiclist)" : "Read back lists, ranges, paths, picture hashes", w,
                    (a, d) =>
                    {
                        Backend.RequireExplorer();
                        GL.Importer.BackupDir = Backend.BackupDir("graphiclist");
                        string run = Program.DryRun && mode == "update" ? "plan-update" : Mode(mode, w);
                        int code = GL.Tool.Run(new[] { run, Backend.ConfigPath("graphiclists", a) });
                        if (w && !Program.DryRun && code == 0 && Backend.Running("Grafexe"))
                        {
                            d["note"] = "the running Graphics Designer does not see new images / lists yet: run 'project restart-designer' before editing or capturing pictures that use them";
                            Console.WriteLine("note: " + d["note"]);
                        }
                        return code;
                    });
            }

            r.Group("iofield", "Numbers -> I/O fields bound to simulated internal tags (configs\\iofields.json)");
            Func<string, bool, Handler> ioRun = (mode, w) => (a, d) =>
            {
                Backend.RequireExplorer();
                IO.Tool.ConfigPath = Backend.ConfigPath("iofields", a);
                IO.Tool.BackupDir = Backend.BackupDir("iofield");
                IO.Tool.Full = a.Flag("full");
                return a.Positional.Count > 0 ? IO.Tool.Run(new[] { Mode(mode, w), a.Pos(0) }) : IO.Tool.Run(new[] { Mode(mode, w) });
            };
            Add(r, "iofield", "plan", "Texts to replace, tags to create, simulation script (read-only)", false, ioRun("plan", false));
            Add(r, "iofield", "tags", "Create the tag group and float internal tags (ASO) [tag]", true, ioRun("tags", true), "[tag]");
            Add(r, "iofield", "pictures", "Create IO_<text> fields + Sim_Clock, hide original texts [picture.Pdl]; skips pictures unchanged since their last good run (--full: all)", true, ioRun("pictures", true), "[picture.Pdl]", Cfg + ",full");
            Add(r, "iofield", "verify", "Tags, bindings, BoxType, hidden texts, Sim_Clock; skips pictures unchanged since their last good run (--full: all)", false, ioRun("verify", false), "", Cfg + ",full");

            r.Group("seqbutton", "Manual buttons -> state images + sequence playback (configs\\seqbutton.json)");
            foreach (var m in new[] { "plan", "apply", "verify" })
            {
                string mode = m;
                bool w = mode == "apply";
                Add(r, "seqbutton", mode, mode == "plan" ? "Check objects/pictures, print generated VBS (read-only)" : w ? "Back up, rebuild Btn_*/Seq_*/images/clock, set draw order, save, verify; --relayout (or --relayout-only a,b) puts sequences back to the config positions" : "Objects, lists, compiled scripts, clock cycle, images, draw order", w,
                    (a, d) =>
                    {
                        SB.Tool.ConfigPath = Backend.ConfigPath("seqbutton", a);
                        SB.Tool.BackupDir = Backend.BackupDir("seqbutton");
                        SB.Spec.Load(SB.Tool.ConfigPath);
                        SB.Spec.Relayout = a.Flag("relayout");
                        SB.Spec.RelayoutOnly = new HashSet<string>((a.Opt("relayout-only") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()));
                        var app = Backend.Designer();   // the seqbutton tool works on an open document: open it when needed
                        bool here;
                        var doc = Backend.Open(app, SB.Spec.Document, Mode(mode, w) == "apply", out here);
                        try { return SB.Tool.Run(new[] { Mode(mode, w) }); }
                        finally { if (here) doc.Close(); }
                    });
            }

            foreach (var c in r.Commands.Where(c => c.Group == "seqbutton")) c.Options = Cfg + ",relayout,relayout-only=";

            r.Group("nav", "Three-level framework: Start station tabs -> level-2 frame per station -> level-3 frame per level-2 item -> content (configs\\nav.json)");
            foreach (var m in new[] { "plan", "apply", "verify", "dump", "test" })
            {
                string mode = m;
                bool w = mode == "apply";
                string summary = mode == "plan" ? "Pictures, clicks and codes of the framework; checks lists, pages, open pictures (read-only)"
                    : w ? "Back up, create the level-2/level-3 frame pictures, switch Start to the level-2 window, state tag, verify"
                    : mode == "verify" ? "Every frame picture equals the model: objects, picture windows, direct connections, dialog tables, tag"
                    : mode == "dump" ? "Write every direct connection and dialog table to work\\nav\\nav-model.md"
                    : "Offline: simulate the Runtime and click every click area in every reachable state (4 Runtime variants)";
                Add(r, "nav", mode, summary, w, (a, d) =>
                {
                    if (mode == "plan" || mode == "apply" || mode == "verify") Backend.RequireExplorer();
                    NV.Tool.ConfigPath = Backend.ConfigPath("nav", a);
                    NV.Tool.BackupDir = Backend.BackupDir("nav");
                    NV.Tool.WorkDir = Backend.Settings.WorkDir;
                    NV.Tool.Root = Backend.Settings.DataDir;
                    NV.Tool.Data = d;
                    NV.Tool.Full = a.Flag("full");
                    return NV.Tool.Run(Mode(mode, w));
                }, "", mode == "apply" || mode == "verify" ? Cfg + ",full" : Cfg);
            }
            r.Group("button", "Tag-driven buttons without scripts: graphic-list states, direct connections, dynamic dialogs (configs\\button.json)");
            foreach (var m in new[] { "plan", "apply", "verify", "test", "live" })
            {
                string mode = m;
                bool w = mode == "apply";
                string summary = mode == "plan" ? "Groups, codes, what each click writes; design objects found under each button (read-only)"
                    : w ? "Back up, create state tags, replace the design buttons by status displays + texts + click areas with direct connections, verify"
                    : mode == "verify" ? "Generated objects, direct connections, dialog tables, hidden design objects, tags"
                    : mode == "live" ? "Runtime (read-only, no clicks): every generated object on the shown picture looks as the model says for the current tag values"
                    : "Offline: every click in every reachable state against the rules (no WinCC needed)";
                bool pictureArg = mode == "plan" || mode == "apply" || mode == "verify";
                if (pictureArg && mode != "plan") summary += "; skips pictures unchanged since their last good run (--full: all)";
                Add(r, "button", mode, summary, w, (a, d) =>
                {
                    if (mode != "test") Backend.RequireExplorer();
                    return BT.ButtonTool.Run(Mode(mode, w), Backend.ConfigPath("button", a), Backend.BackupDir("button"), Backend.Settings.WorkDir, Backend.Settings.DataDir, d, pictureArg ? a.Pos(0) : null, a.Flag("full"));
                }, pictureArg ? "[picture.Pdl]" : "", pictureArg && mode != "plan" ? Cfg + ",full" : Cfg);
            }
            r.Group("popup", "Popups: picture windows in Start shown by one tag (Pop_Page), opened/closed/switched by direct connections, dims behind them (configs\\popup.json)");
            foreach (var m in new[] { "plan", "apply", "verify", "test", "live" })
            {
                string mode = m;
                bool w = mode == "apply";
                string summary = mode == "plan" ? "Codes, windows, triggers, clicks and dialogs per picture; checks pictures and design objects (read-only)"
                    : w ? "Back up, popup windows in the host, triggers + dim in the content pages, clicks + dialogs in the popup pictures, tag, verify"
                    : mode == "verify" ? "Every generated object, direct connection and dialog equals the model; popup objects on top; tag"
                    : mode == "live" ? "Runtime (read-only): windows, dims and dialogs of the shown pictures equal the model at the current tag values"
                    : "Offline: every click area in every reachable popup state (no WinCC needed)";
                Add(r, "popup", mode, summary, w, (a, d) =>
                {
                    if (mode != "test") Backend.RequireExplorer();
                    return PU.PopupTool.Run(Mode(mode, w), Backend.ConfigPath("popup", a), Backend.BackupDir("popup"), Backend.Settings.DataDir, d, a.Flag("full"));
                }, "", mode == "apply" || mode == "verify" ? Cfg + ",full" : Cfg);
            }
            r.Group("text", "Simplified -> Traditional Chinese for displayed texts (configs\\zh-hant.json)");
            foreach (var m in new[] { "plan", "apply", "verify" })
            {
                string mode = m;
                bool w = mode == "apply";
                Add(r, "text", mode, mode == "plan" ? "List every text that would change (read-only)" : w ? "Back up, convert, save" : "No simplified text left", w, (a, d) =>
                {
                    var bad = ZhHant.Run(Mode(mode, w), Backend.ConfigPath("zh-hant", a), a.Opt("picture"), Backend.BackupDir("text"), d);
                    foreach (string b in bad) Console.WriteLine("FAIL  " + b);
                    d["problems"] = bad.Count;
                    return bad.Count == 0 ? 0 : 1;
                }, "", Cfg + ",picture=");
            }

            r.Group("figma", "Figma -> PDL via the figma2pdl backend (arguments are passed through)");
            Add(r, "figma", "convert", "figma2pdl.ps1 -Url <link> [-Picture n] [-Overwrite] [-DryRun] ...", true, (a, d) => Figma(a.Positional, d), "<figma2pdl args>", "");
            Add(r, "figma", "framework", "figma2pdl.ps1 -Framework <framework.json>: rebuilds Start and every content picture (re-run nav apply afterwards); --content-only --pages a,b only writes the content pictures of the named pages and keeps Start", true,
                (a, d) =>
                {
                    var args = new List<string> { "-Framework", a.Pos(0) != null ? Backend.DataPath(a.Pos(0)) : Path.Combine(Backend.Settings.ConfigsDir, "figma-framework.json") };
                    if (a.Opt("pages") != null && !a.Flag("content-only")) throw new CliException("--pages needs --content-only");
                    if (a.Flag("content-only") && a.Opt("pages") == null) throw new CliException("--content-only needs --pages a,b (other content pictures carry generated buttons, I/O fields and texts)");
                    if (a.Flag("content-only")) args.Add("-ContentOnly");
                    if (a.Opt("pages") != null) { args.Add("-Pages"); args.Add(a.Opt("pages")); }
                    return Figma(args, d);
                }, "[framework.json]", "content-only,pages=");
        }

        static int Figma(List<string> args, Dictionary<string, object> d)
        {
            string script = Path.Combine(Backend.Settings.Figma2Pdl, "figma2pdl.ps1");
            if (!File.Exists(script)) throw new CliException("figma2pdl backend not found: " + script);
            if (Program.DryRun && !args.Any(x => x.Equals("-DryRun", StringComparison.OrdinalIgnoreCase))) args = args.Concat(new[] { "-DryRun" }).ToList();
            // the backend writes into the CLI's project and keeps its Figma cache in the project's work folder
            if (!args.Any(x => x.Equals("-Project", StringComparison.OrdinalIgnoreCase))) args = args.Concat(new[] { "-Project", Backend.Settings.Mcp }).ToList();
            if (!args.Any(x => x.Equals("-WorkRoot", StringComparison.OrdinalIgnoreCase))) args = args.Concat(new[] { "-WorkRoot", Path.Combine(Backend.Settings.WorkDir, "figma2pdl") }).ToList();
            string argLine = string.Join(" ", args.Select(x => x.Contains(" ") ? "\"" + x + "\"" : x));
            // the PowerShell host writes redirected output in the console (OEM) code page, e.g. 936 on Chinese Windows
            var oem = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" " + argLine) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = oem, StandardErrorEncoding = oem };
            using (var p = Process.Start(psi))
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) Console.WriteLine(e.Data); };
                p.BeginErrorReadLine();
                string line;
                while ((line = p.StandardOutput.ReadLine()) != null) Console.WriteLine(line);
                p.WaitForExit();
                d["backend"] = script;
                d["arguments"] = argLine;
                return p.ExitCode;
            }
        }
    }
}
