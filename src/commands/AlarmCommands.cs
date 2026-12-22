using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CCALARMASOLib;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>
    /// Alarm Logging: classes and types (alarm ASO), messages (HMIGO). Type id = (class - 1) * 16 + slot, class 1..16 are the user classes.
    /// A message trigger tag is stored through the alarm tag list (CC_Alg_VarList); HMIGO keeps it consistent.
    /// </summary>
    public static class AlarmCommands
    {
        public static void Register(Registry r)
        {
            r.Group("alarm", "Alarm Logging: classes, types, messages; config-driven plan / apply / verify (alarm.json)");
            r.Add(new Command { Group = "alarm", Name = "list", Options = "all", Summary = "Classes, types and messages (--all: also the system classes and messages)", Run = List });
            r.Add(new Command { Group = "alarm", Name = "add", Usage = "<message number>", Options = "class=,type=,text=,lang=,tag=,bit=", Mutating = true,
                Summary = "New message: --class (default 1), --type id (default first type of the class), --text \"...\" (all languages) and/or --lang \"2052=...;1033=...\", --tag <trigger tag> --bit <0..>", Run = Add });
            r.Add(new Command { Group = "alarm", Name = "delete", Usage = "<message number>", Options = "keep-text", Mutating = true, Summary = "Delete a message and its text", Run = Delete });
            r.Add(new Command { Group = "alarm", Name = "class-add", Usage = "<class 2..16>", Options = "text=,lang=", Mutating = true, Summary = "New user message class with its name text", Run = ClassAdd });
            r.Add(new Command { Group = "alarm", Name = "class-delete", Usage = "<class 2..16>", Mutating = true, Summary = "Delete a user class and its types (refuses while messages use it)", Run = ClassDelete });
            r.Add(new Command { Group = "alarm", Name = "type-add", Usage = "<class> <slot 1..16>", Options = "text=,lang=", Mutating = true, Summary = "New message type in a class (type id = (class-1)*16+slot)", Run = TypeAdd });
            r.Add(new Command { Group = "alarm", Name = "type-delete", Usage = "<class> <slot>", Mutating = true, Summary = "Delete a type (refuses while messages use it)", Run = TypeDelete });
            r.Add(new Command { Group = "alarm", Name = "plan", Options = "config=,replace", Summary = "What 'apply' would do with alarm.json (nothing is written)", Run = (a, d) => Apply(a, d, true, false) });
            r.Add(new Command { Group = "alarm", Name = "apply", Options = "config=,replace", Mutating = true, Summary = "Create the classes / types / messages of alarm.json that are missing, update changed texts; --replace re-creates messages whose class / type / tag / bit differ; then verify", Run = (a, d) => Apply(a, d, false, false) });
            r.Add(new Command { Group = "alarm", Name = "verify", Options = "config=", Summary = "Read the project back and compare with alarm.json (exit 1 on differences)", Run = (a, d) => Apply(a, d, true, true) });
        }

        // ------------------------------------------------------------------ reading
        static List<Dictionary<string, object>> Classes(int lang)
        {
            return Backend.Query("SELECT c.CLASSTYP AS number, c.NAME AS text_id, x.[L" + lang + "] AS name FROM MSClass c LEFT JOIN TXTTable x ON x.TEXTID = c.NAME ORDER BY c.CLASSTYP");
        }
        static List<Dictionary<string, object>> Types(int lang)
        {
            return Backend.Query("SELECT t.ID AS id, (t.ID - 1) / 16 + 1 AS class, (t.ID - 1) % 16 + 1 AS slot, t.NAME AS text_id, x.[L" + lang + "] AS name FROM MSType t LEFT JOIN TXTTable x ON x.TEXTID = t.NAME ORDER BY t.ID");
        }
        static List<Dictionary<string, object>> Messages(int? langOrNull, string where, params object[] p)
        {
            int lang = langOrNull ?? ConfigHelp.DisplayLanguage();
            return Backend.Query("SELECT m.NR AS number, m.CLASS AS class, m.[TYPE] AS type, m.TB1 AS text_id, x.[L" + lang + "] AS text, v.VarName AS tag, m.MSGBIT AS bit FROM MSMsgs m"
                + " LEFT JOIN TXTTable x ON x.TEXTID = m.TB1 LEFT JOIN CC_Alg_VarList v ON v.VarID = m.MSGVAR " + (where ?? "") + " ORDER BY m.NR", p);
        }

        static int List(Args a, Dictionary<string, object> data)
        {
            int lang = ConfigHelp.DisplayLanguage();
            bool all = a.Flag("all");
            var classes = Classes(lang).Where(c => all || Convert.ToInt32(c["number"]) <= 16).ToList();
            var types = Types(lang).Where(t => all || Convert.ToInt32(t["class"]) <= 16).ToList();
            var msgs = Messages(lang, all ? null : "WHERE m.CLASS <= 16");
            data["language"] = lang;
            data["classes"] = classes.Cast<object>().ToList();
            data["types"] = types.Cast<object>().ToList();
            data["messages"] = msgs.Cast<object>().ToList();
            return 0;
        }

        static ICCAlarmAso AlarmAso() { return (ICCAlarmAso)Aso.Storage().GetAso("WinCC.CCAlarmRDPAso.1"); }

        static object[] ReadRec(ICCAlarmAso aso, ENUM_ALARMDATA e, int key)
        {
            object k = new object[] { key }, d, err;
            aso.GetRwInterface(e).Read(ref k, out d, out err);
            Aso.Check(err, "read " + e + " " + key);
            return Aso.Flat(d);
        }

        static bool ClassExists(int n) { return Backend.Query("SELECT 1 AS x FROM MSClass WHERE CLASSTYP = @p0", n).Count > 0; }
        static bool TypeExists(int id) { return Backend.Query("SELECT 1 AS x FROM MSType WHERE ID = @p0", id).Count > 0; }
        static bool TagExists(string t) { return Backend.Query("SELECT 1 AS x FROM MCPTVARIABLEDESC WHERE VARIABLENAME = @p0", t).Count > 0; }
        static int ClassNameId(int number)
        {
            var r = Backend.Query("SELECT NAME FROM MSClass WHERE CLASSTYP = @p0", number);
            if (r.Count == 0) throw new CliException("alarm class " + number + " does not exist");
            return Convert.ToInt32(r[0]["NAME"]);
        }
        static int TypeId(int cls, int slot)
        {
            if (cls < 1 || cls > 16) throw new CliException("class: 1..16 (user classes)");
            if (slot < 1 || slot > 16) throw new CliException("type slot: 1..16");
            return (cls - 1) * 16 + slot;
        }

        // ------------------------------------------------------------------ messages
        sealed class Msg { public int Number, Class, Type; public Dictionary<int, string> Text = new Dictionary<int, string>(); public string Tag; public int Bit; }

        static void CheckMsg(Msg m)
        {
            if (m.Number < 1) throw new CliException("message number must be positive");
            if (!ClassExists(m.Class)) throw new CliException("message " + m.Number + ": alarm class " + m.Class + " does not exist ('alarm class-add')");
            if (!TypeExists(m.Type)) throw new CliException("message " + m.Number + ": alarm type " + m.Type + " does not exist ('alarm type-add " + m.Class + " <slot>')");
            if (!string.IsNullOrEmpty(m.Tag) && !TagExists(m.Tag)) throw new CliException("message " + m.Number + ": trigger tag '" + m.Tag + "' does not exist");
            if (m.Text.Count == 0) throw new CliException("message " + m.Number + ": needs a text (--text / --lang)");
            if (m.Bit < 0 || m.Bit > 31) throw new CliException("message " + m.Number + ": bit 0..31");
        }

        static void CreateMsg(Msg m, List<int> langs)
        {
            using (var go = new Hmigo())
            {
                int tid = ConfigHelp.CreateText(go, m.Text, langs);
                try { go.AlarmCreate(m.Number, m.Class, m.Type, tid, m.Tag, m.Bit); }
                catch (CliException) { try { go.TextDelete(tid); } catch (CliException) { } throw; }
            }
            var back = Messages(ConfigHelp.DisplayLanguage(), "WHERE m.NR = @p0", m.Number);
            if (back.Count == 0) throw new CliException("message " + m.Number + " not found after create");
        }

        static int Add(Args a, Dictionary<string, object> data)
        {
            var m = new Msg();
            if (!int.TryParse(a.Need(0, "message number"), out m.Number)) throw new CliException("message number must be a number");
            var langs = ConfigHelp.Languages();
            m.Class = a.Int("class", 1);
            m.Type = a.Int("type", (m.Class - 1) * 16 + 1);
            m.Tag = a.Opt("tag"); m.Bit = a.Int("bit", 0);
            m.Text = ConfigHelp.FromOptions(a, langs);
            data["message"] = m.Number; data["class"] = m.Class; data["type"] = m.Type;
            if (Messages(null, "WHERE m.NR = @p0", m.Number).Count > 0) { data["result"] = "exists"; return 0; }
            CheckMsg(m);
            if (Program.DryRun) { data["result"] = "would create the message"; return 0; }
            CreateMsg(m, langs);
            data["result"] = "created";
            return 0;
        }

        static int Delete(Args a, Dictionary<string, object> data)
        {
            int n; if (!int.TryParse(a.Need(0, "message number"), out n)) throw new CliException("message number must be a number");
            data["message"] = n;
            var cur = Messages(ConfigHelp.DisplayLanguage(), "WHERE m.NR = @p0", n);
            if (cur.Count == 0) { data["result"] = "not present"; return 0; }
            if (Convert.ToInt32(cur[0]["class"]) > 16) throw new CliException("message " + n + " is a system message");
            if (Program.DryRun) { data["result"] = "would delete the message"; return 0; }
            int textId = Convert.ToInt32(cur[0]["text_id"]);
            using (var go = new Hmigo())
            {
                go.AlarmDelete(n);
                if (!a.Flag("keep-text") && textId > 0) go.TextDelete(textId);
            }
            if (Messages(null, "WHERE m.NR = @p0", n).Count > 0) throw new CliException("message " + n + " still present after delete");
            data["result"] = "deleted";
            return 0;
        }

        // ------------------------------------------------------------------ classes and types
        static void CreateClass(int number, Dictionary<int, string> text, List<int> langs)
        {
            var aso = AlarmAso();
            int templateName = ClassNameId(1);
            using (var go = new Hmigo())
            {
                int tid = ConfigHelp.CreateText(go, text, langs);
                try
                {
                    object[] row = ReadRec(aso, ENUM_ALARMDATA.ENUM_SINGLE_CLASS, templateName);
                    if (row.Length != 29) throw new CliException("unsupported class record (" + row.Length + " fields, expected 29)");
                    row[0] = tid; for (int i = 8; i <= 23; i++) row[i] = 0; row[25] = number;
                    object prm = row, err, ret;
                    aso.GetRwInterface(ENUM_ALARMDATA.ENUM_SINGLE_CLASS).Create(ref prm, 0, 0, out err, out ret);
                    Aso.Check(err, "create class " + number);
                }
                catch (Exception) { try { go.TextDelete(tid); } catch (CliException) { } throw; }
            }
            if (!ClassExists(number)) throw new CliException("class " + number + " not found after create");
        }

        static void CreateType(int cls, int slot, Dictionary<int, string> text, List<int> langs)
        {
            var aso = AlarmAso();
            int id = TypeId(cls, slot);
            int className = ClassNameId(cls);
            using (var go = new Hmigo())
            {
                int tid = ConfigHelp.CreateText(go, text, langs);
                try
                {
                    object[] trow = ReadRec(aso, ENUM_ALARMDATA.ENUM_SINGLE_TYPE, 1);
                    if (trow.Length != 22) throw new CliException("unsupported type record (" + trow.Length + " fields, expected 22)");
                    trow[0] = id; trow[1] = tid;
                    object prm = trow, err, ret;
                    aso.GetRwInterface(ENUM_ALARMDATA.ENUM_SINGLE_TYPE).Create(ref prm, 0, 0, out err, out ret);
                    Aso.Check(err, "create type " + id);
                    // enter the type in the class (TYP_1..TYP_16 are fields 8..23)
                    object[] crow = ReadRec(aso, ENUM_ALARMDATA.ENUM_SINGLE_CLASS, className);
                    crow[7 + slot] = id;
                    object key = new object[] { className }, cprm = crow, e2;
                    aso.GetRwInterface(ENUM_ALARMDATA.ENUM_SINGLE_CLASS).Modify(ref key, ref cprm, 0, out e2);
                    Aso.Check(e2, "enter type " + id + " in class " + cls);
                }
                catch (Exception) { try { go.TextDelete(tid); } catch (CliException) { } throw; }
            }
            if (!TypeExists(id)) throw new CliException("type " + id + " not found after create");
        }

        static int ClassAdd(Args a, Dictionary<string, object> data)
        {
            int n = a.Int("number", 0);
            if (!int.TryParse(a.Need(0, "class"), out n) || n < 2 || n > 16) throw new CliException("class: 2..16 (class 1 exists, 17+ are system classes)");
            data["class"] = n;
            if (ClassExists(n)) { data["result"] = "exists"; return 0; }
            var langs = ConfigHelp.Languages();
            var text = ConfigHelp.FromOptions(a, langs);
            if (text.Count == 0) throw new CliException("needs a name: --text \"...\" and/or --lang \"2052=...;1033=...\"");
            if (Program.DryRun) { data["result"] = "would create the class"; return 0; }
            CreateClass(n, text, langs);
            data["result"] = "created; add types with 'alarm type-add " + n + " <slot>'";
            return 0;
        }

        static int ClassDelete(Args a, Dictionary<string, object> data)
        {
            int n;
            if (!int.TryParse(a.Need(0, "class"), out n) || n < 2 || n > 16) throw new CliException("class: 2..16 (only user classes can be deleted)");
            data["class"] = n;
            if (!ClassExists(n)) { data["result"] = "not present"; return 0; }
            if (Backend.Query("SELECT 1 AS x FROM MSMsgs WHERE CLASS = @p0", n).Count > 0) throw new CliException("class " + n + " is used by messages: delete them first ('alarm list')");
            if (Program.DryRun) { data["result"] = "would delete the class and its types"; return 0; }
            var aso = AlarmAso();
            int nameId = ClassNameId(n);
            var typeRows = Backend.Query("SELECT ID, NAME FROM MSType WHERE (ID - 1) / 16 + 1 = @p0", n);
            using (var go = new Hmigo())
            {
                foreach (var t in typeRows)
                {
                    object k = new object[] { Convert.ToInt32(t["ID"]) }, err;
                    aso.GetRwInterface(ENUM_ALARMDATA.ENUM_SINGLE_TYPE).Remove(ref k, 0, out err);
                    Aso.Check(err, "remove type " + t["ID"]);
                    try { go.TextDelete(Convert.ToInt32(t["NAME"])); } catch (CliException) { }
                }
                object ck = new object[] { nameId }, cerr;
                aso.GetRwInterface(ENUM_ALARMDATA.ENUM_SINGLE_CLASS).Remove(ref ck, 0, out cerr);
                Aso.Check(cerr, "remove class " + n);
                try { go.TextDelete(nameId); } catch (CliException) { }
            }
            if (ClassExists(n)) throw new CliException("class " + n + " still present after delete");
            data["result"] = "deleted (" + typeRows.Count + " type(s))";
            return 0;
        }

        static int TypeAdd(Args a, Dictionary<string, object> data)
        {
            int cls, slot;
            if (!int.TryParse(a.Need(0, "class"), out cls) || !int.TryParse(a.Need(1, "slot"), out slot)) throw new CliException("class and slot are numbers");
            int id = TypeId(cls, slot);
            data["class"] = cls; data["slot"] = slot; data["type"] = id;
            if (!ClassExists(cls)) throw new CliException("class " + cls + " does not exist ('alarm class-add')");
            if (TypeExists(id)) { data["result"] = "exists"; return 0; }
            var langs = ConfigHelp.Languages();
            var text = ConfigHelp.FromOptions(a, langs);
            if (text.Count == 0) throw new CliException("needs a name: --text \"...\" and/or --lang \"2052=...;1033=...\"");
            if (Program.DryRun) { data["result"] = "would create the type"; return 0; }
            CreateType(cls, slot, text, langs);
            data["result"] = "created";
            return 0;
        }

        static int TypeDelete(Args a, Dictionary<string, object> data)
        {
            int cls, slot;
            if (!int.TryParse(a.Need(0, "class"), out cls) || !int.TryParse(a.Need(1, "slot"), out slot)) throw new CliException("class and slot are numbers");
            int id = TypeId(cls, slot);
            data["type"] = id;
            if (cls > 16) throw new CliException("only user classes (1..16) can be changed");
            if (!TypeExists(id)) { data["result"] = "not present"; return 0; }
            if (Backend.Query("SELECT 1 AS x FROM MSMsgs WHERE [TYPE] = @p0", id).Count > 0) throw new CliException("type " + id + " is used by messages: delete them first");
            if (Program.DryRun) { data["result"] = "would delete the type"; return 0; }
            var aso = AlarmAso();
            var nameRow = Backend.Query("SELECT NAME FROM MSType WHERE ID = @p0", id);
            object k = new object[] { id }, err;
            aso.GetRwInterface(ENUM_ALARMDATA.ENUM_SINGLE_TYPE).Remove(ref k, 0, out err);
            Aso.Check(err, "remove type " + id);
            if (ClassExists(cls))
            {
                int className = ClassNameId(cls);
                object[] crow = ReadRec(aso, ENUM_ALARMDATA.ENUM_SINGLE_CLASS, className);
                crow[7 + slot] = 0;
                object key = new object[] { className }, cprm = crow, e2;
                aso.GetRwInterface(ENUM_ALARMDATA.ENUM_SINGLE_CLASS).Modify(ref key, ref cprm, 0, out e2);
                Aso.Check(e2, "clear type in class " + cls);
            }
            using (var go = new Hmigo()) try { go.TextDelete(Convert.ToInt32(nameRow[0]["NAME"])); } catch (CliException) { }
            if (TypeExists(id)) throw new CliException("type " + id + " still present after delete");
            data["result"] = "deleted";
            return 0;
        }

        // ------------------------------------------------------------------ config: plan / apply / verify
        static int Apply(Args a, Dictionary<string, object> data, bool dry, bool verifyOnly)
        {
            var cfg = ConfigHelp.Load(a, "alarm.json");
            var langs = ConfigHelp.Languages();
            int disp = ConfigHelp.DisplayLanguage();
            bool replace = a.Flag("replace");
            var todo = new List<object>(); var diffs = new List<object>(); var done = new List<object>();
            int ok = 0;

            // classes and types
            foreach (var c in ConfigHelp.List(cfg, "classes"))
            {
                int n = ConfigHelp.Int(c, "number", 0);
                var ctext = ConfigHelp.ParseText(c.ContainsKey("text") ? c["text"] : null, langs);
                if (!ClassExists(n))
                {
                    if (verifyOnly) { diffs.Add("class " + n + " missing"); continue; }
                    todo.Add("class " + n);
                    if (!dry) { if (ctext.Count == 0) throw new CliException("class " + n + ": needs a text"); CreateClass(n, ctext, langs); done.Add("class " + n + " created"); }
                }
                else ok++;
                foreach (var t in ConfigHelp.List(c, "types"))
                {
                    int slot = ConfigHelp.Int(t, "slot", 0);
                    int id = TypeId(n, slot);
                    if (TypeExists(id)) { ok++; continue; }
                    if (verifyOnly) { diffs.Add("type " + id + " (class " + n + " slot " + slot + ") missing"); continue; }
                    todo.Add("type " + id + " (class " + n + " slot " + slot + ")");
                    if (!dry)
                    {
                        var ttext = ConfigHelp.ParseText(t.ContainsKey("text") ? t["text"] : null, langs);
                        if (ttext.Count == 0) throw new CliException("type " + id + ": needs a text");
                        CreateType(n, slot, ttext, langs); done.Add("type " + id + " created");
                    }
                }
            }

            // messages
            foreach (var m in ConfigHelp.List(cfg, "messages"))
            {
                var msg = new Msg { Number = ConfigHelp.Int(m, "number", 0), Class = ConfigHelp.Int(m, "class", 1), Tag = ConfigHelp.Str(m, "tag"), Bit = ConfigHelp.Int(m, "bit", 0) };
                msg.Type = m.ContainsKey("type") ? ConfigHelp.Int(m, "type", 0) : TypeId(msg.Class, ConfigHelp.Int(m, "slot", 1));
                msg.Text = ConfigHelp.ParseText(m.ContainsKey("text") ? m["text"] : null, langs);
                var cur = Messages(disp, "WHERE m.NR = @p0", msg.Number);
                if (cur.Count == 0)
                {
                    if (verifyOnly) { diffs.Add("message " + msg.Number + " missing"); continue; }
                    todo.Add("message " + msg.Number);
                    if (!dry) { CheckMsg(msg); CreateMsg(msg, langs); done.Add("message " + msg.Number + " created"); }
                    continue;
                }
                var c0 = cur[0];
                var why = new List<string>();
                if (Convert.ToInt32(c0["class"]) != msg.Class) why.Add("class " + c0["class"] + " != " + msg.Class);
                if (Convert.ToInt32(c0["type"]) != msg.Type) why.Add("type " + c0["type"] + " != " + msg.Type);
                string curTag = c0["tag"] is DBNull ? "" : Convert.ToString(c0["tag"]);
                if (!string.Equals(curTag, msg.Tag ?? "", StringComparison.Ordinal)) why.Add("tag '" + curTag + "' != '" + (msg.Tag ?? "") + "'");
                if (!string.IsNullOrEmpty(msg.Tag) && Convert.ToInt32(c0["bit"]) != msg.Bit) why.Add("bit " + c0["bit"] + " != " + msg.Bit);
                int textId = Convert.ToInt32(c0["text_id"]);
                var textDiff = new List<int>();
                foreach (var kv in msg.Text) if (ConfigHelp.TextOf(textId, kv.Key) != kv.Value) textDiff.Add(kv.Key);
                if (why.Count > 0)
                {
                    if (verifyOnly || !replace) { diffs.Add("message " + msg.Number + ": " + string.Join("; ", why) + (verifyOnly ? "" : " (use --replace to re-create)")); continue; }
                    todo.Add("message " + msg.Number + " re-create (" + string.Join("; ", why) + ")");
                    if (!dry)
                    {
                        CheckMsg(msg);
                        using (var go = new Hmigo()) { go.AlarmDelete(msg.Number); if (textId > 0) go.TextDelete(textId); }
                        CreateMsg(msg, langs); done.Add("message " + msg.Number + " re-created");
                    }
                    continue;
                }
                if (textDiff.Count > 0)
                {
                    if (verifyOnly) { diffs.Add("message " + msg.Number + ": text differs in " + string.Join(",", textDiff)); continue; }
                    todo.Add("message " + msg.Number + " text (" + string.Join(",", textDiff) + ")");
                    if (!dry) using (var go = new Hmigo()) { foreach (int l in textDiff) go.TextModify(l, textId, msg.Text[l]); done.Add("message " + msg.Number + " text updated"); }
                    continue;
                }
                ok++;
            }

            data["unchanged"] = ok;
            if (todo.Count > 0) data[dry && !verifyOnly ? "would_do" : "to_do"] = todo;
            if (done.Count > 0) data["done"] = done;
            if (diffs.Count > 0) { data["differences"] = diffs; return 1; }
            if (!dry && !verifyOnly)
            {
                // read back what was written
                var again = new Dictionary<string, object>();
                var args2 = Args.Parse(new List<string>(), "config=,replace");
                if (a.Opt("config") != null) args2.Options["config"] = a.Opt("config");
                int rc = Apply(args2, again, true, true);
                if (rc != 0) { data["differences_after_apply"] = again.ContainsKey("differences") ? again["differences"] : null; return 1; }
                data["verify"] = "ok";
            }
            data["result"] = dry && !verifyOnly ? (todo.Count == 0 ? "nothing to do" : todo.Count + " change(s) planned") : verifyOnly ? "matches the project" : "applied";
            return 0;
        }
    }
}