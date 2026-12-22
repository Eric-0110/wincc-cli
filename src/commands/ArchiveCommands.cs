using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Tag Logging: archives, triggers (timers), archive tags (HMIGO); config-driven plan / apply / verify (archive.json).</summary>
    public static class ArchiveCommands
    {
        static readonly Dictionary<long, string> ArchiveTypes = new Dictionary<long, string> { { 131073, "process" }, { 131074, "compress" } };
        static readonly Dictionary<long, string> Modes = new Dictionary<long, string> { { 8388609, "acyclic" }, { 8388610, "cyclic" }, { 8388612, "selective" }, { 8388616, "change" }, { 8388672, "demand" } };
        static readonly Dictionary<long, string> Bases = new Dictionary<long, string> { { 500, "500ms" }, { 1000, "sec" }, { 60000, "min" }, { 3600000, "hour" }, { 86400000, "day" } };

        public static void Register(Registry r)
        {
            r.Group("archive", "Tag Logging: archives, triggers, archive tags; config-driven plan / apply / verify (archive.json)");
            r.Add(new Command { Group = "archive", Name = "list", Summary = "Archives, triggers (timers) and archive tags", Run = List });
            r.Add(new Command { Group = "archive", Name = "add", Usage = "<name>", Options = "type=,size=,buffer=", Mutating = true,
                Summary = "New archive: --type process|compress (default process), --size records, --buffer ram|disk", Run = Add });
            r.Add(new Command { Group = "archive", Name = "delete", Usage = "<name>", Mutating = true, Summary = "Delete an archive with its archive tags (project must not be activated)", Run = Delete });
            r.Add(new Command { Group = "archive", Name = "trigger-add", Usage = "<name>", Options = "base=,factor=", Mutating = true, Summary = "New trigger (timer): --base 500ms|sec|min|hour|day --factor N, e.g. every 5 sec", Run = TriggerAdd });
            r.Add(new Command { Group = "archive", Name = "trigger-delete", Usage = "<name>", Mutating = true, Summary = "Delete a trigger (refuses while archive tags use it)", Run = TriggerDelete });
            r.Add(new Command { Group = "archive", Name = "tag-add", Usage = "<archive> <tag>", Options = "trigger=,mode=,binary", Mutating = true,
                Summary = "Archive a tag: --trigger <name>, --mode cyclic|selective|change|acyclic|demand (default cyclic), --binary for bool tags", Run = TagAdd });
            r.Add(new Command { Group = "archive", Name = "tag-delete", Usage = "<archive> <tag>", Mutating = true, Summary = "Remove a tag from an archive", Run = TagDelete });
            r.Add(new Command { Group = "archive", Name = "plan", Options = "config=,replace", Summary = "What 'apply' would do with archive.json (nothing is written)", Run = (a, d) => Apply(a, d, true, false) });
            r.Add(new Command { Group = "archive", Name = "apply", Options = "config=,replace", Mutating = true, Summary = "Create the triggers / archives / archive tags of archive.json that are missing; --replace re-creates archive tags with a different trigger or mode; then verify", Run = (a, d) => Apply(a, d, false, false) });
            r.Add(new Command { Group = "archive", Name = "verify", Options = "config=", Summary = "Read the project back and compare with archive.json (exit 1 on differences)", Run = (a, d) => Apply(a, d, true, true) });
        }

        static string Name(Dictionary<long, string> map, object v) { string s; long k = Convert.ToInt64(v); return map.TryGetValue(k, out s) ? s : k.ToString(CultureInfo.InvariantCulture); }
        static string S(object o) { return o is DBNull || o == null ? "" : Convert.ToString(o).Trim(); }

        static List<Dictionary<string, object>> Archives()
        {
            var rows = Backend.Query("SELECT ARCHIVNAME AS name, ARCHIVTYPE AS type, BUFFERSIZE AS size, BUFFERLOCATION AS buffer FROM [PDE#ARCHIVES] ORDER BY ARCHIVNAME");
            foreach (var r in rows) { r["name"] = S(r["name"]); r["type"] = Name(ArchiveTypes, r["type"]); r["buffer"] = Convert.ToInt32(r["buffer"]) == 1 ? "ram" : "disk"; }
            return rows;
        }
        static List<Dictionary<string, object>> Triggers()
        {
            var rows = Backend.Query("SELECT TIMENAME AS name, TIMEVALUE AS factor, TIMEBASE AS [base] FROM [PDE#TIMES] ORDER BY TIMENAME");
            foreach (var r in rows) { r["name"] = S(r["name"]); r["base"] = Name(Bases, r["base"]); }
            return rows;
        }
        static List<Dictionary<string, object>> Tags(string archive)
        {
            var rows = Backend.Query("SELECT ARCNAME AS archive, VARNAME AS tag, VARTYP AS vartype, ARCTYP AS mode, ARCTIME AS [trigger] FROM [PDE#TAGs]" + (archive != null ? " WHERE ARCNAME = @p0" : "") + " ORDER BY ARCNAME, VARNAME", archive != null ? new object[] { archive } : new object[0]);
            foreach (var r in rows) { r["archive"] = S(r["archive"]); r["tag"] = S(r["tag"]); r["trigger"] = S(r["trigger"]); r["mode"] = Name(Modes, r["mode"]); r["binary"] = Convert.ToInt64(r["vartype"]) == 65538; r.Remove("vartype"); }
            return rows;
        }
        static bool ArchiveExists(string n) { return Archives().Any(a => a["name"].ToString() == n); }
        static bool TriggerExists(string n) { return Triggers().Any(a => a["name"].ToString() == n); }
        static bool TagExists(string t) { return Backend.Query("SELECT 1 AS x FROM MCPTVARIABLEDESC WHERE VARIABLENAME = @p0", t).Count > 0; }

        static int List(Args a, Dictionary<string, object> data)
        {
            data["archives"] = Archives().Cast<object>().ToList();
            data["triggers"] = Triggers().Cast<object>().ToList();
            data["tags"] = Tags(null).Cast<object>().ToList();
            return 0;
        }

        static void CheckName(string kind, string n)
        {
            if (string.IsNullOrEmpty(n) || n.Length > 30 || n.IndexOfAny(new[] { '\\', '"', '\'' }) >= 0) throw new CliException(kind + " name '" + n + "': 1..30 characters, no quotes or backslash");
        }

        static void CreateArchive(string name, bool compress, int? size, bool? disk)
        {
            using (var go = new Hmigo()) go.ArchiveCreate(name, compress, size, disk);
            if (!ArchiveExists(name)) throw new CliException("archive " + name + " not found after create");
        }
        static void CreateTrigger(string name, string baseName, int factor)
        {
            if (factor < 1) throw new CliException("trigger " + name + ": factor must be 1 or more");
            using (var go = new Hmigo()) go.TriggerCreate(name, baseName, factor);
            if (!TriggerExists(name)) throw new CliException("trigger " + name + " not found after create");
        }
        static void CreateTag(string archive, string tag, bool binary, string mode, string trigger)
        {
            if (!ArchiveExists(archive)) throw new CliException("archive '" + archive + "' does not exist ('archive add')");
            if (!TagExists(tag)) throw new CliException("tag '" + tag + "' does not exist ('tag add')");
            if (!string.IsNullOrEmpty(trigger) && !TriggerExists(trigger)) throw new CliException("trigger '" + trigger + "' does not exist ('archive trigger-add')");
            using (var go = new Hmigo()) go.ArchiveTagCreate(archive, tag, binary, mode, trigger);
            if (!Tags(archive).Any(t => t["tag"].ToString() == tag)) throw new CliException("archive tag " + archive + "/" + tag + " not found after create");
        }

        static int Add(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name"); CheckName("archive", name);
            string type = a.Opt("type", "process");
            if (type != "process" && type != "compress") throw new CliException("--type process|compress");
            bool? disk = null; if (a.Opt("buffer") != null) { if (a.Opt("buffer") != "ram" && a.Opt("buffer") != "disk") throw new CliException("--buffer ram|disk"); disk = a.Opt("buffer") == "disk"; }
            int? size = a.Opt("size") != null ? (int?)a.Int("size", 0) : null;
            data["archive"] = name;
            if (ArchiveExists(name)) { data["result"] = "exists"; return 0; }
            if (Program.DryRun) { data["result"] = "would create the archive"; return 0; }
            CreateArchive(name, type == "compress", size, disk);
            data["result"] = "created";
            return 0;
        }

        static int Delete(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name");
            data["archive"] = name;
            if (!ArchiveExists(name)) { data["result"] = "not present"; return 0; }
            var tags = Tags(name);
            data["archive_tags"] = tags.Count;
            if (Program.DryRun) { data["result"] = "would delete the archive and its " + tags.Count + " archive tag(s)"; return 0; }
            using (var go = new Hmigo())
            {
                foreach (var t in tags) go.ArchiveTagDelete(name, t["tag"].ToString());
                go.ArchiveDelete(name);
            }
            if (ArchiveExists(name)) throw new CliException("archive " + name + " still present after delete");
            data["result"] = "deleted";
            return 0;
        }

        static int TriggerAdd(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name"); CheckName("trigger", name);
            string b = a.Opt("base", "sec"); int factor = a.Int("factor", 1);
            data["trigger"] = name; data["base"] = b; data["factor"] = factor;
            if (!Hmigo.TriggerBases.ContainsKey(b)) throw new CliException("--base " + string.Join("|", Hmigo.TriggerBases.Keys));
            if (factor < 1) throw new CliException("--factor must be 1 or more");
            if (TriggerExists(name)) { data["result"] = "exists"; return 0; }
            if (Program.DryRun) { data["result"] = "would create the trigger"; return 0; }
            CreateTrigger(name, b, factor);
            data["result"] = "created";
            return 0;
        }

        static int TriggerDelete(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name");
            data["trigger"] = name;
            if (!TriggerExists(name)) { data["result"] = "not present"; return 0; }
            var used = Tags(null).Where(t => t["trigger"].ToString() == name).ToList();
            if (used.Count > 0) throw new CliException("trigger " + name + " is used by " + used.Count + " archive tag(s), e.g. " + used[0]["archive"] + "/" + used[0]["tag"]);
            if (Program.DryRun) { data["result"] = "would delete the trigger"; return 0; }
            using (var go = new Hmigo()) go.TriggerDelete(name);
            if (TriggerExists(name)) throw new CliException("trigger " + name + " still present after delete");
            data["result"] = "deleted";
            return 0;
        }

        static int TagAdd(Args a, Dictionary<string, object> data)
        {
            string archive = a.Need(0, "archive"), tag = a.Need(1, "tag");
            string mode = a.Opt("mode", "cyclic");
            if (!Hmigo.ArchiveModes.ContainsKey(mode)) throw new CliException("--mode " + string.Join("|", Hmigo.ArchiveModes.Keys));
            data["archive"] = archive; data["tag"] = tag; data["mode"] = mode;
            if (Archives().Any(x => x["name"].ToString() == archive) && Tags(archive).Any(t => t["tag"].ToString() == tag)) { data["result"] = "exists"; return 0; }
            if (!ArchiveExists(archive)) throw new CliException("archive '" + archive + "' does not exist ('archive add')");
            if (!TagExists(tag)) throw new CliException("tag '" + tag + "' does not exist ('tag add')");
            if (Program.DryRun) { data["result"] = "would add the archive tag"; return 0; }
            CreateTag(archive, tag, a.Flag("binary"), mode, a.Opt("trigger"));
            data["result"] = "created";
            return 0;
        }

        static int TagDelete(Args a, Dictionary<string, object> data)
        {
            string archive = a.Need(0, "archive"), tag = a.Need(1, "tag");
            data["archive"] = archive; data["tag"] = tag;
            if (!Tags(archive).Any(t => t["tag"].ToString() == tag)) { data["result"] = "not present"; return 0; }
            if (Program.DryRun) { data["result"] = "would remove the archive tag"; return 0; }
            using (var go = new Hmigo()) go.ArchiveTagDelete(archive, tag);
            if (Tags(archive).Any(t => t["tag"].ToString() == tag)) throw new CliException("archive tag still present after delete");
            data["result"] = "deleted";
            return 0;
        }

        // ------------------------------------------------------------------ config
        static int Apply(Args a, Dictionary<string, object> data, bool dry, bool verifyOnly)
        {
            var cfg = ConfigHelp.Load(a, "archive.json");
            bool replace = a.Flag("replace");
            var todo = new List<object>(); var diffs = new List<object>(); var done = new List<object>();
            int ok = 0;

            foreach (var t in ConfigHelp.List(cfg, "triggers"))
            {
                string name = ConfigHelp.Str(t, "name"), b = ConfigHelp.Str(t, "base", "sec"); int f = ConfigHelp.Int(t, "factor", 1);
                CheckName("trigger", name);
                var cur = Triggers().FirstOrDefault(x => x["name"].ToString() == name);
                if (cur == null)
                {
                    if (verifyOnly) { diffs.Add("trigger " + name + " missing"); continue; }
                    todo.Add("trigger " + name + " (" + f + " " + b + ")");
                    if (!dry) { CreateTrigger(name, b, f); done.Add("trigger " + name + " created"); }
                }
                else if (cur["base"].ToString() != b || Convert.ToInt32(cur["factor"]) != f) diffs.Add("trigger " + name + ": " + cur["factor"] + " " + cur["base"] + " != " + f + " " + b + " (delete it first)");
                else ok++;
            }

            foreach (var ar in ConfigHelp.List(cfg, "archives"))
            {
                string name = ConfigHelp.Str(ar, "name"); CheckName("archive", name);
                string type = ConfigHelp.Str(ar, "type", "process"); string buffer = ConfigHelp.Str(ar, "buffer");
                int? size = ar.ContainsKey("size") ? (int?)ConfigHelp.Int(ar, "size", 0) : null;
                var cur = Archives().FirstOrDefault(x => x["name"].ToString() == name);
                if (cur == null)
                {
                    if (verifyOnly) { diffs.Add("archive " + name + " missing"); }
                    else
                    {
                        todo.Add("archive " + name);
                        if (!dry) { CreateArchive(name, type == "compress", size, buffer == null ? (bool?)null : buffer == "disk"); done.Add("archive " + name + " created"); }
                    }
                }
                else
                {
                    var why = new List<string>();
                    if (cur["type"].ToString() != type) why.Add("type " + cur["type"] + " != " + type);
                    if (size.HasValue && Convert.ToInt32(cur["size"]) != size.Value) why.Add("size " + cur["size"] + " != " + size.Value);
                    if (buffer != null && cur["buffer"].ToString() != buffer) why.Add("buffer " + cur["buffer"] + " != " + buffer);
                    if (why.Count > 0) diffs.Add("archive " + name + ": " + string.Join("; ", why) + " (delete it first)"); else ok++;
                }
                foreach (var tg in ConfigHelp.List(ar, "tags"))
                {
                    string tag = ConfigHelp.Str(tg, "tag"), trig = ConfigHelp.Str(tg, "trigger", ""), mode = ConfigHelp.Str(tg, "mode", "cyclic"); bool bin = ConfigHelp.Bool(tg, "binary", false);
                    var curTag = cur == null ? null : Tags(name).FirstOrDefault(x => x["tag"].ToString() == tag);
                    string label = "archive tag " + name + "/" + tag;
                    if (curTag == null)
                    {
                        if (verifyOnly || (dry && cur == null && false)) { diffs.Add(label + " missing"); continue; }
                        todo.Add(label);
                        if (!dry) { CreateTag(name, tag, bin, mode, trig); done.Add(label + " created"); }
                        continue;
                    }
                    var why = new List<string>();
                    if (curTag["mode"].ToString() != mode) why.Add("mode " + curTag["mode"] + " != " + mode);
                    if (curTag["trigger"].ToString() != trig) why.Add("trigger '" + curTag["trigger"] + "' != '" + trig + "'");
                    if (why.Count == 0) { ok++; continue; }
                    if (verifyOnly || !replace) { diffs.Add(label + ": " + string.Join("; ", why) + (verifyOnly ? "" : " (use --replace to re-create)")); continue; }
                    todo.Add(label + " re-create (" + string.Join("; ", why) + ")");
                    if (!dry)
                    {
                        using (var go = new Hmigo()) go.ArchiveTagDelete(name, tag);
                        CreateTag(name, tag, Convert.ToBoolean(curTag["binary"]) || bin, mode, trig); done.Add(label + " re-created");
                    }
                }
            }

            data["unchanged"] = ok;
            if (todo.Count > 0) data[dry && !verifyOnly ? "would_do" : "to_do"] = todo;
            if (done.Count > 0) data["done"] = done;
            if (diffs.Count > 0) { data["differences"] = diffs; return 1; }
            if (!dry && !verifyOnly)
            {
                var again = new Dictionary<string, object>();
                var args2 = Args.Parse(new List<string>(), "config=,replace");
                if (a.Opt("config") != null) args2.Options["config"] = a.Opt("config");
                if (Apply(args2, again, true, true) != 0) { data["differences_after_apply"] = again.ContainsKey("differences") ? again["differences"] : null; return 1; }
                data["verify"] = "ok";
            }
            data["result"] = dry && !verifyOnly ? (todo.Count == 0 ? "nothing to do" : todo.Count + " change(s) planned") : verifyOnly ? "matches the project" : "applied";
            return 0;
        }
    }
}