using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;
using IO = CliAnything.WinCC.Modules.IoFields;

namespace CliAnything.WinCC.Commands
{
    public static class TagCommands
    {
        public static void Register(Registry r)
        {
            r.Group("tag", "Tags: list groups / tags (read-only), create internal float tags (DM ASO)");
            r.Add(new Command { Group = "tag", Name = "groups", Summary = "Tag groups with tag counts", Run = Groups });
            r.Add(new Command { Group = "tag", Name = "list", Summary = "Tags (default: user tags, no @system tags)", Options = "group=,match=,system", Run = List });
            r.Add(new Command { Group = "tag", Name = "create", Usage = "<name>", Summary = "Create a 32-bit float internal tag; if it exists and --start is given, set that start value and make Runtime apply it", Options = "start=,group=,comment=", Mutating = true, Run = Create });
        }

        static int Groups(Args a, Dictionary<string, object> data)
        {
            string q = "SELECT g.VARGROUPID AS id, g.VARGROUPNAME AS name, g.CONNECTIONID AS connection, COUNT(v.VARIABLEID) AS tags"
                     + " FROM MCPTVARGROUP g LEFT JOIN MCPTVARIABLEDESC v ON v.VARGROUPID = g.VARGROUPID"
                     + " GROUP BY g.VARGROUPID, g.VARGROUPNAME, g.CONNECTIONID ORDER BY g.VARGROUPID";
            data["groups"] = Backend.Query(q).Cast<object>().ToList();
            return 0;
        }

        static int List(Args a, Dictionary<string, object> data)
        {
            string q = "SELECT v.VARIABLEID AS id, v.VARIABLENAME AS name, t.VARIABLETYPENAME AS type, v.CONNECTIONID AS connection,"
                     + " g.VARGROUPNAME AS [group], v.STARTVALUE AS start, v.COMMENTS AS comment"
                     + " FROM MCPTVARIABLEDESC v LEFT JOIN MCPTVARIABLETYPE t ON t.VARIABLETYPEID = v.VARIABLETYPEID"
                     + " LEFT JOIN MCPTVARGROUP g ON g.VARGROUPID = v.VARGROUPID WHERE 1 = 1";
            var args = new List<object>();
            if (!a.Flag("system")) q += " AND LEFT(v.VARIABLENAME, 1) <> '@'";
            if (a.Opt("group") != null) { q += " AND g.VARGROUPNAME = @p" + args.Count; args.Add(a.Opt("group")); }
            if (a.Opt("match") != null) { q += " AND v.VARIABLENAME LIKE @p" + args.Count; args.Add(a.Opt("match").Replace('*', '%')); }
            var rows = Backend.Query(q + " ORDER BY v.VARIABLENAME", args.ToArray());
            data["count"] = rows.Count;
            data["tags"] = rows.Cast<object>().ToList();
            return 0;
        }

        static int Create(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name");
            double start = 0;
            if (a.Opt("start") != null && !double.TryParse(a.Opt("start"), NumberStyles.Float, CultureInfo.InvariantCulture, out start)) throw new CliException("--start must be a number");
            var s = Backend.Settings;
            var cfg = new IO.ImportConfig { ProjectDir = s.ProjectDir, Dsn = s.Dsn, SqlInstance = s.SqlInstance, TagGroup = a.Opt("group") ?? Backend.Settings.Name + "_Sim" };
            var f = new IO.FieldSpec { Tag = name, Start = start, Format = "9", Comment = a.Opt("comment") ?? "" };
            cfg.Fields.Add(f);
            foreach (string e in cfg.Validate()) throw new CliException(e);
            data["tag"] = name;
            data["group"] = cfg.TagGroup;
            using (var tags = new IO.Tags(cfg))
            {
                if (tags.Exists(name))
                {
                    // --start on an existing tag: make that start value effective (old tags were created without DM_HAS_STARTUP_VALUE)
                    if (a.Opt("start") == null) { data["result"] = "exists"; return 0; }
                    if (Program.DryRun) { data["result"] = "exists; would set start value " + start.ToString(CultureInfo.InvariantCulture) + " and make Runtime apply it"; return 0; }
                    Backend.RequireExplorer();
                    data["result"] = tags.EnsureStartValue(f) ? "exists; start value " + start.ToString(CultureInfo.InvariantCulture) + " now applied at Runtime start" : "exists";
                    return 0;
                }
                if (Program.DryRun) { data["result"] = "would create float32 internal tag, start " + start.ToString(CultureInfo.InvariantCulture); return 0; }
                Backend.RequireExplorer();
                int group = tags.EnsureGroup();
                tags.Create(f, group);
                var bad = tags.Check(f, group);
                foreach (string b in bad) Console.WriteLine("FAIL  " + b);
                data["result"] = bad.Count == 0 ? "created" : "created with problems";
                return bad.Count == 0 ? 0 : 1;
            }
        }
    }
}
