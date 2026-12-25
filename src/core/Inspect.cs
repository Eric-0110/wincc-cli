using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using GRAFEXELib;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Core
{
    /// <summary>Read-only inspection of a Graphics Designer document.</summary>
    public static class Inspect
    {
        public static object Prop(object owner, string name)
        {
            HMIProperties all = owner is Document ? ((Document)owner).Properties : ((HMIObject)owner).Properties;
            using (Prof.Scope("Inspect.Prop"))
            {
                try
                {
                    HMIProperty p = all[name];
                    if (p != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.value;
                }
                catch (COMException) { }
                catch (ArgumentException) { }
            }
            return null;
        }

        static object Late(object com, string member)
        {
            try { return com.GetType().InvokeMember(member, BindingFlags.GetProperty, null, com, null); }
            catch (TargetInvocationException) { return null; }
            catch (MissingMethodException) { return null; }
            catch (COMException) { return null; }
        }

        /// <summary>Member name -> directly containing group.</summary>
        public static Dictionary<string, string> Parents(Document d)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (HMIObject o in d.HMIObjects)
            {
                if (o.Type != "HMIGroup") continue;
                var members = Late(o, "GroupedHMIObjects") as IEnumerable;
                if (members != null) foreach (HMIObject m in members) map[Convert.ToString(m.ObjectName.value)] = Convert.ToString(o.ObjectName.value);
            }
            return map;
        }

        public static Dictionary<string, object> Info(Document d)
        {
            var types = new SortedDictionary<string, object>(StringComparer.Ordinal);
            int n = 0;
            foreach (HMIObject o in d.HMIObjects) { n++; types[o.Type] = (types.ContainsKey(o.Type) ? (int)types[o.Type] : 0) + 1; }
            return new Dictionary<string, object> {
                { "picture", d.Name }, { "width", Prop(d, "Width") }, { "height", Prop(d, "Height") }, { "back_color", Prop(d, "BackColor") },
                { "objects", n }, { "types", new Dictionary<string, object>(types) }, { "modified", d.Modified } };
        }

        sealed class Rec { public string Name, Type, Text; public Dictionary<string, object> Row; }

        /// <summary>Every object of the document in one pass inside the Designer (VbaHost); null when the helper is not available.</summary>
        static List<Rec> FastRecs(Document d, string[] props, bool scripts)
        {
            if (!VbaHost.Enabled) return null;
            props = props ?? new string[0];
            var lines = VbaHost.Run(d.Application, "op=dump", "doc=" + d.Name, "props=" + string.Join(",", props), "scripts=" + (scripts ? "1" : "0"));
            if (lines == null) return null;
            var recs = new List<Rec>(lines.Count);
            int need = 9 + props.Length + (scripts ? 2 : 0);
            foreach (string ln in lines)
            {
                string[] f = ln.Split('\t');
                if (f.Length < need) return null;   // not the answer that was asked for: the COM path decides
                var r = new Rec { Name = VbaHost.Unesc(f[0]), Type = VbaHost.Unesc(f[1]), Text = VbaHost.Unesc(f[7]) };
                var row = new Dictionary<string, object> {
                    { "name", r.Name }, { "type", r.Type }, { "left", VbaHost.Untag(f[2]) }, { "top", VbaHost.Untag(f[3]) },
                    { "width", VbaHost.Untag(f[4]) }, { "height", VbaHost.Untag(f[5]) }, { "visible", VbaHost.Untag(f[6]) } };
                if (r.Text.Length > 0) row["text"] = r.Text;
                string g = VbaHost.Unesc(f[8]);
                if (g.Length > 0) row["group"] = g;
                for (int i = 0; i < props.Length; i++) { string p = props[i]; row[row.Keys.FirstOrDefault(k => string.Equals(k, p, StringComparison.OrdinalIgnoreCase)) ?? p] = VbaHost.Untag(f[9 + i]); }
                if (scripts) { row["actions"] = VbaHost.Unesc(f[9 + props.Length]); row["dynamics"] = VbaHost.Unesc(f[10 + props.Length]); }
                r.Row = row; recs.Add(r);
            }
            return recs;
        }

        static List<Dictionary<string, object>> Filter(List<Rec> recs, Regex rx, string type, int limit)
        {
            var list = new List<Dictionary<string, object>>();
            foreach (var r in recs)
            {
                if (!string.IsNullOrEmpty(type) && !string.Equals(r.Type, type, StringComparison.OrdinalIgnoreCase)) continue;
                if (rx != null && !rx.IsMatch(r.Name) && !rx.IsMatch(r.Text ?? "")) continue;
                list.Add(r.Row);
                if (limit > 0 && list.Count >= limit) break;
            }
            return list;
        }

        /// <summary>One object of a picture as the in-Designer dump reads it (name, type, geometry, visibility, text, group, requested properties).</summary>
        public sealed class ObjRow
        {
            public string Name, Type, Text, Group; public int X, Y, W, H; public bool Visible; public Dictionary<string, object> Row;
            public object P(string key) { object v; return Row.TryGetValue(key, out v) ? v : null; }
            public string S(string key) { return Convert.ToString(P(key)) ?? ""; }
        }

        /// <summary>Every object in one pass inside the Designer, in picture order, with the extra properties asked for; null when the helper is not available (the caller reads through COM).</summary>
        public static List<ObjRow> FastRows(Document d, params string[] props)
        {
            var recs = FastRecs(d, props ?? new string[0], false);
            if (recs == null) return null;
            var l = new List<ObjRow>(recs.Count);
            foreach (var r in recs)
            {
                Func<string, int> I = k => Convert.ToInt32(r.Row[k] ?? 0, CultureInfo.InvariantCulture);
                l.Add(new ObjRow { Name = r.Name, Type = r.Type, Text = r.Text, Group = r.Row.ContainsKey("group") ? Convert.ToString(r.Row["group"]) : null,
                    X = I("left"), Y = I("top"), W = I("width"), H = I("height"), Visible = Convert.ToBoolean(r.Row["visible"] ?? false), Row = r.Row });
            }
            return l;
        }

        /// <summary>Object names of the document that match (regex on the name, optional type), in picture order; null when the helper is not available.</summary>
        public static List<string> FastNames(Document d, Regex rx, string type)
        {
            var recs = FastRecs(d, null, false);
            if (recs == null) return null;
            return recs.Where(r => (string.IsNullOrEmpty(type) || string.Equals(r.Type, type, StringComparison.OrdinalIgnoreCase)) && rx.IsMatch(r.Name)).Select(r => r.Name).ToList();
        }

        /// <summary>Objects whose name or text matches; extra properties and event/dynamic counts on request.</summary>
        public static List<Dictionary<string, object>> Objects(Document d, string match, string type, string[] props, bool scripts, int limit)
        {
            var rx = string.IsNullOrEmpty(match) ? null : new Regex(match);
            var fast = FastRecs(d, props, scripts);
            if (fast != null) return Filter(fast, rx, type, limit);
            var list = new List<Dictionary<string, object>>();
            foreach (HMIObject o in d.HMIObjects)
            {
                string otype; using (Prof.Scope("objects: type")) otype = o.Type;   // one cheap call: filter by type before anything else is read
                if (!string.IsNullOrEmpty(type) && !string.Equals(otype, type, StringComparison.OrdinalIgnoreCase)) continue;
                string name; using (Prof.Scope("objects: name")) name = Convert.ToString(o.ObjectName.value);
                // ActiveX controls (trend, alarm ...) have hundreds of properties and no "Text": looking up a missing name makes the Designer
                // enumerate them all, which is what crashed it on some controls
                bool control = string.Equals(otype, "HMIActiveXControl", StringComparison.Ordinal);
                string text; using (Prof.Scope("objects: Text lookup")) text = control ? null : Convert.ToString(TextOf(o, otype));
                if (rx != null && !rx.IsMatch(name) && !rx.IsMatch(text ?? "")) continue;
                Dictionary<string, object> row;
                using (Prof.Scope("objects: geometry + visible"))   // HMIObject has these as members: one call each (a property lookup by name is three)
                    row = new Dictionary<string, object> {
                        { "name", name }, { "type", otype }, { "left", o.Left.value }, { "top", o.Top.value }, { "width", o.Width.value }, { "height", o.Height.value }, { "visible", o.Visible.value } };
                if (!string.IsNullOrEmpty(text)) row["text"] = text;
                string g;
                using (Prof.Scope("objects: group parent")) g = GroupName(o);
                if (g != null) row["group"] = g;
                // a requested property that only differs in case from a fixed column (Text / text, Visible / visible) fills that column: no duplicate keys
                using (Prof.Scope("objects: --props"))
                    foreach (string p in props ?? new string[0]) row[row.Keys.FirstOrDefault(k => string.Equals(k, p, StringComparison.OrdinalIgnoreCase)) ?? p] = Prop(o, p);
                if (scripts)
                {
                    using (Prof.Scope("objects: --scripts actions")) row["actions"] = Actions(o);
                    using (Prof.Scope("objects: --scripts dynamics (all properties)")) row["dynamics"] = Dynamics(o);
                }
                list.Add(row);
                if (limit > 0 && list.Count >= limit) break;
            }
            return list;
        }

        /// <summary>Types without a Text property (group, rectangle, line ...): objects of one type have the same properties, so the answer is asked once per type.</summary>
        static readonly HashSet<string> noText = new HashSet<string>(StringComparer.Ordinal);

        static object TextOf(HMIObject o, string otype)
        {
            if (otype != "HMIGroup" && noText.Contains(otype)) return null;   // a group has the properties of its members: asked per object
            using (Prof.Scope("Inspect.Prop"))
            {
                try
                {
                    HMIProperty p = o.Properties["Text"];
                    if (p != null && string.Equals(p.Name, "Text", StringComparison.OrdinalIgnoreCase)) { try { return p.value; } catch (COMException) { return null; } }
                }
                catch (COMException) { }
                catch (ArgumentException) { }
            }
            if (otype != "HMIGroup") noText.Add(otype);
            return null;
        }

        /// <summary>Name of the group that directly contains the object (null at top level): HMIObject.GroupParent, one call.</summary>
        static string GroupName(HMIObject o)
        {
            try { HMIObject g = o.GroupParent; return g == null ? null : Convert.ToString(g.ObjectName.value); }
            catch (COMException) { return null; }
            catch (ArgumentException) { return null; }
        }

        static string Actions(HMIObject o)
        {
            var names = new List<string>();
            foreach (HMIEvent e in o.Events) { int n = 0; try { n = e.Actions.Count; } catch (COMException) { } if (n > 0) names.Add(e.EventName + (n > 1 ? "x" + n : "")); }
            return string.Join(",", names);
        }

        static string Dynamics(HMIObject o)
        {
            var names = new List<string>();
            foreach (HMIProperty p in o.Properties)
            {
                try { if (p.DynamicStateType == HMIDynamicStateType.hmiDynamicStateTypeNoDynamic) continue; } catch (COMException) { continue; }
                object dyn = null;
                try { dyn = p.Dynamic; } catch (COMException) { }
                if (dyn == null) continue;
                var trig = dyn as HMIVariableTrigger;
                names.Add(p.Name + (trig != null ? "=tag:" + trig.VarName : dyn is IHMIScriptInfo ? "=vbs" : ""));
            }
            return string.Join(",", names);
        }

        /// <summary>Per-language object texts (LDTexts); cjkOnly keeps texts with CJK characters.</summary>
        public static List<Dictionary<string, object>> Texts(Document d, int lang, bool cjkOnly)
        {
            var list = new List<Dictionary<string, object>>();
            var cjk = new Regex("[\u3400-\u9FFF]");
            var lines = VbaHost.Enabled ? VbaHost.Run(d.Application, "op=texts", "doc=" + d.Name) : null;
            if (lines != null)
            {
                var rows = new List<Dictionary<string, object>>();
                foreach (string ln in lines)
                {
                    string[] f = ln.Split('\t');
                    if (f.Length < 5) { rows = null; break; }
                    object id = VbaHost.Untag(f[2]);
                    string s = VbaHost.Unesc(f[3]);
                    if (lang > 0 && Convert.ToInt32(id) != lang) continue;
                    if (s.Length == 0 || (cjkOnly && !cjk.IsMatch(s))) continue;
                    rows.Add(new Dictionary<string, object> { { "name", VbaHost.Unesc(f[0]) }, { "type", VbaHost.Unesc(f[1]) }, { "lang", id }, { "text", s }, { "visible", VbaHost.Untag(f[4]) } });
                }
                if (rows != null) return rows;
            }
            foreach (HMIObject o in d.HMIObjects)
            {
                if (o.Type == "HMIGroup") continue;
                var texts = Late(o, "LDTexts") as IEnumerable;
                if (texts == null) continue;
                foreach (HMILanguageText t in texts)
                {
                    if (lang > 0 && t.LanguageID != lang) continue;
                    string s = t.DisplayName ?? "";
                    if (s.Length == 0 || (cjkOnly && !cjk.IsMatch(s))) continue;
                    list.Add(new Dictionary<string, object> { { "name", Convert.ToString(o.ObjectName.value) }, { "type", o.Type }, { "lang", t.LanguageID }, { "text", s }, { "visible", Prop(o, "Visible") } });
                }
            }
            return list;
        }
    }
}
