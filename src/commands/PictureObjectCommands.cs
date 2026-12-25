using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Commands
{
    /// <summary>
    /// Building blocks for pictures, all through the Graphics Designer COM interface: add any object or ActiveX control, change properties of
    /// many objects, attach a VBS action to an event, clone a picture. Backup first, saved by the Graphics Designer, nothing saved when a step fails.
    /// </summary>
    public static class PictureObjectCommands
    {
        const string Var2Tag = "{A3F69593-8AB0-11D2-A440-00A0C9DBB64E}";   // online tag provider of the trend controls

        public static void Register(Registry r)
        {
            r.Add(new Command { Group = "picture", Name = "add-object", Usage = "<picture.Pdl> <type> <name>", Options = "rect=,set=,trend=,columns=", Mutating = true,
                Summary = "Add an object: type text|rect|roundrect|ellipse|line|polyline|polygon|iofield|button|bar|graphic|status or any HMI... type, or an ActiveX control: trend|alarm|table|functiontrend or a ProgID. " +
                          "--rect x,y,w,h; --set \"Prop=value;Prop=#RRGGBB\" (colours #RRGGBB, yes / no as true / false); controls: --trend \"Name=Tag,#color,width,dash;...\" (online tags), --columns Time,Text1 (alarm control)",
                Run = AddObject });
            r.Add(new Command { Group = "picture", Name = "set-props", Usage = "<picture.Pdl>", Options = "match=,type=,set=", Mutating = true,
                Summary = "Set properties of many objects: --match name (regex, or a pattern like btn_* with * and ?) [--type HMIButton] --set \"BackColor=#00B45A;Visible=true\"; all objects are checked first, nothing is changed when one fails",
                Run = SetProps });
            r.Add(new Command { Group = "picture", Name = "set-script", Usage = "<picture.Pdl> <object> <event>", Options = "file=,code=,replace,add", Mutating = true,
                Summary = "Attach a VBS action to an object event (OnClick, OnLButtonDown ...): the body from --file or --code; --replace removes the object's VBS actions on that event first; compiled before saving",
                Run = SetScript });
            r.Add(new Command { Group = "picture", Name = "clone", Usage = "<source.Pdl> <new.Pdl>", Options = "rename=,force", Mutating = true,
                Summary = "Copy a picture; --rename old=new renames the objects whose names contain 'old' (scripts that call ScreenItems(\"old...\") are not rewritten); --force overwrites (backup first)",
                Run = Clone });
        }

        // ------------------------------------------------------------------ type names
        static readonly Dictionary<string, string> Types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "text", "HMIStaticText" }, { "rect", "HMIRectangle" }, { "rectangle", "HMIRectangle" }, { "roundrect", "HMIRoundRectangle" }, { "ellipse", "HMIEllipse" }, { "circle", "HMIEllipse" },
            { "line", "HMILine" }, { "polyline", "HMIPolyline" }, { "polygon", "HMIPolygon" }, { "iofield", "HMIIOField" }, { "button", "HMIButton" }, { "bar", "HMIBar" },
            { "graphic", "HMIGraphicObject" }, { "status", "HMIStatusDisplay" }, { "textlist", "HMITextList" }, { "checkbox", "HMICheckBox" }, { "radiobox", "HMIRadioBox" }, { "slider", "HMISlider" }
        };
        static readonly Dictionary<string, string> Controls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "trend", "CCAxOnlineTrendControl.AxOnlineTrendControl" }, { "alarm", "CCAxAlarmControl.AxAlarmControl" }, { "table", "CCAxOnlineTableControl.AxOnlineTableControl" },
            { "functiontrend", "CCAxFunctionTrendControl.AxFunctionTrendControl" }
        };

        // ------------------------------------------------------------------ helpers
        static HMIProperty FindProp(HMIObject o, string name)
        {
            try { HMIProperty p = o.Properties[name]; if (p != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p; }
            catch (COMException) { }
            catch (ArgumentException) { }
            return null;
        }

        static object Current(HMIProperty p) { try { return p.value; } catch (COMException) { return null; } }

        static HMIObject FindObject(Document d, string name)
        {
            try { return d.HMIObjects[name]; } catch (COMException) { } catch (ArgumentException) { }
            return null;
        }

        static int[] Rect(string spec)
        {
            if (spec == null) return null;
            var p = spec.Split(',');
            int[] r = new int[4];
            if (p.Length != 4) throw new CliException("--rect needs x,y,w,h");
            for (int i = 0; i < 4; i++) if (!int.TryParse(p[i].Trim(), out r[i])) throw new CliException("--rect needs whole numbers x,y,w,h: " + spec);
            if (r[2] < 1 || r[3] < 1) throw new CliException("--rect: width and height must be at least 1");
            return r;
        }

        static void CheckName(string name)
        {
            if (!Regex.IsMatch(name, @"^[\w\u4e00-\u9fff\-]+$")) throw new CliException("object name '" + name + "': letters, digits, '_' and '-' only (no spaces or dots)");
        }

        /// <summary>The picture opened for writing; closed again by the caller when it was opened here. Call Backup right before saving.</summary>
        static Document OpenForWrite(string picture, Dictionary<string, object> data, out bool here)
        {
            Application app = Backend.Designer();
            Document d = Backend.Open(app, picture, true, out here);
            if (!here && d.Modified) Console.WriteLine(picture + ": had unsaved edits in the Designer; they are saved too");
            return d;
        }

        /// <summary>Copies the picture file to backups\picture (the name carries the time to the second, like every other backup: a second command in the same second takes the next free second).</summary>
        static void Backup(string picture, Dictionary<string, object> data)
        {
            string src = Path.Combine(Backend.Settings.GracsDir, picture);
            if (!File.Exists(src)) return;
            DateTime t = DateTime.Now; string backup;
            do { backup = Path.Combine(Backend.BackupDir("picture"), Path.GetFileNameWithoutExtension(picture) + "_" + t.ToString("yyyyMMdd_HHmmss") + ".Pdl"); t = t.AddSeconds(1); } while (File.Exists(backup));
            using (Prof.Scope("picture: backup copy")) File.Copy(src, backup, false);
            data["backup"] = backup;
        }

        static void SaveDoc(Document d) { using (Prof.Scope("picture: Save")) d.Save(); }

        static void CloseHere(Document d, bool here)
        {
            if (!here) return;
            using (Prof.Scope("picture: Close")) { try { d.Close(); } catch (COMException) { } }
        }

        static string Pdl(string picture)
        {
            if (picture.IndexOfAny(new[] { '\\', '/', ':' }) >= 0) throw new CliException("give a picture name, not a path: " + picture);
            return picture.EndsWith(".pdl", StringComparison.OrdinalIgnoreCase) ? picture : picture + ".Pdl";
        }

        /// <summary>Assigns the pairs; every problem is collected (nothing is saved when there is one).</summary>
        static void Assign(HMIObject o, List<KeyValuePair<string, string>> sets, List<string> errors)
        {
            foreach (var kv in sets)
            {
                HMIProperty p = FindProp(o, kv.Key);
                if (p == null) { errors.Add(o.ObjectName.value + " (" + o.Type + ") has no property " + kv.Key); continue; }
                try { p.value = PropValue.Parse(kv.Value, Current(p)); }
                catch (CliException ex) { errors.Add(o.ObjectName.value + "." + kv.Key + ": " + ex.Message); }
                catch (COMException ex) { errors.Add(o.ObjectName.value + "." + kv.Key + " = " + kv.Value + ": " + Aso.Wrap("set", ex).Message); }
            }
        }

        static void Put(HMIObject o, string name, object v, List<string> errors)
        {
            try { o.Properties[name].value = v; }
            catch (COMException ex) { errors.Add(o.ObjectName.value + "." + name + " = " + v + ": 0x" + ((uint)ex.ErrorCode).ToString("X8")); }
        }

        static string Str(HMIObject o, string name) { try { return Convert.ToString(o.Properties[name].value); } catch (COMException) { return null; } }

        // ------------------------------------------------------------------ add-object
        static int AddObject(Args a, Dictionary<string, object> data)
        {
            string picture = Pdl(a.Need(0, "picture.Pdl")), type = a.Need(1, "type"), name = a.Need(2, "name");
            CheckName(name);
            int[] rect = Rect(a.Opt("rect"));
            var sets = PropValue.Pairs(a.Opt("set"), "set");
            string progId = null, hmiType = null;
            if (Controls.TryGetValue(type, out progId)) { }
            else if (type.IndexOf('.') > 0) progId = type;
            else if (!Types.TryGetValue(type, out hmiType)) hmiType = type.StartsWith("HMI", StringComparison.Ordinal) ? type : null;
            if (progId == null && hmiType == null) throw new CliException("unknown type '" + type + "': " + string.Join(", ", Types.Keys) + ", an HMI... type, " + string.Join(", ", Controls.Keys) + " or an ActiveX ProgID");
            if (progId != null && Type.GetTypeFromProgID(progId, false) == null) throw new CliException("ActiveX control " + progId + " is not registered on this PC");
            if ((a.Opt("trend") != null || a.Opt("columns") != null) && progId == null) throw new CliException("--trend and --columns are for the trend / alarm controls");
            if (a.Opt("trend") != null && progId != Controls["trend"] && progId != Controls["functiontrend"]) throw new CliException("--trend is for the trend control");
            if (a.Opt("columns") != null && progId != Controls["alarm"]) throw new CliException("--columns is for the alarm control");
            data["picture"] = picture; data["object"] = name; data["type"] = hmiType ?? progId;
            if (!File.Exists(Path.Combine(Backend.Settings.GracsDir, picture))) throw new CliException("picture not found: " + Path.Combine(Backend.Settings.GracsDir, picture));
            if (Program.DryRun) { data["result"] = "would add " + (hmiType ?? progId) + " " + name + " to " + picture; return 0; }

            bool here;
            Document d = OpenForWrite(picture, data, out here);
            HMIObject o = null; bool saved = false;
            try
            {
                if (FindObject(d, name) != null) throw new CliException("object exists: " + name);
                o = progId != null ? d.HMIObjects.AddActiveXControl(name, progId) : d.HMIObjects.AddHMIObject(name, hmiType);
                var errors = new List<string>();
                if (rect != null) { Put(o, "Left", rect[0], errors); Put(o, "Top", rect[1], errors); Put(o, "Width", rect[2], errors); Put(o, "Height", rect[3], errors); }
                Assign(o, sets, errors);
                if (a.Opt("trend") != null) Trends(o, a.Opt("trend"), errors);
                if (a.Opt("columns") != null) Columns(o, a.Opt("columns"), errors);
                if (errors.Count > 0) throw new CliException(errors.Count + " problem(s), nothing saved:\r\n  " + string.Join("\r\n  ", errors));
                d.Selection.DeselectAll();
                Backup(picture, data);
                SaveDoc(d); saved = true;
                data["properties"] = o.Properties.Count;
                Console.WriteLine("saved " + picture + ": added " + (hmiType ?? progId) + " " + name);
                return 0;
            }
            finally
            {
                if (!saved && o != null && !here) { try { o.Delete(); } catch (COMException) { } }
                CloseHere(d, here);
            }
        }

        /// <summary>"Name=Tag,#color,width,dash;..." -> trends of an online trend control (tags of the project; the first trend is the control's default one).</summary>
        static void Trends(HMIObject o, string spec, List<string> errors)
        {
            string win = null, tax = null, vax = null; int i = 0;
            foreach (string item in spec.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int e = item.IndexOf('=');
                if (e <= 0) { errors.Add("--trend needs Name=Tag[,#color[,width[,dash]]]: " + item); continue; }
                string tname = item.Substring(0, e).Trim();
                string[] f = item.Substring(e + 1).Split(',');
                string tag = f[0].Trim();
                if (tag.Length == 0) { errors.Add("--trend " + tname + ": tag missing"); continue; }
                if (i == 0) { Put(o, "TrendIndex", 0, errors); Put(o, "TrendRename", tname, errors); win = Str(o, "TrendTrendWindow"); tax = Str(o, "TrendTimeAxis"); vax = Str(o, "TrendValueAxis"); }
                else { Put(o, "TrendAdd", tname, errors); Put(o, "TrendIndex", i, errors); Put(o, "TrendTrendWindow", win, errors); Put(o, "TrendTimeAxis", tax, errors); Put(o, "TrendValueAxis", vax, errors); }
                Put(o, "TrendProvider", 2, errors); Put(o, "TrendProviderCLSID", Var2Tag, errors); Put(o, "TrendTagName", tag, errors);
                if (f.Length > 1 && f[1].Trim().Length > 0) { if (PropValue.IsColor(f[1].Trim())) Put(o, "TrendColor", PropValue.Color(f[1].Trim()), errors); else errors.Add("--trend " + tname + ": colour must be #RRGGBB: " + f[1]); }
                int w; if (f.Length > 2 && f[2].Trim().Length > 0) { if (int.TryParse(f[2].Trim(), out w) && w > 0) Put(o, "TrendLineWidth", w, errors); else errors.Add("--trend " + tname + ": width must be a whole number: " + f[2]); }
                if (f.Length > 3 && f[3].Trim().Equals("dash", StringComparison.OrdinalIgnoreCase)) Put(o, "TrendLineStyle", 1, errors);
                i++;
            }
        }

        /// <summary>Alarm control: message blocks shown as columns. Columns not listed are removed, missing ones are appended (existing columns keep their order).</summary>
        static void Columns(HMIObject o, string spec, List<string> errors)
        {
            var want = spec.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
            var blocks = new List<string>();
            try { int n = Convert.ToInt32(o.Properties["MessageBlockCount"].value); for (int i = 0; i < n; i++) { o.Properties["MessageBlockIndex"].value = i; blocks.Add(Convert.ToString(o.Properties["MessageBlockName"].value)); } }
            catch (COMException ex) { errors.Add("alarm control: cannot read the message blocks: 0x" + ((uint)ex.ErrorCode).ToString("X8")); return; }
            foreach (string w in want)
            {
                int ix = blocks.FindIndex(b => string.Equals(b, w, StringComparison.OrdinalIgnoreCase));
                if (ix < 0) { errors.Add("--columns: no message block '" + w + "' (" + string.Join(", ", blocks.Take(12)) + " ...)"); continue; }
                Put(o, "MessageBlockIndex", ix, errors); Put(o, "MessageBlockSelected", true, errors);
            }
            var cur = new List<string>();
            try { int n = Convert.ToInt32(o.Properties["MessageColumnCount"].value); for (int i = 0; i < n; i++) { o.Properties["MessageColumnIndex"].value = i; cur.Add(Convert.ToString(o.Properties["MessageColumnName"].value)); } }
            catch (COMException ex) { errors.Add("alarm control: cannot read the columns: 0x" + ((uint)ex.ErrorCode).ToString("X8")); return; }
            foreach (string c in cur) if (!want.Any(w => string.Equals(w, c, StringComparison.OrdinalIgnoreCase)) && cur.Count > 1) Put(o, "MessageColumnRemove", c, errors);
            foreach (string w in want) if (!cur.Any(c => string.Equals(w, c, StringComparison.OrdinalIgnoreCase))) Put(o, "MessageColumnAdd", blocks.FirstOrDefault(b => string.Equals(b, w, StringComparison.OrdinalIgnoreCase)) ?? w, errors);
        }

        // ------------------------------------------------------------------ set-props
        static Regex NameMatcher(string pattern)
        {
            bool glob = Regex.IsMatch(pattern, @"^[\w\u4e00-\u9fff\-\*\?]+$") && pattern.IndexOfAny(new[] { '*', '?' }) >= 0;
            return new Regex(glob ? "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$" : pattern);
        }

        static int SetProps(Args a, Dictionary<string, object> data)
        {
            string picture = Pdl(a.Need(0, "picture.Pdl"));
            if (a.Opt("match") == null) throw new CliException("--match <name pattern> is required (regex, or btn_* style)");
            var sets = PropValue.Pairs(a.Opt("set"), "set");
            if (sets.Count == 0) throw new CliException("--set \"Property=value;...\" is required");
            Regex rx = NameMatcher(a.Opt("match"));
            string type = a.Opt("type");
            bool here;
            Application app = Backend.Designer();
            Document d = Program.DryRun ? Backend.Open(app, picture, false, out here) : OpenForWrite(picture, data, out here);
            bool saved = false;
            var undo = new List<Action>();
            try
            {
                var hits = new List<HMIObject>();
                // the names come from one pass inside the Designer; only the objects that match are then fetched by name (one call each)
                List<string> fast = Inspect.FastNames(d, rx, type);
                if (fast != null) { foreach (string n in fast) { HMIObject o = FindObject(d, n); if (o != null) hits.Add(o); } }
                else
                    foreach (HMIObject o in d.HMIObjects)
                    {
                        string n = Convert.ToString(o.ObjectName.value);
                        if (!rx.IsMatch(n)) continue;
                        if (!string.IsNullOrEmpty(type) && !string.Equals(o.Type, type, StringComparison.OrdinalIgnoreCase)) continue;
                        hits.Add(o);
                    }
                if (hits.Count == 0) throw new CliException("no object of " + picture + " matches " + a.Opt("match") + (type != null ? " with type " + type : ""));
                // phase 1: every object has every property and every value parses (nothing is changed yet)
                var plan = new List<KeyValuePair<HMIProperty, object>>(); var errors = new List<string>();
                foreach (HMIObject o in hits)
                    foreach (var kv in sets)
                    {
                        HMIProperty p = FindProp(o, kv.Key);
                        if (p == null) { errors.Add(o.ObjectName.value + " (" + o.Type + ") has no property " + kv.Key); continue; }
                        try { plan.Add(new KeyValuePair<HMIProperty, object>(p, PropValue.Parse(kv.Value, Current(p)))); }
                        catch (CliException ex) { errors.Add(o.ObjectName.value + "." + kv.Key + ": " + ex.Message); }
                    }
                data["matched"] = hits.Count; data["objects"] = hits.Take(60).Select(o => (object)Convert.ToString(o.ObjectName.value)).ToList();
                if (errors.Count > 0) throw new CliException(errors.Count + " problem(s), nothing changed (narrow the match, or add --type):\r\n  " + string.Join("\r\n  ", errors.Take(25)) + (errors.Count > 25 ? "\r\n  ..." : ""));
                if (Program.DryRun) { data["result"] = "would set " + sets.Count + " property(ies) on " + hits.Count + " object(s)"; return 0; }
                // phase 2: assign; the old values are kept so that a failure puts everything back
                foreach (var step in plan)
                {
                    object old = Current(step.Key); HMIProperty p = step.Key;
                    try { p.value = step.Value; undo.Add(() => { try { p.value = old; } catch (COMException) { } }); }
                    catch (COMException ex) { throw new CliException("setting " + p.Name + " failed: " + Aso.Wrap("set", ex).Message + " (all earlier changes were put back)"); }
                }
                d.Selection.DeselectAll();
                Backup(picture, data);
                SaveDoc(d); saved = true;
                data["changed"] = plan.Count;
                Console.WriteLine("saved " + picture + ": " + plan.Count + " value(s) on " + hits.Count + " object(s)");
                return 0;
            }
            finally
            {
                if (!saved && !here) foreach (var u in undo) u();   // a picture the user has open in the Designer: put the values back
                CloseHere(d, here);
            }
        }

        // ------------------------------------------------------------------ set-script
        static int SetScript(Args a, Dictionary<string, object> data)
        {
            string picture = Pdl(a.Need(0, "picture.Pdl")), name = a.Need(1, "object"), ev = a.Need(2, "event");
            string code = a.Opt("code"), file = a.Opt("file");
            if ((code == null) == (file == null)) throw new CliException("give the VBS body with --file <script.vbs> or --code \"...\" (the code inside the event's Sub)");
            if (a.Flag("replace") && a.Flag("add")) throw new CliException("--replace and --add exclude each other");
            if (file != null)
            {
                file = Path.GetFullPath(file);
                if (!File.Exists(file)) throw new CliException("script file not found: " + file);
                code = File.ReadAllText(file, Encoding.UTF8);
            }
            code = Regex.Replace(code, "(?<!\r)\n", "\r\n");
            if (code.Trim().Length == 0) throw new CliException("the script is empty");
            data["picture"] = picture; data["object"] = name;
            bool here;
            Application app = Backend.Designer();
            Document d = Program.DryRun ? Backend.Open(app, picture, false, out here) : OpenForWrite(picture, data, out here);
            bool saved = false; HMIEvent hit = null; HMIObject o = null; var removed = 0;
            try
            {
                o = FindObject(d, name);
                if (o == null) throw new CliException("object not found: " + name);
                var names = new List<string>();
                foreach (HMIEvent e in o.Events) { names.Add(e.EventName); if (string.Equals(e.EventName, ev, StringComparison.OrdinalIgnoreCase)) hit = e; }
                if (hit == null) throw new CliException(name + " (" + o.Type + ") has no event '" + ev + "'; events: " + string.Join(", ", names));
                data["event"] = hit.EventName;
                var scripts = new List<IHMIScriptInfo>();
                foreach (HMIActionDynamic ad in Modules.Nav.Kit.Actions(hit)) { var si = ad as IHMIScriptInfo; if (si != null) scripts.Add(si); }   // an empty collection throws when enumerated
                data["existing_vbs_actions"] = scripts.Count;
                if (scripts.Count > 0 && !a.Flag("replace") && !a.Flag("add")) throw new CliException(name + "." + hit.EventName + " already has " + scripts.Count + " VBS action(s): add --replace to replace them or --add to append another");
                if (Program.DryRun) { data["result"] = "would " + (a.Flag("replace") ? "replace " + scripts.Count + " VBS action(s) with" : "add") + " a script of " + code.Split('\n').Length + " line(s)"; return 0; }
                if (a.Flag("replace")) foreach (var si in scripts) { si.Delete(); removed++; }
                try { Modules.Nav.Designer.EventScript(o, hit.EventName, code); }
                catch (COMException ex) { throw new CliException("the Graphics Designer did not accept the script (0x" + ((uint)ex.ErrorCode).ToString("X8") + "), usually a syntax error; nothing saved" + (removed > 0 ? " (the earlier VBS action stays: the picture is only changed when everything works)" : "")); }
                catch (InvalidOperationException ex) { throw new CliException(ex.Message + "; nothing saved"); }
                d.Selection.DeselectAll();
                Backup(picture, data);
                SaveDoc(d); saved = true;
                data["removed"] = removed;
                Console.WriteLine("saved " + picture + ": " + name + "." + hit.EventName + " now runs the script (compiled)");
                return 0;
            }
            finally { CloseHere(d, here); }
        }

        // ------------------------------------------------------------------ clone
        static int Clone(Args a, Dictionary<string, object> data)
        {
            string src = Pdl(a.Need(0, "source.Pdl")), dst = Pdl(a.Need(1, "new.Pdl"));
            string rename = a.Opt("rename"); string oldPart = null, newPart = null;
            if (rename != null)
            {
                int e = rename.IndexOf('=');
                if (e <= 0) throw new CliException("--rename needs old=new");
                oldPart = rename.Substring(0, e); newPart = rename.Substring(e + 1);
                if (oldPart.Length == 0) throw new CliException("--rename: the part to replace is empty");
                CheckName(newPart.Length == 0 ? "x" : newPart);
            }
            string gracs = Backend.Settings.GracsDir, from = Path.Combine(gracs, src), to = Path.Combine(gracs, dst);
            if (!File.Exists(from)) throw new CliException("picture not found: " + from);
            if (string.Equals(src, dst, StringComparison.OrdinalIgnoreCase)) throw new CliException("source and new picture are the same");
            if (File.Exists(to) && !a.Flag("force")) throw new CliException("picture exists: " + to + " (use --force to overwrite)");
            data["source"] = src; data["picture"] = dst;
            if (System.Diagnostics.Process.GetProcessesByName("Grafexe").Length > 0)
                foreach (Document od in Backend.Designer().Documents)
                    if (string.Equals(od.Name, src, StringComparison.OrdinalIgnoreCase) && od.Modified) throw new CliException(src + " has unsaved edits in the Graphics Designer: the copy would not contain them (save or close it first)");
            if (Program.DryRun) { data["result"] = "would copy " + from + " to " + to + (rename != null ? " and rename objects " + oldPart + " -> " + newPart : ""); return 0; }
            bool existed = File.Exists(to);
            if (existed) { Backup(dst, data); data["previous_version"] = data["backup"]; }
            File.Copy(from, to, true);
            File.SetLastWriteTime(to, DateTime.Now);
            if (rename != null)
            {
                bool here; Application app = Backend.Designer();
                Document d = Backend.Open(app, dst, true, out here);
                bool saved = false;
                try
                {
                    var all = new List<HMIObject>(); foreach (HMIObject o in d.HMIObjects) all.Add(o);
                    var names = new HashSet<string>(all.Select(o => Convert.ToString(o.ObjectName.value)), StringComparer.Ordinal);
                    var plan = new List<KeyValuePair<HMIObject, string>>(); var taken = new HashSet<string>(names, StringComparer.Ordinal);
                    foreach (HMIObject o in all)
                    {
                        string n = Convert.ToString(o.ObjectName.value);
                        if (n.IndexOf(oldPart, StringComparison.Ordinal) < 0) continue;
                        string nn = n.Replace(oldPart, newPart);
                        if (taken.Contains(nn) && nn != n) throw new CliException("renaming " + n + " to " + nn + " collides with an existing object (nothing renamed, no copy made)");
                        taken.Add(nn); plan.Add(new KeyValuePair<HMIObject, string>(o, nn));
                    }
                    foreach (var kv in plan) kv.Key.ObjectName.value = kv.Value;
                    d.Selection.DeselectAll();
                    SaveDoc(d); saved = true;
                    data["renamed"] = plan.Count;
                }
                finally
                {
                    CloseHere(d, here);
                    if (!saved)
                    {   // a renamed clone was asked for: do not leave a copy with the old names behind
                        try { if (existed) File.Copy((string)data["backup"], to, true); else File.Delete(to); } catch (IOException) { }
                    }
                }
            }
            data["result"] = "copied to " + to + "; the Runtime shows it after 'runtime restart' when it is used there";
            return 0;
        }
    }
}