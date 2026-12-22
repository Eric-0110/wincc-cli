using System;
using System.Collections.Generic;
using System.Linq;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Tags of any type through the project automation interface (HMIGO).</summary>
    public static class TagManageCommands
    {
        public static void Register(Registry r)
        {
            r.Add(new Command { Group = "tag", Name = "add", Usage = "<name>", Options = "type=,group=,min=,max=,start=,comment=,connection=,address=", Mutating = true,
                Summary = "Create a tag of any type (--type bool|int8|uint8|int16|uint16|int32|uint32|float|double|text8|text16|int64|uint64|datetime, default float); group is created when missing; --connection + --address for external tags" , Run = Add });
            r.Add(new Command { Group = "tag", Name = "info", Usage = "<name>", Summary = "Type, group, limits, start value, comment of one tag", Run = Info });
            r.Add(new Command { Group = "tag", Name = "delete", Usage = "<name>", Mutating = true, Summary = "Delete a tag (the project must not be activated: 'runtime stop')", Run = Delete });
        }

        static bool Exists(string name)
        {
            return Backend.Query("SELECT 1 AS x FROM MCPTVARIABLEDESC WHERE VARIABLENAME = @p0", name).Count > 0;
        }

        static void CheckName(string name)
        {
            if (name.IndexOfAny(new[] { '\\', ':', ' ', '"', '\'', '.' }) >= 0 || name.Length == 0 || name.Length > 128)
                throw new CliException("tag name '" + name + "': no spaces, '\\', ':' or '.', at most 128 characters; the tag group is a separate option (--group)");
        }

        static int Add(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name");
            CheckName(name);
            string type = a.Opt("type", "float");
            var t = Hmigo.ParseTagType(type);
            foreach (string o in new[] { "min", "max", "start" })
            {
                double dummy;
                if (a.Opt(o) != null && !double.TryParse(a.Opt(o), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dummy)) throw new CliException("--" + o + " must be a number");
            }
            data["tag"] = name; data["type"] = type;
            if (a.Opt("group") != null) data["group"] = a.Opt("group");
            if (Exists(name)) { data["result"] = "exists"; return 0; }
            if (Program.DryRun) { data["result"] = "would create the tag"; return 0; }
            using (var go = new Hmigo())
                go.TagCreate(name, t, a.Opt("group"), a.Opt("min"), a.Opt("max"), a.Opt("start"), a.Opt("comment"), a.Opt("connection"), a.Opt("address"));
            if (!Exists(name)) throw new CliException("tag " + name + " not found after create");
            data["result"] = "created";
            return 0;
        }

        static int Info(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name");
            var rows = Backend.Query("SELECT v.VARIABLEID AS id, t.VARIABLETYPENAME AS type, g.VARGROUPNAME AS [group], v.CONNECTIONID AS connection FROM MCPTVARIABLEDESC v"
                + " LEFT JOIN MCPTVARIABLETYPE t ON t.VARIABLETYPEID = v.VARIABLETYPEID LEFT JOIN MCPTVARGROUP g ON g.VARGROUPID = v.VARGROUPID WHERE v.VARIABLENAME = @p0", name);
            if (rows.Count == 0) throw new CliException("tag not found: " + name);
            foreach (var kv in rows[0]) data[kv.Key] = kv.Value;
            using (var go = new Hmigo())
                foreach (var kv in go.TagGet(name)) if (kv.Key != "name" && kv.Key != "type") data[kv.Key] = kv.Value;
            return 0;
        }

        static int Delete(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name");
            data["tag"] = name;
            if (!Exists(name)) { data["result"] = "not present"; return 0; }
            if (Program.DryRun) { data["result"] = "would delete the tag"; return 0; }
            using (var go = new Hmigo()) go.TagDelete(name);
            if (Exists(name)) throw new CliException("tag " + name + " still present after delete");
            data["result"] = "deleted";
            return 0;
        }
    }
}