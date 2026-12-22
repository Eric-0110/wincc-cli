using System;
using System.Collections.Generic;
using System.Linq;
using CCUSERADMINASOLib;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>User Administrator: users (user ASO). Passwords and authorization levels are set in the User Administrator.</summary>
    public static class UserCommands
    {
        public static void Register(Registry r)
        {
            r.Group("user", "User Administrator: list / add / remove users (passwords and authorizations stay in the User Administrator)");
            r.Add(new Command { Group = "user", Name = "list", Summary = "Users and groups", Run = List });
            r.Add(new Command { Group = "user", Name = "add", Usage = "<name>", Options = "id=,group=,description=", Mutating = true,
                Summary = "New user without password (--group: group id, default the group of the first user; --id: user id, default the next free one below 1000)", Run = Add });
            r.Add(new Command { Group = "user", Name = "remove", Usage = "<name | id>", Mutating = true, Summary = "Remove a user (not the Administrator / groups)", Run = Remove });
        }

        static List<Dictionary<string, object>> Users()
        {
            var rows = Backend.Query("SELECT ID AS id, NAME AS name, GRPID AS [group], DESCRIPTION AS description FROM PW_USER ORDER BY ID");
            foreach (var r in rows) { r["name"] = Convert.ToString(r["name"]).Trim(); r["description"] = Convert.ToString(r["description"]).Trim(); r["kind"] = Convert.ToInt32(r["group"]) < 0 ? "group" : "user"; }
            return rows;
        }

        static int List(Args a, Dictionary<string, object> data)
        {
            data["users"] = Users().Cast<object>().ToList();
            return 0;
        }

        static ICCUserAdminAsoRw Rw() { return ((ICCUserAdminAso)Aso.Storage().GetAso("WinCC.CCUserAdminRDPAso.1")).GetRwInterface(ENUM_USERADMINDATA.ENUM_USERINFO2); }

        static int Add(Args a, Dictionary<string, object> data)
        {
            string name = a.Need(0, "name");
            if (name.Length == 0 || name.Length > 24 || name.IndexOfAny(new[] { '\\', '"', '\'' }) >= 0) throw new CliException("user name: 1..24 characters, no quotes or backslash");
            var users = Users();
            data["user"] = name;
            if (users.Any(u => string.Equals(u["name"].ToString(), name, StringComparison.OrdinalIgnoreCase))) { data["result"] = "exists"; return 0; }
            int id = a.Opt("id") != null ? a.Int("id", 0) : Enumerable.Range(11, 988).FirstOrDefault(i => !users.Any(u => Convert.ToInt32(u["id"]) == i));
            if (id < 1 || id >= 1000 || users.Any(u => Convert.ToInt32(u["id"]) == id)) throw new CliException("user id " + id + " is not free (users: 1..999, groups 1000 and up)");
            data["id"] = id;
            if (Program.DryRun) { data["result"] = "would create the user"; return 0; }
            var rw = Rw();
            var template = users.First(u => Convert.ToInt32(u["group"]) >= 0);
            object key = new object[] { Convert.ToInt32(template["id"]) };
            object[] row = Aso.Flat(rw.Read(ref key));
            if (row.Length < 10) throw new CliException("unsupported user record (" + row.Length + " fields)");
            row[0] = id; row[1] = name; row[2] = "";
            if (a.Opt("group") != null) row[3] = a.Int("group", 0);
            if (a.Opt("description") != null) row[8] = a.Opt("description");
            object prm = row;
            try { rw.Create(ref prm, 0); } catch (System.Runtime.InteropServices.COMException ex) { throw Aso.Wrap("create user " + name, ex); }
            if (!Users().Any(u => Convert.ToInt32(u["id"]) == id)) throw new CliException("user " + name + " not found after create");
            data["result"] = "created (no password; set it in the User Administrator)";
            return 0;
        }

        static int Remove(Args a, Dictionary<string, object> data)
        {
            string who = a.Need(0, "name | id");
            var users = Users();
            int idv;
            var hit = int.TryParse(who, out idv) ? users.FirstOrDefault(u => Convert.ToInt32(u["id"]) == idv) : users.FirstOrDefault(u => string.Equals(u["name"].ToString(), who, StringComparison.OrdinalIgnoreCase));
            data["user"] = who;
            if (hit == null) { data["result"] = "not present"; return 0; }
            int id = Convert.ToInt32(hit["id"]);
            if (id == 10 || id >= 1000) throw new CliException("'" + hit["name"] + "' is the Administrator or a group and stays");
            data["id"] = id;
            if (Program.DryRun) { data["result"] = "would remove the user"; return 0; }
            var rw = Rw();
            object key = new object[] { id };
            try { rw.Remove(ref key, 0); } catch (System.Runtime.InteropServices.COMException ex) { throw Aso.Wrap("remove user " + who, ex); }
            if (Users().Any(u => Convert.ToInt32(u["id"]) == id)) throw new CliException("user still present after remove");
            data["result"] = "removed";
            return 0;
        }
    }
}