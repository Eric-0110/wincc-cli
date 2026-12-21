using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CliAnything.WinCC.Cli
{
    public sealed class CliException : Exception { public CliException(string m) : base(m) { } }

    /// <summary>Parsed command arguments. Options are declared per command: "name=" takes a value, "name" is a flag.</summary>
    public sealed class Args
    {
        public readonly List<string> Positional = new List<string>();
        public readonly Dictionary<string, string> Options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static Args Parse(IList<string> tokens, string spec)
        {
            var valued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in (spec ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (s.EndsWith("=")) valued.Add(s.TrimEnd('=').Trim()); else flags.Add(s.Trim());
            var a = new Args();
            for (int i = 0; i < tokens.Count; i++)
            {
                string t = tokens[i];
                if (!t.StartsWith("--") || t == "--") { a.Positional.Add(t); continue; }
                string name = t.Substring(2), value = null;
                int eq = name.IndexOf('=');
                if (eq >= 0) { value = name.Substring(eq + 1); name = name.Substring(0, eq); }
                if (valued.Contains(name))
                {
                    if (value == null)
                    {
                        if (i + 1 >= tokens.Count) throw new CliException("option --" + name + " needs a value");
                        value = tokens[++i];
                    }
                    a.Options[name] = value;
                }
                else if (flags.Contains(name) && value == null) a.Options[name] = "true";
                else throw new CliException("unknown option --" + name + (spec == null || spec.Length == 0 ? "" : " (allowed: " + spec + ")"));
            }
            return a;
        }

        public string Pos(int i, string fallback = null) { return i < Positional.Count ? Positional[i] : fallback; }
        public string Need(int i, string what) { string v = Pos(i); if (v == null) throw new CliException("missing argument <" + what + ">"); return v; }
        public string Opt(string name, string fallback = null) { string v; return Options.TryGetValue(name, out v) ? v : fallback; }
        public bool Flag(string name) { return Options.ContainsKey(name); }
        public int Int(string name, int fallback)
        {
            string v = Opt(name);
            int n;
            if (v == null) return fallback;
            if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) throw new CliException("--" + name + " must be an integer");
            return n;
        }
    }

    /// <summary>Fills "data" and returns the exit code (0 = success).</summary>
    public delegate int Handler(Args a, Dictionary<string, object> data);

    public sealed class Command
    {
        public string Group, Name, Summary, Usage = "", Options = "";
        public bool Mutating;   // changes the WinCC project; --dry-run is honoured by the handler
        public Handler Run;
        public string FullName { get { return Group + " " + Name; } }
    }

    public sealed class Registry
    {
        public readonly List<Command> Commands = new List<Command>();
        public readonly Dictionary<string, string> Groups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public void Group(string name, string summary) { Groups[name] = summary; }

        public void Add(Command c)
        {
            if (!Groups.ContainsKey(c.Group)) throw new InvalidOperationException("unknown group " + c.Group);
            if (Find(c.Group, c.Name) != null) throw new InvalidOperationException("duplicate command " + c.FullName);
            Commands.Add(c);
        }

        public Command Find(string group, string name)
        {
            return Commands.FirstOrDefault(c => string.Equals(c.Group, group, StringComparison.OrdinalIgnoreCase) && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public string Help()
        {
            var s = new StringBuilder();
            s.AppendLine("Usage: cli-anything-wincc [--json] [--dry-run] [--project <folder|.mcp>] <group> <command> [args] [--options]");
            s.AppendLine("       project: --project, else WINCC_PROJECT, else the current folder, else the project open in WinCC Explorer");
            s.AppendLine("       project data (configs, assets, backups, work): <project>\\.wincc\\  ->  cli-anything-wincc project init");
            s.AppendLine("       cli-anything-wincc            (no command: interactive REPL)");
            s.AppendLine();
            s.AppendLine("Groups:");
            foreach (var g in Groups) s.AppendLine("  " + g.Key.PadRight(12) + g.Value);
            s.AppendLine();
            s.AppendLine("cli-anything-wincc <group> --help   lists the commands of a group");
            return s.ToString();
        }

        public string GroupHelp(string group)
        {
            var s = new StringBuilder();
            s.AppendLine(group + ": " + Groups[group]);
            foreach (var c in Commands.Where(c => string.Equals(c.Group, group, StringComparison.OrdinalIgnoreCase)))
                s.AppendLine("  " + (c.Name + " " + c.Usage).PadRight(34) + c.Summary + (c.Mutating ? "  [writes]" : ""));
            return s.ToString();
        }

        public string CommandHelp(Command c)
        {
            var opts = c.Options.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(o => o.EndsWith("=") ? "--" + o.TrimEnd('=') + " <value>" : "--" + o);
            return "cli-anything-wincc " + c.FullName + " " + c.Usage + "\r\n  " + c.Summary + (c.Mutating ? " (writes to the WinCC project; --dry-run = plan only)" : "") +
                   (c.Options.Length > 0 ? "\r\n  options: " + string.Join(" ", opts) : "") + "\r\n";
        }

        /// <summary>Splits a REPL line; double quotes group words.</summary>
        public static List<string> Tokenize(string line)
        {
            var list = new List<string>();
            var cur = new StringBuilder();
            bool quoted = false, any = false;
            foreach (char ch in line)
            {
                if (ch == '"') { quoted = !quoted; any = true; continue; }
                if (char.IsWhiteSpace(ch) && !quoted) { if (any) list.Add(cur.ToString()); cur.Clear(); any = false; continue; }
                cur.Append(ch); any = true;
            }
            if (quoted) throw new CliException("unbalanced quote");
            if (any) list.Add(cur.ToString());
            return list;
        }
    }
}
