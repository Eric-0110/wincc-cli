using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace CliAnything.WinCC.Cli
{
    public static class Program
    {
        public const string Version = "1.7.0";
        public static bool DryRun;
        public static readonly Registry Registry = new Registry();

        /// <summary>Harness root (folder above bin\).</summary>
        public static string Root { get { return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..")); } }

        [STAThread]
        public static int Main(string[] argv)
        {
            // command groups register themselves: CliAnything.WinCC.Commands.*Commands.Register(Registry)
            foreach (Type t in Assembly.GetExecutingAssembly().GetTypes().Where(t => t.Namespace == "CliAnything.WinCC.Commands" && t.Name.EndsWith("Commands")).OrderBy(t => t.Name))
            {
                MethodInfo m = t.GetMethod("Register", BindingFlags.Public | BindingFlags.Static);
                if (m != null) m.Invoke(null, new object[] { Registry });
            }
            List<string> tokens;
            try { tokens = Globals(argv.ToList()); }
            catch (CliException ex) { Console.WriteLine("ERROR: " + ex.Message); return 2; }
            if (tokens.Count == 0 && !Output.Json) return Repl();
            return Execute(tokens);
        }

        /// <summary>Strips --json / --dry-run / --project &lt;path&gt; (allowed anywhere) and returns the rest.</summary>
        static List<string> Globals(List<string> tokens)
        {
            Output.Json = tokens.Any(t => t == "--json") || Output.Json;
            DryRun = tokens.Any(t => t == "--dry-run");
            var rest = new List<string>();
            for (int i = 0; i < tokens.Count; i++)
            {
                string t = tokens[i];
                if (t == "--json" || t == "--dry-run") continue;
                if (t == "--project")
                {
                    if (i + 1 >= tokens.Count) throw new CliException("--project needs a project folder or .mcp file");
                    Utils.Backend.ProjectArg = tokens[++i];
                    continue;
                }
                if (t.StartsWith("--project=", StringComparison.Ordinal)) { Utils.Backend.ProjectArg = t.Substring(10); continue; }
                rest.Add(t);
            }
            return rest;
        }

        public static int Execute(List<string> tokens)
        {
            var sw = Stopwatch.StartNew();
            var data = new Dictionary<string, object>();
            string name = string.Join(" ", tokens.Take(2));
            if (tokens.Count == 0 || tokens[0] == "help" || tokens[0] == "--help" || tokens[0] == "-h")
                return Text("help", tokens.Count > 1 && Registry.Groups.ContainsKey(tokens[1]) ? Registry.GroupHelp(tokens[1]) : Registry.Help());
            if (tokens[0] == "--version") return Text("version", "cli-anything-wincc " + Version + "\r\n");
            if (tokens[0] == "commands")
            {
                data["commands"] = Registry.Commands.Select(c => (object)new Dictionary<string, object> {
                    { "command", c.FullName }, { "usage", c.Usage }, { "options", c.Options }, { "summary", c.Summary }, { "writes", c.Mutating } }).ToList();
                data["groups"] = Registry.Groups.Select(g => (object)new Dictionary<string, object> { { "group", g.Key }, { "summary", g.Value } }).ToList();
                data["version"] = Version;
                Output.Emit("commands", 0, data, new List<string>(), null, sw.ElapsedMilliseconds);
                return 0;
            }
            if (!Registry.Groups.ContainsKey(tokens[0])) return Fail(name, new CliException("unknown group '" + tokens[0] + "'. Run: cli-anything-wincc help"), sw);
            if (tokens.Count == 1 || tokens[1] == "--help") return Text("help", Registry.GroupHelp(tokens[0]));
            Command cmd = Registry.Find(tokens[0], tokens[1]);
            if (cmd == null) return Fail(name, new CliException("unknown command '" + name + "'.\r\n" + Registry.GroupHelp(tokens[0])), sw);
            var rest = tokens.Skip(2).ToList();
            if (rest.Contains("--help")) return Text("help", Registry.CommandHelp(cmd));

            int code = 1;
            Exception error = null;
            Output.BeginCapture();
            try
            {
                if (DryRun && cmd.Mutating) Console.WriteLine("dry-run: " + cmd.FullName + " only reports what it would change");
                code = cmd.Run(Args.Parse(rest, cmd.Options), data);
            }
            catch (Exception ex)
            {
                while ((ex is TargetInvocationException || ex is TypeInitializationException) && ex.InnerException != null) ex = ex.InnerException;
                error = DesignerGone(ex) ?? ex;
            }
            List<string> log = Output.EndCapture();
            if (DryRun && cmd.Mutating) data["dry_run"] = true;
            Output.Emit(cmd.FullName, error == null ? code : 1, data, log, error, sw.ElapsedMilliseconds);
            Utils.Prof.Report();
            return error == null ? code : 1;
        }

        /// <summary>
        /// The Graphics Designer process died during the call (RPC_S_CALL_FAILED, RPC_E_SERVERFAULT, RPC_E_DISCONNECTED, server unavailable):
        /// say so plainly. Writers save only at the end, so the failed step saved nothing. Seen with WinCC ActiveX controls (trend, alarm
        /// control) in pictures opened by the hidden Designer: it crashes now and then (heap corruption), the next call starts a new one.
        /// </summary>
        static Exception DesignerGone(Exception ex)
        {
            if (!Utils.Backend.IsDesignerGone(ex)) return null;
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINCC_CLI_TRACE"))) Console.Error.WriteLine(ex.ToString());
            uint hr = (uint)((System.Runtime.InteropServices.COMException)ex).ErrorCode;
            return new CliException("the Graphics Designer stopped answering (0x" + hr.ToString("X8") + "): it crashed or was ended during the call. The step that failed saved nothing; run the command again (a new Designer starts). The hidden Designer crashes now and then (heap corruption in ntdll, seen most with pictures that contain WinCC ActiveX controls such as the trend / alarm control).");
        }

        static int Text(string command, string text)
        {
            if (Output.Json) Output.Emit(command, 0, new Dictionary<string, object> { { "text", text } }, new List<string>(), null, 0);
            else Console.Write(text);
            return 0;
        }

        static int Fail(string command, Exception ex, Stopwatch sw)
        {
            Output.Emit(command, 1, new Dictionary<string, object>(), new List<string>(), ex, sw.ElapsedMilliseconds);
            return 1;
        }

        static int Repl()
        {
            Console.WriteLine("+----------------------------------------------------------+");
            Console.WriteLine("| cli-anything-wincc " + Version + "  WinCC V8.1 agent harness          |");
            Console.WriteLine("+----------------------------------------------------------+");
            Console.WriteLine("skill: " + Path.Combine(Root, @"skills\cli-anything-wincc\SKILL.md"));
            Console.WriteLine("type 'help', '<group> --help', 'commands', or 'exit'. Prefix --json for JSON output.");
            while (true)
            {
                Console.Write("wincc> ");
                string line = Console.ReadLine();
                if (line == null) break;
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line == "exit" || line == "quit") break;
                try
                {
                    Output.Json = false;
                    Execute(Globals(Registry.Tokenize(line)));
                }
                catch (CliException ex) { Console.WriteLine("ERROR: " + ex.Message); }
            }
            Console.WriteLine("bye");
            return 0;
        }
    }
}
